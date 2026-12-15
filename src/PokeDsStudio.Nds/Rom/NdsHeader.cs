using System.Buffers.Binary;
using System.Text;

namespace PokeDsStudio.Nds.Rom;

/// <summary>
/// ROM header area (everything before the ARM9, usually 0x4000 bytes).
/// Unknown fields are kept as is for a faithful rebuild.
/// </summary>
public sealed class NdsHeader
{
    /// <summary>Length in bytes of the header area covered by the header CRC.</summary>
    public const int CrcRegionLength = 0x15E;

    /// <summary>Raw bytes of the header, edited in place.</summary>
    public byte[] Data { get; }

    /// <summary>Wraps header bytes, and throws InvalidDataException if there are fewer than 0x200.</summary>
    public NdsHeader(byte[] data)
    {
        if (data.Length < 0x200)
        {
            throw new InvalidDataException("En-tête NDS trop court.");
        }

        Data = data;
    }

    private uint U32(int o)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(o));
    }

    private void U32(int o, uint v)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(Data.AsSpan(o), v);
    }

    private ushort U16(int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(o));
    }

    private void U16(int o, ushort v)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(Data.AsSpan(o), v);
    }

    /// <summary>Game title, up to 12 ASCII characters.</summary>
    public string Title
    {
        get
        {
            return Encoding.ASCII.GetString(Data, 0x00, 12).TrimEnd('\0');
        }
    }

    /// <summary>Four-character game code.</summary>
    public string GameCode
    {
        get
        {
            return Encoding.ASCII.GetString(Data, 0x0C, 4);
        }
    }

    /// <summary>Two-character maker code.</summary>
    public string MakerCode
    {
        get
        {
            return Encoding.ASCII.GetString(Data, 0x10, 2);
        }
    }

    /// <summary>Unit code byte; bit 1 set means DSi enhanced.</summary>
    public byte UnitCode
    {
        get
        {
            return Data[0x12];
        }
    }

    /// <summary>True if the ROM is flagged as DSi enhanced.</summary>
    public bool IsDsiEnhanced
    {
        get
        {
            return (UnitCode & 0x02) != 0;
        }
    }

    /// <summary>Device capacity byte of the cartridge.</summary>
    public byte DeviceCapacity
    {
        get
        {
            return Data[0x14];
        }
        set
        {
            Data[0x14] = value;
        }
    }

    /// <summary>ROM version number.</summary>
    public byte RomVersion
    {
        get
        {
            return Data[0x1E];
        }
    }

    /// <summary>Offset of the ARM9 binary in the ROM.</summary>
    public uint Arm9Offset
    {
        get
        {
            return U32(0x20);
        }
        set
        {
            U32(0x20, value);
        }
    }

    /// <summary>Entry point address of the ARM9 binary.</summary>
    public uint Arm9Entry
    {
        get
        {
            return U32(0x24);
        }
    }

    /// <summary>RAM address where the ARM9 binary is loaded.</summary>
    public uint Arm9RamAddress
    {
        get
        {
            return U32(0x28);
        }
    }

    /// <summary>Size in bytes of the ARM9 binary.</summary>
    public uint Arm9Size
    {
        get
        {
            return U32(0x2C);
        }
        set
        {
            U32(0x2C, value);
        }
    }

    /// <summary>Offset of the ARM7 binary in the ROM.</summary>
    public uint Arm7Offset
    {
        get
        {
            return U32(0x30);
        }
        set
        {
            U32(0x30, value);
        }
    }

    /// <summary>RAM address where the ARM7 binary is loaded.</summary>
    public uint Arm7RamAddress
    {
        get
        {
            return U32(0x38);
        }
    }

    /// <summary>Size in bytes of the ARM7 binary.</summary>
    public uint Arm7Size
    {
        get
        {
            return U32(0x3C);
        }
        set
        {
            U32(0x3C, value);
        }
    }

    /// <summary>Offset of the file name table.</summary>
    public uint FntOffset
    {
        get
        {
            return U32(0x40);
        }
        set
        {
            U32(0x40, value);
        }
    }

    /// <summary>Size in bytes of the file name table.</summary>
    public uint FntSize
    {
        get
        {
            return U32(0x44);
        }
        set
        {
            U32(0x44, value);
        }
    }

    /// <summary>Offset of the file allocation table.</summary>
    public uint FatOffset
    {
        get
        {
            return U32(0x48);
        }
        set
        {
            U32(0x48, value);
        }
    }

    /// <summary>Size in bytes of the file allocation table.</summary>
    public uint FatSize
    {
        get
        {
            return U32(0x4C);
        }
        set
        {
            U32(0x4C, value);
        }
    }

    /// <summary>Offset of the ARM9 overlay table.</summary>
    public uint Arm9OverlayOffset
    {
        get
        {
            return U32(0x50);
        }
        set
        {
            U32(0x50, value);
        }
    }

    /// <summary>Size in bytes of the ARM9 overlay table.</summary>
    public uint Arm9OverlaySize
    {
        get
        {
            return U32(0x54);
        }
        set
        {
            U32(0x54, value);
        }
    }

    /// <summary>Offset of the ARM7 overlay table.</summary>
    public uint Arm7OverlayOffset
    {
        get
        {
            return U32(0x58);
        }
        set
        {
            U32(0x58, value);
        }
    }

    /// <summary>Size in bytes of the ARM7 overlay table.</summary>
    public uint Arm7OverlaySize
    {
        get
        {
            return U32(0x5C);
        }
        set
        {
            U32(0x5C, value);
        }
    }

    /// <summary>Offset of the banner.</summary>
    public uint BannerOffset
    {
        get
        {
            return U32(0x68);
        }
        set
        {
            U32(0x68, value);
        }
    }

    /// <summary>End of the "NDS" data (excluding the DSi area).</summary>
    public uint UsedRomSize
    {
        get
        {
            return U32(0x80);
        }
        set
        {
            U32(0x80, value);
        }
    }

    /// <summary>Size in bytes of the header as declared in the ROM.</summary>
    public uint HeaderSize
    {
        get
        {
            return U32(0x84);
        }
    }

    /// <summary>CRC-16 stored in the header, covering the first 0x15E bytes.</summary>
    public ushort HeaderCrc
    {
        get
        {
            return U16(0x15E);
        }
        set
        {
            U16(0x15E, value);
        }
    }

    // --- DSi extended area (only if IsDsiEnhanced) ---
    internal static readonly int[] s_dsiOffsetFields = [0x1C0, 0x1D0, 0x1E8, 0x1F0, 0x1F8, 0x220, 0x228];

    internal uint ReadField(int offset)
    {
        return U32(offset);
    }

    internal void WriteField(int offset, uint value)
    {
        U32(offset, value);
    }

    /// <summary>Size in bytes of the DSi banner, or 0 if the ROM is not DSi enhanced.</summary>
    public uint DsiBannerSize
    {
        get
        {
            return IsDsiEnhanced ? U32(0x208) : 0;
        }
    }

    /// <summary>Total ROM size declared by DSi enhanced ROMs.</summary>
    public uint DsiTotalRomSize
    {
        get
        {
            return U32(0x210);
        }
        set
        {
            U32(0x210, value);
        }
    }

    /// <summary>True if the stored header CRC matches the header contents.</summary>
    public bool IsCrcValid
    {
        get
        {
            return Crc16.Compute(Data.AsSpan(0, CrcRegionLength)) == HeaderCrc;
        }
    }

    /// <summary>Recomputes the header CRC and stores it in the header.</summary>
    public void UpdateCrc()
    {
        HeaderCrc = Crc16.Compute(Data.AsSpan(0, CrcRegionLength));
    }
}
