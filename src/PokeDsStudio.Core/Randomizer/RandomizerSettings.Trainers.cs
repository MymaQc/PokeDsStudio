using System.Text.Json.Serialization;
namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Extra trainer options (inspired by Universal Pokemon Randomizer ZX). All disabled by
/// default: without them, a seed gives exactly the same ROM as before they were added.
/// </summary>
public sealed partial record RandomizerSettings
{
    /// <summary>Largest number of Pokémon that can be added to a team.</summary>
    public const int MaxTrainerExtraPokemon = 3;

    /// <summary>
    /// Pokémon added to the teams of ordinary trainers (0 to 3; a team never exceeds 6 Pokémon, nor 3
    /// for trainers in multi battles). The newcomers have the team's average level and
    /// follow the same rules as the "Trainers" step (type theme, power, legendaries, restrictions).
    /// </summary>
    public int TrainerExtraPokemon { get; init; }

    /// <summary>
    /// Pokémon added to the teams of important trainers (Gym Leaders, Elite Four, Champion, rivals,
    /// team bosses and commanders), from 0 to 3. The first battles against a rival (a single Pokémon) are spared.
    /// </summary>
    public int TrainerExtraPokemonImportant { get; init; }

    /// <summary>
    /// Level from which trainers' Pokémon are at their final evolution stage (0 = disabled).
    /// If the line splits (Eevee, Wurmple…), a branch is drawn at random.
    /// </summary>
    public int TrainerForceFullyEvolvedLevel { get; init; }

    /// <summary>
    /// All battles against trainers with at least 2 Pokémon are double battles (after the optional addition of
    /// Pokémon). Partners and scripted multi battles are not touched; the game code
    /// is tweaked as in UPR so that a single trainer can challenge you to a double battle.
    /// </summary>
    [JsonPropertyName("TrainerDoubleBattles")]
    public bool HasTrainerDoubleBattles { get; init; }

    /// <summary>The game's trainer names are shuffled among themselves (no name from outside the ROM).</summary>
    [JsonPropertyName("TrainerRandomNames")]
    public bool ShouldRandomizeTrainerNames { get; init; }

    /// <summary>The trainer class names (Youngster, Hiker…) are shuffled among themselves.</summary>
    [JsonPropertyName("TrainerRandomClassNames")]
    public bool ShouldRandomizeTrainerClassNames { get; init; }

    /// <summary>
    /// The names of important characters (rivals, Gym Leaders, Elite Four…) and of their classes are shuffled
    /// too. Disabled: they stay as in the story.
    /// </summary>
    [JsonPropertyName("TrainerNamesIncludeImportant")]
    public bool ShouldIncludeImportantTrainerNames { get; init; }

    /// <summary>
    /// Chance (0 to 100%) that a trainer's Pokémon without an item receives one, useful in battle (see
    /// <see cref="Items.BattleItems"/>): general item, one for its type or one for its species. Original items are
    /// kept. </summary>
    public int TrainerHeldItemsAddPercent { get; init; }

    /// <summary>Held items added only to important trainers (Gym Leaders, Elite Four, rivals, team bosses).</summary>
    [JsonPropertyName("TrainerHeldItemsImportantOnly")]
    public bool ShouldLimitHeldItemsToImportantTrainers { get; init; }
}
