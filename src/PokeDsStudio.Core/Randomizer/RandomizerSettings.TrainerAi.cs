using System.Text.Json.Serialization;
namespace PokeDsStudio.Core.Randomizer;

// Trainer AI.
public sealed partial record RandomizerSettings
{
    /// <summary>
    /// "Expert AI everywhere": each trainer receives the basic, move-evaluation and
    /// expert AI flags (those of the HGSS and BW Gym Leaders), in addition to their own. Gen 5 tutorial battles do not
    /// change. </summary>
    [JsonPropertyName("TrainersSmartAi")]
    public bool HasSmartTrainerAi { get; init; }
}
