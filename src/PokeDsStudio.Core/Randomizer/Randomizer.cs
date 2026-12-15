using System.Text;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Moves;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>Readable log of everything the randomizer changed.</summary>
public sealed class RandomizerLog
{
    private readonly StringBuilder _sb = new();
    public List<string> Warnings { get; } = [];

    public void Section(string title) => _sb.AppendLine().AppendLine($"## {title}").AppendLine();
    public void Line(string text) => _sb.AppendLine(text);
    public void Warn(string text)
    {
        Warnings.Add(text);
        _sb.AppendLine($"> ⚠ {text}");
    }

    public override string ToString() => _sb.ToString();
}

/// <summary>A randomizer step (traits, trainers, encounters…), applied in a fixed order.</summary>
public interface IRandomizerStep
{
    string Name { get; }
    bool IsEnabled(RandomizerSettings settings);
    void Apply(RandomizerContext context);
}

/// <summary>Data shared between the steps: ROM, random generator, log and caches.</summary>
public sealed class RandomizerContext
{
    private List<PokemonPersonal>? _personal;

    public RomProject Project { get; }
    public RandomizerSettings Settings { get; }
    public Random Rng { get; }
    public RandomizerLog Log { get; } = new();

    public RandomizerContext(RomProject project, RandomizerSettings settings)
    {
        Project = project;
        Settings = settings;
        Rng = new Random(unchecked((int)(settings.Seed ^ (settings.Seed >> 32))));
    }

    public GameInfo Game => Project.Game;
    public int SpeciesCount => GameFiles.SpeciesCount(Game);
    public IEnumerable<int> AllSpecies => Enumerable.Range(1, SpeciesCount);
    public string SpeciesName(int species) => Project.PokemonNames.ElementAtOrDefault(species) ?? $"#{species}";

    /// <summary>Personal records (loaded once; saved at the end of randomization).</summary>
    public List<PokemonPersonal> Personal => _personal ??= Project.LoadPersonal();
    public bool PersonalModified { get; set; }

    /// <summary>Original types (before randomization), for the trainer themes.</summary>
    public IReadOnlyList<(int Type1, int Type2)> OriginalTypes { get; private set; } = [];

    internal void CaptureOriginals() =>
        OriginalTypes = Personal.Select(p => ((int)p.Type1, (int)p.Type2)).ToList();

    /// <summary>
    /// Evolution links (pre-evolution → evolution). Provided by the evolutions module;
    /// empty until it is wired in (the "follow evolutions" options then have no effect).
    /// </summary>
    public IReadOnlyList<(int From, int To)> EvolutionLinks { get; set; } = [];

    /// <summary>Valid types (Gen 4 has a "???" type at position 9, never used).</summary>
    public IReadOnlyList<int> ValidTypes => Game.Generation == 4
        ? [0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 12, 13, 14, 15, 16, 17]
        : Enumerable.Range(0, 17).ToList();

    public string TypeName(int type) => Project.TypeNames.ElementAtOrDefault(type) ?? $"type {type}";

    /// <summary>
    /// Processing order in which each pre-evolution comes before its evolutions, and the "root"
    /// (pre-evolution) of each species, to propagate a choice along a family.
    /// </summary>
    public (List<int> Order, Dictionary<int, int> Parent) EvolutionOrder()
    {
        var parent = new Dictionary<int, int>();
        foreach (var (from, to) in EvolutionLinks)
            if (from != to && to >= 1 && to <= SpeciesCount && from >= 1 && from <= SpeciesCount)
                parent.TryAdd(to, from);

        var order = new List<int>();
        var visited = new HashSet<int>();
        void Visit(int s, int depth)
        {
            if (visited.Contains(s) || depth > 10)
                return;
            if (parent.TryGetValue(s, out int p))
                Visit(p, depth + 1);
            if (visited.Add(s))
                order.Add(s);
        }
        foreach (var s in AllSpecies)
            Visit(s, 0);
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
    public int MoveCount => Math.Min(Project.MoveNames.Count - 1, Game.Generation == 4 ? 467 : 559);

    private static readonly HashSet<int> Legendaries =
    [
        144, 145, 146, 150, 151, 243, 244, 245, 249, 250, 251,
        377, 378, 379, 380, 381, 382, 383, 384, 385, 386,
        480, 481, 482, 483, 484, 485, 486, 487, 488, 489, 490, 491, 492, 493,
        494, 638, 639, 640, 641, 642, 643, 644, 645, 646, 647, 648, 649,
    ];

    public static bool IsLegendary(int species) => Legendaries.Contains(species);

    public int Bst(int species) => Personal[species].BaseStats.Sum(b => b);

    /// <summary>
    /// Picks a species from <paramref name="pool"/> with power close to <paramref name="reference"/>
    /// (the range widens as long as there are fewer than 5 candidates).
    /// </summary>
    public int PickSimilar(int reference, IReadOnlyList<int> pool, bool similar, Func<int, bool>? extraFilter = null)
    {
        var filtered = extraFilter is null ? pool : pool.Where(extraFilter).ToList();
        if (filtered.Count == 0)
            filtered = pool;
        if (!similar || reference < 1 || reference > SpeciesCount)
            return Pick(filtered);
        int bst = Bst(reference);
        for (double margin = 0.15; margin < 3; margin += 0.1)
        {
            var close = filtered.Where(s => Math.Abs(Bst(s) - bst) <= bst * margin).ToList();
            if (close.Count >= 5)
                return Pick(close);
        }
        return Pick(filtered);
    }

    public T Pick<T>(IReadOnlyList<T> items) => items[Rng.Next(items.Count)];

    /// <summary>Original generation of a species (National Pokédex number).</summary>
    public static int GenerationOf(int species) => species switch
    {
        <= 151 => 1,
        <= 251 => 2,
        <= 386 => 3,
        <= 493 => 4,
        _ => 5,
    };

    public bool HasSpeciesRestriction => Settings.AllowedGenerations.Length > 0 || Monotype >= 0;

    private int? _monotype;

    /// <summary>
    /// Imposed type, or -1. A "random" type is drawn with a separate generator (derived from the seed),
    /// so as not to shift the draws of the steps.
    /// </summary>
    public int Monotype => _monotype ??= Settings.MonotypeType == RandomizerSettings.RandomMonotype
        ? ValidTypes[new Random(unchecked((int)Settings.Seed * 31 + 7)).Next(ValidTypes.Count)]
        : Settings.MonotypeType;

    /// <summary>The species respects the restrictions (generations, monotype) of the settings.</summary>
    public bool IsAllowed(int species) =>
        (Settings.AllowedGenerations.Length == 0 || Settings.AllowedGenerations.Contains(GenerationOf(species)))
        && (Monotype < 0 || species >= Personal.Count
            || Personal[species].Type1 == Monotype || Personal[species].Type2 == Monotype);

    private readonly HashSet<string> _restrictionWarnings = [];

    /// <summary>
    /// Applies the species restrictions to <paramref name="pool"/>. If nothing is left (for example
    /// "Gen 2 legendaries of Grass type"), the original list is kept and the log reports it.
    /// Without restrictions, the list is returned as is (existing seeds give the same result).
    /// </summary>
    public List<int> Restrict(List<int> pool, string what)
    {
        if (!HasSpeciesRestriction)
            return pool;
        var allowed = pool.Where(IsAllowed).ToList();
        if (allowed.Count > 0)
            return allowed;
        if (_restrictionWarnings.Add(what))
            Log.Warn($"Aucune espèce autorisée pour : {what} — restriction ignorée ici.");
        return pool;
    }

    public bool Chance(int percent) => Rng.Next(100) < percent;
}

public sealed record RandomizerResult(RandomizerLog Log, RandomizerSettings Settings);

/// <summary>
/// Orchestrator: applies the enabled steps in a fixed order (the order matters for
/// reproducibility: each step consumes the same random generator).
/// </summary>
public sealed class Randomizer
{
    private readonly List<IRandomizerStep> _steps;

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
                FieldItemsKeepTms = s.FieldItemsKeepTms,
                ShopItems = s.ShopItems,
                RandomizeWildHeldItems = s.RandomizeWildHeldItems,
                RandomizeTrainerHeldItems = s.RandomizeTrainerHeldItems,
            }),
            // Added after the existing steps: seeds that were already shared give the same result.
            new StaticPokemonStep(),
            new RivalStartersStep(),
            .. TradeTutorSteps.All(s => new TradeTutorOptions
            {
                InGameTrades = s.InGameTrades,
                TradesRandomNicknames = s.TradesRandomNicknames,
                TradesRandomOtNames = s.TradesRandomOtNames,
                TradesRandomIvs = s.TradesRandomIvs,
                TradesRandomItems = s.TradesRandomItems,
                TutorMoves = s.TutorMoves,
                TutorKeepFieldMoves = s.TutorKeepFieldMoves,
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
            _steps.AddRange(extraSteps);
    }

    public IReadOnlyList<IRandomizerStep> Steps => _steps;

    /// <summary>Hook to plug in data from other modules (evolutions…) before the steps.</summary>
    public Action<RandomizerContext>? Prepare { get; set; }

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
            var moves = project.LoadMoves();
            ctx.MoveTypes = moves.Select(m => (int)m.Type).ToList();
            // Power 0 = status; fixed-damage moves (Seismic Toss…) have a power of 1.
            ctx.MovePowers = moves.Select(m => m.Category == MoveCategory.Status ? 0 : (int)m.Power).ToList();
        }
        try { ctx.MachineMoves = project.LoadMachines()?.Moves.Select(m => (int)m).ToList(); }
        catch (Exception ex) { ctx.Log.Warn($"Table des CT/CS introuvable : {ex.Message}"); }
        ctx.CaptureOriginals();
        Prepare?.Invoke(ctx);
        if (settings.AllowedGenerations.Length > 0)
            ctx.Log.Line($"Espèces limitées aux générations : {string.Join(", ", settings.AllowedGenerations.Order())}.");
        if (ctx.Monotype >= 0)
            ctx.Log.Line($"Monotype : uniquement des Pokémon de type {ctx.TypeName(ctx.Monotype)}.");

        foreach (var step in _steps.Where(s => s.IsEnabled(settings)))
        {
            ctx.Log.Section(step.Name);
            step.Apply(ctx);
        }

        if (ctx.PersonalModified)
            project.SavePersonal(ctx.Personal);
        return new RandomizerResult(ctx.Log, settings);
    }
}

internal static class LogExtensions
{
    public static void Line(this RandomizerLog log) => log.Line("");
}
