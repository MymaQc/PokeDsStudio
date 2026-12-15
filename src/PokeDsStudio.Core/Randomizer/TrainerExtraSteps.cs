using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Extra trainer options (additional Pokémon, forced evolutions, double battles, shuffled names).
/// These steps are placed at the end of the list: when disabled, they consume no random number and
/// existing seeds give the same ROM.
/// </summary>
public static class TrainerExtraSteps
{
    /// <summary>Steps in application order (teams are filled out before the evolutions and the doubles).</summary>
    public static IEnumerable<IRandomizerStep> All()
    {
        return [
                new TrainerExtraPokemonStep(),
                new TrainerForceEvolvedStep(),
                new TrainerDoubleBattlesStep(),
                new TrainerNamesStep(),
            ];
    }

    internal static bool HasTrainerFiles(RandomizerContext ctx)
    {
        if (ctx.Project.Has(GameFile.TrainerData) && ctx.Project.Has(GameFile.TrainerPokemon))
        {
            return true;
        }

        ctx.Log.Warn("Fichiers des dresseurs introuvables : étape ignorée.");
        return false;
    }

    internal static Dictionary<int, Learnset> Learnsets(RandomizerContext ctx)
    {
        return ctx.Project.Has(GameFile.Learnsets) ? ctx.Project.LoadLearnsets().ToDictionary(l => l.Index) : [];
    }

    /// <summary>The last 4 moves learned at the Pokémon's level (like the "Trainers" step).</summary>
    internal static void ResetMoves(TrainerPokemon mon, Dictionary<int, Learnset> learnsets)
    {
        List<int> known = learnsets.TryGetValue(mon.Species, out Learnset? ls)
            ? ls.Entries.Where(e => e.Level <= mon.Level).Select(e => e.Move).Distinct().TakeLast(4).ToList()
            : [];
        for (int i = 0; i < 4; i++)
        {
            mon.Moves[i] = (ushort)(i < known.Count ? known[i] : 0);
        }

        if (known.Count == 0)
        {
            mon.Moves[0] = 33; // Tackle
        }
    }

    internal static string Label(RandomizerContext ctx, Trainer t, IReadOnlyList<string> names, IReadOnlyList<string> classes)
    {
        return $"#{t.Index,-4} {$"{classes.ElementAtOrDefault(t.Class)} {names.ElementAtOrDefault(t.Index)}".Trim()}";
    }

    internal static string Team(RandomizerContext ctx, Trainer t)
    {
        return string.Join(", ", t.Team.Select(p => $"{ctx.SpeciesName(p.Species)} N{p.Level}"));
    }
}

/// <summary>
/// Held items given to trainers' Pokémon that have none (<see cref="RandomizerSettings.TrainerHeldItemsAddPercent"/>);
/// never the same item twice in a team. Partners and the first battles against a rival (a single
/// Pokémon) are spared.
/// </summary>
public sealed class TrainerHeldItemsAddStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Objets tenus ajoutés (dresseurs)";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.TrainerHeldItemsAddPercent > 0;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        if (!TrainerExtraSteps.HasTrainerFiles(ctx))
        {
            return;
        }

        RandomizerSettings s = ctx.Settings;
        int percent = Math.Clamp(s.TrainerHeldItemsAddPercent, 0, 100);
        int given = 0;
        var rng = new Random(unchecked((int)s.Seed * 31 + 4217));
        var catalog = ItemCatalog.Load(ctx.Project);
        var roles = TrainerRoles.Analyse(ctx.Project);
        List<string> names = ctx.Project.TrainerNames().Lines;
        IReadOnlyList<string> classes = ctx.Project.TrainerClassNames();
        var changed = new List<Trainer>();
        foreach (Trainer trainer in ctx.Project.LoadTrainers().Where(t => t.Team.Count > 0))
        {
            TrainerRole role = roles.RoleOf(trainer.Index);
            if (role == TrainerRole.Partner || role != TrainerRole.Important && s.ShouldLimitHeldItemsToImportantTrainers
                || role == TrainerRole.Important && trainer.Team.Count == 1)
            {
                continue;
            }

            var used = trainer.Team.Where(_ => trainer.HasItems).Select(p => (int)p.HeldItem).ToHashSet();
            int before = given;
            foreach (TrainerPokemon mon in trainer.Team)
            {
                if (trainer.HasItems && mon.HeldItem != 0 || mon.Species < 1 || mon.Species >= ctx.Personal.Count || rng.Next(100) >= percent)
                {
                    continue;
                }

                PokemonPersonal traits = ctx.Personal[mon.Species];
                var pool = BattleItems.For(catalog, ctx.Game.Generation, mon.Species, traits.Type1, traits.Type2)
                    .Where(i => !used.Contains(i)).ToList();
                if (pool.Count == 0)
                {
                    continue;
                }

                if (!trainer.HasItems)
                {
                    foreach (TrainerPokemon other in trainer.Team)
                    {
                        other.HeldItem = 0;
                    }

                    trainer.HasItems = true;
                }

                mon.HeldItem = (ushort)pool[rng.Next(pool.Count)];
                used.Add(mon.HeldItem);
                given++;
            }

            if (given == before)
            {
                continue;
            }

            changed.Add(trainer);
            ctx.Log.Line($"{TrainerExtraSteps.Label(ctx, trainer, names, classes)} : " + string.Join(", ", trainer.Team.Select(m =>
                ctx.SpeciesName(m.Species) + (m.HeldItem == 0 ? "" : $" @ {catalog.Name(m.HeldItem)}"))));
        }

        ctx.Log.Line($"{given} objet(s) donné(s) à {changed.Count} dresseur(s).");
        if (changed.Count > 0)
        {
            ctx.Project.SaveTrainers(changed);
        }
    }
}

/// <summary>Adds 1 to 3 Pokémon to teams (separate settings for ordinary and important trainers).</summary>
public sealed class TrainerExtraPokemonStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Pokémon supplémentaires des dresseurs";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.TrainerExtraPokemon > 0 || s.TrainerExtraPokemonImportant > 0;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        if (!TrainerExtraSteps.HasTrainerFiles(ctx))
        {
            return;
        }

        RandomizerSettings s = ctx.Settings;
        int regular = Math.Clamp(s.TrainerExtraPokemon, 0, RandomizerSettings.MaxTrainerExtraPokemon);
        int important = Math.Clamp(s.TrainerExtraPokemonImportant, 0, RandomizerSettings.MaxTrainerExtraPokemon);
        var roles = TrainerRoles.Analyse(ctx.Project);
        List<Trainer> trainers = ctx.Project.LoadTrainers();
        List<string> names = ctx.Project.TrainerNames().Lines;
        IReadOnlyList<string> classes = ctx.Project.TrainerClassNames();
        Dictionary<int, Learnset> learnsets = TrainerExtraSteps.Learnsets(ctx);
        List<int> pool = ctx.Restrict(ctx.AllSpecies.Where(x => !s.ShouldExcludeTrainerLegendaries || !RandomizerContext.IsLegendary(x)).ToList(),
            "Pokémon supplémentaires des dresseurs");
        var byType = ctx.ValidTypes.ToDictionary(t => t,
            t => pool.Where(x => ctx.Personal[x].Type1 == t || ctx.Personal[x].Type2 == t).ToList());
        bool Valid(int species)
        {
            return species >= 1 && species <= ctx.SpeciesCount;
        }

        var changed = new List<Trainer>();
        int skippedFirst = 0;
        foreach (Trainer trainer in trainers.Where(t => t.Team.Count > 0 && t.Team.Any(p => Valid(p.Species))))
        {
            TrainerRole role = roles.RoleOf(trainer.Index);
            if (role == TrainerRole.Partner)
            {
                continue;
            }

            int add = role == TrainerRole.Important ? important : regular;
            if (add == 0)
            {
                continue;
            }
            // First battle against a rival (or N): the player has only one Pokémon, so nothing is touched.
            if (role == TrainerRole.Important && trainer.Team.Count == 1)
            {
                skippedFirst++;
                continue;
            }

            int max = roles.IsMultiBattle(trainer.Index) ? 3 : Trainer.MaxTeamSize;
            if (trainer.Team.Count >= max)
            {
                continue;
            }

            // Theme: type shared by the whole current team (at least 2 Pokémon).
            var members = trainer.Team.Where(p => Valid(p.Species)).ToList();
            List<int> common = members.Count >= 2
                ? members.Select(p => new[] { (int)ctx.Personal[p.Species].Type1, ctx.Personal[p.Species].Type2 }.Distinct())
                    .Aggregate((IEnumerable<int>?)null, (acc, types) => acc is null ? types : acc.Intersect(types))!
                    .Where(t => byType.TryGetValue(t, out List<int>? l) && l.Count > 0).Order().ToList()
                : [];
            int? theme = common.Count switch { 0 => null, 1 => common[0], _ => ctx.Pick(common) };

            int level = (int)Math.Round(members.Average(p => p.Level));
            TrainerPokemon template = members.OrderBy(p => Math.Abs(p.Level - level)).First();
            byte difficulty = members.Max(p => p.Difficulty);
            var used = members.Select(p => p.Species).ToHashSet();
            int before = trainer.Team.Count;
            while (trainer.Team.Count < Math.Min(max, before + add))
            {
                int reference = ctx.Pick(members).Species;
                List<int> from = theme is { } th ? byType[th] : pool;
                int species = ctx.PickSimilar(reference, from, s.ShouldTrainersKeepSimilarStrength, x => !used.Contains(x));
                used.Add(species);
                var mon = new TrainerPokemon
                {
                    Difficulty = difficulty,
                    Level = level,
                    Species = species,
                    // Gen 5: unknown byte after the level, copied from the team; Gen 4: no seal.
                    Extra = ctx.Game.Generation == 5 ? template.Extra : (ushort)0,
                };
                if (trainer.HasMoves)
                {
                    TrainerExtraSteps.ResetMoves(mon, learnsets);
                }
                // The last Pokémon (the strongest, or the rival's starter) stays last.
                trainer.Team.Insert(trainer.Team.Count - 1, mon);
            }

            if (trainer.Team.Count == before)
            {
                continue;
            }

            changed.Add(trainer);
            ctx.Log.Line($"{TrainerExtraSteps.Label(ctx, trainer, names, classes)}{(theme is { } t2 ? $" [{ctx.TypeName(t2)}]" : "")}"
                + $" : +{trainer.Team.Count - before} → {TrainerExtraSteps.Team(ctx, trainer)}");
        }

        if (skippedFirst > 0)
        {
            ctx.Log.Line($"{skippedFirst} premier(s) combat(s) contre un rival (1 seul Pokémon) laissé(s) tel(s) quel(s).");
        }

        ctx.Log.Line($"{changed.Count} dresseur(s) complété(s).");
        if (changed.Count > 0)
        {
            ctx.Project.SaveTrainers(changed);
        }
    }
}

/// <summary>From a given level, trainers' Pokémon are at their final evolution stage.</summary>
public sealed class TrainerForceEvolvedStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Dresseurs : Pokémon complètement évolués";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.TrainerForceFullyEvolvedLevel > 0;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        if (!TrainerExtraSteps.HasTrainerFiles(ctx))
        {
            return;
        }

        RandomizerSettings s = ctx.Settings;
        int minLevel = s.TrainerForceFullyEvolvedLevel;
        ctx.Log.Line($"Pokémon de niveau {minLevel} ou plus : dernier stade de leur lignée.");

        // Current evolutions (after any evolution randomization).
        List<(int From, int To)> links = ctx.Project.Has(GameFile.Evolutions)
            ? ctx.Project.LoadEvolutions()
                .Where(e => e.Index >= 1 && e.Index <= ctx.SpeciesCount)
                .SelectMany(e => e.Evolutions.Where(v => v.MethodCode != 0 && v.Target > 0).Select(v => (From: e.Index, To: v.Target)))
                .ToList()
            : ctx.EvolutionLinks.ToList();
        var children = links.Where(l => l.From != l.To && l.To >= 1 && l.To <= ctx.SpeciesCount)
            .GroupBy(l => l.From).ToDictionary(g => g.Key, g => g.Select(l => l.To).Distinct().Order().ToList());
        if (children.Count == 0)
        {
            ctx.Log.Warn("Aucune évolution connue : Pokémon des dresseurs inchangés.");
            return;
        }

        // All possible evolutions of a species (no loops, even if the evolutions are randomized).
        List<int> Descendants(int species)
        {
            var result = new List<int>();
            var seen = new HashSet<int> { species };
            var stack = new Stack<int>([species]);
            while (stack.Count > 0)
            {
                foreach (int c in children.GetValueOrDefault(stack.Pop(), []))
                {
                    if (seen.Add(c))
                    {
                        result.Add(c);
                        stack.Push(c);
                    }
                }
            }

            return result;
        }

        // Final stages: allowed evolutions that no longer evolve into an allowed species.
        var cache = new Dictionary<int, List<int>>();
        List<int> FinalStages(int species)
        {
            if (cache.TryGetValue(species, out List<int>? known))
            {
                return known;
            }

            bool Ok(int x)
            {
                return (!ctx.HasSpeciesRestriction || ctx.IsAllowed(x))
                    && !(s.ShouldExcludeTrainerLegendaries && RandomizerContext.IsLegendary(x) && !RandomizerContext.IsLegendary(species));
            }

            var allowed = Descendants(species).Where(Ok).ToHashSet();
            var result = allowed.Where(x => !Descendants(x).Any(allowed.Contains)).Order().ToList();
            cache[species] = result;
            return result;
        }

        List<Trainer> trainers = ctx.Project.LoadTrainers();
        List<string> names = ctx.Project.TrainerNames().Lines;
        IReadOnlyList<string> classes = ctx.Project.TrainerClassNames();
        Dictionary<int, Learnset> learnsets = TrainerExtraSteps.Learnsets(ctx);
        var changed = new List<Trainer>();
        int count = 0;
        foreach (Trainer trainer in trainers)
        {
            var changes = new List<string>();
            foreach (TrainerPokemon mon in trainer.Team)
            {
                if (mon.Level < minLevel || mon.Species < 1 || mon.Species > ctx.SpeciesCount)
                {
                    continue;
                }

                List<int> finals = FinalStages(mon.Species);
                if (finals.Count == 0)
                {
                    continue;
                }

                int before = mon.Species;
                mon.Species = finals.Count == 1 ? finals[0] : ctx.Pick(finals);
                mon.Form = 0;
                if (trainer.HasMoves)
                {
                    TrainerExtraSteps.ResetMoves(mon, learnsets);
                }

                changes.Add($"{ctx.SpeciesName(before)} → {ctx.SpeciesName(mon.Species)} N{mon.Level}");
            }

            if (changes.Count == 0)
            {
                continue;
            }

            count += changes.Count;
            changed.Add(trainer);
            ctx.Log.Line($"{TrainerExtraSteps.Label(ctx, trainer, names, classes)} : {string.Join(", ", changes)}");
        }

        ctx.Log.Line($"{count} Pokémon évolué(s) chez {changed.Count} dresseur(s).");
        if (changed.Count > 0)
        {
            ctx.Project.SaveTrainers(changed);
        }
    }
}

/// <summary>
/// Double battles: trainers with at least 2 Pokémon fight in double battles (see <see cref="DoubleBattles"/>).
/// Not touched: the player's partners, scripted multi battles (already doubles),
/// triple/rotation battles (Gen 5) and trainers with a single Pokémon.
/// </summary>
public sealed class TrainerDoubleBattlesStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Combats en duo";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.HasTrainerDoubleBattles;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        if (!TrainerExtraSteps.HasTrainerFiles(ctx))
        {
            return;
        }

        var roles = TrainerRoles.Analyse(ctx.Project);
        List<Trainer> trainers = ctx.Project.LoadTrainers();
        List<string> names = ctx.Project.TrainerNames().Lines;
        IReadOnlyList<string> classes = ctx.Project.TrainerClassNames();
        var originalDoubles = trainers.Where(t => t.BattleType != BattleType.Single).Select(t => t.Index).ToHashSet();

        int single = 0;
        int multi = 0;
        int partner = 0;
        var eligible = new List<Trainer>();
        foreach (Trainer t in trainers.Where(t => t.Index > 0 && t.Team.Count > 0 && t.BattleType == BattleType.Single))
        {
            if (roles.RoleOf(t.Index) == TrainerRole.Partner)
            {
                partner++;
            }
            else if (roles.IsAlwaysMultiBattle(t.Index))
            {
                multi++;
            }
            else if (t.Team.Count < 2)
            {
                single++;
            }
            else
            {
                eligible.Add(t);
            }
        }

        if (eligible.Count == 0)
        {
            ctx.Log.Line("Aucun dresseur à convertir.");
            return;
        }

        if (DoubleBattles.PrepareCode(ctx.Project, originalDoubles) is { } error)
        {
            ctx.Log.Warn($"Combats en duo non pris en charge pour cette ROM ({error}) : combats inchangés.");
            return;
        }

        foreach (Trainer t in eligible)
        {
            t.BattleType = BattleType.Double;
            if (ctx.Game.Generation == 5)
            {
                t.AiFlags |= DoubleBattles.Gen5DoubleAiFlag;
            }
        }

        ctx.Project.SaveTrainers(eligible);
        if (ctx.Game.Generation == 4)
        {
            // Gen 4: flag 3 ("lone trainer in a double battle"); 2 stays reserved for the original pairs.
            Narc data = ctx.Project.GetNarc(GameFile.TrainerData);
            foreach (Trainer t in eligible)
            {
                if (data[t.Index].Length >= 20)
                {
                    data[t.Index][16] = DoubleBattles.Gen4ConvertedFlag;
                    data[t.Index][17] = data[t.Index][18] = data[t.Index][19] = 0;
                }
            }

            ctx.Project.MarkDirty(GameFile.TrainerData);
        }

        foreach (Trainer t in eligible)
        {
            ctx.Log.Line($"{TrainerExtraSteps.Label(ctx, t, names, classes)} ({t.Team.Count} Pokémon)");
        }

        ctx.Log.Line($"{eligible.Count} dresseur(s) en duo ; déjà en duo ou plus : {originalDoubles.Count(i => i > 0)} ; "
            + $"un seul Pokémon : {single} ; combats à plusieurs dresseurs scriptés : {multi} ; partenaires : {partner}.");
    }
}

/// <summary>
/// Trainer and class names shuffled among themselves (all come from the ROM: length and alphabet are suitable).
/// The same name becomes the same other name everywhere (consistent rematches). The names of pairs ("Léa &amp; Lou")
/// are only swapped among themselves. Important characters keep their name unless the setting says otherwise.
/// </summary>
public sealed class TrainerNamesStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Noms des dresseurs";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.ShouldRandomizeTrainerNames || s.ShouldRandomizeTrainerClassNames;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        if (!TrainerExtraSteps.HasTrainerFiles(ctx))
        {
            return;
        }

        RandomizerSettings s = ctx.Settings;
        var roles = TrainerRoles.Analyse(ctx.Project);
        List<Trainer> trainers = ctx.Project.LoadTrainers();
        bool Kept(int trainer)
        {
            return roles.RoleOf(trainer) switch
            {
                TrainerRole.Partner => true,
                TrainerRole.Important => !s.ShouldIncludeImportantTrainerNames,
                _ => false,
            };
        }

        if (s.ShouldRandomizeTrainerNames)
        {
            TextBank bank = ctx.Project.TrainerNames();
            int n = Math.Min(bank.Count, trainers.Count);
            string Name(int i)
            {
                return bank.Lines[i].Trim();
            }

            var keep = Enumerable.Range(1, Math.Max(0, n - 1)).Where(Kept).Select(Name).ToHashSet(StringComparer.Ordinal);
            var candidates = Enumerable.Range(1, Math.Max(0, n - 1)).Where(i => !Kept(i)).Select(Name)
                .Where(x => x.Length > 0 && !keep.Contains(x)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (List<string> group in new[] { candidates.Where(x => x.Contains('&')).ToList(), candidates.Where(x => !x.Contains('&')).ToList() })
            {
                List<string> shuffled = Shuffle(ctx, group);
                for (int i = 0; i < group.Count; i++)
                {
                    map[group[i]] = shuffled[i];
                }
            }

            int lines = 0;
            for (int i = 1; i < n; i++)
            {
                if (!Kept(i) && map.TryGetValue(Name(i), out string? renamed) && renamed != bank.Lines[i])
                {
                    bank.Lines[i] = renamed;
                    lines++;
                }
            }

            ctx.Project.MarkTrainerNamesDirty();
            ctx.Log.Line($"Noms des dresseurs : {map.Count} noms mélangés ({lines} dresseurs renommés), {keep.Count} gardés.");
            foreach ((string from, string to) in map.Where(kv => kv.Key != kv.Value))
            {
                ctx.Log.Line($"  {from} → {to}");
            }
        }

        if (s.ShouldRandomizeTrainerClassNames)
        {
            int bankIndex = ctx.Project.TextBanks.TrainerClasses;
            TextBank bank = ctx.Project.GetText(bankIndex);
            // Classes used by trainers; never the player's (0 and 1).
            var used = trainers.Where(t => t.Index > 0 && t.Team.Count > 0).GroupBy(t => (int)t.Class)
                .Where(g => g.Key > 1 && g.Key < bank.Count).ToDictionary(g => g.Key, g => g.Select(t => t.Index).ToList());
            bool KeptClass(int cls)
            {
                return roles.IsPartnerClass(cls) || used[cls].Any(Kept)
                    || (!s.ShouldIncludeImportantTrainerNames && roles.IsImportantClass(cls));
            }

            var keptClasses = used.Keys.Where(KeptClass).ToHashSet();
            var keepNames = keptClasses.Select(c => bank.Lines[c]).ToHashSet(StringComparer.Ordinal);
            var changing = used.Keys.Where(c => !keptClasses.Contains(c) && !keepNames.Contains(bank.Lines[c])).Order().ToList();
            var distinct = changing.Select(c => bank.Lines[c]).Where(x => x.Trim().Length > 0)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            List<string> shuffled = Shuffle(ctx, distinct);
            var map = distinct.Select((x, i) => (x, shuffled[i])).ToDictionary(p => p.x, p => p.Item2, StringComparer.Ordinal);
            foreach (int c in changing)
            {
                if (map.TryGetValue(bank.Lines[c], out string? renamed))
                {
                    bank.Lines[c] = renamed;
                }
            }

            ctx.Project.MarkTextDirty(bankIndex);
            ctx.Log.Line($"Classes de dresseurs : {distinct.Count} noms mélangés entre {changing.Count} classes, {keptClasses.Count} gardées.");
            foreach ((string from, string to) in map.Where(kv => kv.Key != kv.Value))
            {
                ctx.Log.Line($"  {from} → {to}");
            }
        }
    }

    /// <summary>Fisher-Yates shuffle with the randomizer's generator (reproducible).</summary>
    private static List<string> Shuffle(RandomizerContext ctx, List<string> items)
    {
        var list = items.ToList();
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = ctx.Rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }
}
