using System.Buffers.Binary;
using System.Text;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Compression;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Tests;

public class RomTests
{
    [Fact]
    public void Narc_RoundTrip()
    {
        var files = Enumerable.Range(0, 20).Select(i => CompressionTests.MakeData(i * 13, i)).ToList();
        var narc = new Narc(files);
        var parsed = Narc.Parse(narc.ToBytes());
        Assert.Equal(files.Count, parsed.Count);
        for (int i = 0; i < files.Count; i++)
        {
            Assert.Equal(files[i], parsed[i]);
        }
    }

    [Fact]
    public void FileNameTable_BuildAndParse()
    {
        var root = new NitroDirectory("", null);
        root.AddFile("root.bin", 2);
        NitroDirectory a = root.AddDirectory("a");
        NitroDirectory a0 = a.AddDirectory("0");
        a0.AddFile("0", 3);
        a0.AddFile("1", 4);
        NitroDirectory poke = root.AddDirectory("poketool");
        poke.AddFile("personal.narc", 5);

        var fs = new NitroFileSystem(root);
        var parsed = NitroFileSystem.Parse(fs.Build());

        Assert.Equal(2, parsed.FindFile("root.bin"));
        Assert.Equal(4, parsed.FindFile("a/0/1"));
        Assert.Equal(5, parsed.FindFile("POKETOOL/personal.narc"));
        Assert.Null(parsed.FindFile("a/0/2"));
        Assert.Equal("a/0/0", parsed.GetPath(3));
    }

    [Fact]
    public void Rom_LoadModifySaveReload()
    {
        byte[] romBytes = SyntheticRom.Build(out List<byte[]>? expectedFiles);
        var rom = NdsRom.FromBytes(romBytes);

        Assert.Equal("POKEMON PL", rom.Header.Title);
        Assert.Equal("CPUF", rom.Header.GameCode);
        Assert.True(rom.Header.IsCrcValid);
        Assert.NotNull(rom.Arm9Footer);
        Assert.Equal(expectedFiles.Count, rom.FileCount);
        Assert.Equal(expectedFiles[3], rom.GetFile("poketool/personal/pl_personal.narc"));

        // A file that grows, one that shrinks: the rebuild must realign everything.
        byte[] bigger = CompressionTests.MakeData(10_000, 99);
        rom.SetFile("poketool/personal/pl_personal.narc", bigger);
        rom.SetFile(4, [1, 2, 3]);

        byte[] saved = rom.ToBytes();
        var reloaded = NdsRom.FromBytes(saved);
        Assert.True(reloaded.Header.IsCrcValid);
        Assert.Equal(bigger, reloaded.GetFile("poketool/personal/pl_personal.narc"));
        Assert.Equal([1, 2, 3], reloaded.GetFile(4));
        Assert.Equal(expectedFiles[2], reloaded.GetFile(2));
        Assert.Equal(rom.Arm9, reloaded.Arm9);
        Assert.Equal(rom.Arm7, reloaded.Arm7);
        Assert.Equal(rom.Banner, reloaded.Banner);
        Assert.Equal(rom.Arm9Footer, reloaded.Arm9Footer);
        Assert.Equal(rom.Arm9Overlays.Count, reloaded.Arm9Overlays.Count);
    }

    [Fact]
    public void Rom_OverlayAndArm9Decompression()
    {
        byte[] romBytes = SyntheticRom.Build(out _, shouldCompressArm9: true);
        var rom = NdsRom.FromBytes(romBytes);

        Assert.True(rom.Arm9Overlays[0].IsCompressed);
        Assert.Equal(SyntheticRom.OverlayPlain, rom.GetOverlay(0));

        Assert.True(rom.IsArm9Compressed);
        rom.DecompressArm9();
        Assert.False(rom.IsArm9Compressed);
        Assert.Equal(SyntheticRom.Arm9Plain.Length, rom.Arm9.Length);
        // With the "compressedStaticEnd" field reset to zero, the content must be identical.
        byte[] expected = (byte[])SyntheticRom.Arm9Plain.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(expected.AsSpan(SyntheticRom.ModuleParamsOffset + 0x14), 0);
        Assert.Equal(expected, rom.Arm9);

        rom.SetOverlay(0, [9, 9, 9, 9]);
        var reloaded = NdsRom.FromBytes(rom.ToBytes());
        Assert.False(reloaded.Arm9Overlays[0].IsCompressed);
        Assert.Equal([9, 9, 9, 9], reloaded.GetOverlay(0));
        Assert.False(reloaded.IsArm9Compressed);
    }
}

/// <summary>Builds a small valid DS ROM (same structure as a real one, dummy content).</summary>
internal static class SyntheticRom
{
    public const uint Arm9Ram = 0x02000000;
    public const int ModuleParamsOffset = 0x900;
    public static readonly byte[] Arm9Plain = MakeArm9();
    public static readonly byte[] OverlayPlain = CompressionTests.MakeData(6000, 77);

    private static byte[] MakeArm9()
    {
        byte[] arm9 = CompressionTests.MakeData(0x8000, 11);
        // ModuleParams: nitrocode magic at +0x1C/+0x20
        BinaryPrimitives.WriteUInt32LittleEndian(arm9.AsSpan(ModuleParamsOffset + 0x14), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(arm9.AsSpan(ModuleParamsOffset + 0x1C), 0xDEC00621);
        BinaryPrimitives.WriteUInt32LittleEndian(arm9.AsSpan(ModuleParamsOffset + 0x20), 0x2106C0DE);
        return arm9;
    }

    public static byte[] Build(out List<byte[]> files, bool shouldCompressArm9 = false)
    {
        byte[] arm9 = Arm9Plain;
        if (shouldCompressArm9)
        {
            byte[] packed = Blz.Compress(Arm9Plain, minRawPrefix: 0x1000)!;
            BinaryPrimitives.WriteUInt32LittleEndian(packed.AsSpan(ModuleParamsOffset + 0x14), Arm9Ram + (uint)packed.Length);
            arm9 = packed;
        }

        byte[] overlayPacked = Blz.Compress(OverlayPlain)!;
        files =
        [
            overlayPacked,                                  // 0: overlay 0
            CompressionTests.MakeData(300, 1),              // 1: overlay 1
            CompressionTests.MakeData(1234, 2),             // 2: root.bin
            new Narc([[1, 2, 3], [4, 5]]).ToBytes(),        // 3: poketool/personal/pl_personal.narc
            CompressionTests.MakeData(777, 4),              // 4 : a/0/0
        ];

        var root = new NitroDirectory("", null);
        root.AddFile("root.bin", 2);
        root.AddDirectory("poketool").AddDirectory("personal").AddFile("pl_personal.narc", 3);
        root.AddDirectory("a").AddDirectory("0").AddFile("0", 4);
        byte[] fnt = new NitroFileSystem(root).Build();

        var overlays = new List<OverlayEntry>
        {
            new() { Id = 0, RamAddress = 0x021D0000, RamSize = (uint)OverlayPlain.Length, FileId = 0,
                    CompressedField = (uint)overlayPacked.Length | 0x0100_0000 },
            new() { Id = 1, RamAddress = 0x021D0000, RamSize = 300, FileId = 1 },
        };
        byte[] ovt = OverlayEntry.WriteTable(overlays);
        byte[] arm7 = CompressionTests.MakeData(0x2000, 12);
        byte[] banner = new byte[0x840];
        banner[0] = 1;

        var rom = new MemoryStream();
        byte[] header = new byte[0x4000];
        Encoding.ASCII.GetBytes("POKEMON PL").CopyTo(header, 0);
        Encoding.ASCII.GetBytes("CPUF01").CopyTo(header, 0x0C);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(0x84), 0x4000);
        rom.Write(header);

        uint Place(byte[] data)
        {
            while (rom.Length % 0x200 != 0)
            {
                rom.WriteByte(0xFF);
            }

            uint pos = (uint)rom.Position;
            rom.Write(data);
            return pos;
        }

        void Field(int off, uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(off), value);
        }

        Field(0x20, Place(arm9));
        Field(0x28, Arm9Ram);
        Field(0x2C, (uint)arm9.Length);
        byte[] footer = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(footer, 0xDEC00621);
        BinaryPrimitives.WriteUInt32LittleEndian(footer.AsSpan(4), ModuleParamsOffset);
        rom.Write(footer);
        Field(0x50, Place(ovt));
        Field(0x54, (uint)ovt.Length);
        Field(0x30, Place(arm7));
        Field(0x3C, (uint)arm7.Length);
        Field(0x40, Place(fnt));
        Field(0x44, (uint)fnt.Length);

        byte[] fat = new byte[files.Count * 8];
        Field(0x48, Place(fat));
        Field(0x4C, (uint)fat.Length);
        Field(0x68, Place(banner));
        for (int i = 0; i < files.Count; i++)
        {
            uint start = Place(files[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(fat.AsSpan(i * 8), start);
            BinaryPrimitives.WriteUInt32LittleEndian(fat.AsSpan(i * 8 + 4), start + (uint)files[i].Length);
        }

        Field(0x80, (uint)rom.Length);

        byte[] result = rom.ToArray();
        fat.CopyTo(result, (int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(0x48)));
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(0x15E), Nds.Crc16.Compute(header.AsSpan(0, 0x15E)));
        header.CopyTo(result, 0);
        return result;
    }
}
