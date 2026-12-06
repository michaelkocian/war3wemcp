using System.Buffers.Binary;

namespace War3weMcp.Extensions;

/// <summary>Little-endian reads and writes of the editor's in-memory structures.</summary>
public static class ByteArrayExtensions
{
    public static int ReadInt32(this byte[] bytes, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset));

    public static uint ReadUInt32(this byte[] bytes, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));

    public static long ReadInt64(this byte[] bytes, int offset) =>
        BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan(offset));

    public static float ReadSingle(this byte[] bytes, int offset) =>
        BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(offset));

    public static void WriteInt32(this byte[] bytes, int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);

    public static void WriteUInt32(this byte[] bytes, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);

    public static void WriteInt64(this byte[] bytes, int offset, long value) =>
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(offset), value);

    public static void WriteSingle(this byte[] bytes, int offset, float value) =>
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(offset), value);

    /// <summary>True if every byte is printable ASCII without space, as in a four-character code ("hfoo").</summary>
    public static bool IsPrintableAscii(this ReadOnlySpan<byte> bytes)
    {
        foreach (var value in bytes)
        {
            if (value <= 0x20 || value >= 0x7F)
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Every offset at which <paramref name="pattern"/> occurs, overlapping matches included.</summary>
    public static IEnumerable<int> IndexesOf(this byte[] bytes, byte[] pattern, int length)
    {
        var position = 0;
        while (position <= length - pattern.Length)
        {
            var found = bytes.AsSpan(position, length - position).IndexOf(pattern);
            if (found < 0)
            {
                yield break;
            }
            yield return position + found;
            position += found + 1;
        }
    }
}
