using System.Buffers.Binary;

namespace PokeDsStudio.Nds.Rom;

/// <summary>Entry of the overlay table (32 bytes).</summary>
public sealed class OverlayEntry
{
    /// <summary>Size in bytes of one overlay table entry.</summary>
    public const int Size = 32;

    /// <summary>Overlay number.</summary>
    public uint Id { get; set; }

    /// <summary>RAM address where the overlay is loaded.</summary>
    public uint RamAddress { get; set; }

    /// <summary>Size in RAM (decompressed size).</summary>
    public uint RamSize { get; set; }

    /// <summary>Size in bytes of the uninitialized data (BSS) of the overlay.</summary>
    public uint BssSize { get; set; }

    /// <summary>Start address of the static initializer functions of the overlay.</summary>
    public uint StaticInitStart { get; set; }

    /// <summary>End address of the static initializer functions of the overlay.</summary>
    public uint StaticInitEnd { get; set; }

    /// <summary>Identifier of the file holding the overlay.</summary>
    public uint FileId { get; set; }

    /// <summary>Raw field: compressed size (24 bits) | flags (8 high bits).</summary>
    public uint CompressedField { get; set; }

    /// <summary>True if the overlay file is compressed.</summary>
    public bool IsCompressed
    {
        get
        {
            return (CompressedField & 0x0100_0000) != 0;
        }
        set
        {
            CompressedField = value ? CompressedField | 0x0100_0000 : CompressedField & ~0x0100_0000u;
        }
    }

    /// <summary>Compressed size in bytes, stored in the 24 low bits of the compression field.</summary>
    public uint CompressedSize
    {
        get
        {
            return CompressedField & 0xFFFFFF;
        }
        set
        {
            CompressedField = (CompressedField & 0xFF00_0000) | (value & 0xFFFFFF);
        }
    }

    /// <summary>Reads an overlay entry from a 32-byte table record.</summary>
    public static OverlayEntry Read(ReadOnlySpan<byte> s)
    {
        return new()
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
    }

    /// <summary>Writes the entry into a 32-byte table record.</summary>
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

    /// <summary>Reads a whole overlay table into a list of entries.</summary>
    public static List<OverlayEntry> ReadTable(ReadOnlySpan<byte> table)
    {
        var list = new List<OverlayEntry>(table.Length / Size);
        for (int i = 0; i + Size <= table.Length; i += Size)
        {
            list.Add(Read(table[i..]));
        }

        return list;
    }

    /// <summary>Writes a list of entries as an overlay table.</summary>
    public static byte[] WriteTable(IReadOnlyList<OverlayEntry> entries)
    {
        byte[] data = new byte[entries.Count * Size];
        for (int i = 0; i < entries.Count; i++)
        {
            entries[i].Write(data.AsSpan(i * Size));
        }

        return data;
    }
}
