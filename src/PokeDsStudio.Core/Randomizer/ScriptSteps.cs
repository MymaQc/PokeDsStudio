using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Statics;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>Randomization mode for static Pokémon (scripted battles, gifts, Eggs).</summary>
public enum StaticPokemonMode
{
    /// <summary>Static Pokémon are left as they are.</summary>
    Unchanged,
    /// <summary>Legendary ↔ legendary, the others ↔ non-legendaries of similar power.</summary>
    LegendaryForLegendary,
    /// <summary>Similar power (total base stats), legendaries included.</summary>
    SimilarStrength,
    /// <summary>Completely random.</summary>
    Random,
}

/// <summary>Static Pokémon options (to be integrated into RandomizerSettings).</summary>
public sealed record StaticPokemonOptions(StaticPokemonMode Mode = StaticPokemonMode.Unchanged, int LevelPercent = 100)
{
    /// <summary>True if static Pokémon are randomized or their level percentage is not 100.</summary>
    public bool IsEnabled
    {
        get
        {
            return Mode != StaticPokemonMode.Unchanged || LevelPercent != 100;
        }
    }
}

/// <summary>
/// Static Pokémon: legendaries, Snorlax, gifts (Eevee, fossils…) and Eggs, found in the scripts.
/// Runs after the other steps (stats already randomized: the power used is the current one).
/// </summary>
public sealed class StaticPokemonStep : IRandomizerStep
{
    private readonly Func<RandomizerSettings, StaticPokemonOptions> _options;

    /// <summary>Reads the mode and the level percentage from <see cref="RandomizerSettings"/>.</summary>
    public StaticPokemonStep()
    {
        _options = s => new StaticPokemonOptions(s.StaticPokemon, s.StaticLevelPercent);
    }

    /// <summary>Fixed settings (tests, additional steps).</summary>
    public StaticPokemonStep(StaticPokemonOptions options)
    {
        _options = _ => options;
    }

    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Pokémon fixes";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return _options(s).IsEnabled;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        StaticPokemonOptions options = _options(ctx.Settings);
        if (!StaticEncounterData.IsSupported(ctx.Project))
        {
            ctx.Log.Warn("Scripts introuvables : Pokémon fixes inchangés.");
            return;
        }

        List<StaticEncounter> statics = ctx.Project.LoadStaticEncounters();
        if (statics.Count == 0)
        {
            ctx.Log.Warn("Aucun Pokémon fixe reconnu dans ce jeu : étape ignorée.");
            return;
        }

        List<int> legendaries = ctx.Restrict(ctx.AllSpecies.Where(RandomizerContext.IsLegendary).ToList(), "Pokémon fixes légendaires");
        List<int> normals = ctx.Restrict(ctx.AllSpecies.Where(x => !RandomizerContext.IsLegendary(x)).ToList(), "Pokémon fixes");
        List<int> all = ctx.Restrict(ctx.AllSpecies.ToList(), "Pokémon fixes");

        // Roamers: all species different. Mystery Egg: numbers 1 to 255.
        var roaming = new HashSet<int>();
        List<int> For(StaticEncounter e, List<int> pool)
        {
            if (e.MaxSpecies > ctx.SpeciesCount && e.Kind != StaticKind.Roaming)
            {
                return pool;
            }

            var left = pool.Where(x => x <= e.MaxSpecies && !(e.Kind == StaticKind.Roaming && roaming.Contains(x))).ToList();
            return left.Count > 0 ? left : ctx.AllSpecies.Where(x => x <= e.MaxSpecies && !roaming.Contains(x)).ToList();
        }

        foreach (StaticEncounter e in statics)
        {
            int before = e.Species;
            if (options.Mode != StaticPokemonMode.Unchanged && e.Species >= 1 && e.Species <= ctx.SpeciesCount)
            {
                e.Species = options.Mode switch
                {
                    StaticPokemonMode.LegendaryForLegendary => RandomizerContext.IsLegendary(e.Species)
                        ? ctx.Pick(For(e, legendaries))
                        : ctx.PickSimilar(e.Species, For(e, normals), isSimilar: true),
                    StaticPokemonMode.SimilarStrength => ctx.PickSimilar(e.Species, For(e, all), isSimilar: true),
                    _ => ctx.Pick(For(e, all)),
                };
                e.Form = 0;
                if (e.Kind == StaticKind.Roaming)
                {
                    roaming.Add(e.Species);
                }
            }

            if (options.LevelPercent != 100 && e.HasLevel && e.Level > 0)
            {
                e.Level = Math.Clamp((int)Math.Round(e.Level * options.LevelPercent / 100.0), 1, 100);
            }

            string where = e.Location.Length > 0 ? e.Location : $"script {e.ScriptFile}";
            ctx.Log.Line($"{e.Kind.Label(),-6} {where,-22} : {ctx.SpeciesName(before)} → {ctx.SpeciesName(e.Species)}"
                + (e.HasLevel ? $" N{e.Level}" : ""));
        }

        ctx.Project.SaveStaticEncounters(statics);
    }
}

/// <summary>
/// The rival keeps the line of the starter that goes to them: each Pokémon from an original starter line
/// (Piplup, Chikorita, Tepig… and their evolutions) on a rival becomes the same stage of the line of the
/// corresponding new starter. To be placed after the Starters and Trainers steps.
/// </summary>
public sealed class RivalStartersStep : IRandomizerStep
{
    private readonly bool? _isEnabled;

    /// <summary>Reads <see cref="RandomizerSettings.ShouldRivalCarryStarter"/>.</summary>
    public RivalStartersStep() { }

    /// <summary>Fixed setting (tests, additional steps).</summary>
    public RivalStartersStep(bool isEnabled)
    {
        _isEnabled = isEnabled;
    }

    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Starters des rivaux";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return _isEnabled ?? s.ShouldRivalCarryStarter;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        int[]? starters = Starters.Load(ctx.Project);
        if (starters is null)
        {
            ctx.Log.Warn("Starters introuvables : équipes des rivaux inchangées.");
            return;
        }

        IReadOnlyList<RivalGroup> groups = RivalBattles.Find(ctx.Project);
        if (groups.Count == 0)
        {
            ctx.Log.Warn("Aucun rival reconnu : étape ignorée.");
            return;
        }

        // With a species restriction (Gen 1 only, monotype), the line stops at the last allowed stage.
        List<int>[] lines = starters.Select(s => RivalBattles.LineFrom(s, ctx.EvolutionLinks))
            .Select(l => ctx.HasSpeciesRestriction && l.Count > 1
                ? l.Take(1).Concat(l.Skip(1).TakeWhile(ctx.IsAllowed)).ToList()
                : l)
            .ToArray();
        Dictionary<int, Learnset> learnsets = ctx.Project.Has(GameFile.Learnsets)
            ? ctx.Project.LoadLearnsets().ToDictionary(l => l.Index)
            : [];
        var trainers = ctx.Project.LoadTrainers().ToDictionary(t => t.Index);
        var changed = new HashSet<Trainer>();

        foreach (RivalGroup group in groups)
        {
            foreach (RivalSlot slot in group.Slots)
            {
                if (!trainers.TryGetValue(slot.Trainer, out Trainer? trainer) || slot.Slot >= trainer.Team.Count)
                {
                    continue;
                }

                List<int> line = lines[slot.StarterIndex];
                TrainerPokemon mon = trainer.Team[slot.Slot];
                int species = line[Math.Min(slot.Stage, line.Count - 1)];
                if (mon.Species == species)
                {
                    continue;
                }

                mon.Species = species;
                mon.Form = 0;
                if (trainer.HasMoves)
                {
                    List<int> known = learnsets.TryGetValue(species, out Learnset? ls)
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

                changed.Add(trainer);
            }

            ctx.Log.Line($"{group.Name} ({group.Trainers.Count} combats) : "
                + string.Join(" / ", lines.Select(l => string.Join(" → ", l.Select(ctx.SpeciesName)))));
        }

        if (changed.Count > 0)
        {
            ctx.Project.SaveTrainers(changed);
        }
    }
}
