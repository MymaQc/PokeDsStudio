using System.Buffers.Binary;
using System.Text;

namespace PokeDsStudio.Nds.Rom;

/// <summary>
/// ROM header area (everything before the ARM9, usually 0x4000 bytes).
/// Unknown fields are kept as is for a faithful rebuild.
/// </summary>
public sealed class NdsHeader
{
    public const int CrcRegionLength = 0x15E;

    public byte[] Data { get; }

    public NdsHeader(byte[] data)
    {
        if (data.Length < 0x200)
            throw new InvalidDataException("En-tête NDS trop court.");
        Data = data;
    }

    private uint U32(int o) => BinaryPrimitives.ReadUInt32LittleEndian(Data.AsSpan(o));
    private void U32(int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Data.AsSpan(o), v);
    private ushort U16(int o) => BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(o));
    private void U16(int o, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(Data.AsSpan(o), v);

    public string Title => Encoding.ASCII.GetString(Data, 0x00, 12).TrimEnd('\0');
    public string GameCode => Encoding.ASCII.GetString(Data, 0x0C, 4);
    public string MakerCode => Encoding.ASCII.GetString(Data, 0x10, 2);
    public byte UnitCode => Data[0x12];
    public bool IsDsiEnhanced => (UnitCode & 0x02) != 0;
    public byte DeviceCapacity { get => Data[0x14]; set => Data[0x14] = value; }
    public byte RomVersion => Data[0x1E];

    public uint Arm9Offset { get => U32(0x20); set => U32(0x20, value); }
    public uint Arm9Entry => U32(0x24);
    public uint Arm9RamAddress => U32(0x28);
    public uint Arm9Size { get => U32(0x2C); set => U32(0x2C, value); }

    public uint Arm7Offset { get => U32(0x30); set => U32(0x30, value); }
    public uint Arm7RamAddress => U32(0x38);
    public uint Arm7Size { get => U32(0x3C); set => U32(0x3C, value); }

    public uint FntOffset { get => U32(0x40); set => U32(0x40, value); }
    public uint FntSize { get => U32(0x44); set => U32(0x44, value); }
    public uint FatOffset { get => U32(0x48); set => U32(0x48, value); }
    public uint FatSize { get => U32(0x4C); set => U32(0x4C, value); }

    public uint Arm9OverlayOffset { get => U32(0x50); set => U32(0x50, value); }
    public uint Arm9OverlaySize { get => U32(0x54); set => U32(0x54, value); }
    public uint Arm7OverlayOffset { get => U32(0x58); set => U32(0x58, value); }
    public uint Arm7OverlaySize { get => U32(0x5C); set => U32(0x5C, value); }

    public uint BannerOffset { get => U32(0x68); set => U32(0x68, value); }

    /// <summary>End of the "NDS" data (excluding the DSi area).</summary>
    public uint UsedRomSize { get => U32(0x80); set => U32(0x80, value); }
    public uint HeaderSize => U32(0x84);

    public ushort HeaderCrc { get => U16(0x15E); set => U16(0x15E, value); }

    // --- DSi extended area (only if IsDsiEnhanced) ---
    internal static readonly int[] DsiOffsetFields = [0x1C0, 0x1D0, 0x1E8, 0x1F0, 0x1F8, 0x220, 0x228];
    internal uint ReadField(int offset) => U32(offset);
    internal void WriteField(int offset, uint value) => U32(offset, value);
    public uint DsiBannerSize => IsDsiEnhanced ? U32(0x208) : 0;
    public uint DsiTotalRomSize { get => U32(0x210); set => U32(0x210, value); }

    public bool IsCrcValid => Crc16.Compute(Data.AsSpan(0, CrcRegionLength)) == HeaderCrc;

    public void UpdateCrc() => HeaderCrc = Crc16.Compute(Data.AsSpan(0, CrcRegionLength));
}
