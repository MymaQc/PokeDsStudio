using System.Text.Json.Serialization;
namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Extra options for evolutions and learned moves (inspired by Universal Pokemon Randomizer ZX).
/// All default values mean "disabled": an existing seed gives exactly the same ROM.
/// </summary>
public sealed partial record RandomizerSettings
{
    // --- Random evolutions ---

    /// <summary>
    /// Random evolutions: the new evolution shares at least one type with its pre-evolution
    /// (original types, before any type randomization).
    /// </summary>
    [JsonPropertyName("EvolutionsSameType")]
    public bool ShouldKeepEvolutionType { get; init; }

    /// <summary>Random evolutions: no line exceeds 3 stages (no A → B → C → D chain).</summary>
    [JsonPropertyName("EvolutionsLimitThreeStages")]
    public bool ShouldLimitEvolutionsToThreeStages { get; init; }

    // --- Evolutions (independent of randomization) ---

    /// <summary>
    /// Easier evolutions: maximum level of level-based evolutions (0 = unchanged; 40 recommended).
    /// An evolution into a species that still evolves is capped at 3/4 of that level (30 for 40),
    /// to keep a gap between the stages of a 3-stage line.
    /// </summary>
    public int EvolutionsMaxLevel { get; init; }

    /// <summary>
    /// Removes evolutions tied to the time of day: friendship day/night → friendship at any time
    /// (Eevee: Sun Stone for the "day" evolution, Moon Stone for the "night" evolution),
    /// held item day/night → held item day or night.
    /// </summary>
    [JsonPropertyName("RemoveTimeBasedEvolutions")]
    public bool ShouldRemoveTimeBasedEvolutions { get; init; }

    // --- Level-up moves ---

    /// <summary>
    /// The damaging moves of a list (random or original) are learned by increasing power;
    /// status moves keep their place.
    /// </summary>
    [JsonPropertyName("MovesetsReorderDamaging")]
    public bool ShouldReorderDamagingMoves { get; init; }

    /// <summary>
    /// Random moves: never an "unbalanced" move — fixed damage early in the game
    /// (Sonic Boom, Dragon Rage) or one-hit KOs (Guillotine, Horn Drill, Fissure, Sheer Cold).
    /// </summary>
    [JsonPropertyName("MovesetsBanBrokenMoves")]
    public bool ShouldBanBrokenMoves { get; init; }

    /// <summary>
    /// Random moves: share (0-100%) of the drawn moves that are "good" damaging moves
    /// (power ≥ 100, or ≥ 50 with accuracy ≥ 90%). 0 = disabled.
    /// </summary>
    public int MovesetsGoodDamagingPercent { get; init; }
}
