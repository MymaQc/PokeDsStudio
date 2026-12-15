using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Randomizer;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.App.ViewModels;

// Evolutions for all, added held items, difficulty curve, starting items and Pokérus (ProgressionSteps.cs).
public partial class RandomizerViewModel
{
    [ObservableProperty] private bool _everyoneEvolves;
    [ObservableProperty] private int _wildHeldItemsAddPercent;
    [ObservableProperty] private int _difficultyStartPercent = 100;
    [ObservableProperty] private int _difficultyEndPercent = 100;

    [ObservableProperty] private bool _frequentPokerus;
    [ObservableProperty] private int _difficultyModeIndex;

    private StartingItemsViewModel? _startingItemList;
    public StartingItemsViewModel StartingItemList => _startingItemList ??= new(_project, StartingItems.IsSupported(_project));
    public bool FrequentPokerusSupported => Core.Tweaks.FrequentPokerus.IsSupported(_project);
    public bool DifficultyModeSupported => DifficultyMode.IsSupported(_project);
    public IReadOnlyList<string> DifficultyModes => DifficultyMode.Labels;

    private RandomizerSettings WithProgression(RandomizerSettings s) => s with
    {
        EveryoneEvolves = EveryoneEvolves,
        WildHeldItemsAddPercent = WildHeldItemsAddPercent,
        DifficultyStartPercent = DifficultyStartPercent,
        DifficultyEndPercent = DifficultyEndPercent,
        StartingItems = [.. StartingItemList.Items.SelectMany(i => new[] { i.Item, i.Quantity })],
        FrequentPokerus = FrequentPokerus,
        DifficultyMode = (DifficultySetting)Math.Max(0, DifficultyModeIndex),
    };

    private void LoadProgression(RandomizerSettings s)
    {
        EveryoneEvolves = s.EveryoneEvolves;
        WildHeldItemsAddPercent = s.WildHeldItemsAddPercent;
        DifficultyStartPercent = s.DifficultyStartPercent;
        DifficultyEndPercent = s.DifficultyEndPercent;
        StartingItemList.Load(s.StartingItems.Chunk(2).Where(c => c.Length == 2).Select(c => new StartingItem(c[0], c[1])));
        FrequentPokerus = s.FrequentPokerus;
        DifficultyModeIndex = (int)s.DifficultyMode;
    }
}
