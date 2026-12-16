using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Facilities;

/// <summary>
/// Trainers and Pokémon sets of the battle facilities: Battle Tower (DP, Pt), Battle Tower and
/// Battle Frontier (HGSS, shared data), Battle Subway (BW, B2W2).
/// <para>
/// Files: DP <c>battle/b_tower/btdtr.narc</c> (trainers) and <c>btdpm.narc</c> (Pokémon); Platinum
/// <c>battle/b_pl_tower/pl_btdtr.narc</c> and <c>pl_btdpm.narc</c>; HGSS <c>a/2/0/2</c> and <c>a/2/0/3</c>; BW
/// <c>a/2/1/5</c> and <c>a/2/1/4</c>; B2W2 <c>a/2/1/2</c> and <c>a/2/1/1</c> (verified on the US ROMs of every game).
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
/// by its number of lines.
/// </para>
/// The game avoids two Pokémon of the same species (or, according to the documentation, holding the same item) in an
/// opposing team: randomization therefore keeps these values distinct within each trainer's list when possible.
/// </summary>
public sealed class BattleFacility
{
    /// <summary>Size in bytes of one facility Pokémon entry, 16.</summary>
    public const int PokemonSize = 16;

    /// <summary>Number of moves of a facility Pokémon, 4.</summary>
    public const int MoveCount = 4;
    private const int SpeciesMask = 0x3FF;

    /// <summary>One Pokémon set of a battle facility.</summary>
    public sealed class FacilityPokemon
    {
        /// <summary>Index of the Pokémon in the facility's Pokémon file.</summary>
        public int Index { get; init; }

        /// <summary>Species number of the Pokémon.</summary>
        public int Species { get; set; }

        /// <summary>Form (bits 10-15 of the species word, always 0 in the original data).</summary>
        public int Form { get; set; }

        /// <summary>Move numbers of the Pokémon, four entries.</summary>
        public int[] Moves { get; } = new int[MoveCount];

        /// <summary>Trained stats (flags, see <see cref="EvLabels"/>).</summary>
        public int EvFlags { get; set; }

        /// <summary>Nature index of the Pokémon.</summary>
        public int Nature { get; set; }

        /// <summary>Held item number of the Pokémon.</summary>
        public int Item { get; set; }
        internal byte[] Raw { get; init; } = [];

        /// <summary>Returns the entry's bytes, starting from the original and rewriting the edited fields.</summary>
        public byte[] Write()
        {
            byte[] f = (byte[])Raw.Clone();
            BinaryPrimitives.WriteUInt16LittleEndian(f, (ushort)((Species & SpeciesMask) | (Form << 10)));
            for (int i = 0; i < MoveCount; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(2 + i * 2), (ushort)Moves[i]);
            }

            f[10] = (byte)EvFlags;
            f[11] = (byte)Nature;
            BinaryPrimitives.WriteUInt16LittleEndian(f.AsSpan(12), (ushort)Item);
            if (Species != (BinaryPrimitives.ReadUInt16LittleEndian(Raw) & SpeciesMask))
            {
                f[14] = f[15] = 0;
            }

            return f;
        }

        /// <summary>True if the species is 0, meaning the entry is unused.</summary>
        public bool IsEmpty
        {
            get
            {
                return Species == 0;
            }
        }
    }

    /// <summary>One trainer of a battle facility.</summary>
    public sealed class FacilityTrainer
    {
        /// <summary>Index of the trainer in the facility's trainer file.</summary>
        public int Index { get; init; }

        /// <summary>Trainer class number of the trainer.</summary>
        public int Class { get; init; }

        /// <summary>Name read from the text bank (empty if not found).</summary>
        public string Name { get; init; } = "";

        /// <summary>Indices of the facility Pokémon this trainer can use.</summary>
        public List<int> PokemonIndices { get; init; } = [];
    }

    /// <summary>French labels of the six stats, in order, for display of EVs.</summary>
    public static readonly string[] EvLabels = ["PV", "Attaque", "Défense", "Vitesse", "Atq. Spé.", "Déf. Spé."];

    private BattleFacility(FacilitySource source)
    {
        Source = source;
    }

    /// <summary>Where the facility data is read from in the ROM.</summary>
    public FacilitySource Source { get; }

    /// <summary>Trainers of the facility.</summary>
    public List<FacilityTrainer> Trainers { get; } = [];

    /// <summary>Pokémon sets of the facility.</summary>
    public List<FacilityPokemon> Pokemon { get; } = [];

    /// <summary>Name of the facility for the UI and the log.</summary>
    public static string FacilityName(GameInfo game)
    {
        return game.Generation == 4 ? "Tour de Combat" : "Métro de Combat";
    }

    /// <summary>Returns true if the ROM has both the facility trainer and Pokémon files.</summary>
    public static bool IsSupported(RomProject p)
    {
        return p.Has(GameFile.FacilityTrainers) && p.Has(GameFile.FacilityPokemon);
    }

    /// <summary>Battle Tower or Subway, or null if the game has none or the format is unexpected.</summary>
    public static BattleFacility? Load(RomProject p)
    {
        return FacilitySource.Of(p).FirstOrDefault(s => s.IsMain) is { } s ? Load(p, s) : null;
    }

    /// <summary>All readable facilities of the game.</summary>
    public static List<BattleFacility> LoadAll(RomProject p)
    {
        return [.. FacilitySource.Of(p).Select(s => Load(p, s)).OfType<BattleFacility>()];
    }

    private static BattleFacility? Load(RomProject p, FacilitySource source)
    {
        Narc pokemon = source.IsMain ? p.GetNarc(GameFile.FacilityPokemon) : Narc.Parse(p.Rom.GetFile(source.PokemonPath));
        List<Narc> lists = source.IsMain ? [p.GetNarc(GameFile.FacilityTrainers)] : source.TrainerPaths.Select(x => Narc.Parse(p.Rom.GetFile(x))).ToList();
        Narc trainers = lists[0];
        if (pokemon.Count == 0 || trainers.Count == 0 || lists.Any(l => l.Count != trainers.Count) || pokemon.Files.Any(f => f.Length != PokemonSize))
        {
            return null;
        }

        var result = new BattleFacility(source);
        for (int i = 0; i < pokemon.Count; i++)
        {
            byte[] f = pokemon[i];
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
            {
                mon.Moves[m] = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(2 + m * 2));
            }

            result.Pokemon.Add(mon);
        }

        IReadOnlyList<string>? names = TrainerNames(p, trainers.Count, source);
        int nameOffset = p.Game.Generation == 5 ? 1 : 0;
        for (int t = 0; t < trainers.Count; t++)
        {
            var indices = new List<int>();
            foreach (Narc list in lists)
            {
                byte[] f = list[t];
                if (f.Length < 4)
                {
                    return null;
                }

                int count = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(2));
                if (f.Length < 4 + count * 2)
                {
                    return null;
                }

                for (int k = 0; k < count; k++)
                {
                    int idx = BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(4 + k * 2));
                    if (idx >= pokemon.Count)
                    {
                        return null;
                    }

                    if (list == trainers || !indices.Contains(idx)) // the favorite is also in the team
                    {
                        indices.Add(idx);
                    }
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

    /// <summary>
    /// Trainers from whom the game can no longer draw a team. It draws until it has Pokémon of different species, with
    /// different items: if their sets no longer offer enough of them, it draws forever and freezes. A list that was
    /// already short in the original is compared with itself.
    /// </summary>
    public List<FacilityTrainer> TrainersWithTooFewChoices()
    {
        const int TeamSize = 3;

        bool IsShort(FacilityTrainer trainer, Func<FacilityPokemon, int> now, Func<FacilityPokemon, int> before)
        {
            var sets = trainer.PokemonIndices.Select(i => Pokemon[i]).ToList();
            return sets.Select(now).Distinct().Count() < Math.Min(TeamSize, sets.Select(before).Distinct().Count());
        }

        return [.. Trainers.Where(t => IsShort(t, m => m.Species, m => BinaryPrimitives.ReadUInt16LittleEndian(m.Raw) & SpeciesMask)
            || IsShort(t, m => m.Item, m => BinaryPrimitives.ReadUInt16LittleEndian(m.Raw.AsSpan(12))))];
    }

    /// <summary>Writes the Pokémon sets (trainers are not modified).</summary>
    public void Save(RomProject p)
    {
        Narc narc = Source.IsMain ? p.GetNarc(GameFile.FacilityPokemon) : Narc.Parse(p.Rom.GetFile(Source.PokemonPath));
        bool hasChanged = false;
        foreach (FacilityPokemon mon in Pokemon.Where(x => x.Index < narc.Count))
        {
            byte[] bytes = mon.Write();
            if (bytes.AsSpan().SequenceEqual(narc[mon.Index]))
            {
                continue;
            }

            narc[mon.Index] = bytes;
            hasChanged = true;
        }

        if (hasChanged && Source.IsMain)
        {
            p.MarkDirty(GameFile.FacilityPokemon);
        }
        else if (hasChanged)
        {
            p.Rom.SetFile(Source.PokemonPath, narc.ToBytes());
        }
    }

    /// <summary>Trained stats, readable ("PV, Attaque").</summary>
    public static string EvText(int flags)
    {
        var parts = Enumerable.Range(0, EvLabels.Length).Where(i => (flags & (1 << i)) != 0).Select(i => EvLabels[i]).ToList();
        return parts.Count == 0 ? "aucune" : string.Join(", ", parts);
    }

    /// <summary>
    /// Trainer name bank: the one expected for the game if its number of lines matches,
    /// otherwise a bank of short names with exactly that number of lines.
    /// </summary>
    private static IReadOnlyList<string>? TrainerNames(RomProject p, int trainerCount, FacilitySource source)
    {
        if (!p.Has(GameFile.TextSystem))
        {
            return null;
        }

        if (source.NameBank is { } own)
        {
            try
            {
                return p.GetText(own).Lines is var all && all.Count >= trainerCount - 1 && all.All(l => l.Length < 20) ? all : null;
            }
            catch (Exception)
            {
                return null;
            }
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
                List<string> lines = p.GetText(bank).Lines;
                return lines.Count == expected && lines.All(l => l.Length < 20 && !l.Contains(@"\n")) ? lines : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        if (known is { } k && Try(k) is { } found)
        {
            return found;
        }

        try
        {
            int banks = p.GetNarc(GameFile.TextSystem).Count;
            for (int b = 0; b < banks; b++)
            {
                if (Try(b) is { } l)
                {
                    return l;
                }
            }
        }
        catch (Exception) { }

        return null;
    }
}
