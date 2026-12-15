using System.Text.Json.Serialization;
namespace PokeDsStudio.Core.Randomizer;

// Level caps by badge count (code tweak, Gen 4).
public sealed partial record RandomizerSettings
{
    /// <summary>
    /// Sets the level caps: a Pokémon at the cap matching the player's badges no longer gains
    /// experience. Default caps: level of the next Gym Leader's strongest Pokémon (computed AFTER the
    /// trainer randomization, so with their modified levels).
    /// </summary>
    [JsonPropertyName("LevelCaps")]
    public bool HasLevelCaps { get; init; }

    /// <summary>
    /// Custom caps (index = number of badges: 9 values, 17 for HGSS); empty = default caps.
    /// Ignored if their count does not match the game.
    /// </summary>
    public int[] LevelCapsCustom { get; init; } = [];
}
