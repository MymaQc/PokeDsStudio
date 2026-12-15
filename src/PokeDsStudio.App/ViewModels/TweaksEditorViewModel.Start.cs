using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.App.ViewModels;

/// <summary>"Début de partie" card of the Tweaks tab: starting items and Pokérus.</summary>
public partial class TweaksEditorViewModel
{
    public StartingItemsViewModel StartingItemList { get; private set; } = null!;
    public bool IsFrequentPokerusSupported { get; private set; }

    public bool HasSupportedStartTweak
    {
        get
        {
            return StartingItemList.IsSupported || IsFrequentPokerusSupported || IsDifficultyModeSupported;
        }
    }

    /// <summary>Easy and Challenge Modes (B2W2).</summary>
    public bool IsDifficultyModeSupported { get; private set; }

    public IReadOnlyList<string> DifficultyModes
    {
        get
        {
            return DifficultyMode.Labels;
        }
    }

    [ObservableProperty] private bool _isFrequentPokerusEnabled;
    [ObservableProperty] private int _difficultyModeIndex;

    private void InitStart()
    {
        StartingItemList = new StartingItemsViewModel(_project, Safe(() => StartingItems.IsSupported(_project)));
        if (StartingItemList.IsSupported)
        {
            StartingItemList.Load(StartingItems.Get(_project));
        }

        IsFrequentPokerusSupported = Safe(() => FrequentPokerus.IsSupported(_project));
        IsFrequentPokerusEnabled = IsFrequentPokerusSupported && FrequentPokerus.IsEnabled(_project);
        IsDifficultyModeSupported = Safe(() => DifficultyMode.IsSupported(_project));
        DifficultyModeIndex = IsDifficultyModeSupported ? (int)DifficultyMode.Get(_project) : 0;
    }

    private void ApplyStart()
    {
        if (StartingItemList.IsSupported)
        {
            StartingItems.Set(_project, StartingItemList.Items); // no effect if the list has not changed
        }

        if (IsFrequentPokerusSupported && FrequentPokerus.IsEnabled(_project) != IsFrequentPokerusEnabled)
        {
            FrequentPokerus.SetEnabled(_project, IsFrequentPokerusEnabled);
        }

        if (IsDifficultyModeSupported && DifficultyModeIndex >= 0)
        {
            DifficultyMode.Set(_project, (DifficultySetting)DifficultyModeIndex); // no effect if the mode has not changed
        }
    }
}
