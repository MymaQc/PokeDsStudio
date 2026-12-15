using System.Text;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Moves;
using PokeDsStudio.Core.Pokemon;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>Readable log of everything the randomizer changed.</summary>
public sealed class RandomizerLog
{
    private readonly StringBuilder _sb = new();

    /// <summary>Warnings recorded in the log.</summary>
    public List<string> Warnings { get; } = [];

    /// <summary>Starts a new titled section in the log.</summary>
    public void Section(string title)
    {
        _sb.AppendLine().AppendLine($"## {title}").AppendLine();
    }

    /// <summary>Adds a line of text to the log.</summary>
    public void Line(string text)
    {
        _sb.AppendLine(text);
    }

    /// <summary>Adds a line to the log and records it as a warning.</summary>
    public void Warn(string text)
    {
        Warnings.Add(text);
        _sb.AppendLine($"> ⚠ {text}");
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return _sb.ToString();
    }
}

/// <summary>A randomizer step (traits, trainers, encounters…), applied in a fixed order.</summary>
public interface IRandomizerStep
{
    /// <summary>Name of the step.</summary>
    string Name { get; }

    /// <summary>Returns true if the step is enabled by the given settings.</summary>
    bool IsEnabled(RandomizerSettings settings);

    /// <summary>Applies the step to the ROM held by the context.</summary>
    void Apply(RandomizerContext context);
}

/// <summary>Data shared between the steps: ROM, random generator, log and caches.</summary>
public sealed class RandomizerContext
{
    private List<PokemonPersonal>? _personal;

    /// <summary>ROM project being randomized.</summary>
    public RomProject Project { get; }

    /// <summary>Settings of the current run.</summary>
    public RandomizerSettings Settings { get; }

    /// <summary>Random generator shared by the steps, seeded from the settings.</summary>
    public Random Rng { get; }

    /// <summary>Log of the changes made.</summary>
    public RandomizerLog Log { get; } = new();

    /// <summary>Creates a context whose random generator is seeded from the settings seed.</summary>
    public RandomizerContext(RomProject project, RandomizerSettings settings)
    {
        Project = project;
        Settings = settings;
        Rng = new Random(unchecked((int)(settings.Seed ^ (settings.Seed >> 32))));
    }

    /// <summary>Information about the detected game.</summary>
    public GameInfo Game
    {
        get
        {
            return Project.Game;
        }
    }

    /// <summary>Number of species of the game.</summary>
    public int SpeciesCount
    {
        get
        {
            return GameFiles.SpeciesCount(Game);
        }
    }

    /// <summary>All species numbers, from 1 to the species count.</summary>
    public IEnumerable<int> AllSpecies
    {
        get
        {
            return Enumerable.Range(1, SpeciesCount);
        }
    }

    /// <summary>Returns the name of the species, or a number placeholder if unknown.</summary>
    public string SpeciesName(int species)
    {
        return Project.PokemonNames.ElementAtOrDefault(species) ?? $"#{species}";
    }

    /// <summary>Personal records (loaded once; saved at the end of randomization).</summary>
    public List<PokemonPersonal> Personal
    {
        get
        {
            return _personal ??= Project.LoadPersonal();
        }
    }

    /// <summary>True if the personal data was modified and must be saved.</summary>
    public bool IsPersonalModified { get; set; }

    /// <summary>Original types (before randomization), for the trainer themes.</summary>
    public IReadOnlyList<(int Type1, int Type2)> OriginalTypes { get; private set; } = [];

    internal void CaptureOriginals()
    {
        OriginalTypes = Personal.Select(p => ((int)p.Type1, (int)p.Type2)).ToList();
    }

    /// <summary>
    /// Evolution links (pre-evolution → evolution). Provided by the evolutions module;
    /// empty until it is wired in (the "follow evolutions" options then have no effect).
    /// </summary>
    public IReadOnlyList<(int From, int To)> EvolutionLinks { get; set; } = [];

    /// <summary>Valid types (Gen 4 has a "???" type at position 9, never used).</summary>
    public IReadOnlyList<int> ValidTypes
    {
        get
        {
            return Game.Generation == 4
                ? [0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 12, 13, 14, 15, 16, 17]
                : Enumerable.Range(0, 17).ToList();
        }
    }

    /// <summary>Returns the name of the type, or a number placeholder if unknown.</summary>
    public string TypeName(int type)
    {
        return Project.TypeNames.ElementAtOrDefault(type) ?? $"type {type}";
    }

    /// <summary>
    /// Processing order in which each pre-evolution comes before its evolutions, and the "root"
    /// (pre-evolution) of each species, to propagate a choice along a family.
    /// </summary>
    public (List<int> Order, Dictionary<int, int> Parent) EvolutionOrder()
    {
        var parent = new Dictionary<int, int>();
        foreach ((int from, int to) in EvolutionLinks)
        {
            if (from != to && to >= 1 && to <= SpeciesCount && from >= 1 && from <= SpeciesCount)
            {
                parent.TryAdd(to, from);
            }
        }

        var order = new List<int>();
        var visited = new HashSet<int>();
        void Visit(int s, int depth)
        {
            if (visited.Contains(s) || depth > 10)
            {
                return;
            }

            if (parent.TryGetValue(s, out int p))
            {
                Visit(p, depth + 1);
            }

            if (visited.Add(s))
            {
                order.Add(s);
            }
        }

        foreach (int s in AllSpecies)
        {
            Visit(s, 0);
        }

        return (order, parent);
    }

    /// <summary>
    /// Move types (index = move no.), for the "same type" options.
    /// Provided by the moves module; null until it is wired in.
    /// </summary>
    public IReadOnlyList<int>? MoveTypes { get; set; }

    /// <summary>Move power (0 = status move). Null if unknown.</summary>
    public IReadOnlyList<int>? MovePowers { get; set; }

    /// <summary>Move taught by each TM/HM, in the order of the compatibility bits.</summary>
    public IReadOnlyList<int>? MachineMoves { get; set; }

    /// <summary>Number of playable moves (Gen 4: 467, Gen 5: 559).</summary>
    public int MoveCount
    {
        get
        {
            return Math.Min(Project.MoveNames.Count - 1, Game.Generation == 4 ? 467 : 559);
        }
    }

    private static readonly HashSet<int> s_legendaries =
    [
        144, 145, 146, 150, 151, 243, 244, 245, 249, 250, 251,
        377, 378, 379, 380, 381, 382, 383, 384, 385, 386,
        480, 481, 482, 483, 484, 485, 486, 487, 488, 489, 490, 491, 492, 493,
        494, 638, 639, 640, 641, 642, 643, 644, 645, 646, 647, 648, 649,
    ];

    /// <summary>Returns true if the species is considered a legendary Pokémon.</summary>
    public static bool IsLegendary(int species)
    {
        return s_legendaries.Contains(species);
    }

    /// <summary>Returns the base stat total of the species.</summary>
    public int Bst(int species)
    {
        return Personal[species].BaseStats.Sum(b => b);
    }

    /// <summary>
    /// Picks a species from <paramref name="pool"/> with power close to <paramref name="reference"/>
    /// (the range widens as long as there are fewer than 5 candidates).
    /// </summary>
    public int PickSimilar(int reference, IReadOnlyList<int> pool, bool isSimilar, Func<int, bool>? extraFilter = null)
    {
        IReadOnlyList<int> filtered = extraFilter is null ? pool : pool.Where(extraFilter).ToList();
        if (filtered.Count == 0)
        {
            filtered = pool;
        }

        if (!isSimilar || reference < 1 || reference > SpeciesCount)
        {
            return Pick(filtered);
        }

        int bst = Bst(reference);
        for (double margin = 0.15; margin < 3; margin += 0.1)
        {
            var close = filtered.Where(s => Math.Abs(Bst(s) - bst) <= bst * margin).ToList();
            if (close.Count >= 5)
            {
                return Pick(close);
            }
        }

        return Pick(filtered);
    }

    /// <summary>Returns a random element of the list.</summary>
    public T Pick<T>(IReadOnlyList<T> items)
    {
        return items[Rng.Next(items.Count)];
    }

    /// <summary>Original generation of a species (National Pokédex number).</summary>
    public static int GenerationOf(int species)
    {
        return species switch
        {
            <= 151 => 1,
            <= 251 => 2,
            <= 386 => 3,
            <= 493 => 4,
            _ => 5,
        };
    }

    /// <summary>True if species are restricted by allowed generations or by a monotype.</summary>
    public bool HasSpeciesRestriction
    {
        get
        {
            return Settings.AllowedGenerations.Length > 0 || Monotype >= 0;
        }
    }

    private int? _monotype;

    /// <summary>
    /// Imposed type, or -1. A "random" type is drawn with a separate generator (derived from the seed),
    /// so as not to shift the draws of the steps.
    /// </summary>
    public int Monotype
    {
        get
        {
            return _monotype ??= Settings.MonotypeType == RandomizerSettings.RandomMonotype
                ? ValidTypes[new Random(unchecked((int)Settings.Seed * 31 + 7)).Next(ValidTypes.Count)]
                : Settings.MonotypeType;
        }
    }

    /// <summary>The species respects the restrictions (generations, monotype) of the settings.</summary>
    public bool IsAllowed(int species)
    {
        return (Settings.AllowedGenerations.Length == 0 || Settings.AllowedGenerations.Contains(GenerationOf(species)))
            && (Monotype < 0 || species >= Personal.Count
                || Personal[species].Type1 == Monotype || Personal[species].Type2 == Monotype);
    }

    private readonly HashSet<string> _restrictionWarnings = [];

    /// <summary>
    /// Applies the species restrictions to <paramref name="pool"/>. If nothing is left (for example
    /// "Gen 2 legendaries of Grass type"), the original list is kept and the log reports it.
    /// Without restrictions, the list is returned as is (existing seeds give the same result).
    /// </summary>
    public List<int> Restrict(List<int> pool, string what)
    {
        if (!HasSpeciesRestriction)
        {
            return pool;
        }

        var allowed = pool.Where(IsAllowed).ToList();
        if (allowed.Count > 0)
        {
            return allowed;
        }

        if (_restrictionWarnings.Add(what))
        {
            Log.Warn($"Aucune espèce autorisée pour : {what} — restriction ignorée ici.");
        }

        return pool;
    }

    /// <summary>Returns true with the given percent probability, from 0 to 100.</summary>
    public bool Chance(int percent)
    {
        return Rng.Next(100) < percent;
    }
}

/// <summary>Result of a randomizer run: its log and the settings used.</summary>
public sealed record RandomizerResult(RandomizerLog Log, RandomizerSettings Settings);

/// <summary>
/// Orchestrator: applies the enabled steps in a fixed order (the order matters for
/// reproducibility: each step consumes the same random generator).
/// </summary>
public sealed class Randomizer
{
    private readonly List<IRandomizerStep> _steps;

    /// <summary>Creates the randomizer with its fixed list of steps, plus optional extra steps.</summary>
    public Randomizer(IEnumerable<IRandomizerStep>? extraSteps = null)
    {
        _steps =
        [
            // First but without drawing from the shared generator: existing seeds give the same result.
            new ModernBaseStatsStep(),
            new MoveDataStep(),
            new ImpossibleEvolutionsStep(),
            new EvolutionsStep(),
            // "Everyone evolves" (ProgressionSteps.cs): only draws randomly if the option is checked.
            new EveryoneEvolvesStep(),
            new BaseStatsStep(),
            new TypesStep(),
            new AbilitiesStep(),
            new TmMovesStep(),
            new TmCompatibilityStep(),
            new CatchRateStep(),
            new MovesetsStep(),
            new StartersStep(),
            new TrainersStep(),
            new WildPokemonStep(),
            .. ItemSteps.Create(s => new ItemRandomizerSettings
            {
                FieldItems = s.FieldItems,
                ShouldKeepFieldItemTms = s.ShouldKeepFieldItemTms,
                ShopItems = s.ShopItems,
                ShouldRandomizeWildHeldItems = s.ShouldRandomizeWildHeldItems,
                ShouldRandomizeTrainerHeldItems = s.ShouldRandomizeTrainerHeldItems,
            }),
            // Added after the existing steps: seeds that were already shared give the same result.
            new StaticPokemonStep(),
            new RivalStartersStep(),
            .. TradeTutorSteps.All(s => new TradeTutorOptions
            {
                InGameTrades = s.InGameTrades,
                ShouldRandomizeTradeNicknames = s.ShouldRandomizeTradeNicknames,
                ShouldRandomizeTradeOtNames = s.ShouldRandomizeTradeOtNames,
                ShouldRandomizeTradeIvs = s.ShouldRandomizeTradeIvs,
                ShouldRandomizeTradeItems = s.ShouldRandomizeTradeItems,
                TutorMoves = s.TutorMoves,
                ShouldKeepTutorFieldMoves = s.ShouldKeepTutorFieldMoves,
                TutorCompatibility = s.TutorCompatibility,
                TutorCompatibilityPercent = s.TutorCompatibilityPercent,
            }),
            new ShinyRateStep(),
            new ExperienceRateStep(),
            new CodeTweaksStep(),
            new PickupItemsStep(),
            // Evolutions and moves (EvolutionMoveSteps.cs): no random draw, the evolution links do not change.
            new TimeBasedEvolutionsStep(),
            new EasierEvolutionsStep(),
            // Extra trainer options (disabled by default: no additional random draw).
            // Before "Metronome everywhere", so that added or evolved Pokémon also get Metronome.
            // Difficulty curve (ProgressionSteps.cs): no draw; before the options that depend on levels.
            new DifficultyCurveStep(),
            .. TrainerExtraSteps.All(),
            new MetronomeTrainersStep(),
            new TrainerAiStep(),
            new HiddenGrottoesStep(),
            // Area music (MusicSteps.cs): own generator, no effect on the previous steps.
            new MapMusicStep(),
            new FacilityPokemonStep(),
            // Level caps (LevelCapsStep.cs): no draw, after the trainers (default caps).
            new LevelCapsStep(),
            // Held items added to wild Pokémon (ProgressionSteps.cs): last, new draws.
            new WildHeldItemsAddStep(),
            new StartingItemsStep(),
            // Battle music (MusicSteps.cs): own generator.
            new BattleMusicStep(),
            // Headbutt, Safari Zone, Game Corner… (SpecialPlacesStep.cs): last, new draws.
            new SpecialPlacesStep(),
            // Held items added to trainers (TrainerExtraSteps.cs): own generator.
            new TrainerHeldItemsAddStep(),
        ];
        if (extraSteps is not null)
        {
            _steps.AddRange(extraSteps);
        }
    }

    /// <summary>Steps in the order they are applied.</summary>
    public IReadOnlyList<IRandomizerStep> Steps
    {
        get
        {
            return _steps;
        }
    }

    /// <summary>Hook to plug in data from other modules (evolutions…) before the steps.</summary>
    public Action<RandomizerContext>? Prepare { get; set; }

    /// <summary>Applies the enabled steps to the project and returns the log and settings.</summary>
    public RandomizerResult Run(RomProject project, RandomizerSettings settings)
    {
        var ctx = new RandomizerContext(project, settings);
        ctx.Log.Line($"# Journal PokeDsStudio — {project.Game}");
        ctx.Log.Line();
        ctx.Log.Line($"Graine : {settings.Seed}");
        ctx.Log.Line($"Code de partage : `{settings.ToShareCode()}`");
        if (project.Has(GameFile.Evolutions))
        {
            ctx.EvolutionLinks = project.LoadEvolutions()
                .Where(e => e.Index >= 1 && e.Index <= ctx.SpeciesCount)
                .SelectMany(e => e.Evolutions.Where(v => v.MethodCode != 0 && v.Target > 0).Select(v => (e.Index, v.Target)))
                .ToList();
        }

        if (project.Has(GameFile.Moves))
        {
            List<MoveData> moves = project.LoadMoves();
            ctx.MoveTypes = moves.Select(m => (int)m.Type).ToList();
            // Power 0 = status; fixed-damage moves (Seismic Toss…) have a power of 1.
            ctx.MovePowers = moves.Select(m => m.Category == MoveCategory.Status ? 0 : (int)m.Power).ToList();
        }

        try
        {
            ctx.MachineMoves = project.LoadMachines()?.Moves.Select(m => (int)m).ToList();
        }
        catch (Exception ex)
        {
            ctx.Log.Warn($"Table des CT/CS introuvable : {ex.Message}");
        }

        ctx.CaptureOriginals();
        Prepare?.Invoke(ctx);
        if (settings.AllowedGenerations.Length > 0)
        {
            ctx.Log.Line($"Espèces limitées aux générations : {string.Join(", ", settings.AllowedGenerations.Order())}.");
        }

        if (ctx.Monotype >= 0)
        {
            ctx.Log.Line($"Monotype : uniquement des Pokémon de type {ctx.TypeName(ctx.Monotype)}.");
        }

        foreach (IRandomizerStep step in _steps.Where(s => s.IsEnabled(settings)))
        {
            ctx.Log.Section(step.Name);
            step.Apply(ctx);
        }

        if (ctx.IsPersonalModified)
        {
            project.SavePersonal(ctx.Personal);
        }

        return new RandomizerResult(ctx.Log, settings);
    }
}

internal static class LogExtensions
{
    public static void Line(this RandomizerLog log)
    {
        log.Line("");
    }
}
