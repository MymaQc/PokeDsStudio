using System.Buffers.Binary;

namespace PokeDsStudio.Nds.Rom;

/// <summary>Entry of the overlay table (32 bytes).</summary>
public sealed class OverlayEntry
{
    public const int Size = 32;

    public uint Id { get; set; }
    public uint RamAddress { get; set; }
    /// <summary>Size in RAM (decompressed size).</summary>
    public uint RamSize { get; set; }
    public uint BssSize { get; set; }
    public uint StaticInitStart { get; set; }
    public uint StaticInitEnd { get; set; }
    public uint FileId { get; set; }
    /// <summary>Raw field: compressed size (24 bits) | flags (8 high bits).</summary>
    public uint CompressedField { get; set; }

    public bool IsCompressed
    {
        get => (CompressedField & 0x0100_0000) != 0;
        set => CompressedField = value ? CompressedField | 0x0100_0000 : CompressedField & ~0x0100_0000u;
    }

    public uint CompressedSize
    {
        get => CompressedField & 0xFFFFFF;
        set => CompressedField = (CompressedField & 0xFF00_0000) | (value & 0xFFFFFF);
    }

    public static OverlayEntry Read(ReadOnlySpan<byte> s) => new()
    {
        Id = BinaryPrimitives.ReadUInt32LittleEndian(s),
        RamAddress = BinaryPrimitives.ReadUInt32LittleEndian(s[4..]),
        RamSize = BinaryPrimitives.ReadUInt32LittleEndian(s[8..]),
        BssSize = BinaryPrimitives.ReadUInt32LittleEndian(s[12..]),
        StaticInitStart = BinaryPrimitives.ReadUInt32LittleEndian(s[16..]),
        StaticInitEnd = BinaryPrimitives.ReadUInt32LittleEndian(s[20..]),
        FileId = BinaryPrimitives.ReadUInt32LittleEndian(s[24..]),
        CompressedField = BinaryPrimitives.ReadUInt32LittleEndian(s[28..]),
    };

    public void Write(Span<byte> s)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(s, Id);
        BinaryPrimitives.WriteUInt32LittleEndian(s[4..], RamAddress);
        BinaryPrimitives.WriteUInt32LittleEndian(s[8..], RamSize);
        BinaryPrimitives.WriteUInt32LittleEndian(s[12..], BssSize);
        BinaryPrimitives.WriteUInt32LittleEndian(s[16..], StaticInitStart);
        BinaryPrimitives.WriteUInt32LittleEndian(s[20..], StaticInitEnd);
        BinaryPrimitives.WriteUInt32LittleEndian(s[24..], FileId);
        BinaryPrimitives.WriteUInt32LittleEndian(s[28..], CompressedField);
    }

    public static List<OverlayEntry> ReadTable(ReadOnlySpan<byte> table)
    {
        var list = new List<OverlayEntry>(table.Length / Size);
        for (int i = 0; i + Size <= table.Length; i += Size)
            list.Add(Read(table[i..]));
        return list;
    }

    public static byte[] WriteTable(IReadOnlyList<OverlayEntry> entries)
    {
        var data = new byte[entries.Count * Size];
        for (int i = 0; i < entries.Count; i++)
            entries[i].Write(data.AsSpan(i * Size));
        return data;
    }
}
