using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Options for evolutions and learned moves (see RandomizerSettings.EvoMoves.cs).</summary>
public partial class RandomizerViewModel
{
    [ObservableProperty] private bool _evolutionsSameType;
    [ObservableProperty] private bool _evolutionsLimitThreeStages;
    [ObservableProperty] private bool _easierEvolutions;
    [ObservableProperty] private int _evolutionsMaxLevel = 40;
    [ObservableProperty] private bool _removeTimeBasedEvolutions;
    [ObservableProperty] private bool _movesetsReorderDamaging;
    [ObservableProperty] private bool _movesetsBanBrokenMoves;
    [ObservableProperty] private int _movesetsGoodDamagingPercent;

    /// <summary>The "same type" and "3 stages" options only apply to random evolutions.</summary>
    public bool EvolutionsRandomized => Evolutions != (int)EvolutionsMode.Unchanged;
    /// <summary>The banned moves and "good" moves options only apply to random moves.</summary>
    public bool MovesetsRandomized => Movesets is (int)MovesetsMode.Random or (int)MovesetsMode.PreferSameType;

    partial void OnEvolutionsChanged(int value) => OnPropertyChanged(nameof(EvolutionsRandomized));
    partial void OnMovesetsChanged(int value) => OnPropertyChanged(nameof(MovesetsRandomized));

    private RandomizerSettings WithEvoMoves(RandomizerSettings s) => s with
    {
        EvolutionsSameType = EvolutionsSameType,
        EvolutionsLimitThreeStages = EvolutionsLimitThreeStages,
        EvolutionsMaxLevel = EasierEvolutions ? Math.Clamp(EvolutionsMaxLevel, 2, 100) : 0,
        RemoveTimeBasedEvolutions = RemoveTimeBasedEvolutions,
        MovesetsReorderDamaging = MovesetsReorderDamaging,
        MovesetsBanBrokenMoves = MovesetsBanBrokenMoves,
        MovesetsGoodDamagingPercent = MovesetsGoodDamagingPercent,
    };

    private void LoadEvoMoves(RandomizerSettings s)
    {
        EvolutionsSameType = s.EvolutionsSameType;
        EvolutionsLimitThreeStages = s.EvolutionsLimitThreeStages;
        EasierEvolutions = s.EvolutionsMaxLevel > 0;
        EvolutionsMaxLevel = s.EvolutionsMaxLevel > 0 ? s.EvolutionsMaxLevel : 40;
        RemoveTimeBasedEvolutions = s.RemoveTimeBasedEvolutions;
        MovesetsReorderDamaging = s.MovesetsReorderDamaging;
        MovesetsBanBrokenMoves = s.MovesetsBanBrokenMoves;
        MovesetsGoodDamagingPercent = s.MovesetsGoodDamagingPercent;
    }
}
