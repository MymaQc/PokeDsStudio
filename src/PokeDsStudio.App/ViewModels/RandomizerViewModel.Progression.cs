using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.App.ViewModels;

// Evolutions for all, added held items, difficulty curve, starting items and Pokérus (ProgressionSteps.cs).
public partial class RandomizerViewModel
{
    [ObservableProperty] private bool _shouldEveryoneEvolve;
    [ObservableProperty] private int _wildHeldItemsAddPercent;
    [ObservableProperty] private int _difficultyStartPercent = 100;
    [ObservableProperty] private int _difficultyEndPercent = 100;

    [ObservableProperty] private bool _hasFrequentPokerus;
    [ObservableProperty] private int _difficultyModeIndex;

    private StartingItemsViewModel? _startingItemList;

    public StartingItemsViewModel StartingItemList
    {
        get
        {
            return _startingItemList ??= new(_project, StartingItems.IsSupported(_project));
        }
    }

    public bool IsFrequentPokerusSupported
    {
        get
        {
            return Core.Tweaks.FrequentPokerus.IsSupported(_project);
        }
    }

    public bool IsDifficultyModeSupported
    {
        get
        {
            return DifficultyMode.IsSupported(_project);
        }
    }

    public IReadOnlyList<string> DifficultyModes
    {
        get
        {
            return DifficultyMode.Labels;
        }
    }

    private RandomizerSettings WithProgression(RandomizerSettings s)
    {
        return s with
        {
            ShouldEveryoneEvolve = ShouldEveryoneEvolve,
            WildHeldItemsAddPercent = WildHeldItemsAddPercent,
            DifficultyStartPercent = DifficultyStartPercent,
            DifficultyEndPercent = DifficultyEndPercent,
            StartingItems = [.. StartingItemList.Items.SelectMany(i => new[] { i.Item, i.Quantity })],
            HasFrequentPokerus = HasFrequentPokerus,
            DifficultyMode = (DifficultySetting)Math.Max(0, DifficultyModeIndex),
        };
    }

    private void LoadProgression(RandomizerSettings s)
    {
        ShouldEveryoneEvolve = s.ShouldEveryoneEvolve;
        WildHeldItemsAddPercent = s.WildHeldItemsAddPercent;
        DifficultyStartPercent = s.DifficultyStartPercent;
        DifficultyEndPercent = s.DifficultyEndPercent;
        StartingItemList.Load(s.StartingItems.Chunk(2).Where(c => c.Length == 2).Select(c => new StartingItem(c[0], c[1])));
        HasFrequentPokerus = s.HasFrequentPokerus;
        DifficultyModeIndex = (int)s.DifficultyMode;
    }
}
