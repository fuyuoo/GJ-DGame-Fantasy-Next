using System.Buffers.Binary;
using System.Text;

namespace DGame.SpineSkeleton;

/// <summary>按 Spine 二进制格式写基本类型，对应 SkeletonBinary.SkeletonInput 的各个读取方法。</summary>
internal sealed class BinaryOutput
{
    private readonly MemoryStream _stream = new();

    public void Byte(int value) => _stream.WriteByte((byte)value);

    /// <summary>变长正整数，每字节 7 位。</summary>
    public void VarInt(int value)
    {
        uint rest = (uint)value;
        for (; rest >= 0x80; rest >>= 7)
            Byte((int)(rest & 0x7f | 0x80));
        Byte((int)rest);
    }

    public void Float(float value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteSingleBigEndian(bytes, value);
        _stream.Write(bytes);
    }

    public void Floats(IEnumerable<float> values)
    {
        foreach (float value in values)
            Float(value);
    }

    public void Color(uint rgba)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, rgba);
        _stream.Write(bytes);
    }

    public void Text(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        VarInt(bytes.Length + 1);
        _stream.Write(bytes);
    }

    public void Append(BinaryOutput other) => other._stream.WriteTo(_stream);

    public byte[] ToArray() => _stream.ToArray();
}
