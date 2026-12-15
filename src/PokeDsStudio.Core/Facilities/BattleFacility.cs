using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Facilities;

/// <summary>
/// Trainers and Pokémon sets of the battle facilities: Battle Tower (DP, Pt), Battle Tower and
/// Battle Frontier (HGSS, shared data), Battle Subway (BW, B2W2).
/// <para>
/// Files: DP <c>battle/b_tower/btdtr.narc</c> (trainers) and <c>btdpm.narc</c> (Pokémon); HGSS <c>a/2/0/2</c> and
/// <c>a/2/0/3</c>; BW <c>a/2/1/5</c> and <c>a/2/1/4</c>; B2W2 <c>a/2/1/2</c> and <c>a/2/1/1</c> (verified on US
/// ROMs of Diamond, Pearl, HeartGold, SoulSilver, Black, White and Black 2).
/// Platinum (<c>battle/b_pl_tower/pl_btdtr.narc</c> and <c>pl_btdpm.narc</c>) and White 2: not verified.
/// </para>
/// <para>
/// A Pokémon set = a 16-byte file:
/// <c>0x00</c> u16 species (bits 0-9; bits 10-15 = form, never used in the original data, so unverified),
/// <c>0x02</c> 4 × u16 moves,
/// <c>0x0A</c> u8 EVs (flags: bit 0 HP, 1 Attack, 2 Defense, 3 Speed, 4 Sp. Atk, 5 Sp. Def),
/// <c>0x0B</c> u8 nature (0-24),
/// <c>0x0C</c> u16 held item,
/// <c>0x0E</c> u16 always 0, except in the Pokémon World Tournament: form (Rotom); reset to 0 if the species changes.
/// File 0 is empty (species 0).
/// </para>
/// <para>
/// A trainer = <c>u16 class</c>, <c>u16 number of sets</c>, then the list of indices (u16) of the Pokémon sets
/// from which the game draws its team. In Gen 4 the file is padded to a multiple of 4 bytes.
/// In Gen 5, trainer 0 is a dummy (class 0, a single set: set 0).
/// Names are a "system" text bank: one line per trainer in Gen 4 (DP: bank 16, HGSS: 27),
/// one line per trainer starting from trainer 1 in Gen 5 (BW: 11, B2W2: 15). In Platinum the bank is searched for
/// by its number of lines (unverified).
/// </para>
/// The game avoids two Pokémon of the same species (or, according to the documentation, holding the same item) in an
/// opposing team: randomization therefore keeps these values distinct within each trainer's list when possible.
/// </summary>
public sealed class BattleFacility
{
    public const int PokemonSize = 16;
    public const int MoveCount = 4;
    private const int SpeciesMask = 0x3FF;

    public sealed class FacilityPokemon
    {
        public int Index { get; init; }
        public int Species { get; set; }
        /// <summary>Form (bits 10-15 of the species word, always 0 in the original data).</summary>
        public int Form { get; set; }
        public int[] Moves { get; } = new int[MoveCount];
        /// <summary>Trained stats (flags, see <see cref="EvLabels"/>).</summary>
        public int EvFlags { get; set; }
        public int Nature { get; set; }
        public int Item { get; set; }
        internal byte[] Raw { get; init; } = [];

        public byte[] Write()
        {
            var f = (byte[])Raw.Clone();
            BinaryPrimitives.WriteUInt16LittleEndian(f, (ushort)((Species & SpeciesMask) | (Form << 10)));
            for (int i = 0; i < MoveCount; i++)
                BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(2 + i * 2), (ushort)Moves[i]);
            f[10] = (byte)EvFlags;
            f[11] = (byte)Nature;
            BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(12), (ushort)Item);
            if (Species != (BinaryPrimitives.ReadUInt16LittleEndian(Raw) & SpeciesMask))
                f[14] = f[15] = 0;
            return f;
        }

        public bool IsEmpty => Species == 0;
    }

    public sealed class FacilityTrainer
    {
        public int Index { get; init; }
        public int Class { get; init; }
        /// <summary>Name read from the text bank (empty if not found).</summary>
        public string Name { get; init; } = "";
        public List<int> PokemonIndices { get; init; } = [];
    }

    public static readonly string[] EvLabels = ["PV", "Attaque", "Défense", "Vitesse", "Atq. Spé.", "Déf. Spé."];

    private BattleFacility(FacilitySource source) => Source = source;

    public FacilitySource Source { get; }
    public List<FacilityTrainer> Trainers { get; } = [];
    public List<FacilityPokemon> Pokemon { get; } = [];

    /// <summary>Name of the facility for the UI and the log.</summary>
    public static string FacilityName(GameInfo game) => game.Generation == 4 ? "Tour de Combat" : "Métro de Combat";

    /// <summary>Games whose files could not be verified on a real ROM.</summary>
    public static bool IsUnverified(GameInfo game) =>
        game.Family == GameFamily.Platinum || game.Version == GameVersion.White2;

    public static bool IsSupported(RomProject p) => p.Has(GameFile.FacilityTrainers) && p.Has(GameFile.FacilityPokemon);

    /// <summary>Battle Tower or Subway, or null if the game has none or the format is unexpected.</summary>
    public static BattleFacility? Load(RomProject p) => FacilitySource.Of(p).FirstOrDefault(s => s.IsMain) is { } s ? Load(p, s) : null;

    /// <summary>All readable facilities of the game.</summary>
    public static List<BattleFacility> LoadAll(RomProject p) => [.. FacilitySource.Of(p).Select(s => Load(p, s)).OfType<BattleFacility>()];

    private static BattleFacility? Load(RomProject p, FacilitySource source)
    {
        var pokemon = source.IsMain ? p.GetNarc(GameFile.FacilityPokemon) : Narc.Parse(p.Rom.GetFile(source.PokemonPath));
        var lists = source.IsMain ? [p.GetNarc(GameFile.FacilityTrainers)] : source.TrainerPaths.Select(x => Narc.Parse(p.Rom.GetFile(x))).ToList();
        var trainers = lists[0];
        if (pokemon.Count == 0 || trainers.Count == 0 || lists.Any(l => l.Count != trainers.Count) || pokemon.Files.Any(f => f.Length != PokemonSize))
            return null;

        var result = new BattleFacility(source);
        for (int i = 0; i < pokemon.Count; i++)
        {
            var f = pokemon[i];
            int word = BinaryPrimitives.ReadUInt16LittleEndian(f);
            var mon = new FacilityPokemon
            {
                Index = i,
                Raw = (byte[])f.Clone(),
                Species = word & SpeciesMask,
                Form = word >> 10,
                EvFlags = f[10],
                Nature = f[11],
                Item = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(12)),
            };
            for (int m = 0; m < MoveCount; m++)
                mon.Moves[m] = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(2 + m * 2));
            result.Pokemon.Add(mon);
        }

        var names = TrainerNames(p, trainers.Count, source);
        int nameOffset = p.Game.Generation == 5 ? 1 : 0;
        for (int t = 0; t < trainers.Count; t++)
        {
            var indices = new List<int>();
            foreach (var list in lists)
            {
                var f = list[t];
                if (f.Length < 4)
                    return null;
                int count = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(2));
                if (f.Length < 4 + count * 2)
                    return null;
                for (int k = 0; k < count; k++)
                {
                    int idx = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(4 + k * 2));
                    if (idx >= pokemon.Count)
                        return null;
                    if (list == trainers || !indices.Contains(idx)) // the favorite is also in the team
                        indices.Add(idx);
                }
            }
            int nameIndex = t - nameOffset;
            result.Trainers.Add(new FacilityTrainer
            {
                Index = t,
                Class = source.HasClasses ? BinaryPrimitives.ReadUInt16LittleEndian(trainers[t]) : 0,
                Name = names is not null && nameIndex >= 0 && nameIndex < names.Count ? names[nameIndex] : "",
                PokemonIndices = indices,
            });
        }
        return result;
    }

    /// <summary>Writes the Pokémon sets (trainers are not modified).</summary>
    public void Save(RomProject p)
    {
        var narc = Source.IsMain ? p.GetNarc(GameFile.FacilityPokemon) : Narc.Parse(p.Rom.GetFile(Source.PokemonPath));
        bool changed = false;
        foreach (var mon in Pokemon.Where(x => x.Index < narc.Count))
        {
            var bytes = mon.Write();
            if (bytes.AsSpan().SequenceEqual(narc[mon.Index]))
                continue;
            narc[mon.Index] = bytes;
            changed = true;
        }
        if (changed && Source.IsMain)
            p.MarkDirty(GameFile.FacilityPokemon);
        else if (changed)
            p.Rom.SetFile(Source.PokemonPath, narc.ToBytes());
    }

    /// <summary>Trained stats, readable ("PV, Attaque").</summary>
    public static string EvText(int flags)
    {
        var parts = Enumerable.Range(0, EvLabels.Length).Where(i => (flags & (1 << i)) != 0).Select(i => EvLabels[i]).ToList();
        return parts.Count == 0 ? "aucune" : string.Join(", ", parts);
    }

    /// <summary>
    /// Trainer name bank: the one expected for the game if its number of lines matches,
    /// otherwise (Platinum, untested versions) a bank of short names with exactly that number of lines.
    /// </summary>
    private static IReadOnlyList<string>? TrainerNames(RomProject p, int trainerCount, FacilitySource source)
    {
        if (!p.Has(GameFile.TextSystem))
            return null;
        if (source.NameBank is { } own)
        {
            try { return p.GetText(own).Lines is var all && all.Count >= trainerCount - 1 && all.All(l => l.Length < 20) ? all : null; }
            catch (Exception) { return null; }
        }
        int expected = p.Game.Generation == 5 ? trainerCount - 1 : trainerCount;
        int? known = p.Game.Family switch
        {
            GameFamily.DiamondPearl => 16,
            GameFamily.HeartGoldSoulSilver => 27,
            GameFamily.BlackWhite => 11,
            GameFamily.Black2White2 => 15,
            _ => null,
        };
        IReadOnlyList<string>? Try(int bank)
        {
            try
            {
                var lines = p.GetText(bank).Lines;
                return lines.Count == expected && lines.All(l => l.Length < 20 && !l.Contains(@"\n")) ? lines : null;
            }
            catch (Exception) { return null; }
        }
        if (known is { } k && Try(k) is { } found)
            return found;
        try
        {
            int banks = p.GetNarc(GameFile.TextSystem).Count;
            for (int b = 0; b < banks; b++)
                if (Try(b) is { } l)
                    return l;
        }
        catch (Exception) { }
        return null;
    }
}
