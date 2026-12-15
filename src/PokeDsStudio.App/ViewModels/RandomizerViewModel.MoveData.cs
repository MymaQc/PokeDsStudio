using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.App.ViewModels;

// Move data, updates to a recent generation, themed zones and Pickup.
public partial class RandomizerViewModel
{
    /// <summary>Generations offered for updates (index 0 = unchanged).</summary>
    public static IReadOnlyList<int> UpdateGenerations { get; } = [0, .. ModernData.SupportedGenerations];

    public static IReadOnlyList<string> UpdateGenerationLabels { get; } =
        [.. UpdateGenerations.Select(g => g == 0 ? "Inchangées" : $"Valeurs de la {g}e génération ({ModernData.GameNames(g)})")];

    [ObservableProperty] private bool _randomizeMovePower;
    [ObservableProperty] private bool _randomizeMoveAccuracy;
    [ObservableProperty] private bool _randomizeMovePP;
    [ObservableProperty] private bool _randomizeMoveTypes;
    [ObservableProperty] private bool _randomizeMoveCategories;
    [ObservableProperty] private int _updateMovesIndex;
    [ObservableProperty] private int _updateBaseStatsIndex;
    [ObservableProperty] private bool _wildTypeThemedAreas;
    [ObservableProperty] private bool _randomizePickupItems;
    [ObservableProperty] private bool _trainersSmartAi;
    [ObservableProperty] private bool _randomizeHiddenGrottoes;
    /// <summary>B2W2 only.</summary>
    public bool HasHiddenGrottoes => _project.Game.Family == PokeDsStudio.Core.Games.GameFamily.Black2White2;

    private RandomizerSettings WithMoveData(RandomizerSettings s) => s with
    {
        RandomizeMovePower = RandomizeMovePower,
        RandomizeMoveAccuracy = RandomizeMoveAccuracy,
        RandomizeMovePP = RandomizeMovePP,
        RandomizeMoveTypes = RandomizeMoveTypes,
        RandomizeMoveCategories = RandomizeMoveCategories,
        UpdateMovesGeneration = UpdateGenerations[Math.Clamp(UpdateMovesIndex, 0, UpdateGenerations.Count - 1)],
        UpdateBaseStatsGeneration = UpdateGenerations[Math.Clamp(UpdateBaseStatsIndex, 0, UpdateGenerations.Count - 1)],
        WildTypeThemedAreas = WildTypeThemedAreas,
        RandomizePickupItems = RandomizePickupItems,
        TrainersSmartAi = TrainersSmartAi,
        RandomizeHiddenGrottoes = RandomizeHiddenGrottoes,
    };

    private void LoadMoveData(RandomizerSettings s)
    {
        RandomizeMovePower = s.RandomizeMovePower;
        RandomizeMoveAccuracy = s.RandomizeMoveAccuracy;
        RandomizeMovePP = s.RandomizeMovePP;
        RandomizeMoveTypes = s.RandomizeMoveTypes;
        RandomizeMoveCategories = s.RandomizeMoveCategories;
        UpdateMovesIndex = Math.Max(0, UpdateGenerations.ToList().IndexOf(s.UpdateMovesGeneration));
        UpdateBaseStatsIndex = Math.Max(0, UpdateGenerations.ToList().IndexOf(s.UpdateBaseStatsGeneration));
        WildTypeThemedAreas = s.WildTypeThemedAreas;
        RandomizePickupItems = s.RandomizePickupItems;
        TrainersSmartAi = s.TrainersSmartAi;
        RandomizeHiddenGrottoes = s.RandomizeHiddenGrottoes;
    }
}
