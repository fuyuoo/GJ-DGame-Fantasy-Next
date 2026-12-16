using System;
using System.Collections.Generic;
using System.IO;

namespace DGame.SharedGameplay
{
    /// <summary>
    /// 只读的快门结果。V1 预设为两个字节（版本、花签 ID），手写为版本、类型、笔数，
    /// 每笔为分区、点数以及 400×260 局部坐标。点数和坐标均为无符号 16 位小端。
    /// 不公开底层数组，克隆、离线积压和回执可安全共享。
    /// </summary>
    public sealed class ScheduleInk : IEquatable<ScheduleInk>
    {
        public const int Width = 400, Height = 260, MaxStrokes = 32, MaxPoints = 1024;
        public const int MaxBytes = 3 + 3 * MaxStrokes + 4 * MaxPoints;
        /// <summary>一批指令里至多几条带笔迹：客户端取批时遇到下一条就截断，Gate 与 Game 按 <see cref="FitsBatch"/> 校验。</summary>
        public const int MaxPerBatch = 1;
        public static readonly ScheduleInk Flower = new ScheduleInk(new byte[] { 1, 1 });
        readonly byte[] bytes;
        ScheduleInk(byte[] data) => bytes = data;
        public bool IsFlower => bytes[1] == 1;
        public byte[] Copy() => (byte[])bytes.Clone();

        /// <summary>一批指令的笔迹载荷能否提交：每条不超过 <see cref="MaxBytes"/>，非空的至多 <see cref="MaxPerBatch"/> 条。</summary>
        public static bool FitsBatch(IEnumerable<byte[]> inks)
        {
            int inked = 0;
            foreach (var ink in inks)
            {
                if (ink == null || ink.Length == 0) continue;
                if (ink.Length > MaxBytes || ++inked > MaxPerBatch) return false;
            }
            return true;
        }

        public static bool TryRead(byte[] data, out ScheduleInk ink)
        {
            ink = null;
            if (data == null || data.Length == 0) return true;
            if (data.Length < 2 || data.Length > MaxBytes || data[0] != 1) return false;
            if (data[1] == 1 && data.Length == 2) { ink = Flower; return true; }
            if (data[1] != 2 || data.Length < 3 || data[2] == 0 || data[2] > MaxStrokes) return false;
            int cursor = 3, points = 0;
            for (int i = 0; i < data[2]; i++)
            {
                if (cursor + 3 > data.Length || data[cursor++] > 1) return false;
                int n = Read(data, ref cursor);
                points += n;
                if (n < 2 || points > MaxPoints || cursor + 4 * n > data.Length) return false;
                int lastX = -1, lastY = -1;
                for (int j = 0; j < n; j++)
                {
                    int x = Read(data, ref cursor), y = Read(data, ref cursor);
                    if (x > Width || y > Height || x == lastX && y == lastY) return false;
                    lastX = x;
                    lastY = y;
                }
            }
            if (cursor != data.Length) return false;
            ink = new ScheduleInk((byte[])data.Clone());
            return true;
        }

        static int Read(byte[] data, ref int cursor)
        {
            int value = data[cursor] | data[cursor + 1] << 8;
            cursor += 2;
            return value;
        }

        public readonly struct Point
        {
            public readonly int X, Y;
            public Point(int x, int y) { X = x; Y = y; }
        }

        public sealed class Stroke
        {
            public int Side { get; }
            public List<Point> Points { get; } = new List<Point>();
            public Stroke(int side) => Side = side;
        }

        public static ScheduleInk Create(IReadOnlyList<Stroke> strokes)
        {
            if (strokes == null || strokes.Count == 0 || strokes.Count > MaxStrokes)
                throw new ArgumentException("Invalid stroke count");
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer);
            writer.Write((byte)1);
            writer.Write((byte)2);
            writer.Write((byte)strokes.Count);
            int total = 0;
            foreach (var stroke in strokes)
            {
                total += stroke.Points.Count;
                if (total > MaxPoints || (uint)stroke.Side > 1) throw new ArgumentException("Invalid stroke");
                writer.Write((byte)stroke.Side);
                writer.Write((ushort)stroke.Points.Count);
                foreach (var point in stroke.Points)
                {
                    if ((uint)point.X > Width || (uint)point.Y > Height) throw new ArgumentException("Invalid point");
                    writer.Write((ushort)point.X);
                    writer.Write((ushort)point.Y);
                }
            }
            if (!TryRead(buffer.ToArray(), out var ink)) throw new ArgumentException("Invalid drawing");
            return ink;
        }

        public List<Stroke> Unpack()
        {
            if (IsFlower) throw new InvalidOperationException("Preset has no custom strokes");
            int cursor = 3;
            var result = new List<Stroke>();
            for (int i = 0; i < bytes[2]; i++)
            {
                var stroke = new Stroke(bytes[cursor++]);
                int n = Read(bytes, ref cursor);
                for (int j = 0; j < n; j++)
                    stroke.Points.Add(new Point(Read(bytes, ref cursor), Read(bytes, ref cursor)));
                result.Add(stroke);
            }
            return result;
        }

        public bool Equals(ScheduleInk other) => other != null && bytes.AsSpan().SequenceEqual(other.bytes);
        public override bool Equals(object obj) => Equals(obj as ScheduleInk);
        public override int GetHashCode()
        {
            int hash = 17;
            foreach (byte b in bytes) hash = unchecked(hash * 31 + b);
            return hash;
        }
    }
}
