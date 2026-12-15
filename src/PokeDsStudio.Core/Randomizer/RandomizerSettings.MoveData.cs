using System.Text.Json.Serialization;
namespace PokeDsStudio.Core.Randomizer;

// Move data: power, accuracy, PP, type, category, and update to a recent generation.
public sealed partial record RandomizerSettings
{
    /// <summary>Random power for damaging moves (20 to 150, multi-hit moves scaled accordingly).</summary>
    [JsonPropertyName("RandomizeMovePower")]
    public bool ShouldRandomizeMovePower { get; init; }

    /// <summary>Random accuracy (50 to 100%); moves that never miss and one-hit KOs do not change.</summary>
    [JsonPropertyName("RandomizeMoveAccuracy")]
    public bool ShouldRandomizeMoveAccuracy { get; init; }

    /// <summary>Random PP (5 to 40, in steps of 5).</summary>
    [JsonPropertyName("RandomizeMovePP")]
    public bool ShouldRandomizeMovePP { get; init; }

    /// <summary>Random move types (except Struggle).</summary>
    [JsonPropertyName("RandomizeMoveTypes")]
    public bool ShouldRandomizeMoveTypes { get; init; }

    /// <summary>Random physical/special category for damaging moves.</summary>
    [JsonPropertyName("RandomizeMoveCategories")]
    public bool ShouldRandomizeMoveCategories { get; init; }

    /// <summary>
    /// Sets the moves to the values of a more recent generation (power, accuracy, PP, type): 0 = unchanged,
    /// otherwise the target generation (6 to 9). Applied before the move randomization.
    /// </summary>
    public int UpdateMovesGeneration { get; init; }

    /// <summary>
    /// Sets the base stats to the values of a more recent generation: 0 = unchanged, otherwise the target generation (6
    /// to 9). Applied before the stat randomization.
    /// </summary>
    public int UpdateBaseStatsGeneration { get; init; }
}
