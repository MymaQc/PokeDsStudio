using System.Text.Json.Serialization;
namespace PokeDsStudio.Core.Randomizer;

// Battle facilities (Battle Tower in Gen 4, Battle Subway in Gen 5).
public sealed partial record RandomizerSettings
{
    /// <summary>
    /// Each Pokémon set of the battle facilities receives a randomly drawn species (form 0), moves
    /// it can learn (by level or by TM/HM) and an item drawn from those of the original sets.
    /// Nature and EVs are kept.
    /// </summary>
    [JsonPropertyName("RandomizeFacilityPokemon")]
    public bool ShouldRandomizeFacilityPokemon { get; init; }

    /// <summary>Species of comparable strength (base stat total) to that of the original set.</summary>
    [JsonPropertyName("FacilitySimilarStrength")]
    public bool ShouldFacilitiesKeepSimilarStrength { get; init; }
}
