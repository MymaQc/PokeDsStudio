using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Trades;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Core.Tutors;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>Way in-game trades are randomized.</summary>
public enum InGameTradesMode
{
    /// <summary>In-game trades are left as they are.</summary>
    Unchanged,
    /// <summary>The given Pokémon is random.</summary>
    RandomGiven,
    /// <summary>Both the given and the requested Pokémon are random.</summary>
    RandomGivenAndRequested,
}
/// <summary>Way move tutor moves are randomized.</summary>
public enum TutorMovesMode
{
    /// <summary>Move tutor moves are left as they are.</summary>
    Unchanged,
    /// <summary>Move tutor moves are random.</summary>
    Random,
}

/// <summary>
/// Settings for in-game trades and move tutors. Meant to become properties of
/// <see cref="RandomizerSettings"/> (same names); until then, they are passed to the steps through
/// <see cref="TradeTutorSteps.All(TradeTutorOptions)"/>. </summary>
public sealed record TradeTutorOptions
{
    /// <summary>How in-game trades are randomized.</summary>
    public InGameTradesMode InGameTrades { get; init; } = InGameTradesMode.Unchanged;

    /// <summary>Random nickname when the given species changes (otherwise the original nickname is kept).</summary>
    public bool ShouldRandomizeTradeNicknames { get; init; } = true;

    /// <summary>True if in-game trades get random original trainer names.</summary>
    public bool ShouldRandomizeTradeOtNames { get; init; }

    /// <summary>True if in-game trade Pokémon get random IVs.</summary>
    public bool ShouldRandomizeTradeIvs { get; init; }

    /// <summary>True if in-game trade Pokémon get random held items.</summary>
    public bool ShouldRandomizeTradeItems { get; init; }

    /// <summary>How move tutor moves are randomized.</summary>
    public TutorMovesMode TutorMoves { get; init; } = TutorMovesMode.Unchanged;

    /// <summary>Keeps the moves useful outside battle (Headbutt in HGSS).</summary>
    public bool ShouldKeepTutorFieldMoves { get; init; } = true;

    /// <summary>How move tutor compatibility is randomized.</summary>
    public TmCompatibilityMode TutorCompatibility { get; init; } = TmCompatibilityMode.Unchanged;

    /// <summary>Percentage of compatible species for tutors in random compatibility modes, from 0 to 100.</summary>
    public int TutorCompatibilityPercent { get; init; } = 50;
}

/// <summary>Factory for the in-game trade and move tutor steps.</summary>
public static class TradeTutorSteps
{
    /// <summary>
    /// The three steps, in order (tutor moves before their compatibility), to pass to
    /// <c>new Randomizer(extraSteps)</c>. <paramref name="options"/> reads the settings from
    /// <see cref="RandomizerSettings"/>. </summary>
    public static IReadOnlyList<IRandomizerStep> All(Func<RandomizerSettings, TradeTutorOptions> options)
    {
        return [new InGameTradesStep(options), new TutorMovesStep(options), new TutorCompatibilityStep(options)];
    }

    /// <summary>Fixed-settings variant (independent of <see cref="RandomizerSettings"/>).</summary>
    public static IReadOnlyList<IRandomizerStep> All(TradeTutorOptions options)
    {
        return All(_ => options);
    }

    /// <summary>DP and BW have no move tutors (information only); elsewhere, table not found (warning).</summary>
    internal static void NoTutors(RandomizerContext ctx)
    {
        if (ctx.Game.Family is Games.GameFamily.DiamondPearl or Games.GameFamily.BlackWhite)
        {
            ctx.Log.Line("Ce jeu n'a pas de Donneurs de capacités : rien à faire.");
        }
        else
        {
            ctx.Log.Warn("Table des Donneurs de capacités introuvable : étape ignorée.");
        }
    }

    /// <summary>
    /// Writes the tutor table while keeping <see cref="RandomizerContext.Personal"/> consistent: in B2W2 the
    /// compatibility lives in the personal records, which the randomizer saves again at the end.
    /// </summary>
    internal static void SaveTutors(RandomizerContext ctx, TutorTable table)
    {
        if (!table.IsB2W2)
        {
            ctx.Project.SaveTutors(table);
            return;
        }

        ctx.Project.SavePersonal(ctx.Personal);
        ctx.Project.SaveTutors(table);
        Narc narc = ctx.Project.GetNarc(Games.GameFile.PokemonPersonal);
        for (int i = 0; i < ctx.Personal.Count && i < narc.Count; i++)
        {
            ctx.Personal[i] = PokemonPersonal.Read(ctx.Game.Generation, i, narc[i]);
        }
    }
}

/// <summary>In-game trades: species, nicknames, trainer names, IVs and items.</summary>
internal sealed class InGameTradesStep(Func<RandomizerSettings, TradeTutorOptions> options) : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Échanges en jeu";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        TradeTutorOptions o = options(s);
        return o.InGameTrades != InGameTradesMode.Unchanged || o.ShouldRandomizeTradeIvs || o.ShouldRandomizeTradeItems || o.ShouldRandomizeTradeOtNames;
    }

    public void Apply(RandomizerContext ctx)
    {
        TradeTutorOptions o = options(ctx.Settings);
        if (!ctx.Project.HasTrades())
        {
            ctx.Log.Warn("Échanges en jeu introuvables : étape ignorée.");
            return;
        }

        List<InGameTrade> trades = ctx.Project.LoadTrades();
        List<int> pool = ctx.Restrict(ctx.AllSpecies.Where(x => !RandomizerContext.IsLegendary(x)).ToList(), "échanges en jeu");
        List<string> names = NamePool(ctx);
        List<int> items = o.ShouldRandomizeTradeItems ? HoldableItems(ctx) : [];

        foreach (InGameTrade t in trades)
        {
            int oldGiven = t.GivenSpecies;
            int oldRequested = t.RequestedSpecies;
            string oldGivenName = ctx.SpeciesName(oldGiven);

            // Same species given and requested: scripted gift or loan (Kenya, Shuckle…): species kept.
            bool isScripted = oldGiven == oldRequested;
            if (o.InGameTrades != InGameTradesMode.Unchanged && !isScripted && oldGiven >= 1 && oldGiven <= ctx.SpeciesCount)
            {
                t.GivenSpecies = ctx.Pick(pool.Where(x => x != oldGiven).ToList());
                if (o.InGameTrades == InGameTradesMode.RandomGivenAndRequested)
                {
                    t.RequestedSpecies = ctx.Pick(pool.Where(x => x != t.GivenSpecies).ToList());
                }

                FixGen5Fields(ctx, t);

                // A "nickname" equal to the species name is not one: it follows the new species.
                if (t.Nickname is { } nick)
                {
                    if (string.Equals(nick, oldGivenName, StringComparison.OrdinalIgnoreCase))
                    {
                        t.Nickname = ctx.SpeciesName(t.GivenSpecies);
                    }
                    else if (o.ShouldRandomizeTradeNicknames && names.Count > 0)
                    {
                        t.Nickname = ctx.Pick(names.Where(n => n.Length <= TradeData.MaxNicknameLength).ToList());
                    }
                }
            }

            if (o.ShouldRandomizeTradeOtNames && t.OtName is not null)
            {
                var shortNames = names.Where(n => n.Length <= TradeData.MaxOtNameLength).ToList();
                if (shortNames.Count > 0)
                {
                    t.OtName = ctx.Pick(shortNames);
                }
            }

            if (o.ShouldRandomizeTradeIvs)
            {
                for (int i = 0; i < 6; i++)
                {
                    t.Ivs[i] = ctx.Rng.Next(32);
                }
            }

            if (o.ShouldRandomizeTradeItems && items.Count > 0 && !isScripted)   // Kenya carries a Mail needed for the quest
            {
                t.HeldItem = ctx.Pick(items);
            }

            ctx.Log.Line($"#{t.Index,-2} {ctx.SpeciesName(t.GivenSpecies)} « {t.Nickname} » (dresseur {t.OtName})"
                + $" contre {ctx.SpeciesName(t.RequestedSpecies)}"
                + (oldGiven != t.GivenSpecies || oldRequested != t.RequestedSpecies
                    ? $" — avant : {oldGivenName} contre {ctx.SpeciesName(oldRequested)}" : "")
                + (t.HeldItem > 0 ? $" · objet {ctx.Project.ItemNames.ElementAtOrDefault(t.HeldItem)}" : ""));
        }

        ctx.Project.SaveTrades(trades);
    }

    /// <summary>Gen 5: form, gender and Ability compatible with the new species.</summary>
    private static void FixGen5Fields(RandomizerContext ctx, InGameTrade t)
    {
        if (ctx.Game.Generation != 5)
        {
            return;
        }

        t.Form = 0;
        PokemonPersonal p = ctx.Personal[t.GivenSpecies];
        if (t.Gender != InGameTrade.Random)
        {
            t.Gender = p.GenderRatio switch
            {
                255 => 2,
                254 => 1,
                0 => 0,
                _ => t.Gender is 0 or 1 ? t.Gender : 0,
            };
        }

        if (t.AbilitySlot is 1 or 2 && p.Abilities[t.AbilitySlot] == 0)
        {
            t.AbilitySlot = 0;
        }

        t.RequestedGender = 2;
    }

    /// <summary>Short names drawn from the game's trainer names (already in the right language and alphabet).</summary>
    private static List<string> NamePool(RandomizerContext ctx)
    {
        try
        {
            return ctx.Project.TrainerNames().Lines
                .Where(n => n.Length is > 1 and <= TradeData.MaxNicknameLength && n.All(c => char.IsLetter(c) || c == '-'))
                .Distinct().ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>Items that can be held: items, healing and Berries, with a price.</summary>
    internal static List<int> HoldableItems(RandomizerContext ctx)
    {
        var result = new List<int>();
        try
        {
            List<ItemData> data = ctx.Project.LoadItemData();
            IReadOnlyList<ItemIndexEntry> index = ctx.Project.GetItemIndex();
            IReadOnlyList<string> names = ctx.Project.ItemNames;
            int[] pockets = ctx.Game.Generation == 4 ? [0, 1, 4] : [0, 1, 3];
            for (int id = 1; id < index.Count && id < names.Count; id++)
            {
                ItemData? d = data.ElementAtOrDefault(index[id].DataIndex);
                if (d is { IsValid: true } && d.Price > 0 && pockets.Contains(d.Pocket)
                    && !string.IsNullOrWhiteSpace(names[id]) && !names[id].Contains('?'))
                {
                    result.Add(id);
                }
            }
        }
        catch (Exception)
        {
            // Item data unreadable: no random items.
        }

        return result;
    }
}

/// <summary>Moves taught by move tutors (no duplicates, no Struggle, no TMs).</summary>
internal sealed class TutorMovesStep(Func<RandomizerSettings, TradeTutorOptions> options) : IRandomizerStep
{
    private const int Headbutt = 29;

    public string Name
    {
        get
        {
            return "Capacités des Donneurs de capacités";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return options(s).TutorMoves != TutorMovesMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        TradeTutorOptions o = options(ctx.Settings);
        TutorTable? table = ctx.Project.LoadTutors();
        if (table is null)
        {
            TradeTutorSteps.NoTutors(ctx);
            return;
        }

        var machine = (ctx.MachineMoves ?? []).ToHashSet();
        bool Keep(TutorMove m)
        {
            return o.ShouldKeepTutorFieldMoves && m.Move == Headbutt;
        }

        var used = table.Moves.Where(Keep).Select(m => m.Move).ToHashSet();
        var candidates = Enumerable.Range(1, ctx.MoveCount)
            .Where(m => m is not (165 or 448) && !machine.Contains(m)).ToList();
        IReadOnlyList<int>? powers = ctx.MovePowers;
        List<int> damaging = powers is null ? candidates : candidates.Where(m => m < powers.Count && powers[m] > 1).ToList();

        foreach (TutorMove m in table.Moves)
        {
            if (Keep(m))
            {
                continue;
            }

            List<int> from = ctx.Chance(60) && damaging.Count > 0 ? damaging : candidates;
            int move;
            int guard = 0;
            do
            {
                move = ctx.Pick(from);
            } while (!used.Add(move) && ++guard < 200);
            ctx.Log.Line($"{table.GroupName(m.Group),-26} {ctx.Project.MoveNames.ElementAtOrDefault(m.Move)} → {ctx.Project.MoveNames.ElementAtOrDefault(move)}");
            m.Move = move;
        }

        TradeTutorSteps.SaveTutors(ctx, table);
    }
}

/// <summary>Move tutor compatibility, like that of TMs.</summary>
internal sealed class TutorCompatibilityStep(Func<RandomizerSettings, TradeTutorOptions> options) : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Compatibilité des Donneurs de capacités";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return options(s).TutorCompatibility != TmCompatibilityMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        TradeTutorOptions o = options(ctx.Settings);
        TutorTable? table = ctx.Project.LoadTutors();
        if (table is null)
        {
            TradeTutorSteps.NoTutors(ctx);
            return;
        }

        IReadOnlyList<int>? types = ctx.MoveTypes;
        if (o.TutorCompatibility == TmCompatibilityMode.PreferSameType && types is null)
        {
            ctx.Log.Warn("Types des capacités inconnus : compatibilité aléatoire simple utilisée.");
        }

        foreach (int species in ctx.AllSpecies)
        {
            if (species >= table.Compatibility.Length || table.Compatibility[species].Length == 0)
            {
                continue;
            }

            bool[] row = table.Compatibility[species];
            PokemonPersonal p = ctx.Personal[species];
            foreach (TutorMove m in table.Moves)
            {
                if (o.ShouldKeepTutorFieldMoves && m.Move == 29)
                {
                    continue;   // Headbutt: original compatibility
                }

                int type = types is not null && m.Move < types.Count ? types[m.Move] : -1;
                row[m.Index] = o.TutorCompatibility switch
                {
                    TmCompatibilityMode.Full => true,
                    TmCompatibilityMode.PreferSameType when type >= 0 =>
                        type == p.Type1 || type == p.Type2
                            ? ctx.Chance(90)
                            : type == 0 ? ctx.Chance(50) : ctx.Chance(Math.Max(5, o.TutorCompatibilityPercent / 2)),
                    _ => ctx.Chance(o.TutorCompatibilityPercent),
                };
            }

            ctx.Log.Line($"{ctx.SpeciesName(species),-12} {row.Count(b => b)} capacité(s) de tuteur");
        }

        TradeTutorSteps.SaveTutors(ctx, table);
    }
}
