using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.App.ViewModels;

/// <summary>A shiny rate offered in the list.</summary>
public sealed record ShinyOddsOption(int Odds, string Label)
{
    public override string ToString()
    {
        return Label;
    }
}

/// <summary>An experience multiplier offered in the list.</summary>
public sealed record ExperienceOption(int Percent, string Label)
{
    public override string ToString()
    {
        return Label;
    }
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

    public bool IsShinySupported
    {
        get
        {
            return _originalOdds is not null;
        }
    }

    public string ShinyStatus
    {
        get
        {
            return _originalOdds switch
            {
                null => "Le test des Pokémon chromatiques est introuvable dans cette ROM : réglage indisponible.",
                int odds when ShinyRate.SupportedOdds.Contains(odds) => $"Taux actuel de la ROM : {ShinyRate.Describe(odds)}.",
                int odds => $"Taux actuel de la ROM : 1 sur {odds} (valeur modifiée par un autre outil).",
            };
        }
    }

    /// <summary>Meaningful order of magnitude: how many encounters on average for a shiny.</summary>
    public string ShinyExample
    {
        get
        {
            return SelectedShiny is { } s
                ? $"En moyenne, un Pokémon chromatique toutes les {s.Odds} rencontres. Le taux vaut pour les Pokémon sauvages, " +
                "les œufs et les Pokémon offerts."
                : "";
        }
    }

    // --- Experience speed ---
    private readonly bool _isExperienceSupported;

    public IReadOnlyList<ExperienceOption> ExperienceOptions { get; } =
        ExperienceRate.SupportedPercents.Select(p => new ExperienceOption(p, ExperienceRate.Describe(p))).ToList();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExperienceExample))]
    private ExperienceOption? _selectedExperience;

    public bool IsExperienceSupported
    {
        get
        {
            return _isExperienceSupported;
        }
    }

    public string ExperienceStatus
    {
        get
        {
            return !_isExperienceSupported
                ? "Courbes d'expérience introuvables dans cette ROM : réglage indisponible."
                : SelectedExperience is null
                    ? "Les courbes d'expérience de cette ROM ont été modifiées par un autre outil : choisir une valeur les remplace."
                    : "Les six courbes de croissance du jeu sont recalculées : même effet qu'un multiplicateur sur l'expérience gagnée.";
        }
    }

    public string ExperienceExample
    {
        get
        {
            return SelectedExperience is { } x
                ? $"Exemple (courbe « moyenne ») : niveau 50 à {ExperienceRate.Table(ExperienceRate.GrowthRate.MediumFast, x.Percent)[50]:N0} points " +
                $"d'expérience, niveau 100 à {ExperienceRate.Table(ExperienceRate.GrowthRate.MediumFast, x.Percent)[100]:N0}."
                : "";
        }
    }

    // --- Code tweaks (Gen 4) ---
    public bool IsInstantTextSupported { get; }
    public bool AreReusableTmsSupported { get; }
    public bool IsNationalDexSupported { get; }

    public bool HasSupportedCodeTweak
    {
        get
        {
            return IsInstantTextSupported || AreReusableTmsSupported || IsNationalDexSupported;
        }
    }

    [ObservableProperty] private bool _isInstantTextEnabled;
    [ObservableProperty] private bool _areReusableTmsEnabled;
    [ObservableProperty] private bool _isNationalDexEnabled;

    public TweaksEditorViewModel(RomProject project)
    {
        IsInstantTextSupported = Safe(() => InstantText.IsSupported(project));
        AreReusableTmsSupported = Safe(() => ReusableTms.IsSupported(project));
        IsNationalDexSupported = Safe(() => NationalDexAtStart.IsSupported(project));
        _isInstantTextEnabled = IsInstantTextSupported && InstantText.IsEnabled(project);
        _areReusableTmsEnabled = AreReusableTmsSupported && ReusableTms.IsEnabled(project);
        _isNationalDexEnabled = IsNationalDexSupported && NationalDexAtStart.IsEnabled(project);
        _project = project;
        _originalOdds = ShinyRate.GetOdds(project);
        _selectedShiny = ShinyOptions.FirstOrDefault(o => o.Odds == _originalOdds);
        _isExperienceSupported = ExperienceRate.IsSupported(project);
        if (_isExperienceSupported)
        {
            _selectedExperience = ExperienceOptions.FirstOrDefault(o => o.Percent == ExperienceRate.GetPercent(project));
        }

        InitLevelCaps();
        InitStart();
    }

    private static bool Safe(Func<bool> f)
    {
        try
        {
            return f();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Carries the tweaks over into the project (touching nothing if they have not changed).</summary>
    public void ApplyChanges()
    {
        if (_originalOdds is not null && SelectedShiny is { } shiny && ShinyRate.GetOdds(_project) != shiny.Odds)
        {
            ShinyRate.SetOdds(_project, shiny.Odds);
        }

        if (_isExperienceSupported && SelectedExperience is { } xp && ExperienceRate.GetPercent(_project) != xp.Percent)
        {
            ExperienceRate.SetPercent(_project, xp.Percent);
        }

        if (IsInstantTextSupported && InstantText.IsEnabled(_project) != IsInstantTextEnabled)
        {
            InstantText.SetEnabled(_project, IsInstantTextEnabled);
        }

        if (AreReusableTmsSupported && ReusableTms.IsEnabled(_project) != AreReusableTmsEnabled)
        {
            ReusableTms.SetEnabled(_project, AreReusableTmsEnabled);
        }

        if (IsNationalDexSupported && NationalDexAtStart.IsEnabled(_project) != IsNationalDexEnabled)
        {
            NationalDexAtStart.SetEnabled(_project, IsNationalDexEnabled);
        }

        ApplyLevelCaps();
        ApplyStart();
    }
}
