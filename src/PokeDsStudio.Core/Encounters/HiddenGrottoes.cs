using System.Buffers.Binary;
using PokeDsStudio.Core.Games;

namespace PokeDsStudio.Core.Encounters;

/// <summary>
/// Hidden Grotto Pokémon of B2W2 (NARC <c>a/2/7/3</c>, one 220-byte file per grotto).
/// Each file contains, for each of the 2 versions, 3 groups of 26 bytes:
/// 4 species (u16), 4 max levels, 4 min levels, 4 male rates (u8, out of 100), 4 forms, 2 padding bytes.
/// The following 64 bytes (findable items) are not modified.
/// </summary>
public sealed class HiddenGrottoes
{
    public const int Versions = 2, Groups = 3, Slots = 4;
    private const int GroupSize = 26, VersionSize = Groups * GroupSize, EntrySize = 220;

    public sealed class Slot
    {
        public int Species { get; set; }
        public int MaxLevel { get; set; }
        public int MinLevel { get; set; }
        /// <summary>Male percentage (as stored in the game).</summary>
        public int MaleRate { get; set; }
        public int Form { get; set; }
    }

    public sealed class Group
    {
        public Slot[] Slots { get; } = Enumerable.Range(0, HiddenGrottoes.Slots).Select(_ => new Slot()).ToArray();
    }

    public sealed class Grotto
    {
        public Group[,] Groups { get; } = new Group[Versions, HiddenGrottoes.Groups];
        internal byte[] Raw { get; init; } = [];
    }

    public List<Grotto> Grottoes { get; } = [];

    /// <summary>Name of the version of a block. ⚠️ Assumed order (Black 2 then White 2), not verified in
    /// game.</summary>
    public static string VersionName(GameInfo game, int version) => version == 0 ? "Noir 2" : "Blanc 2";

    public static bool IsSupported(RomProject p) => p.Has(GameFile.HiddenGrottoes);

    /// <summary>Reads the grottoes, or null if the game has none (or if the format is unexpected).</summary>
    public static HiddenGrottoes? Load(RomProject p)
    {
        if (!IsSupported(p))
            return null;
        var narc = p.GetNarc(GameFile.HiddenGrottoes);
        if (narc.Count == 0 || narc.Files.Any(f => f.Length != EntrySize))
            return null;
        var result = new HiddenGrottoes();
        foreach (var f in narc.Files)
        {
            var g = new Grotto { Raw = f };
            for (int v = 0; v < Versions; v++)
                for (int k = 0; k < Groups; k++)
                {
                    var group = new Group();
                    int o = v * VersionSize + k * GroupSize;
                    for (int i = 0; i < Slots; i++)
                    {
                        var s = group.Slots[i];
                        s.Species = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(o + i * 2));
                        s.MaxLevel = f[o + 8 + i];
                        s.MinLevel = f[o + 12 + i];
                        s.MaleRate = f[o + 16 + i];
                        s.Form = f[o + 20 + i];
                    }
                    g.Groups[v, k] = group;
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
            var table = new EncounterTable { Name = VersionName(game, v) };
            for (int k = 0; k < Groups; k++)
            {
                var section = new EncounterSection { Kind = EncounterKind.Grass, Title = $"Groupe {k + 1}" };
                foreach (var s in Grottoes[grotto].Groups[v, k].Slots)
                    section.Slots.Add(new EncounterSlot { Species = s.Species, Form = s.Form, MinLevel = s.MinLevel, MaxLevel = s.MaxLevel });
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
            for (int k = 0; k < Groups; k++)
                for (int i = 0; i < Slots; i++)
                {
                    var (from, to) = (zone.Tables[v].Sections[k].Slots[i], Grottoes[grotto].Groups[v, k].Slots[i]);
                    to.Species = from.Species;
                    to.Form = from.Form;
                    to.MinLevel = from.MinLevel;
                    to.MaxLevel = Math.Max(from.MinLevel, from.MaxLevel);
                }
    }

    public void Save(RomProject p)
    {
        var narc = p.GetNarc(GameFile.HiddenGrottoes);
        for (int n = 0; n < Grottoes.Count && n < narc.Count; n++)
        {
            var g = Grottoes[n];
            var f = (byte[])g.Raw.Clone();
            for (int v = 0; v < Versions; v++)
                for (int k = 0; k < Groups; k++)
                {
                    int o = v * VersionSize + k * GroupSize;
                    for (int i = 0; i < Slots; i++)
                    {
                        var s = g.Groups[v, k].Slots[i];
                        BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(o + i * 2), (ushort)s.Species);
                        f[o + 8 + i] = (byte)Math.Clamp(s.MaxLevel, 1, 100);
                        f[o + 12 + i] = (byte)Math.Clamp(s.MinLevel, 1, 100);
                        f[o + 16 + i] = (byte)s.MaleRate;
                        f[o + 20 + i] = (byte)s.Form;
                    }
                }
            narc.Files[n] = f;
        }
        p.MarkDirty(GameFile.HiddenGrottoes);
    }
}
