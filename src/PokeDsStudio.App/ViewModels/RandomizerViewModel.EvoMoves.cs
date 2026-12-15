using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Options for evolutions and learned moves (see RandomizerSettings.EvoMoves.cs).</summary>
public partial class RandomizerViewModel
{
    [ObservableProperty] private bool _shouldKeepEvolutionType;
    [ObservableProperty] private bool _shouldLimitEvolutionsToThreeStages;
    [ObservableProperty] private bool _shouldEaseEvolutions;
    [ObservableProperty] private int _evolutionsMaxLevel = 40;
    [ObservableProperty] private bool _shouldRemoveTimeBasedEvolutions;
    [ObservableProperty] private bool _shouldReorderDamagingMoves;
    [ObservableProperty] private bool _shouldBanBrokenMoves;
    [ObservableProperty] private int _movesetsGoodDamagingPercent;

    /// <summary>The "same type" and "3 stages" options only apply to random evolutions.</summary>
    public bool AreEvolutionsRandomized
    {
        get
        {
            return Evolutions != (int)EvolutionsMode.Unchanged;
        }
    }

    /// <summary>The banned moves and "good" moves options only apply to random moves.</summary>
    public bool AreMovesetsRandomized
    {
        get
        {
            return Movesets is (int)MovesetsMode.Random or (int)MovesetsMode.PreferSameType;
        }
    }

    partial void OnEvolutionsChanged(int value)
    {
        OnPropertyChanged(nameof(AreEvolutionsRandomized));
    }

    partial void OnMovesetsChanged(int value)
    {
        OnPropertyChanged(nameof(AreMovesetsRandomized));
    }

    private RandomizerSettings WithEvoMoves(RandomizerSettings s)
    {
        return s with
        {
            ShouldKeepEvolutionType = ShouldKeepEvolutionType,
            ShouldLimitEvolutionsToThreeStages = ShouldLimitEvolutionsToThreeStages,
            EvolutionsMaxLevel = ShouldEaseEvolutions ? Math.Clamp(EvolutionsMaxLevel, 2, 100) : 0,
            ShouldRemoveTimeBasedEvolutions = ShouldRemoveTimeBasedEvolutions,
            ShouldReorderDamagingMoves = ShouldReorderDamagingMoves,
            ShouldBanBrokenMoves = ShouldBanBrokenMoves,
            MovesetsGoodDamagingPercent = MovesetsGoodDamagingPercent,
        };
    }

    private void LoadEvoMoves(RandomizerSettings s)
    {
        ShouldKeepEvolutionType = s.ShouldKeepEvolutionType;
        ShouldLimitEvolutionsToThreeStages = s.ShouldLimitEvolutionsToThreeStages;
        ShouldEaseEvolutions = s.EvolutionsMaxLevel > 0;
        EvolutionsMaxLevel = s.EvolutionsMaxLevel > 0 ? s.EvolutionsMaxLevel : 40;
        ShouldRemoveTimeBasedEvolutions = s.ShouldRemoveTimeBasedEvolutions;
        ShouldReorderDamagingMoves = s.ShouldReorderDamagingMoves;
        ShouldBanBrokenMoves = s.ShouldBanBrokenMoves;
        MovesetsGoodDamagingPercent = s.MovesetsGoodDamagingPercent;
    }
}
