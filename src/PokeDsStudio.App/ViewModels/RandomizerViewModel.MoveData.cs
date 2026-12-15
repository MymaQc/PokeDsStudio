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

    [ObservableProperty] private bool _shouldRandomizeMovePower;
    [ObservableProperty] private bool _shouldRandomizeMoveAccuracy;
    [ObservableProperty] private bool _shouldRandomizeMovePP;
    [ObservableProperty] private bool _shouldRandomizeMoveTypes;
    [ObservableProperty] private bool _shouldRandomizeMoveCategories;
    [ObservableProperty] private int _updateMovesIndex;
    [ObservableProperty] private int _updateBaseStatsIndex;
    [ObservableProperty] private bool _hasWildTypeThemedAreas;
    [ObservableProperty] private bool _shouldRandomizePickupItems;
    [ObservableProperty] private bool _hasSmartTrainerAi;
    [ObservableProperty] private bool _shouldRandomizeHiddenGrottoes;

    /// <summary>B2W2 only.</summary>
    public bool HasHiddenGrottoes
    {
        get
        {
            return _project.Game.Family == PokeDsStudio.Core.Games.GameFamily.Black2White2;
        }
    }

    private RandomizerSettings WithMoveData(RandomizerSettings s)
    {
        return s with
        {
            ShouldRandomizeMovePower = ShouldRandomizeMovePower,
            ShouldRandomizeMoveAccuracy = ShouldRandomizeMoveAccuracy,
            ShouldRandomizeMovePP = ShouldRandomizeMovePP,
            ShouldRandomizeMoveTypes = ShouldRandomizeMoveTypes,
            ShouldRandomizeMoveCategories = ShouldRandomizeMoveCategories,
            UpdateMovesGeneration = UpdateGenerations[Math.Clamp(UpdateMovesIndex, 0, UpdateGenerations.Count - 1)],
            UpdateBaseStatsGeneration = UpdateGenerations[Math.Clamp(UpdateBaseStatsIndex, 0, UpdateGenerations.Count - 1)],
            HasWildTypeThemedAreas = HasWildTypeThemedAreas,
            ShouldRandomizePickupItems = ShouldRandomizePickupItems,
            HasSmartTrainerAi = HasSmartTrainerAi,
            ShouldRandomizeHiddenGrottoes = ShouldRandomizeHiddenGrottoes,
        };
    }

    private void LoadMoveData(RandomizerSettings s)
    {
        ShouldRandomizeMovePower = s.ShouldRandomizeMovePower;
        ShouldRandomizeMoveAccuracy = s.ShouldRandomizeMoveAccuracy;
        ShouldRandomizeMovePP = s.ShouldRandomizeMovePP;
        ShouldRandomizeMoveTypes = s.ShouldRandomizeMoveTypes;
        ShouldRandomizeMoveCategories = s.ShouldRandomizeMoveCategories;
        UpdateMovesIndex = Math.Max(0, UpdateGenerations.ToList().IndexOf(s.UpdateMovesGeneration));
        UpdateBaseStatsIndex = Math.Max(0, UpdateGenerations.ToList().IndexOf(s.UpdateBaseStatsGeneration));
        HasWildTypeThemedAreas = s.HasWildTypeThemedAreas;
        ShouldRandomizePickupItems = s.ShouldRandomizePickupItems;
        HasSmartTrainerAi = s.HasSmartTrainerAi;
        ShouldRandomizeHiddenGrottoes = s.ShouldRandomizeHiddenGrottoes;
    }
}
