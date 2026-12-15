using System.Buffers.Binary;
using System.Text;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Sound;

/// <summary>A sequence of the sound archive (music, fanfare, cry or sound effect).</summary>
/// <param name="Id">Sequence number (the one stored by the map headers).</param>
/// <param name="Name">Name from the SYMB block ("SEQ_TOWN01_D"), null if absent.</param>
/// <param name="FileId">File number in the sound archive.</param>
/// <param name="Bank">Instrument bank.</param>
/// <param name="Volume">Playback volume.</param>
/// <param name="Player">Player: in Gen 4, 1 = field music, 7 = other music, 2 = fanfares; in Gen 5, 0
/// everywhere.</param>
public sealed record SoundSequence(int Id, string? Name, int FileId, int Bank, int Volume, int Player)
{
    /// <summary>Name of the sequence, or a generic label built from its number if the archive has no name.</summary>
    public string DisplayName
    {
        get
        {
            return Name ?? $"Séquence {Id}";
        }
    }
}

/// <summary>
/// Read-only access to the game's SDAT sound archive ("sound_data.sdat", "gs_sound_data.sdat",
/// "wb_sound_data.sdat", "swan_sound_data.sdat"): list of sequences and their names.
/// <list type="bullet">
/// <item>Header: "SDAT", then (u32 position, u32 size) of the blocks SYMB @0x10, INFO @0x18, FAT @0x20, FILE @0x28.
/// A null SYMB position means "no names".</item>
/// <item>SYMB / INFO: signature, size, then 8 u32 positions (relative to the block) of the lists
/// SEQ, SEQARC, BANK, WAVEARC, PLAYER, GROUP, PLAYER2, STRM. Each list: u32 count, then
/// a u32 position (relative to the block, 0 = empty entry) per entry.</item>
/// <item>SYMB: ASCII strings terminated by 0. INFO, sequence: u16 file, u16 unknown, u16 bank,
/// u8 volume, u8 channel priority, u8 player priority, u8 player.</item>
/// </list>
/// The 4 games tested (DP, HGSS, BW, B2W2) contain a complete SYMB block.
/// </summary>
public sealed class SdatInfo
{
    /// <summary>Known archives, in order of preference (HGSS also contains a copy of the DP one,
    /// "pbr/sound_data.sdat").</summary>
    private static readonly string[] s_knownPaths =
    [
        "data/sound/gs_sound_data.sdat",
        "data/sound/pl_sound_data.sdat",
        "data/sound/sound_data.sdat",
        "swan_sound_data.sdat",
        "wb_sound_data.sdat",
    ];

    /// <summary>First music number (Gen 4 and 5: sequences 1000 and up).</summary>
    public const int FirstBgm = 1000;

    /// <summary>Path of the SDAT file in the ROM.</summary>
    public string Path { get; }

    /// <summary>Sequences by number (null for a number without an entry).</summary>
    public IReadOnlyList<SoundSequence?> Sequences { get; }

    /// <summary>True if the archive contains a name block for its sequences.</summary>
    public bool HasNames { get; }

    private SdatInfo(string path, List<SoundSequence?> sequences, bool hasNames)
    {
        Path = path;
        Sequences = sequences;
        HasNames = hasNames;
    }

    /// <summary>Locates the ROM's sound archive (null if none or unreadable).</summary>
    public static SdatInfo? Load(NdsRom rom)
    {
        string? path = s_knownPaths.FirstOrDefault(rom.FileExists);
        if (path is null)
        {
            // Other version: the largest .sdat archive in the ROM.
            path = rom.FileSystem.AllFiles
                .Where(f => f.Name.EndsWith(".sdat", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => rom.GetFile(f.Id).Length)
                .Select(f => f.Path)
                .FirstOrDefault();
        }

        if (path is null)
        {
            return null;
        }

        try
        {
            return Parse(rom.GetFile(path), path);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Loads the sound archive of the ROM of a project, or returns null if none is found.</summary>
    public static SdatInfo? Load(RomProject project)
    {
        return Load(project.Rom);
    }

    /// <summary>
    /// Parses SDAT archive bytes into a sequence list, and throws InvalidDataException if the data is not a valid SDAT.
    /// </summary>
    public static SdatInfo Parse(byte[] data, string path = "")
    {
        if (data.Length < 0x40 || Encoding.ASCII.GetString(data, 0, 4) != "SDAT")
        {
            throw new InvalidDataException("Archive SDAT invalide.");
        }

        int symb = (int)U32(data, 0x10);
        int info = (int)U32(data, 0x18);
        if (info <= 0 || info + 0x28 > data.Length || Encoding.ASCII.GetString(data, info, 4) != "INFO")
        {
            throw new InvalidDataException("Bloc INFO introuvable dans l'archive SDAT.");
        }

        bool hasSymb = symb > 0 && symb + 0x28 <= data.Length && Encoding.ASCII.GetString(data, symb, 4) == "SYMB";

        int infoList = info + (int)U32(data, info + 8);
        int count = (int)U32(data, infoList);
        if (count < 0 || infoList + 4 + count * 4 > data.Length)
        {
            throw new InvalidDataException("Liste des séquences invalide.");
        }

        string?[] names = new string?[count];
        if (hasSymb)
        {
            int symbList = symb + (int)U32(data, symb + 8);
            int nameCount = symbList + 4 <= data.Length ? (int)U32(data, symbList) : 0;
            for (int i = 0; i < Math.Min(count, nameCount); i++)
            {
                if (symbList + 8 + i * 4 > data.Length)
                {
                    break;
                }

                int o = (int)U32(data, symbList + 4 + i * 4);
                if (o == 0 || symb + o >= data.Length)
                {
                    continue;
                }

                int start = symb + o;
                int end = start;
                while (end < data.Length && data[end] != 0 && end - start < 128)
                {
                    end++;
                }

                names[i] = Encoding.ASCII.GetString(data, start, end - start);
            }
        }

        var list = new List<SoundSequence?>(count);
        for (int i = 0; i < count; i++)
        {
            int o = (int)U32(data, infoList + 4 + i * 4);
            if (o == 0 || info + o + 10 > data.Length)
            {
                list.Add(null);
                continue;
            }

            int p = info + o;
            list.Add(new SoundSequence(i, names[i], U16(data, p), U16(data, p + 4), data[p + 6], data[p + 9]));
        }

        return new SdatInfo(path, list, hasSymb && names.Any(n => n is not null));
    }

    /// <summary>Returns the sequence with the given number, or null if the number is out of range.</summary>
    public SoundSequence? Get(int id)
    {
        return id >= 0 && id < Sequences.Count ? Sequences[id] : null;
    }

    /// <summary>Readable name of a sequence ("SEQ_TOWN01_D" or "Séquence 1004").</summary>
    public string Name(int id)
    {
        return Get(id)?.Name ?? $"Séquence {id}";
    }

    /// <summary>End of the music range: "SEQ_BGM_END" if it exists, otherwise the first sound effect
    /// (SEQ_SE_).</summary>
    public int BgmEnd
    {
        get
        {
            for (int i = FirstBgm; i < Sequences.Count; i++)
            {
                if (Sequences[i]?.Name is { } n && (n == "SEQ_BGM_END" || n.StartsWith("SEQ_SE_", StringComparison.Ordinal)))
                {
                    return i;
                }
            }

            return Math.Min(Sequences.Count, 2000);
        }
    }

    /// <summary>Fanfare or jingle (SEQ_ME_*, player 2 in Gen 4): played once, never looped.</summary>
    public bool IsFanfare(int id)
    {
        return Get(id) is { } s && (s.Player == 2 || s.Name is { } n && n.StartsWith("SEQ_ME_", StringComparison.Ordinal));
    }

    /// <summary>Music offered in the editor: the music range, without fanfares or end markers.</summary>
    public IReadOnlyList<int> BgmTracks()
    {
        int end = BgmEnd;
        var result = new List<int>();
        for (int i = FirstBgm; i < end && i < Sequences.Count; i++)
        {
            if (Sequences[i] is { } s && !IsFanfare(i) && s.Name is not ("SEQ_BGM_END" or "SEQ_ME_END"))
            {
                result.Add(i);
            }
        }

        return result;
    }

    private static uint U32(byte[] d, int o)
    {
        return o + 4 <= d.Length ? BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o)) : 0;
    }

    private static int U16(byte[] d, int o)
    {
        return o + 2 <= d.Length ? BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o)) : 0;
    }
}
