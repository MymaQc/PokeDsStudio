using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core.Randomizer;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Extra trainer options ("Dresseurs" card of the Randomizer tab).</summary>
public partial class RandomizerViewModel
{
    /// <summary>Number of Pokémon added (index = number).</summary>
    public static IReadOnlyList<string> TrainerExtraLabels { get; } = ["Aucun", "+1", "+2", "+3"];

    [ObservableProperty] private int _trainerExtraPokemon;
    [ObservableProperty] private int _trainerExtraPokemonImportant;
    [ObservableProperty] private int _trainerForceFullyEvolvedLevel;
    [ObservableProperty] private bool _hasTrainerDoubleBattles;
    [ObservableProperty] private bool _shouldRandomizeTrainerNames;
    [ObservableProperty] private bool _shouldRandomizeTrainerClassNames;
    [ObservableProperty] private bool _shouldIncludeImportantTrainerNames;
    [ObservableProperty] private int _trainerHeldItemsAddPercent;
    [ObservableProperty] private bool _shouldLimitHeldItemsToImportantTrainers;

    public bool ShowTrainerNamesOptions
    {
        get
        {
            return ShouldRandomizeTrainerNames || ShouldRandomizeTrainerClassNames;
        }
    }

    partial void OnShouldRandomizeTrainerNamesChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowTrainerNamesOptions));
    }

    partial void OnShouldRandomizeTrainerClassNamesChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowTrainerNamesOptions));
    }

    private RandomizerSettings WithTrainerExtras(RandomizerSettings s)
    {
        return s with
        {
            TrainerExtraPokemon = TrainerExtraPokemon,
            TrainerExtraPokemonImportant = TrainerExtraPokemonImportant,
            TrainerForceFullyEvolvedLevel = TrainerForceFullyEvolvedLevel,
            HasTrainerDoubleBattles = HasTrainerDoubleBattles,
            ShouldRandomizeTrainerNames = ShouldRandomizeTrainerNames,
            ShouldRandomizeTrainerClassNames = ShouldRandomizeTrainerClassNames,
            ShouldIncludeImportantTrainerNames = ShouldIncludeImportantTrainerNames,
            TrainerHeldItemsAddPercent = TrainerHeldItemsAddPercent,
            ShouldLimitHeldItemsToImportantTrainers = ShouldLimitHeldItemsToImportantTrainers,
        };
    }

    private void LoadTrainerExtras(RandomizerSettings s)
    {
        TrainerExtraPokemon = Math.Clamp(s.TrainerExtraPokemon, 0, RandomizerSettings.MaxTrainerExtraPokemon);
        TrainerExtraPokemonImportant = Math.Clamp(s.TrainerExtraPokemonImportant, 0, RandomizerSettings.MaxTrainerExtraPokemon);
        TrainerForceFullyEvolvedLevel = s.TrainerForceFullyEvolvedLevel;
        HasTrainerDoubleBattles = s.HasTrainerDoubleBattles;
        ShouldRandomizeTrainerNames = s.ShouldRandomizeTrainerNames;
        ShouldRandomizeTrainerClassNames = s.ShouldRandomizeTrainerClassNames;
        ShouldIncludeImportantTrainerNames = s.ShouldIncludeImportantTrainerNames;
        TrainerHeldItemsAddPercent = Math.Clamp(s.TrainerHeldItemsAddPercent, 0, 100);
        ShouldLimitHeldItemsToImportantTrainers = s.ShouldLimitHeldItemsToImportantTrainers;
    }
}
