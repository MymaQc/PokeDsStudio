using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Reports;
using PokeDsStudio.Nds.Patching;

namespace PokeDsStudio.App.ViewModels;

/// <summary>
/// Randomizer tab. Randomization always starts again from the original ROM (reloaded from
/// disk): rerunning with other settings therefore never stacks the effects.
/// </summary>
public partial class RandomizerViewModel : ObservableObject
{
    private RomProject _project;

    /// <summary>
    /// Randomizes the open project (provided by the main window: history point, rebuilding of the
    /// editors). Returns the log.
    /// </summary>
    public Func<RandomizerSettings, Task<RandomizerResult>>? ApplyToProject { get; set; }

    public static IReadOnlyList<string> PresetNames { get; } =
        ["Personnalisé", .. RandomizerPresets.All.Select(p => p.Name)];
    [ObservableProperty] private int _selectedPreset;
    [ObservableProperty] private bool _shouldCreateReport = true;

    public string PresetDescription
    {
        get
        {
            return SelectedPreset > 0
                ? RandomizerPresets.All[SelectedPreset - 1].Description + " Vous pouvez ensuite ajuster chaque option."
                : "Choisissez un préréglage comme point de départ, ou réglez chaque option vous-même.";
        }
    }

    partial void OnSelectedPresetChanged(int value)
    {
        OnPropertyChanged(nameof(PresetDescription));
        if (value <= 0)
        {
            return;
        }

        long seed = long.TryParse(Seed.Trim(), out long s) ? s : 0;
        Load(RandomizerPresets.Apply(RandomizerPresets.All[value - 1], seed));
        Message = $"Préréglage « {RandomizerPresets.All[value - 1].Name} » appliqué.";
    }

    /// <summary>Attaches the tab to a new project (after undo/redo), without losing the settings or the log.</summary>
    public void Attach(RomProject project)
    {
        _project = project;
    }

    /// <summary>Extra steps provided by the other modules (trainers, encounters…).</summary>
    public static Func<IEnumerable<IRandomizerStep>>? ExtraSteps { get; set; }

    /// <summary>Common preparation (evolution links, TM types…).</summary>
    public static Action<RandomizerContext>? Prepare { get; set; }

    public static IReadOnlyList<string> BaseStatsModes { get; } =
        ["Inchangées", "Mélangées (mêmes valeurs, ordre aléatoire)", "Aléatoires (total conservé)"];
    public static IReadOnlyList<string> TypesModes { get; } = ["Inchangés", "Aléatoires"];
    public static IReadOnlyList<string> AbilitiesModes { get; } = ["Inchangés", "Aléatoires"];
    public static IReadOnlyList<string> TmModes { get; } =
        ["Inchangée", "Aléatoire", "Aléatoire, favorise le type du Pokémon", "Tous compatibles"];

    public static IReadOnlyList<string> StartersModes { get; } =
        ["Inchangés", "Aléatoires", "Aléatoires, à 3 stades d'évolution", "Choisis ci-dessous"];
    public static IReadOnlyList<string> TmMovesModes { get; } = ["Inchangées", "Aléatoires (les CS ne changent pas)"];
    public static IReadOnlyList<string> EvolutionsModes { get; } =
        ["Inchangées", "Aléatoires", "Aléatoires, puissance comparable"];
    public static IReadOnlyList<string> MovesetsModes { get; } =
        ["Inchangées", "Aléatoires", "Aléatoires, favorise le type du Pokémon", "Métronome seul (dresseurs compris)"];
    public static IReadOnlyList<string> TrainerModes { get; } =
        ["Inchangés", "Aléatoires", "Aléatoires, équipes à thème de type (champions…)"];
    public static IReadOnlyList<string> WildModes { get; } =
        ["Inchangés", "Aléatoires", "1 pour 1 par zone", "1 pour 1 dans tout le jeu"];

    public static IReadOnlyList<string> FieldItemsModes { get; } =
        ["Inchangés", "Mélangés (mêmes objets, autres emplacements)", "Aléatoires"];
    public static IReadOnlyList<string> ShopItemsModes { get; } =
        ["Inchangées", "Aléatoires (Poké Ball et Potion toujours en vente)"];

    public static IReadOnlyList<string> StaticModes { get; } =
        ["Inchangés", "Légendaire ↔ légendaire, les autres de puissance proche", "Puissance proche (légendaires compris)", "Aléatoires"];
    public static IReadOnlyList<string> TradeModes { get; } =
        ["Inchangés", "Pokémon reçu aléatoire", "Pokémon reçu et demandé aléatoires"];
    public static IReadOnlyList<string> TutorMovesModes { get; } = ["Inchangées", "Aléatoires"];

    /// <summary>"Inchangé", then the rates of <see cref="ShinyRate.SupportedOdds"/>.</summary>
    public static IReadOnlyList<string> ShinyOddsLabels { get; } = ["Inchangé", .. ShinyRate.SupportedOdds.Select(ShinyRate.Describe)];

    /// <summary>"Inchangée", then the multipliers of
    /// <see cref="Core.Tweaks.ExperienceRate.SupportedPercents"/>.</summary>
    public static IReadOnlyList<string> ExperienceLabels { get; } =
        ["Inchangée", .. Core.Tweaks.ExperienceRate.SupportedPercents.Select(Core.Tweaks.ExperienceRate.Describe)];

    [ObservableProperty] private int _experienceIndex;
    [ObservableProperty] private bool _hasInstantText;
    [ObservableProperty] private bool _hasReusableTms;
    [ObservableProperty] private bool _hasNationalDexAtStart;

    public bool IsGen4Game
    {
        get
        {
            return !IsGen5Game;
        }
    }

    // --- Allowed species ---
    [ObservableProperty] private bool _allowGen1 = true;
    [ObservableProperty] private bool _allowGen2 = true;
    [ObservableProperty] private bool _allowGen3 = true;
    [ObservableProperty] private bool _allowGen4 = true;
    [ObservableProperty] private bool _allowGen5 = true;

    /// <summary>0 = none, 1 = random pick, then the types of <see cref="_monotypeTypes"/>.</summary>
    [ObservableProperty] private int _monotypeIndex;
    public bool IsGen5Game { get; }

    /// <summary>Types offered for monotype (without the Gen 4 "???" type).</summary>
    private readonly List<int> _monotypeTypes;
    public IReadOnlyList<string> MonotypeLabels { get; }

    private int[] AllowedGenerations()
    {
        int[] gens = new[] { AllowGen1, AllowGen2, AllowGen3, AllowGen4, AllowGen5 && IsGen5Game }
            .Select((on, i) => (on, gen: i + 1)).Where(x => x.on).Select(x => x.gen).ToArray();
        int max = IsGen5Game ? 5 : 4;
        // All checked (or none) = no restriction.
        return gens.Length == 0 || gens.Length == max ? [] : gens;
    }

    // --- Batch randomization ---
    [ObservableProperty] private int _batchCount = 5;

    [ObservableProperty] private bool _shouldMakeAllSpeciesCatchable;
    [ObservableProperty] private int _staticPokemon;
    [ObservableProperty] private int _staticLevelPercent = 100;
    [ObservableProperty] private bool _shouldRivalCarryStarter;
    [ObservableProperty] private int _inGameTrades;
    [ObservableProperty] private bool _shouldRandomizeTradeNicknames = true;
    [ObservableProperty] private bool _shouldRandomizeTradeOtNames;
    [ObservableProperty] private bool _shouldRandomizeTradeIvs;
    [ObservableProperty] private bool _shouldRandomizeTradeItems;
    [ObservableProperty] private int _tutorMoves;
    [ObservableProperty] private bool _shouldKeepTutorFieldMoves = true;
    [ObservableProperty] private int _tutorCompatibility;
    [ObservableProperty] private int _tutorCompatibilityPercent = 50;
    [ObservableProperty] private int _fieldItems;
    [ObservableProperty] private bool _shouldKeepFieldItemTms = true;
    [ObservableProperty] private int _shopItems;
    [ObservableProperty] private bool _shouldRandomizeWildHeldItems;
    [ObservableProperty] private bool _shouldRandomizeTrainerHeldItems;
    [ObservableProperty] private string _seed = "";
    [ObservableProperty] private int _tmMoves;
    [ObservableProperty] private int _starters;
    [ObservableProperty] private int _starter1;
    [ObservableProperty] private int _starter2;
    [ObservableProperty] private int _starter3;
    [ObservableProperty] private int _evolutions;
    [ObservableProperty] private bool _shouldAvoidWeakerEvolutions = true;
    [ObservableProperty] private bool _shouldFixImpossibleEvolutions;
    [ObservableProperty] private int _movesets;
    [ObservableProperty] private bool _shouldGuaranteeDamagingStart = true;
    [ObservableProperty] private int _trainerPokemon;
    [ObservableProperty] private bool _shouldTrainersKeepSimilarStrength = true;
    [ObservableProperty] private bool _shouldExcludeTrainerLegendaries = true;
    [ObservableProperty] private int _trainerLevelPercent = 100;
    [ObservableProperty] private int _wildPokemon;
    [ObservableProperty] private bool _shouldWildPokemonKeepSimilarStrength = true;
    [ObservableProperty] private bool _shouldExcludeWildLegendaries = true;
    [ObservableProperty] private int _wildLevelPercent = 100;
    [ObservableProperty] private int _baseStats;
    [ObservableProperty] private bool _shouldBaseStatsFollowEvolutions = true;
    [ObservableProperty] private int _types;
    [ObservableProperty] private bool _shouldTypesFollowEvolutions = true;
    [ObservableProperty] private int _dualTypePercent = 50;
    [ObservableProperty] private int _abilities;
    [ObservableProperty] private bool _shouldAbilitiesFollowEvolutions = true;
    [ObservableProperty] private bool _shouldBanWonderGuard = true;
    [ObservableProperty] private bool _shouldBanTrappingAbilities = true;
    [ObservableProperty] private bool _shouldBanNegativeAbilities = true;
    [ObservableProperty] private int _tmCompatibility;
    [ObservableProperty] private int _tmCompatibilityPercent = 50;
    [ObservableProperty] private int _minimumCatchRate;
    [ObservableProperty] private int _shinyOddsIndex;
    [ObservableProperty] private bool _shouldCreatePatch = true;

    [ObservableProperty] private string _shareCode = "";
    [ObservableProperty] private string _shareCodeInput = "";
    [ObservableProperty] private string _log = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _isBusy;

    public IReadOnlyList<string> PokemonNames { get; }
    public bool AreStartersSupported { get; }

    public bool ShowCustomStarters
    {
        get
        {
            return Starters == (int)StartersMode.Custom;
        }
    }

    partial void OnStartersChanged(int value)
    {
        OnPropertyChanged(nameof(ShowCustomStarters));
    }

    public RandomizerViewModel(RomProject project)
    {
        _project = project;
        IsGen5Game = project.Game.Generation == 5;
        _monotypeTypes = project.Game.Generation == 4
            ? [0, 1, 2, 3, 4, 5, 6, 7, 8, 10, 11, 12, 13, 14, 15, 16, 17]
            : Enumerable.Range(0, 17).ToList();
        MonotypeLabels = ["Aucun", "Tiré au sort (selon la graine)",
            .. _monotypeTypes.Select(t => project.TypeNames.ElementAtOrDefault(t) ?? $"Type {t}")];
        PokemonNames = project.PokemonNames.Take(Core.Games.GameFiles.SpeciesCount(project.Game) + 1).ToList();
        AreStartersSupported = Core.Pokemon.Starters.IsSupported(project);
        if (Core.Pokemon.Starters.Load(project) is { } current)
        {
            (_starter1, _starter2, _starter3) = (current[0], current[1], current[2]);
        }

        Load(new RandomizerSettings());
    }

    public string SourceName
    {
        get
        {
            return Path.GetFileName(_project.SourcePath);
        }
    }

    /// <summary>Recomputes the share code whenever a setting changes.</summary>
    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is not (nameof(ShareCode) or nameof(ShareCodeInput) or nameof(Log)
            or nameof(Message) or nameof(IsBusy) or nameof(ShouldCreatePatch) or nameof(ShouldCreateReport)
            or nameof(SelectedPreset) or nameof(PresetDescription)))
        {
            try
            {
                ShareCode = Build().ToShareCode();
            }
            catch (FormatException)
            {
                ShareCode = "(graine invalide)";
            }
        }
    }

    public RandomizerSettings Build()
    {
        return WithPlaces(WithProgression(WithLevelCaps(WithFacility(WithMusic(WithTrainerExtras(WithEvoMoves(WithMoveData(new()
        {
            Seed = long.TryParse(Seed.Trim(), out long s) ? s : throw new FormatException("La graine doit être un nombre."),
            BaseStats = (BaseStatsMode)BaseStats,
            ShouldBaseStatsFollowEvolutions = ShouldBaseStatsFollowEvolutions,
            Types = (TypesMode)Types,
            ShouldTypesFollowEvolutions = ShouldTypesFollowEvolutions,
            DualTypePercent = DualTypePercent,
            Abilities = (AbilitiesMode)Abilities,
            ShouldAbilitiesFollowEvolutions = ShouldAbilitiesFollowEvolutions,
            ShouldBanWonderGuard = ShouldBanWonderGuard,
            ShouldBanTrappingAbilities = ShouldBanTrappingAbilities,
            ShouldBanNegativeAbilities = ShouldBanNegativeAbilities,
            TmCompatibility = (TmCompatibilityMode)TmCompatibility,
            TmCompatibilityPercent = TmCompatibilityPercent,
            MinimumCatchRate = MinimumCatchRate,
            ShinyOdds = ShinyOddsIndex <= 0 ? 0 : ShinyRate.SupportedOdds[ShinyOddsIndex - 1],
            ExperiencePercent = ExperienceIndex <= 0 ? 0 : Core.Tweaks.ExperienceRate.SupportedPercents[ExperienceIndex - 1],
            AllowedGenerations = AllowedGenerations(),
            HasInstantText = HasInstantText,
            HasReusableTms = HasReusableTms,
            HasNationalDexAtStart = HasNationalDexAtStart,
            MonotypeType = MonotypeIndex switch
            {
                <= 0 => -1,
                1 => RandomizerSettings.RandomMonotype,
                int i => _monotypeTypes[Math.Min(i - 2, _monotypeTypes.Count - 1)],
            },
            TmMoves = (TmMovesMode)TmMoves,
            Starters = (StartersMode)Starters,
            CustomStarters = Starters == (int)StartersMode.Custom ? [Starter1, Starter2, Starter3] : [],
            Evolutions = (EvolutionsMode)Evolutions,
            ShouldAvoidWeakerEvolutions = ShouldAvoidWeakerEvolutions,
            ShouldFixImpossibleEvolutions = ShouldFixImpossibleEvolutions,
            Movesets = (MovesetsMode)Movesets,
            ShouldGuaranteeDamagingStart = ShouldGuaranteeDamagingStart,
            TrainerPokemon = (TrainerPokemonMode)TrainerPokemon,
            ShouldTrainersKeepSimilarStrength = ShouldTrainersKeepSimilarStrength,
            ShouldExcludeTrainerLegendaries = ShouldExcludeTrainerLegendaries,
            TrainerLevelPercent = TrainerLevelPercent,
            WildPokemon = (WildPokemonMode)WildPokemon,
            ShouldWildPokemonKeepSimilarStrength = ShouldWildPokemonKeepSimilarStrength,
            ShouldExcludeWildLegendaries = ShouldExcludeWildLegendaries,
            WildLevelPercent = WildLevelPercent,
            FieldItems = (FieldItemsMode)FieldItems,
            ShouldKeepFieldItemTms = ShouldKeepFieldItemTms,
            ShopItems = (ShopItemsMode)ShopItems,
            ShouldRandomizeWildHeldItems = ShouldRandomizeWildHeldItems,
            ShouldRandomizeTrainerHeldItems = ShouldRandomizeTrainerHeldItems,
            ShouldMakeAllSpeciesCatchable = ShouldMakeAllSpeciesCatchable,
            StaticPokemon = (StaticPokemonMode)StaticPokemon,
            StaticLevelPercent = StaticLevelPercent,
            ShouldRivalCarryStarter = ShouldRivalCarryStarter,
            InGameTrades = (InGameTradesMode)InGameTrades,
            ShouldRandomizeTradeNicknames = ShouldRandomizeTradeNicknames,
            ShouldRandomizeTradeOtNames = ShouldRandomizeTradeOtNames,
            ShouldRandomizeTradeIvs = ShouldRandomizeTradeIvs,
            ShouldRandomizeTradeItems = ShouldRandomizeTradeItems,
            TutorMoves = (TutorMovesMode)TutorMoves,
            ShouldKeepTutorFieldMoves = ShouldKeepTutorFieldMoves,
            TutorCompatibility = (TmCompatibilityMode)TutorCompatibility,
            TutorCompatibilityPercent = TutorCompatibilityPercent,
        }))))))));
    }

    public void Load(RandomizerSettings s)
    {
        Seed = s.Seed.ToString();
        BaseStats = (int)s.BaseStats;
        ShouldBaseStatsFollowEvolutions = s.ShouldBaseStatsFollowEvolutions;
        Types = (int)s.Types;
        ShouldTypesFollowEvolutions = s.ShouldTypesFollowEvolutions;
        DualTypePercent = s.DualTypePercent;
        Abilities = (int)s.Abilities;
        ShouldAbilitiesFollowEvolutions = s.ShouldAbilitiesFollowEvolutions;
        ShouldBanWonderGuard = s.ShouldBanWonderGuard;
        ShouldBanTrappingAbilities = s.ShouldBanTrappingAbilities;
        ShouldBanNegativeAbilities = s.ShouldBanNegativeAbilities;
        TmCompatibility = (int)s.TmCompatibility;
        TmCompatibilityPercent = s.TmCompatibilityPercent;
        MinimumCatchRate = s.MinimumCatchRate;
        ShinyOddsIndex = s.ShinyOdds <= 0 ? 0 : ShinyRate.SupportedOdds.ToList().IndexOf(s.ShinyOdds) + 1;
        ExperienceIndex = s.ExperiencePercent <= 0 ? 0 : Core.Tweaks.ExperienceRate.SupportedPercents.ToList().IndexOf(s.ExperiencePercent) + 1;
        HasInstantText = s.HasInstantText;
        HasReusableTms = s.HasReusableTms;
        HasNationalDexAtStart = s.HasNationalDexAtStart;
        bool isAll = s.AllowedGenerations.Length == 0;
        AllowGen1 = isAll || s.AllowedGenerations.Contains(1);
        AllowGen2 = isAll || s.AllowedGenerations.Contains(2);
        AllowGen3 = isAll || s.AllowedGenerations.Contains(3);
        AllowGen4 = isAll || s.AllowedGenerations.Contains(4);
        AllowGen5 = isAll || s.AllowedGenerations.Contains(5);
        MonotypeIndex = s.MonotypeType switch
        {
            RandomizerSettings.RandomMonotype => 1,
            < 0 => 0,
            int t => _monotypeTypes.IndexOf(t) is >= 0 and int k ? k + 2 : 0,
        };
        TmMoves = (int)s.TmMoves;
        Starters = (int)s.Starters;
        if (s.CustomStarters.Length == 3)
        {
            (Starter1, Starter2, Starter3) = (s.CustomStarters[0], s.CustomStarters[1], s.CustomStarters[2]);
        }

        Evolutions = (int)s.Evolutions;
        ShouldAvoidWeakerEvolutions = s.ShouldAvoidWeakerEvolutions;
        ShouldFixImpossibleEvolutions = s.ShouldFixImpossibleEvolutions;
        Movesets = (int)s.Movesets;
        ShouldGuaranteeDamagingStart = s.ShouldGuaranteeDamagingStart;
        TrainerPokemon = (int)s.TrainerPokemon;
        ShouldTrainersKeepSimilarStrength = s.ShouldTrainersKeepSimilarStrength;
        ShouldExcludeTrainerLegendaries = s.ShouldExcludeTrainerLegendaries;
        TrainerLevelPercent = s.TrainerLevelPercent;
        WildPokemon = (int)s.WildPokemon;
        ShouldWildPokemonKeepSimilarStrength = s.ShouldWildPokemonKeepSimilarStrength;
        ShouldExcludeWildLegendaries = s.ShouldExcludeWildLegendaries;
        WildLevelPercent = s.WildLevelPercent;
        FieldItems = (int)s.FieldItems;
        ShouldKeepFieldItemTms = s.ShouldKeepFieldItemTms;
        ShopItems = (int)s.ShopItems;
        ShouldRandomizeWildHeldItems = s.ShouldRandomizeWildHeldItems;
        ShouldRandomizeTrainerHeldItems = s.ShouldRandomizeTrainerHeldItems;
        ShouldMakeAllSpeciesCatchable = s.ShouldMakeAllSpeciesCatchable;
        StaticPokemon = (int)s.StaticPokemon;
        StaticLevelPercent = s.StaticLevelPercent;
        ShouldRivalCarryStarter = s.ShouldRivalCarryStarter;
        InGameTrades = (int)s.InGameTrades;
        ShouldRandomizeTradeNicknames = s.ShouldRandomizeTradeNicknames;
        ShouldRandomizeTradeOtNames = s.ShouldRandomizeTradeOtNames;
        ShouldRandomizeTradeIvs = s.ShouldRandomizeTradeIvs;
        ShouldRandomizeTradeItems = s.ShouldRandomizeTradeItems;
        TutorMoves = (int)s.TutorMoves;
        ShouldKeepTutorFieldMoves = s.ShouldKeepTutorFieldMoves;
        TutorCompatibility = (int)s.TutorCompatibility;
        TutorCompatibilityPercent = s.TutorCompatibilityPercent;
        LoadMoveData(s);
        LoadTrainerExtras(s);
        LoadMusic(s);
        LoadPlaces(s);
        LoadFacility(s);
        LoadLevelCaps(s);
        LoadEvoMoves(s);
        LoadProgression(s);
    }

    public void NewSeed()
    {
        Seed = Random.Shared.NextInt64(1, 1_000_000_000_000).ToString();
    }

    public void ApplyShareCode()
    {
        try
        {
            Load(RandomizerSettings.FromShareCode(ShareCodeInput));
            Message = "Réglages chargés depuis le code de partage.";
        }
        catch (Exception ex)
        {
            Message = $"Code de partage invalide : {ex.Message}";
        }
    }

    public void LoadJson(string path)
    {
        try
        {
            Load(RandomizerSettings.FromJson(File.ReadAllText(path)));
            Message = $"Réglages chargés : {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            Message = $"Fichier de réglages illisible : {ex.Message}";
        }
    }

    public void SaveJson(string path)
    {
        try
        {
            File.WriteAllText(path, Build().ToJson());
            Message = $"Réglages enregistrés : {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            Message = $"Impossible d'enregistrer les réglages : {ex.Message}";
        }
    }

    /// <summary>Randomizes a fresh copy of the original ROM and saves it (+ log, + BPS patch).</summary>
    public async Task RandomizeAsync(string outputPath)
    {
        RandomizerSettings settings;
        try
        {
            settings = Build();
        }
        catch (FormatException ex)
        {
            Message = ex.Message;
            return;
        }

        if (string.Equals(Path.GetFullPath(outputPath), Path.GetFullPath(_project.SourcePath), StringComparison.OrdinalIgnoreCase))
        {
            Message = "Par sécurité, choisissez un autre fichier que la ROM d'origine.";
            return;
        }

        IsBusy = true;
        Message = "Randomisation en cours…";
        try
        {
            (string log, List<string> warnings, string? patchPath) = await Task.Run(() => RandomizeTo(settings, outputPath));

            Log = log;
            Message = $"ROM randomisée enregistrée : {Path.GetFileName(outputPath)} (journal : .log.md"
                + (ShouldCreateReport ? ", rapport : .html" : "")
                + (patchPath is null ? ")" : ", patch : .bps)")
                + (warnings.Count > 0 ? $" — {warnings.Count} avertissement(s), voir le journal." : ".");
        }
        catch (Exception ex)
        {
            Message = $"Échec de la randomisation : {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Randomizes a fresh copy of the original ROM into <paramref name="outputPath"/> (+ log, report,
    /// patch).</summary>
    private (string Log, List<string> Warnings, string? Patch) RandomizeTo(RandomizerSettings settings, string outputPath)
    {
        var fresh = RomProject.Open(_project.SourcePath);
        var randomizer = new Randomizer(ExtraSteps?.Invoke()) { Prepare = Prepare };
        RandomizerResult result = randomizer.Run(fresh, settings);
        fresh.Save(outputPath);

        string text = result.Log.ToString();
        File.WriteAllText(Path.ChangeExtension(outputPath, ".log.md"), text);

        if (ShouldCreateReport)
        {
            File.WriteAllText(Path.ChangeExtension(outputPath, ".html"), RomReport.Generate(fresh, new RomReportOptions
            {
                Title = Path.GetFileNameWithoutExtension(outputPath),
                Summary = $"Graine {settings.Seed} — code de partage : {settings.ToShareCode()}",
                Appendix = text,
            }));
        }

        string? bps = null;
        if (ShouldCreatePatch)
        {
            bps = Path.ChangeExtension(outputPath, ".bps");
            File.WriteAllBytes(bps, BpsPatch.Create(File.ReadAllBytes(_project.SourcePath),
                File.ReadAllBytes(outputPath), $"PokeDsStudio {settings.ToShareCode()}"));
        }

        return (text, result.Log.Warnings.ToList(), bps);
    }

    /// <summary>
    /// Batch randomization: <see cref="BatchCount"/> ROMs with the same settings and different seeds,
    /// in <paramref name="folder"/> (each ROM with its log, and its report/patch if requested).
    /// The seed of ROM no. i is derived from the displayed seed: the whole batch is reproducible.
    /// </summary>
    public async Task RandomizeBatchAsync(string folder)
    {
        RandomizerSettings settings;
        try
        {
            settings = Build();
        }
        catch (FormatException ex)
        {
            Message = ex.Message;
            return;
        }

        int count = Math.Clamp(BatchCount, 1, 100);
        string baseName = Path.GetFileNameWithoutExtension(_project.SourcePath);

        IsBusy = true;
        int warnings = 0;
        try
        {
            long[] seeds = RandomizerSettings.BatchSeeds(settings.Seed, count);
            for (int i = 0; i < count; i++)
            {
                Message = $"Randomisation par lots : ROM {i + 1} sur {count}…";
                RandomizerSettings s = settings with { Seed = seeds[i] };
                string output = Path.Combine(folder, $"{baseName} (randomisée {i + 1:00} - graine {seeds[i]}).nds");
                if (string.Equals(Path.GetFullPath(output), Path.GetFullPath(_project.SourcePath), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                (string log, List<string> w, _) = await Task.Run(() => RandomizeTo(s, output));
                warnings += w.Count;
                Log = log;
            }

            Message = $"{count} ROM randomisées dans {folder}" + (warnings > 0 ? $" — {warnings} avertissement(s) au total, voir les journaux." : ".");
        }
        catch (Exception ex)
        {
            Message = $"Échec de la randomisation par lots : {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Randomizes the open project: manual changes are kept, and the operation can be undone
    /// (Ctrl+Z).</summary>
    public async Task RandomizeProjectAsync()
    {
        if (ApplyToProject is null)
        {
            return;
        }

        RandomizerSettings settings;
        try
        {
            settings = Build();
        }
        catch (FormatException ex)
        {
            Message = ex.Message;
            return;
        }

        IsBusy = true;
        Message = "Randomisation du projet en cours…";
        try
        {
            RandomizerResult result = await ApplyToProject(settings);
            Log = result.Log.ToString();
            int warnings = result.Log.Warnings.Count;
            Message = "Projet randomisé. Annulez avec Ctrl+Z si le résultat ne vous plaît pas ; « Exporter la ROM » pour jouer."
                + (warnings > 0 ? $" {warnings} avertissement(s), voir le journal." : "");
        }
        catch (Exception ex)
        {
            Message = $"Échec de la randomisation : {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
