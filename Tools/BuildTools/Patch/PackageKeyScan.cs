using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DGame.PatchTools
{
    /// <summary>
    /// 查安装包内置资源里有没有登录密钥：旧的密钥字段名，或 PEM 标记。只给出命中数，不留内容和位置。
    /// 资源包是 LZ4 压缩的 UnityFS，前面还可能加了偏移字节，直接搜文件会漏，所以先解开再搜。
    /// </summary>
    public sealed class PackageKeyScan
    {
        private const string ASSETS = "assets/yoo/";
        private static readonly string[] s_fields = { "AccountTokenPrivateKeyPem", "AccountTokenPublicKeyPem" };

        /// <summary>解开并查过的资源包数。</summary>
        public int Bundles;
        /// <summary>没能解开的资源包数。查不了就不能当作没有。</summary>
        public int Unreadable;
        /// <summary>密钥字段名的命中数。表里不存字段名，它们在读表代码 GameProto.dll 里。</summary>
        public int FieldNames;
        /// <summary>PEM 标记的命中数。</summary>
        public int PemMarkers;
        /// <summary>查到了功能参数表和它的读表代码；没查到说明查的不是完整的包。</summary>
        public bool HasConfig => m_hasTable && m_hasCode;

        private bool m_hasTable;
        private bool m_hasCode;

        public static PackageKeyScan ScanApk(string path)
        {
            var scan = new PackageKeyScan();
            using var apk = ZipFile.OpenRead(path);
            foreach (var entry in apk.Entries)
            {
                if (!entry.FullName.StartsWith(ASSETS, StringComparison.Ordinal) || entry.Length == 0)
                {
                    continue;
                }
                var data = new byte[entry.Length];
                using (var stream = entry.Open())
                {
                    stream.ReadExactly(data);
                }
                scan.Add(entry.FullName, data);
            }
            return scan;
        }

        private void Add(string name, byte[] data)
        {
            int start = data.AsSpan(0, Math.Min(data.Length, 128)).IndexOf("UnityFS\0"u8);
            if (start < 0 && !name.EndsWith(".bundle", StringComparison.Ordinal) && !name.EndsWith(".rawfile", StringComparison.Ordinal))
            {
                Search(data);
                return;
            }
            try
            {
                byte[] content = Unpack(data.AsSpan(start));
                Search(content);
                // 只认解开的资源包：资源清单里也写着表的路径，表没进包时它照样在。
                m_hasTable |= content.AsSpan().IndexOf("tbfuncparamconfig"u8) >= 0;
                m_hasCode |= content.AsSpan().IndexOf("TbFuncParamConfig"u8) >= 0;
                Bundles++;
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidDataException || e is OverflowException)
            {
                Unreadable++;
            }
        }

        private void Search(ReadOnlySpan<byte> data)
        {
            foreach (string field in s_fields)
            {
                FieldNames += data.Count(Encoding.ASCII.GetBytes(field)) + data.Count(Encoding.Unicode.GetBytes(field));
            }
            // 文本里的 PEM 不分类型都算。代码里的字符串是 UTF-16，System.dll 自带证书标记常量，所以那里只认密钥。
            PemMarkers += CountPem(data, 1, false) + CountPem(data, 2, true);
        }

        private static int CountPem(ReadOnlySpan<byte> data, int width, bool keyOnly)
        {
            byte[] begin = (width == 1 ? Encoding.ASCII : Encoding.Unicode).GetBytes("-----BEGIN ");
            int count = 0;
            for (int at = data.IndexOf(begin); at >= 0; at = data.IndexOf(begin))
            {
                data = data.Slice(at + begin.Length);
                var label = new StringBuilder();
                for (int i = 0; i + width <= data.Length && label.Length < 64 && (width == 1 || data[i + 1] == 0); i += width)
                {
                    label.Append((char)data[i]);
                }
                string text = label.ToString();
                int end = text.IndexOf("-----", StringComparison.Ordinal);
                if (end > 0 && (!keyOnly || text.AsSpan(0, end).EndsWith("KEY")))
                {
                    count++;
                }
            }
            return count;
        }

        /// <summary>解开一个 UnityFS 资源包，返回连在一起的全部内容。</summary>
        private static byte[] Unpack(ReadOnlySpan<byte> bundle)
        {
            int at = "UnityFS\0".Length;
            uint version = BinaryPrimitives.ReadUInt32BigEndian(bundle.Slice(at));
            at += 4;
            for (int i = 0; i < 2; i++)
            {
                at += bundle.Slice(at).IndexOf((byte)0) + 1;
            }
            long size = BinaryPrimitives.ReadInt64BigEndian(bundle.Slice(at));
            int packed = BinaryPrimitives.ReadInt32BigEndian(bundle.Slice(at + 8));
            int unpacked = BinaryPrimitives.ReadInt32BigEndian(bundle.Slice(at + 12));
            int flags = BinaryPrimitives.ReadInt32BigEndian(bundle.Slice(at + 16));
            at += 20;
            if (size != bundle.Length)
            {
                throw new InvalidDataException("长度不符");
            }
            if (version >= 7)
            {
                at = Align(at);
            }
            bool infoAtEnd = (flags & 0x80) != 0;
            byte[] info = Decompress(bundle.Slice(infoAtEnd ? bundle.Length - packed : at, packed), unpacked, flags & 0x3F);
            if (!infoAtEnd)
            {
                at += packed;
            }
            if ((flags & 0x200) != 0)
            {
                at = Align(at);
            }
            int blocks = BinaryPrimitives.ReadInt32BigEndian(info.AsSpan(16));
            using var output = new MemoryStream();
            for (int i = 0; i < blocks; i++)
            {
                var block = info.AsSpan(20 + i * 10);
                int length = BinaryPrimitives.ReadInt32BigEndian(block);
                int stored = BinaryPrimitives.ReadInt32BigEndian(block.Slice(4));
                output.Write(Decompress(bundle.Slice(at, stored), length, BinaryPrimitives.ReadUInt16BigEndian(block.Slice(8)) & 0x3F));
                at += stored;
            }
            return output.ToArray();
        }

        private static int Align(int at) => (at + 15) & ~15;

        private static byte[] Decompress(ReadOnlySpan<byte> source, int length, int method)
        {
            if (method == 0)
            {
                return source.ToArray();
            }
            if (method != 2 && method != 3)
            {
                throw new InvalidDataException("只支持 LZ4");
            }
            var output = new byte[length];
            int read = 0, write = 0;
            while (read < source.Length)
            {
                int token = source[read++];
                int literals = Length(source, ref read, token >> 4);
                source.Slice(read, literals).CopyTo(output.AsSpan(write));
                read += literals;
                write += literals;
                if (read == source.Length)
                {
                    break;
                }
                int from = write - BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(read));
                read += 2;
                int match = Length(source, ref read, token & 15) + 4;
                if (from < 0 || from >= write || match > length - write)
                {
                    throw new InvalidDataException("LZ4 数据损坏");
                }
                // 来源可以和目标重叠，只能逐字节复制。
                for (int i = 0; i < match; i++)
                {
                    output[write++] = output[from++];
                }
            }
            return write == length ? output : throw new InvalidDataException("解开后的长度不符");
        }

        private static int Length(ReadOnlySpan<byte> source, ref int read, int value)
        {
            if (value < 15)
            {
                return value;
            }
            byte next;
            do
            {
                next = read < source.Length ? source[read++] : throw new InvalidDataException("LZ4 数据损坏");
                value += next;
            }
            while (next == 255);
            return value;
        }
    }
}
