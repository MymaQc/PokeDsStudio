namespace PokeDsStudio.Nds.Rom;

/// <summary>
/// Snapshot of a ROM's modifiable content: header, ARM9/ARM7, banner, overlay tables and
/// files that differ from the source ROM. Used for the history (undo/redo) and project files.
/// <para>
/// The arrays are private copies, never exposed to an <see cref="NdsRom"/> (they are copied again on
/// apply): a later in-place modification therefore cannot alter a snapshot.
/// Two successive snapshots share the arrays whose content has not changed.
/// </para>
/// </summary>
public sealed class RomState
{
    /// <summary>Copy of the ROM header bytes.</summary>
    public required byte[] Header { get; init; }

    /// <summary>Copy of the ARM9 binary.</summary>
    public required byte[] Arm9 { get; init; }

    /// <summary>Copy of the ARM7 binary.</summary>
    public required byte[] Arm7 { get; init; }

    /// <summary>Copy of the banner bytes.</summary>
    public required byte[] Banner { get; init; }

    /// <summary>Copy of the ARM9 overlay table bytes.</summary>
    public required byte[] Arm9OverlayTable { get; init; }

    /// <summary>Copy of the ARM7 overlay table bytes.</summary>
    public required byte[] Arm7OverlayTable { get; init; }

    /// <summary>Number of files in the ROM at capture time.</summary>
    public required int FileCount { get; init; }

    /// <summary>Files that differ from the source ROM (ID → content).</summary>
    public required IReadOnlyDictionary<int, byte[]> Files { get; init; }

    /// <summary>Total size of the data specific to this snapshot (approximate).</summary>
    public long Size
    {
        get
        {
            return Header.Length + Arm9.Length + Arm7.Length + Banner.Length
                + Arm9OverlayTable.Length + Arm7OverlayTable.Length + Files.Values.Sum(f => (long)f.Length);
        }
    }

    /// <summary>
    /// Captures the state of <paramref name="rom"/>.
    /// </summary>
    /// <param name="rom">ROM to capture.</param>
    /// <param name="previous">Previous snapshot: identical contents are shared instead of copied.</param>
    /// <param name="sourceFile">
    /// Reads a file from the source ROM (ID → content, or null if it does not exist): a file
    /// rewritten but identical to the source is not kept. Without this parameter, every touched file is kept.
    /// </param>
    public static RomState Capture(NdsRom rom, RomState? previous = null, Func<int, byte[]?>? sourceFile = null)
    {
        var files = new Dictionary<int, byte[]>();
        foreach (int id in rom.TouchedFiles.Order())
        {
            byte[] data = rom.GetFile(id);
            if (previous is not null && previous.Files.TryGetValue(id, out byte[]? old))
            {
                if (old.AsSpan().SequenceEqual(data))
                {
                    files[id] = old;
                    continue;
                }
            }
            else if (sourceFile?.Invoke(id) is { } original && original.AsSpan().SequenceEqual(data))
            {
                continue;
            }

            files[id] = (byte[])data.Clone();
        }

        return new RomState
        {
            Header = Share(rom.Header.Data, previous?.Header),
            Arm9 = Share(rom.Arm9, previous?.Arm9),
            Arm7 = Share(rom.Arm7, previous?.Arm7),
            Banner = Share(rom.Banner, previous?.Banner),
            Arm9OverlayTable = Share(WriteTable(rom.Arm9Overlays), previous?.Arm9OverlayTable),
            Arm7OverlayTable = Share(WriteTable(rom.Arm7Overlays), previous?.Arm7OverlayTable),
            FileCount = rom.FileCount,
            Files = files,
        };
    }

    /// <summary>
    /// Applies this snapshot to <paramref name="rom"/>, which must be the freshly loaded source ROM.
    /// </summary>
    public void ApplyTo(NdsRom rom)
    {
        if (FileCount != rom.FileCount)
        {
            throw new InvalidDataException(
                $"Cet état compte {FileCount} fichiers, la ROM source {rom.FileCount} : ce n'est pas la même ROM.");
        }

        if (Header.Length == rom.Header.Data.Length)
        {
            Header.CopyTo(rom.Header.Data, 0);
        }

        rom.Arm9 = (byte[])Arm9.Clone();
        rom.Arm7 = (byte[])Arm7.Clone();
        rom.Banner = (byte[])Banner.Clone();
        ReadTable(Arm9OverlayTable, rom.Arm9Overlays);
        ReadTable(Arm7OverlayTable, rom.Arm7Overlays);
        foreach ((int id, byte[] data) in Files)
        {
            rom.SetFile(id, (byte[])data.Clone());
        }
    }

    /// <summary>Same content (shared arrays make the comparison nearly free).</summary>
    public bool ContentEquals(RomState other)
    {
        if (FileCount != other.FileCount || Files.Count != other.Files.Count)
        {
            return false;
        }

        if (!Same(Header, other.Header) || !Same(Arm9, other.Arm9) || !Same(Arm7, other.Arm7)
            || !Same(Banner, other.Banner) || !Same(Arm9OverlayTable, other.Arm9OverlayTable)
            || !Same(Arm7OverlayTable, other.Arm7OverlayTable))
        {
            return false;
        }

        foreach ((int id, byte[] data) in Files)
        {
            if (!other.Files.TryGetValue(id, out byte[]? o) || !Same(data, o))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>IDs of the files whose content differs between two snapshots.</summary>
    public IEnumerable<int> ChangedFiles(RomState other)
    {
        return Files.Keys.Union(other.Files.Keys).Where(id =>
            !Files.TryGetValue(id, out byte[]? a) || !other.Files.TryGetValue(id, out byte[]? b) || !Same(a, b));
    }

    private static bool Same(byte[] a, byte[] b)
    {
        return ReferenceEquals(a, b) || a.AsSpan().SequenceEqual(b);
    }

    private static byte[] Share(byte[] current, byte[]? previous)
    {
        return previous is not null && previous.AsSpan().SequenceEqual(current) ? previous : (byte[])current.Clone();
    }

    private static byte[] WriteTable(List<OverlayEntry> table)
    {
        byte[] data = new byte[table.Count * OverlayEntry.Size];
        for (int i = 0; i < table.Count; i++)
        {
            table[i].Write(data.AsSpan(i * OverlayEntry.Size));
        }

        return data;
    }

    private static void ReadTable(byte[] data, List<OverlayEntry> table)
    {
        if (data.Length != table.Count * OverlayEntry.Size)
        {
            throw new InvalidDataException("Table des overlays incompatible avec la ROM source.");
        }

        for (int i = 0; i < table.Count; i++)
        {
            var e = OverlayEntry.Read(data.AsSpan(i * OverlayEntry.Size));
            OverlayEntry t = table[i];
            t.Id = e.Id;
            t.RamAddress = e.RamAddress;
            t.RamSize = e.RamSize;
            t.BssSize = e.BssSize;
            t.StaticInitStart = e.StaticInitStart;
            t.StaticInitEnd = e.StaticInitEnd;
            t.FileId = e.FileId;
            t.CompressedField = e.CompressedField;
        }
    }
}

/// <summary>
/// One-off reading of files from a ROM on disk, without loading it entirely (via the FAT).
/// </summary>
public sealed class SourceRomReader : IDisposable
{
    private readonly FileStream _stream;
    private readonly uint _fatOffset;
    private readonly int _fileCount;

    /// <summary>Opens a ROM file on disk for reading, loading only its header and file allocation table.</summary>
    public SourceRomReader(string path)
    {
        _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] header = new byte[0x200];
        _stream.ReadExactly(header);
        var h = new NdsHeader(header);
        _fatOffset = h.FatOffset;
        _fileCount = (int)(h.FatSize / 8);
    }

    /// <summary>Number of files in the ROM.</summary>
    public int FileCount
    {
        get
        {
            return _fileCount;
        }
    }

    /// <summary>Content of file <paramref name="id"/>, or null if it does not exist in the source.</summary>
    public byte[]? Read(int id)
    {
        if (id < 0 || id >= _fileCount)
        {
            return null;
        }

        byte[] entry = new byte[8];
        _stream.Position = _fatOffset + (long)id * 8;
        _stream.ReadExactly(entry);
        uint start = BitConverter.ToUInt32(entry, 0);
        uint end = BitConverter.ToUInt32(entry, 4);
        if (end < start || end > _stream.Length)
        {
            return null;
        }

        byte[] data = new byte[end - start];
        _stream.Position = start;
        _stream.ReadExactly(data);
        return data;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stream.Dispose();
    }
}
