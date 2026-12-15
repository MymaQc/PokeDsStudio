using System.Text.Json.Serialization;
namespace PokeDsStudio.Core.Randomizer;

// Progression: evolutions for everyone, added held items, difficulty curve (ProgressionSteps.cs).
public sealed partial record RandomizerSettings
{
    /// <summary>
    /// "Everyone evolves": each Pokémon that does not evolve (except legendaries) receives a level-based evolution
    /// into a stronger species that has no pre-evolution (a single pre-evolution per species, never a loop).
    /// </summary>
    [JsonPropertyName("EveryoneEvolves")]
    public bool ShouldEveryoneEvolve { get; init; }

    /// <summary>
    /// Percentage of species WITHOUT a wild held item that receive one (common slot, 50%);
    /// 0 = none. Independent of <see cref="ShouldRandomizeWildHeldItems"/> (which changes items already present).
    /// </summary>
    public int WildHeldItemsAddPercent { get; init; }

    /// <summary>
    /// Progressive difficulty curve: levels of trainers' Pokémon multiplied by a percentage that goes from
    /// <see cref="DifficultyStartPercent"/> (before the 1st badge) to <see cref="DifficultyEndPercent"/> (League),
    /// depending on the estimated progress of each trainer (see <see cref="Trainers.DifficultyCurve"/>). 100 / 100 = no
    /// effect. </summary>
    public int DifficultyStartPercent { get; init; } = 100;

    /// <inheritdoc cref="DifficultyStartPercent"/>
    public int DifficultyEndPercent { get; init; } = 100;

    /// <summary>
    /// Starting items (see <see cref="Items.StartingItems"/>): item no. and quantity in sequence
    /// (50, 99, 1, 5 = 99 × item 50 and 5 × item 1); empty = unchanged.
    /// </summary>
    public int[] StartingItems { get; init; } = [];

    /// <summary>Pokérus is caught from the very first battle (see <see cref="Tweaks.FrequentPokerus"/>).</summary>
    [JsonPropertyName("FrequentPokerus")]
    public bool HasFrequentPokerus { get; init; }

    /// <summary>B2W2: Easy and Challenge Modes (see <see cref="Tweaks.DifficultyMode"/>).</summary>
    public Tweaks.DifficultySetting DifficultyMode { get; init; }
}
