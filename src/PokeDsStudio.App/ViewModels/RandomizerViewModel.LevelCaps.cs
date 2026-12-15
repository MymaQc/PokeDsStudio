using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.App.ViewModels;

// Level caps based on badges (Gen 4).
public partial class RandomizerViewModel
{
    [ObservableProperty] private bool _hasLevelCaps;

    /// <summary>Custom caps carried over from a loaded setting (not editable here: kept as they are).</summary>
    private int[] _levelCapsCustom = [];

    private RandomizerSettings WithLevelCaps(RandomizerSettings s)
    {
        return s with
        {
            HasLevelCaps = HasLevelCaps,
            LevelCapsCustom = _levelCapsCustom,
        };
    }

    private void LoadLevelCaps(RandomizerSettings s)
    {
        _levelCapsCustom = s.LevelCapsCustom;
        HasLevelCaps = s.HasLevelCaps;
    }
}
