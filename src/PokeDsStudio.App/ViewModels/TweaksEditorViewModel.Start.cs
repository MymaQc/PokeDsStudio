using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.App.ViewModels;

/// <summary>"Début de partie" card of the Tweaks tab: starting items and Pokérus.</summary>
public partial class TweaksEditorViewModel
{
    public StartingItemsViewModel StartingItemList { get; private set; } = null!;
    public bool FrequentPokerusSupported { get; private set; }
    public bool AnyStartTweakSupported => StartingItemList.IsSupported || FrequentPokerusSupported || DifficultyModeSupported;
    /// <summary>Easy and Challenge Modes (B2W2).</summary>
    public bool DifficultyModeSupported { get; private set; }
    public IReadOnlyList<string> DifficultyModes => DifficultyMode.Labels;

    [ObservableProperty] private bool _frequentPokerusEnabled;
    [ObservableProperty] private int _difficultyModeIndex;

    private void InitStart()
    {
        StartingItemList = new StartingItemsViewModel(_project, Safe(() => StartingItems.IsSupported(_project)));
        if (StartingItemList.IsSupported)
            StartingItemList.Load(StartingItems.Get(_project));
        FrequentPokerusSupported = Safe(() => FrequentPokerus.IsSupported(_project));
        FrequentPokerusEnabled = FrequentPokerusSupported && FrequentPokerus.IsEnabled(_project);
        DifficultyModeSupported = Safe(() => DifficultyMode.IsSupported(_project));
        DifficultyModeIndex = DifficultyModeSupported ? (int)DifficultyMode.Get(_project) : 0;
    }

    private void ApplyStart()
    {
        if (StartingItemList.IsSupported)
            StartingItems.Set(_project, StartingItemList.Items); // no effect if the list has not changed
        if (FrequentPokerusSupported && FrequentPokerus.IsEnabled(_project) != FrequentPokerusEnabled)
            FrequentPokerus.SetEnabled(_project, FrequentPokerusEnabled);
        if (DifficultyModeSupported && DifficultyModeIndex >= 0)
            DifficultyMode.Set(_project, (DifficultySetting)DifficultyModeIndex); // no effect if the mode has not changed
    }
}
