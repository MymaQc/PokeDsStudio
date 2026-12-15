using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.App.ViewModels;

/// <summary>A shiny rate offered in the list.</summary>
public sealed record ShinyOddsOption(int Odds, string Label)
{
    public override string ToString() => Label;
}

/// <summary>An experience multiplier offered in the list.</summary>
public sealed record ExperienceOption(int Percent, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Global game tweaks: shiny Pokémon rate, experience speed, and other settings
/// that modify the game code or shared tables.
/// </summary>
public partial class TweaksEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly int? _originalOdds;

    public IReadOnlyList<ShinyOddsOption> ShinyOptions { get; } =
        ShinyRate.SupportedOdds.Select(o => new ShinyOddsOption(o, ShinyRate.Describe(o))).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShinyExample))]
    private ShinyOddsOption? _selectedShiny;

    public bool IsShinySupported => _originalOdds is not null;

    public string ShinyStatus => _originalOdds switch
    {
        null => "Le test des Pokémon chromatiques est introuvable dans cette ROM : réglage indisponible.",
        int odds when ShinyRate.SupportedOdds.Contains(odds) => $"Taux actuel de la ROM : {ShinyRate.Describe(odds)}.",
        int odds => $"Taux actuel de la ROM : 1 sur {odds} (valeur modifiée par un autre outil).",
    };

    /// <summary>Meaningful order of magnitude: how many encounters on average for a shiny.</summary>
    public string ShinyExample => SelectedShiny is { } s
        ? $"En moyenne, un Pokémon chromatique toutes les {s.Odds} rencontres. Le taux vaut pour les Pokémon sauvages, " +
          "les œufs et les Pokémon offerts."
        : "";

    // --- Experience speed ---
    private readonly bool _xpSupported;

    public IReadOnlyList<ExperienceOption> ExperienceOptions { get; } =
        ExperienceRate.SupportedPercents.Select(p => new ExperienceOption(p, ExperienceRate.Describe(p))).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExperienceExample))]
    private ExperienceOption? _selectedExperience;

    public bool IsExperienceSupported => _xpSupported;

    public string ExperienceStatus => !_xpSupported
        ? "Courbes d'expérience introuvables dans cette ROM : réglage indisponible."
        : SelectedExperience is null
            ? "Les courbes d'expérience de cette ROM ont été modifiées par un autre outil : choisir une valeur les remplace."
            : "Les six courbes de croissance du jeu sont recalculées : même effet qu'un multiplicateur sur l'expérience gagnée.";

    public string ExperienceExample => SelectedExperience is { } x
        ? $"Exemple (courbe « moyenne ») : niveau 50 à {ExperienceRate.Table(ExperienceRate.GrowthRate.MediumFast, x.Percent)[50]:N0} points " +
          $"d'expérience, niveau 100 à {ExperienceRate.Table(ExperienceRate.GrowthRate.MediumFast, x.Percent)[100]:N0}."
        : "";

    // --- Code tweaks (Gen 4) ---
    public bool InstantTextSupported { get; }
    public bool ReusableTmsSupported { get; }
    public bool NationalDexSupported { get; }
    public bool AnyCodeTweakSupported => InstantTextSupported || ReusableTmsSupported || NationalDexSupported;
    [ObservableProperty] private bool _instantTextEnabled;
    [ObservableProperty] private bool _reusableTmsEnabled;
    [ObservableProperty] private bool _nationalDexEnabled;

    public TweaksEditorViewModel(RomProject project)
    {
        InstantTextSupported = Safe(() => InstantText.IsSupported(project));
        ReusableTmsSupported = Safe(() => ReusableTms.IsSupported(project));
        NationalDexSupported = Safe(() => NationalDexAtStart.IsSupported(project));
        _instantTextEnabled = InstantTextSupported && InstantText.IsEnabled(project);
        _reusableTmsEnabled = ReusableTmsSupported && ReusableTms.IsEnabled(project);
        _nationalDexEnabled = NationalDexSupported && NationalDexAtStart.IsEnabled(project);
        _project = project;
        _originalOdds = ShinyRate.GetOdds(project);
        _selectedShiny = ShinyOptions.FirstOrDefault(o => o.Odds == _originalOdds);
        _xpSupported = ExperienceRate.IsSupported(project);
        if (_xpSupported)
            _selectedExperience = ExperienceOptions.FirstOrDefault(o => o.Percent == ExperienceRate.GetPercent(project));
        InitLevelCaps();
        InitStart();
    }

    private static bool Safe(Func<bool> f)
    {
        try { return f(); }
        catch (Exception) { return false; }
    }

    /// <summary>Carries the tweaks over into the project (touching nothing if they have not changed).</summary>
    public void ApplyChanges()
    {
        if (_originalOdds is not null && SelectedShiny is { } shiny && ShinyRate.GetOdds(_project) != shiny.Odds)
            ShinyRate.SetOdds(_project, shiny.Odds);
        if (_xpSupported && SelectedExperience is { } xp && ExperienceRate.GetPercent(_project) != xp.Percent)
            ExperienceRate.SetPercent(_project, xp.Percent);
        if (InstantTextSupported && InstantText.IsEnabled(_project) != InstantTextEnabled)
            InstantText.SetEnabled(_project, InstantTextEnabled);
        if (ReusableTmsSupported && ReusableTms.IsEnabled(_project) != ReusableTmsEnabled)
            ReusableTms.SetEnabled(_project, ReusableTmsEnabled);
        if (NationalDexSupported && NationalDexAtStart.IsEnabled(_project) != NationalDexEnabled)
            NationalDexAtStart.SetEnabled(_project, NationalDexEnabled);
        ApplyLevelCaps();
        ApplyStart();
    }
}
