using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;
using PokeDsStudio.Nds.Compression;

namespace PokeDsStudio.Nds.Rom;

/// <summary>
/// Nintendo DS ROM loaded in memory: header, ARM9/ARM7, overlays, file system and banner.
/// <see cref="ToBytes"/> rebuilds a complete ROM (files may change size).
/// </summary>
public sealed class NdsRom
{
    private const uint NitroCodeMagic1 = 0x2106C0DE;
    private const uint NitroCodeMagic2 = 0xDEC00621;
    private const int SectionAlign = 0x200;
    private const int FileAlign = 0x200;

    private readonly List<byte[]> _files;
    private readonly HashSet<int> _touched = [];
    private readonly byte[] _originalFnt;
    private readonly byte[]? _dsiRegion;
    private readonly uint _dsiRegionOriginalOffset;

    /// <summary>Header of the ROM.</summary>
    public NdsHeader Header { get; }

    /// <summary>ARM9 binary, as stored in the ROM and possibly compressed.</summary>
    public byte[] Arm9 { get; set; }

    /// <summary>12-byte "nitrocode" footer following the ARM9 (outside the declared size), if present.</summary>
    public byte[]? Arm9Footer { get; }

    /// <summary>ARM7 binary.</summary>
    public byte[] Arm7 { get; set; }

    /// <summary>ARM9 overlay table entries.</summary>
    public List<OverlayEntry> Arm9Overlays { get; }

    /// <summary>ARM7 overlay table entries.</summary>
    public List<OverlayEntry> Arm7Overlays { get; }

    /// <summary>File tree of the ROM.</summary>
    public NitroFileSystem FileSystem { get; }

    /// <summary>Banner bytes, holding the icon and the titles.</summary>
    public byte[] Banner { get; set; }

    /// <summary>Set to true after modifying the tree (files added/renamed).</summary>
    public bool IsFileSystemModified { get; set; }

    /// <summary>Number of files in the ROM file system.</summary>
    public int FileCount
    {
        get
        {
            return _files.Count;
        }
    }

    /// <summary>Files replaced since loading (via <see cref="SetFile(int, byte[])"/> or
    /// <see cref="SetOverlay"/>).</summary>
    public IReadOnlyCollection<int> TouchedFiles
    {
        get
        {
            return _touched;
        }
    }

    private NdsRom(NdsHeader header, byte[] arm9, byte[]? arm9Footer, byte[] arm7,
        List<OverlayEntry> arm9Overlays, List<OverlayEntry> arm7Overlays,
        byte[] fnt, NitroFileSystem fs, List<byte[]> files, byte[] banner,
        byte[]? dsiRegion, uint dsiRegionOffset)
    {
        Header = header;
        Arm9 = arm9;
        Arm9Footer = arm9Footer;
        Arm7 = arm7;
        Arm9Overlays = arm9Overlays;
        Arm7Overlays = arm7Overlays;
        _originalFnt = fnt;
        FileSystem = fs;
        _files = files;
        Banner = banner;
        _dsiRegion = dsiRegion;
        _dsiRegionOriginalOffset = dsiRegionOffset;
    }

    /// <summary>
    /// Loads a ROM by reading each section directly from the file: the memory used matches the ROM
    /// data, with no intermediate copy of the whole file (512 MiB for Black 2).
    /// </summary>
    public static NdsRom Load(string path)
    {
        return Load(path, null);
    }

    /// <summary>
    /// Loads the original of a ROM that is already in memory: the files that <paramref name="modified"/> never replaced
    /// are shared with it instead of being read again, so the second copy costs almost no memory.
    /// </summary>
    public static NdsRom LoadOriginalOf(NdsRom modified, string path)
    {
        return Load(path, id => id < modified._files.Count && !modified._touched.Contains(id) ? modified._files[id] : null);
    }

    private static NdsRom Load(string path, Func<int, byte[]?>? knownFile)
    {
        using (SafeFileHandle handle = File.OpenHandle(path))
        {
            long length = RandomAccess.GetLength(handle);
            return Parse(length, (offset, size) =>
            {
                byte[] buffer = new byte[size];
                int done = 0;
                while (done < size)
                {
                    int n = RandomAccess.Read(handle, buffer.AsSpan(done), offset + done);
                    if (n == 0)
                    {
                        throw new EndOfStreamException("Fin de fichier inattendue dans la ROM.");
                    }

                    done += n;
                }

                return buffer;
            }, knownFile);
        }
    }

    /// <summary>Parses a ROM held in a byte array.</summary>
    public static NdsRom FromBytes(byte[] rom)
    {
        return Parse(rom.Length, (offset, size) => rom.AsSpan((int)offset, size).ToArray());
    }

    /// <summary>Reads the ROM from a read function (position, size) → bytes.</summary>
    private static NdsRom Parse(long romLength, Func<long, int, byte[]> read, Func<int, byte[]?>? knownFile = null)
    {
        if (romLength < 0x4000)
        {
            throw new InvalidDataException("Fichier trop petit pour être une ROM DS.");
        }

        byte[] Slice(long offset, long size, string what)
        {
            if (size == 0)
            {
                return [];
            }

            if (offset < 0 || offset + size > romLength)
            {
                throw new InvalidDataException($"Section « {what} » hors de la ROM.");
            }

            return read(offset, (int)size);
        }

        var probe = new NdsHeader(read(0, 0x200));
        int headerLen = (int)Math.Clamp(probe.Arm9Offset, 0x200u, (uint)Math.Min(romLength, int.MaxValue));
        var header = new NdsHeader(read(0, headerLen));

        byte[] arm9 = Slice(header.Arm9Offset, header.Arm9Size, "ARM9");
        byte[]? footer = null;
        long footerPos = (long)header.Arm9Offset + header.Arm9Size;
        if (footerPos + 12 <= romLength)
        {
            byte[] candidate = read(footerPos, 12);
            if (BinaryPrimitives.ReadUInt32LittleEndian(candidate) == NitroCodeMagic2)
            {
                footer = candidate;
            }
        }

        byte[] arm7 = Slice(header.Arm7Offset, header.Arm7Size, "ARM7");
        List<OverlayEntry> ovt9 = OverlayEntry.ReadTable(Slice(header.Arm9OverlayOffset, header.Arm9OverlaySize, "table overlays ARM9"));
        List<OverlayEntry> ovt7 = OverlayEntry.ReadTable(Slice(header.Arm7OverlayOffset, header.Arm7OverlaySize, "table overlays ARM7"));
        byte[] fnt = Slice(header.FntOffset, header.FntSize, "FNT");
        byte[] fat = Slice(header.FatOffset, header.FatSize, "FAT");

        int fileCount = fat.Length / 8;
        var files = new List<byte[]>(fileCount);
        for (int i = 0; i < fileCount; i++)
        {
            uint start = BinaryPrimitives.ReadUInt32LittleEndian(fat.AsSpan(i * 8));
            uint end = BinaryPrimitives.ReadUInt32LittleEndian(fat.AsSpan(i * 8 + 4));
            if (end < start || end > romLength)
            {
                throw new InvalidDataException($"Entrée FAT invalide pour le fichier {i}.");
            }

            files.Add(end == start ? [] : knownFile?.Invoke(i) ?? read(start, (int)(end - start)));
        }

        byte[] banner = [];
        if (header.BannerOffset != 0 && header.BannerOffset + 2L <= romLength)
        {
            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(read(header.BannerOffset, 2));
            uint size = header.DsiBannerSize != 0 ? header.DsiBannerSize : version switch
            {
                2 => 0x940u,
                3 => 0xA40u,
                0x103 => 0x23C0u,
                _ => 0x840u,
            };
            banner = Slice(header.BannerOffset, Math.Min(size, romLength - header.BannerOffset), "bannière");
        }

        // DSi area (ARM9i/ARM7i, hash tables): kept as is, then moved to the end of the ROM.
        byte[]? dsiRegion = null;
        uint dsiStart = 0;
        if (header.IsDsiEnhanced)
        {
            uint ntrEnd = header.UsedRomSize;
            var candidates = NdsHeader.s_dsiOffsetFields
                .Select(header.ReadField)
                .Where(v => v >= ntrEnd && v < romLength && v != 0)
                .ToList();
            if (candidates.Count > 0)
            {
                dsiStart = candidates.Min();
                long dsiEnd = header.DsiTotalRomSize > dsiStart && header.DsiTotalRomSize <= romLength
                    ? header.DsiTotalRomSize
                    : romLength;
                dsiRegion = read(dsiStart, (int)(dsiEnd - dsiStart));
            }
        }

        return new NdsRom(header, arm9, footer, arm7, ovt9, ovt7, fnt, NitroFileSystem.Parse(fnt),
            files, banner, dsiRegion, dsiStart);
    }

    // ------------------------------------------------------------------ Files

    /// <summary>Returns the contents of the file with the given identifier.</summary>
    public byte[] GetFile(int id)
    {
        return _files[id];
    }

    /// <summary>
    /// Returns the contents of the file at the given path, and throws FileNotFoundException if it does not exist.
    /// </summary>
    public byte[] GetFile(string path)
    {
        return _files[FileSystem.FindFile(path) ?? throw new FileNotFoundException($"Fichier introuvable dans la ROM : {path}")];
    }

    /// <summary>True if a file exists at the given path.</summary>
    public bool FileExists(string path)
    {
        return FileSystem.FindFile(path) is not null;
    }

    /// <summary>Replaces the contents of the file with the given identifier, and marks it as modified.</summary>
    public void SetFile(int id, byte[] data)
    {
        _files[id] = data ?? throw new ArgumentNullException(nameof(data));
        _touched.Add(id);
    }

    /// <summary>
    /// Replaces the contents of the file at the given path, and throws FileNotFoundException if it does not exist.
    /// </summary>
    public void SetFile(string path, byte[] data)
    {
        SetFile(FileSystem.FindFile(path) ?? throw new FileNotFoundException($"Fichier introuvable dans la ROM : {path}"), data);
    }

    /// <summary>Adds a file (new ID at the end of the FAT). Remember to insert it into the tree.</summary>
    public int AddFile(byte[] data)
    {
        _files.Add(data);
        _touched.Add(_files.Count - 1);
        IsFileSystemModified = true;
        return _files.Count - 1;
    }

    // ------------------------------------------------------------------ ARM9

    /// <summary>Position of the Nitro SDK "ModuleParams" in the ARM9 (or -1).</summary>
    public int FindModuleParamsOffset()
    {
        if (Arm9Footer is not null)
        {
            int off = (int)BinaryPrimitives.ReadUInt32LittleEndian(Arm9Footer.AsSpan(4));
            if (off >= 0 && off + 0x24 <= Arm9.Length && IsModuleParams(off))
            {
                return off;
            }
        }

        for (int i = 0; i + 0x24 <= Arm9.Length; i += 4)
        {
            if (IsModuleParams(i))
            {
                return i;
            }
        }

        return -1;
    }

    private bool IsModuleParams(int off)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(Arm9.AsSpan(off + 0x1C)) == NitroCodeMagic2 && // actual order: 0xDEC00621 then 0x2106C0DE
            BinaryPrimitives.ReadUInt32LittleEndian(Arm9.AsSpan(off + 0x20)) == NitroCodeMagic1;
    }

    /// <summary>True if the ARM9 binary is compressed, according to its module parameters.</summary>
    public bool IsArm9Compressed
    {
        get
        {
            int mp = FindModuleParamsOffset();
            return mp >= 0 && BinaryPrimitives.ReadUInt32LittleEndian(Arm9.AsSpan(mp + 0x14)) != 0;
        }
    }

    /// <summary>
    /// Decompresses the ARM9 (BLZ) and zeroes "compressedStaticEnd": the game then loads
    /// the code uncompressed. Required before modifying any ARM9 data.
    /// </summary>
    public void DecompressArm9()
    {
        int mp = FindModuleParamsOffset();
        if (mp < 0)
        {
            return;
        }

        uint compEnd = BinaryPrimitives.ReadUInt32LittleEndian(Arm9.AsSpan(mp + 0x14));
        if (compEnd == 0)
        {
            return;
        }

        int compLen = (int)(compEnd - Header.Arm9RamAddress);
        if (compLen <= 0 || compLen > Arm9.Length)
        {
            throw new InvalidDataException("Adresse de fin de compression ARM9 incohérente.");
        }

        byte[] decompressed = Blz.Decompress(Arm9.AsSpan(0, compLen));
        byte[] result = new byte[decompressed.Length + (Arm9.Length - compLen)];
        decompressed.CopyTo(result, 0);
        Arm9.AsSpan(compLen).CopyTo(result.AsSpan(decompressed.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(mp + 0x14), 0);
        Arm9 = result;
    }

    // ------------------------------------------------------------------ Overlays

    /// <summary>
    /// Returns the ARM9 overlay entry with the given identifier, and throws ArgumentOutOfRangeException if there is
    /// none.
    /// </summary>
    public OverlayEntry GetOverlayEntry(int overlayId)
    {
        return Arm9Overlays.FirstOrDefault(o => o.Id == overlayId)
            ?? throw new ArgumentOutOfRangeException(nameof(overlayId), $"Overlay ARM9 {overlayId} inexistant.");
    }

    /// <summary>Decompressed content of an ARM9 overlay.</summary>
    public byte[] GetOverlay(int overlayId)
    {
        OverlayEntry entry = GetOverlayEntry(overlayId);
        byte[] data = _files[(int)entry.FileId];
        return entry.IsCompressed ? Blz.Decompress(data) : data;
    }

    /// <summary>Replaces an ARM9 overlay (stored uncompressed, which the game accepts).</summary>
    public void SetOverlay(int overlayId, byte[] data)
    {
        OverlayEntry entry = GetOverlayEntry(overlayId);
        _files[(int)entry.FileId] = data;
        _touched.Add((int)entry.FileId);
        entry.CompressedField = 0;
        if (data.Length > entry.RamSize)
        {
            entry.RamSize = (uint)data.Length;
        }
    }

    // ------------------------------------------------------------------ Rebuild

    /// <summary>Writes the ROM directly to the file (without building it in memory), via a temporary file.</summary>
    public void Save(string path)
    {
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 20))
        {
            WriteTo(fs);
        }

        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Rebuilds the complete ROM as bytes, with files allowed to change size.</summary>
    public byte[] ToBytes()
    {
        using (var ms = new MemoryStream(checked((int)Math.Min(int.MaxValue, _files.Sum(f => (long)f.Length + FileAlign) + 0x200000))))
        {
            WriteTo(ms);
            // The buffer has the exact size in most cases: this avoids a second copy.
            return ms.TryGetBuffer(out ArraySegment<byte> seg) && seg.Offset == 0 && seg.Count == seg.Array!.Length ? seg.Array : ms.ToArray();
        }
    }

    /// <summary>
    /// SHA-256 hash of the content (header, ARM9/ARM7, overlay tables, file system, files, banner,
    /// DSi area), computed without rebuilding the ROM in memory. Two ROMs with the same hash produce the same
    /// rebuilt ROM, byte for byte.
    /// </summary>
    public byte[] ContentHash()
    {
        using (var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256))
        {
            byte[] len = new byte[4];
            void Add(ReadOnlySpan<byte> data)
            {
                BinaryPrimitives.WriteInt32LittleEndian(len, data.Length);
                hash.AppendData(len);
                hash.AppendData(data);
            }

            Add(Header.Data);
            Add(Arm9);
            Add(Arm9Footer ?? []);
            Add(Arm7);
            Add(OverlayEntry.WriteTable(Arm9Overlays));
            Add(OverlayEntry.WriteTable(Arm7Overlays));
            Add(IsFileSystemModified ? FileSystem.Build() : _originalFnt);
            Add(Banner);
            Add(_dsiRegion ?? []);
            foreach (byte[] f in _files)
            {
                Add(f);
            }

            return hash.GetHashAndReset();
        }
    }

    private static readonly byte[] s_fillBytes = Enumerable.Repeat((byte)0xFF, 0x10000).ToArray();

    /// <summary>Rebuilds the ROM into a stream (which must support seeking back: FAT and header are written
    /// last).</summary>
    public void WriteTo(Stream ms)
    {
        var header = new NdsHeader((byte[])Header.Data.Clone());
        byte[] fat = new byte[_files.Count * 8];
        bool[] written = new bool[_files.Count];

        void Pad(int align)
        {
            long missing = (align - ms.Length % align) % align;
            while (missing > 0)
            {
                int n = (int)Math.Min(missing, s_fillBytes.Length);
                ms.Write(s_fillBytes, 0, n);
                missing -= n;
            }
        }

        void WriteFile(int id)
        {
            if (written[id])
            {
                return;
            }

            Pad(FileAlign);
            uint start = (uint)ms.Position;
            ms.Write(_files[id]);
            BinaryPrimitives.WriteUInt32LittleEndian(fat.AsSpan(id * 8), start);
            BinaryPrimitives.WriteUInt32LittleEndian(fat.AsSpan(id * 8 + 4), start + (uint)_files[id].Length);
            written[id] = true;
        }

        ms.Write(header.Data);

        // ARM9 (+ nitrocode footer)
        Pad(SectionAlign);
        header.Arm9Offset = (uint)ms.Position;
        header.Arm9Size = (uint)Arm9.Length;
        ms.Write(Arm9);
        if (Arm9Footer is not null)
        {
            ms.Write(Arm9Footer);
        }

        // ARM9 overlays
        WriteOverlayTable(ms, Arm9Overlays, out uint ovt9Off, out uint ovt9Size, Pad);
        header.Arm9OverlayOffset = ovt9Off;
        header.Arm9OverlaySize = ovt9Size;
        foreach (OverlayEntry o in Arm9Overlays)
        {
            WriteFile((int)o.FileId);
        }

        // ARM7
        Pad(SectionAlign);
        header.Arm7Offset = (uint)ms.Position;
        header.Arm7Size = (uint)Arm7.Length;
        ms.Write(Arm7);

        WriteOverlayTable(ms, Arm7Overlays, out uint ovt7Off, out uint ovt7Size, Pad);
        header.Arm7OverlayOffset = ovt7Off;
        header.Arm7OverlaySize = ovt7Size;
        foreach (OverlayEntry o in Arm7Overlays)
        {
            WriteFile((int)o.FileId);
        }

        // FNT
        byte[] fnt = IsFileSystemModified ? FileSystem.Build() : _originalFnt;
        Pad(SectionAlign);
        header.FntOffset = (uint)ms.Position;
        header.FntSize = (uint)fnt.Length;
        ms.Write(fnt);

        // FAT (reserved, filled in at the end)
        Pad(SectionAlign);
        long fatPos = ms.Position;
        header.FatOffset = (uint)fatPos;
        header.FatSize = (uint)fat.Length;
        ms.Write(fat);

        // Banner
        if (Banner.Length > 0)
        {
            Pad(SectionAlign);
            header.BannerOffset = (uint)ms.Position;
            ms.Write(Banner);
        }

        // Files
        for (int id = 0; id < _files.Count; id++)
        {
            WriteFile(id);
        }

        uint ntrEnd = (uint)ms.Length;
        header.UsedRomSize = ntrEnd;

        // DSi area moved after the NDS data
        if (_dsiRegion is not null)
        {
            Pad(0x100000);
            uint newStart = (uint)ms.Position;
            long delta = (long)newStart - _dsiRegionOriginalOffset;
            foreach (int field in NdsHeader.s_dsiOffsetFields)
            {
                uint v = header.ReadField(field);
                if (v >= _dsiRegionOriginalOffset && v != 0)
                {
                    header.WriteField(field, (uint)(v + delta));
                }
            }

            ms.Write(_dsiRegion);
            header.DsiTotalRomSize = (uint)ms.Length;
        }

        ms.Position = fatPos;
        ms.Write(fat);

        // Card capacity: smallest power of two (128 KiB << n) that contains the ROM.
        byte capacity = 0;
        while ((0x20000L << capacity) < ms.Length)
        {
            capacity++;
        }

        header.DeviceCapacity = capacity;
        header.UpdateCrc();

        ms.Position = 0;
        ms.Write(header.Data);
        ms.Position = ms.Length;
    }

    private static void WriteOverlayTable(Stream ms, List<OverlayEntry> table, out uint offset, out uint size, Action<int> pad)
    {
        if (table.Count == 0)
        {
            offset = 0;
            size = 0;
            return;
        }

        pad(SectionAlign);
        offset = (uint)ms.Position;
        byte[] bytes = OverlayEntry.WriteTable(table);
        size = (uint)bytes.Length;
        ms.Write(bytes);
    }
}
