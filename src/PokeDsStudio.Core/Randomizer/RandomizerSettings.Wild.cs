using System.Text.Json.Serialization;
namespace PokeDsStudio.Core.Randomizer;

// Extra options for wild Pokémon and items.
public sealed partial record RandomizerSettings
{
    /// <summary>
    /// Themed areas: each area (route, cave…) is assigned a randomly drawn type, and all its wild Pokémon are of
    /// that type ("Random" and "1-to-1 per area" modes; no effect in "global 1-to-1").
    /// </summary>
    [JsonPropertyName("WildTypeThemedAreas")]
    public bool HasWildTypeThemedAreas { get; init; }

    /// <summary>Items found by the Pickup Ability drawn at random (ordinary items, no rare items or TMs).</summary>
    [JsonPropertyName("RandomizePickupItems")]
    public bool ShouldRandomizePickupItems { get; init; }

    /// <summary>
    /// B2W2: Hidden Grotto Pokémon drawn at random (same rules as wild ones: legendaries excluded if requested,
    /// similar strength, levels adjusted by <see cref="WildLevelPercent"/>).
    /// </summary>
    [JsonPropertyName("RandomizeHiddenGrottoes")]
    public bool ShouldRandomizeHiddenGrottoes { get; init; }
}
