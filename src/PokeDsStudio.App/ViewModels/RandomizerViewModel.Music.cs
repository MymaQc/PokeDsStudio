using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.App.ViewModels;

// Zone music.
public partial class RandomizerViewModel
{
    /// <summary>Labels in the order of <see cref="MusicMode"/>.</summary>
    public static IReadOnlyList<string> MusicModes { get; } =
    [
        "Inchangée",
        "Échangée 1 pour 1 (chaque thème remplacé partout par un même autre thème)",
        "Aléatoire pour chaque zone",
    ];

    [ObservableProperty] private int _mapMusic;
    [ObservableProperty] private bool _shouldRandomizeBattleMusic;

    private RandomizerSettings WithMusic(RandomizerSettings s)
    {
        return s with
        {
            MapMusic = (MusicMode)Math.Clamp(MapMusic, 0, MusicModes.Count - 1),
            ShouldRandomizeBattleMusic = ShouldRandomizeBattleMusic,
        };
    }

    private void LoadMusic(RandomizerSettings s)
    {
        MapMusic = (int)s.MapMusic;
        ShouldRandomizeBattleMusic = s.ShouldRandomizeBattleMusic;
    }
}
