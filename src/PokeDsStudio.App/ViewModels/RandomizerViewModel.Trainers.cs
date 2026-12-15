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
    [ObservableProperty] private bool _trainerDoubleBattles;
    [ObservableProperty] private bool _trainerRandomNames;
    [ObservableProperty] private bool _trainerRandomClassNames;
    [ObservableProperty] private bool _trainerNamesIncludeImportant;
    [ObservableProperty] private int _trainerHeldItemsAddPercent;
    [ObservableProperty] private bool _trainerHeldItemsImportantOnly;

    public bool ShowTrainerNamesOptions => TrainerRandomNames || TrainerRandomClassNames;

    partial void OnTrainerRandomNamesChanged(bool value) => OnPropertyChanged(nameof(ShowTrainerNamesOptions));
    partial void OnTrainerRandomClassNamesChanged(bool value) => OnPropertyChanged(nameof(ShowTrainerNamesOptions));

    private RandomizerSettings WithTrainerExtras(RandomizerSettings s) => s with
    {
        TrainerExtraPokemon = TrainerExtraPokemon,
        TrainerExtraPokemonImportant = TrainerExtraPokemonImportant,
        TrainerForceFullyEvolvedLevel = TrainerForceFullyEvolvedLevel,
        TrainerDoubleBattles = TrainerDoubleBattles,
        TrainerRandomNames = TrainerRandomNames,
        TrainerRandomClassNames = TrainerRandomClassNames,
        TrainerNamesIncludeImportant = TrainerNamesIncludeImportant,
        TrainerHeldItemsAddPercent = TrainerHeldItemsAddPercent,
        TrainerHeldItemsImportantOnly = TrainerHeldItemsImportantOnly,
    };

    private void LoadTrainerExtras(RandomizerSettings s)
    {
        TrainerExtraPokemon = Math.Clamp(s.TrainerExtraPokemon, 0, RandomizerSettings.MaxTrainerExtraPokemon);
        TrainerExtraPokemonImportant = Math.Clamp(s.TrainerExtraPokemonImportant, 0, RandomizerSettings.MaxTrainerExtraPokemon);
        TrainerForceFullyEvolvedLevel = s.TrainerForceFullyEvolvedLevel;
        TrainerDoubleBattles = s.TrainerDoubleBattles;
        TrainerRandomNames = s.TrainerRandomNames;
        TrainerRandomClassNames = s.TrainerRandomClassNames;
        TrainerNamesIncludeImportant = s.TrainerNamesIncludeImportant;
        TrainerHeldItemsAddPercent = Math.Clamp(s.TrainerHeldItemsAddPercent, 0, 100);
        TrainerHeldItemsImportantOnly = s.TrainerHeldItemsImportantOnly;
    }
}
