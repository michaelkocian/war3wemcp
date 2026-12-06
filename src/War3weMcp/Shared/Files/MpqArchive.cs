using System.IO.Compression;
using System.Text;
using War3weMcp.Exceptions;

namespace War3weMcp.Shared.Files;

/// <summary>
/// Reads single files out of a map archive (.w3x/.w3m: an MPQ, usually behind a 512-byte map
/// header). Just enough MPQ for the files the editor writes: hash/block table lookup, plain and
/// zlib-compressed sectors. Encrypted, imploded or bzip2 files are refused.
/// </summary>
public sealed class MpqArchive
{
    private const uint Signature = 0x1A51504D;                   // "MPQ\x1A"
    private const uint FileExists = 0x80000000;
    private const uint FileCompressed = 0x00000200;
    private const uint FileImploded = 0x00000100;
    private const uint FileEncrypted = 0x00010000;
    private const uint FileSingleUnit = 0x01000000;
    private const uint FileSectorCrc = 0x04000000;
    private const uint HashEntryEmpty = 0xFFFFFFFF;
    private const uint HashEntryDeleted = 0xFFFFFFFE;
    private const byte ZlibCompression = 0x02;

    private static readonly uint[] CryptTable = BuildCryptTable();

    private readonly byte[] data;
    private readonly long archiveStart;
    private readonly int sectorSize;
    private readonly uint[] hashTable;
    private readonly uint[] blockTable;

    private MpqArchive(byte[] data)
    {
        this.data = data;
        archiveStart = FindHeader(data);
        sectorSize = 512 << BitConverter.ToUInt16(data, (int)archiveStart + 0x0E);
        var hashTableOffset = BitConverter.ToUInt32(data, (int)archiveStart + 0x10);
        var blockTableOffset = BitConverter.ToUInt32(data, (int)archiveStart + 0x14);
        var hashEntries = BitConverter.ToUInt32(data, (int)archiveStart + 0x18);
        var blockEntries = BitConverter.ToUInt32(data, (int)archiveStart + 0x1C);
        hashTable = ReadTable(archiveStart + hashTableOffset, hashEntries * 4, HashString("(hash table)", 3));
        blockTable = ReadTable(archiveStart + blockTableOffset, blockEntries * 4, HashString("(block table)", 3));
    }

    /// <summary>Opens a map file; it is read into memory at once, so the editor may keep writing it.</summary>
    public static MpqArchive Open(string path)
    {
        byte[] bytes;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }
        return new MpqArchive(bytes);
    }

    /// <summary>A file's bytes, or null when the archive has no such file.</summary>
    public byte[]? ReadFile(string name)
    {
        var block = FindBlock(name);
        if (block < 0)
        {
            return null;
        }
        var offset = blockTable[block * 4];
        var archivedSize = blockTable[block * 4 + 1];
        var fileSize = blockTable[block * 4 + 2];
        var flags = blockTable[block * 4 + 3];
        if ((flags & FileExists) == 0)
        {
            return null;
        }
        if ((flags & (FileEncrypted | FileImploded)) != 0)
        {
            throw new EditorException($"'{name}' is stored encrypted or imploded, which this reader does not support.");
        }
        var start = archiveStart + offset;
        if ((flags & FileCompressed) == 0)
        {
            return data.AsSpan((int)start, (int)fileSize).ToArray();
        }
        if ((flags & FileSingleUnit) != 0)
        {
            return DecompressSector(data.AsSpan((int)start, (int)archivedSize), (int)fileSize, name);
        }
        var sectorCount = (int)((fileSize + sectorSize - 1) / sectorSize);
        var tableLength = sectorCount + 1 + ((flags & FileSectorCrc) != 0 ? 1 : 0);
        var sectorOffsets = Enumerable.Range(0, tableLength).Select(index => BitConverter.ToUInt32(data, (int)start + index * 4)).ToArray();
        var output = new byte[fileSize];
        for (var sector = 0; sector < sectorCount; sector++)
        {
            var expected = (int)Math.Min(sectorSize, fileSize - (long)sector * sectorSize);
            var raw = data.AsSpan((int)(start + sectorOffsets[sector]), (int)(sectorOffsets[sector + 1] - sectorOffsets[sector]));
            DecompressSector(raw, expected, name).CopyTo(output, sector * sectorSize);
        }
        return output;
    }

    /// <summary>A file as UTF-8 text, or null when missing.</summary>
    public string? ReadText(string name) => ReadFile(name) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;

    private static byte[] DecompressSector(ReadOnlySpan<byte> raw, int expectedSize, string name)
    {
        if (raw.Length >= expectedSize)                          // stored: compressing did not pay off
        {
            return raw[..expectedSize].ToArray();
        }
        if (raw[0] != ZlibCompression)
        {
            throw new EditorException($"'{name}' uses MPQ compression 0x{raw[0]:X2}; only zlib is supported.");
        }
        using var input = new MemoryStream(raw[1..].ToArray());
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        var output = new byte[expectedSize];
        zlib.ReadExactly(output);
        return output;
    }

    private int FindBlock(string name)
    {
        var entries = hashTable.Length / 4;
        if (entries == 0)
        {
            return -1;
        }
        var nameA = HashString(name, 1);
        var nameB = HashString(name, 2);
        var start = (int)(HashString(name, 0) % (uint)entries);
        for (var probe = 0; probe < entries; probe++)
        {
            var index = (start + probe) % entries;
            var block = hashTable[index * 4 + 3];
            if (block == HashEntryEmpty)
            {
                return -1;
            }
            if (block != HashEntryDeleted && hashTable[index * 4] == nameA && hashTable[index * 4 + 1] == nameB)
            {
                return (int)block;
            }
        }
        return -1;
    }

    private static long FindHeader(byte[] bytes)
    {
        for (long offset = 0; offset + 32 <= bytes.Length; offset += 512)
        {
            if (BitConverter.ToUInt32(bytes, (int)offset) == Signature)
            {
                return offset;
            }
        }
        throw new EditorException("Not a Warcraft III map: no MPQ archive found in the file.");
    }

    private uint[] ReadTable(long offset, uint words, uint key)
    {
        var table = new uint[words];
        for (var index = 0; index < words; index++)
        {
            table[index] = BitConverter.ToUInt32(data, (int)(offset + index * 4));
        }
        Decrypt(table, key);
        return table;
    }

    private static void Decrypt(uint[] words, uint key)
    {
        uint seed = 0xEEEEEEEE;
        for (var index = 0; index < words.Length; index++)
        {
            seed += CryptTable[0x400 + (key & 0xFF)];
            var plain = words[index] ^ (key + seed);
            key = ((~key << 0x15) + 0x11111111) | (key >> 0x0B);
            seed = plain + seed + (seed << 5) + 3;
            words[index] = plain;
        }
    }

    private static uint HashString(string text, uint hashType)
    {
        uint seed1 = 0x7FED7FED, seed2 = 0xEEEEEEEE;
        foreach (var character in text.ToUpperInvariant().Replace('/', '\\'))
        {
            var value = (uint)character;
            seed1 = CryptTable[hashType * 0x100 + value] ^ (seed1 + seed2);
            seed2 = value + seed1 + seed2 + (seed2 << 5) + 3;
        }
        return seed1;
    }

    private static uint[] BuildCryptTable()
    {
        var table = new uint[0x500];
        uint seed = 0x00100001;
        for (var index1 = 0; index1 < 0x100; index1++)
        {
            for (int index2 = index1, round = 0; round < 5; round++, index2 += 0x100)
            {
                seed = (seed * 125 + 3) % 0x2AAAAB;
                var high = (seed & 0xFFFF) << 0x10;
                seed = (seed * 125 + 3) % 0x2AAAAB;
                table[index2] = high | (seed & 0xFFFF);
            }
        }
        return table;
    }
}
