using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Encounters;

/// <summary>
/// Hidden Grotto Pokémon of B2W2 (NARC <c>a/2/7/3</c>, one 220-byte file per grotto).
/// Each file contains, for each of the 2 versions (White 2, then Black 2), 3 groups of 26 bytes:
/// 4 species (u16), 4 max levels, 4 min levels, 4 male rates (u8, out of 100), 4 forms, 2 padding bytes.
/// The following 64 bytes (findable items) are not modified.
/// </summary>
public sealed class HiddenGrottoes
{
    /// <summary>Number of game versions stored in each grotto file, 2.</summary>
    public const int Versions = 2;

    /// <summary>Number of slot groups per version in a grotto, 3.</summary>
    public const int Groups = 3;

    /// <summary>Number of Pokémon slots per group, 4.</summary>
    public const int Slots = 4;
    private const int GroupSize = 26;
    private const int VersionSize = Groups * GroupSize;
    private const int EntrySize = 220;

    /// <summary>One Pokémon slot of a Hidden Grotto group.</summary>
    public sealed class Slot
    {
        /// <summary>Species number of the slot.</summary>
        public int Species { get; set; }

        /// <summary>Maximum level of the Pokémon.</summary>
        public int MaxLevel { get; set; }

        /// <summary>Minimum level of the Pokémon.</summary>
        public int MinLevel { get; set; }

        /// <summary>Male percentage (as stored in the game).</summary>
        public int MaleRate { get; set; }

        /// <summary>Form number of the species.</summary>
        public int Form { get; set; }
    }

    /// <summary>A group of Pokémon slots in a Hidden Grotto.</summary>
    public sealed class Group
    {
        /// <summary>The slots of the group.</summary>
        public Slot[] Slots { get; } = Enumerable.Range(0, HiddenGrottoes.Slots).Select(_ => new Slot()).ToArray();
    }

    /// <summary>One Hidden Grotto, with its groups for each game version.</summary>
    public sealed class Grotto
    {
        /// <summary>Groups of the grotto, indexed by version then by group number.</summary>
        public Group[,] Groups { get; } = new Group[Versions, HiddenGrottoes.Groups];
        internal byte[] Raw { get; init; } = [];
    }

    /// <summary>All Hidden Grottoes read from the ROM, in file order.</summary>
    public List<Grotto> Grottoes { get; } = [];

    /// <summary>Name of the version of a block: the code of Black 2 skips the first one, the code of White 2 does
    /// not.</summary>
    public static string VersionName(int version)
    {
        return version == 0 ? "Blanc 2" : "Noir 2";
    }

    /// <summary>Returns true if the ROM has the Hidden Grotto data, which only B2W2 has.</summary>
    public static bool IsSupported(RomProject p)
    {
        return p.Has(GameFile.HiddenGrottoes);
    }

    /// <summary>Reads the grottoes, or null if the game has none (or if the format is unexpected).</summary>
    public static HiddenGrottoes? Load(RomProject p)
    {
        if (!IsSupported(p))
        {
            return null;
        }

        Narc narc = p.GetNarc(GameFile.HiddenGrottoes);
        if (narc.Count == 0 || narc.Files.Any(f => f.Length != EntrySize))
        {
            return null;
        }

        var result = new HiddenGrottoes();
        foreach (byte[] f in narc.Files)
        {
            var g = new Grotto { Raw = f };
            for (int v = 0; v < Versions; v++)
            {
                for (int k = 0; k < Groups; k++)
                {
                    var group = new Group();
                    int o = v * VersionSize + k * GroupSize;
                    for (int i = 0; i < Slots; i++)
                    {
                        Slot s = group.Slots[i];
                        s.Species = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(o + i * 2));
                        s.MaxLevel = f[o + 8 + i];
                        s.MinLevel = f[o + 12 + i];
                        s.MaleRate = f[o + 16 + i];
                        s.Form = f[o + 20 + i];
                    }

                    g.Groups[v, k] = group;
                }
            }

            result.Grottoes.Add(g);
        }

        return result;
    }

    /// <summary>
    /// Presents a grotto as an encounter zone (one table per version, one section per group), for
    /// the encounter editor. Changes are copied back with <see cref="ReadZone"/>.
    /// </summary>
    public EncounterZone ToZone(int grotto, GameInfo game)
    {
        var zone = new EncounterZone(grotto + 1, []);
        zone.LocationNames.Add($"Trouée Cachée n°{grotto + 1}");
        for (int v = 0; v < Versions; v++)
        {
            var table = new EncounterTable { Name = VersionName(v) };
            for (int k = 0; k < Groups; k++)
            {
                var section = new EncounterSection { Kind = EncounterKind.Grass, Title = $"Groupe {k + 1}" };
                foreach (Slot s in Grottoes[grotto].Groups[v, k].Slots)
                {
                    section.Slots.Add(new EncounterSlot { Species = s.Species, Form = s.Form, MinLevel = s.MinLevel, MaxLevel = s.MaxLevel });
                }

                table.Sections.Add(section);
            }

            zone.Tables.Add(table);
        }

        return zone;
    }

    /// <summary>Copies the values of a zone produced by <see cref="ToZone"/> back into the grotto.</summary>
    public void ReadZone(int grotto, EncounterZone zone)
    {
        for (int v = 0; v < Versions; v++)
        {
            for (int k = 0; k < Groups; k++)
            {
                for (int i = 0; i < Slots; i++)
                {
                    (EncounterSlot from, Slot to) = (zone.Tables[v].Sections[k].Slots[i], Grottoes[grotto].Groups[v, k].Slots[i]);
                    to.Species = from.Species;
                    to.Form = from.Form;
                    to.MinLevel = from.MinLevel;
                    to.MaxLevel = Math.Max(from.MinLevel, from.MaxLevel);
                }
            }
        }
    }

    /// <summary>Writes the edited grottoes back into the Hidden Grotto NARC of the project.</summary>
    public void Save(RomProject p)
    {
        Narc narc = p.GetNarc(GameFile.HiddenGrottoes);
        for (int n = 0; n < Grottoes.Count && n < narc.Count; n++)
        {
            Grotto g = Grottoes[n];
            byte[] f = (byte[])g.Raw.Clone();
            for (int v = 0; v < Versions; v++)
            {
                for (int k = 0; k < Groups; k++)
                {
                    int o = v * VersionSize + k * GroupSize;
                    for (int i = 0; i < Slots; i++)
                    {
                        Slot s = g.Groups[v, k].Slots[i];
                        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(o + i * 2), (ushort)s.Species);
                        f[o + 8 + i] = (byte)Math.Clamp(s.MaxLevel, 1, 100);
                        f[o + 12 + i] = (byte)Math.Clamp(s.MinLevel, 1, 100);
                        f[o + 16 + i] = (byte)s.MaleRate;
                        f[o + 20 + i] = (byte)s.Form;
                    }
                }
            }

            narc.Files[n] = f;
        }

        p.MarkDirty(GameFile.HiddenGrottoes);
    }
}
