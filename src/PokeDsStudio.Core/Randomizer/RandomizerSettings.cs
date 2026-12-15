using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>Way base stats are randomized.</summary>
public enum BaseStatsMode
{
    /// <summary>Base stats are left as they are.</summary>
    Unchanged,
    /// <summary>Base stats are shuffled among the six stats.</summary>
    Shuffle,
    /// <summary>Base stats are random but the total is kept.</summary>
    RandomKeepTotal,
}
/// <summary>Way types are randomized.</summary>
public enum TypesMode
{
    /// <summary>Types are left as they are.</summary>
    Unchanged,
    /// <summary>Types are random.</summary>
    Random,
}
/// <summary>Way Abilities are randomized.</summary>
public enum AbilitiesMode
{
    /// <summary>Abilities are left as they are.</summary>
    Unchanged,
    /// <summary>Abilities are random.</summary>
    Random,
}
/// <summary>Way TM/HM compatibility is randomized.</summary>
public enum TmCompatibilityMode
{
    /// <summary>Compatibility is left as it is.</summary>
    Unchanged,
    /// <summary>Compatibility is random.</summary>
    Random,
    /// <summary>Random compatibility that favors moves of the species' types.</summary>
    PreferSameType,
    /// <summary>Every species can learn every TM/HM.</summary>
    Full,
}
/// <summary>Way starters are chosen.</summary>
public enum StartersMode
{
    /// <summary>Starters are left as they are.</summary>
    Unchanged,
    /// <summary>Starters are random.</summary>
    Random,
    /// <summary>Starters are random three-stage evolution lines.</summary>
    RandomThreeStage,
    /// <summary>Starters are chosen by the user.</summary>
    Custom,
}
/// <summary>Way TM moves are randomized.</summary>
public enum TmMovesMode
{
    /// <summary>TM moves are left as they are.</summary>
    Unchanged,
    /// <summary>TM moves are random.</summary>
    Random,
}
/// <summary>Way evolutions are randomized.</summary>
public enum EvolutionsMode
{
    /// <summary>Evolutions are left as they are.</summary>
    Unchanged,
    /// <summary>Evolutions are random.</summary>
    Random,
    /// <summary>Evolutions are random but with similar base stat totals.</summary>
    RandomSimilarStrength,
}
/// <summary>Way level-up movesets are randomized.</summary>
public enum MovesetsMode
{
    /// <summary>Movesets are left as they are.</summary>
    Unchanged,
    /// <summary>Movesets are random.</summary>
    Random,
    /// <summary>Random movesets that favor moves of the species' types.</summary>
    PreferSameType,
    /// <summary>Every species only learns Metronome.</summary>
    MetronomeOnly,
}
/// <summary>Way trainers' Pokémon are randomized.</summary>
public enum TrainerPokemonMode
{
    /// <summary>Trainers' Pokémon are left as they are.</summary>
    Unchanged,
    /// <summary>Trainers' Pokémon are random.</summary>
    Random,
    /// <summary>Random Pokémon that keep the trainer's type theme.</summary>
    KeepTypeTheme,
}
/// <summary>Way wild Pokémon are randomized.</summary>
public enum WildPokemonMode
{
    /// <summary>Wild Pokémon are left as they are.</summary>
    Unchanged,
    /// <summary>Wild Pokémon are random.</summary>
    Random,
    /// <summary>Each species of an area is replaced by one other species within that area.</summary>
    AreaOneToOne,
    /// <summary>Each species is replaced by one other species everywhere in the game.</summary>
    GlobalOneToOne,
}

/// <summary>
/// Randomizer settings. Serializable to JSON and to a compact "share code", so that
/// two players get exactly the same ROM from the same seed and the same settings.
/// Partial: each family of options can live in its own file (RandomizerSettings.*.cs).
/// </summary>
public sealed partial record RandomizerSettings
{
    /// <summary>Seed: same seed + same settings + same ROM = same result.</summary>
    public long Seed { get; init; } = Random.Shared.NextInt64(1, 1_000_000_000_000);

    // --- Pokémon traits ---
    /// <summary>How base stats are randomized.</summary>
    public BaseStatsMode BaseStats { get; init; } = BaseStatsMode.Unchanged;

    /// <summary>True if evolutions share the randomized base stats of their pre-evolution.</summary>
    [JsonPropertyName("BaseStatsFollowEvolutions")]
    public bool ShouldBaseStatsFollowEvolutions { get; init; } = true;

    /// <summary>How types are randomized.</summary>
    public TypesMode Types { get; init; } = TypesMode.Unchanged;

    /// <summary>True if evolutions follow the randomized types of their pre-evolution.</summary>
    [JsonPropertyName("TypesFollowEvolutions")]
    public bool ShouldTypesFollowEvolutions { get; init; } = true;

    /// <summary>Probability (0-100) that a randomized Pokémon has two types.</summary>
    public int DualTypePercent { get; init; } = 50;

    /// <summary>How Abilities are randomized.</summary>
    public AbilitiesMode Abilities { get; init; } = AbilitiesMode.Unchanged;

    /// <summary>True if evolutions follow the randomized Abilities of their pre-evolution.</summary>
    [JsonPropertyName("AbilitiesFollowEvolutions")]
    public bool ShouldAbilitiesFollowEvolutions { get; init; } = true;

    /// <summary>True if Wonder Guard is excluded from random Abilities.</summary>
    [JsonPropertyName("BanWonderGuard")]
    public bool ShouldBanWonderGuard { get; init; } = true;

    /// <summary>True if Abilities that trap the opponent are excluded from random Abilities.</summary>
    [JsonPropertyName("BanTrappingAbilities")]
    public bool ShouldBanTrappingAbilities { get; init; } = true;

    /// <summary>True if Abilities that harm their owner are excluded from random Abilities.</summary>
    [JsonPropertyName("BanNegativeAbilities")]
    public bool ShouldBanNegativeAbilities { get; init; } = true;

    // --- TMs/HMs ---
    /// <summary>Moves taught by TMs (HMs never change).</summary>
    public TmMovesMode TmMoves { get; init; } = TmMovesMode.Unchanged;

    /// <summary>How TM/HM compatibility is randomized.</summary>
    public TmCompatibilityMode TmCompatibility { get; init; } = TmCompatibilityMode.Unchanged;

    /// <summary>Probability (0-100) of compatibility in random mode.</summary>
    public int TmCompatibilityPercent { get; init; } = 50;

    // --- Starters (Gen 4) ---
    /// <summary>How starters are chosen.</summary>
    public StartersMode Starters { get; init; } = StartersMode.Unchanged;

    /// <summary>Species chosen in custom mode (3 National Pokédex numbers).</summary>
    public int[] CustomStarters { get; init; } = [];

    // --- Evolutions ---
    /// <summary>How evolutions are randomized.</summary>
    public EvolutionsMode Evolutions { get; init; } = EvolutionsMode.Unchanged;

    /// <summary>
    /// Evolutions that are impossible without a 2nd player made possible: trade → level 37, trade with item →
    /// level up holding the item, Karrablast/Shelmet → level with the other in the party, locations absent from HGSS.
    /// </summary>
    [JsonPropertyName("FixImpossibleEvolutions")]
    public bool ShouldFixImpossibleEvolutions { get; init; }

    /// <summary>An evolution cannot have lower stats than its pre-evolution (within 10%).</summary>
    [JsonPropertyName("EvolutionsNoWeaker")]
    public bool ShouldAvoidWeakerEvolutions { get; init; } = true;

    // --- Level-up moves ---
    /// <summary>How level-up movesets are randomized.</summary>
    public MovesetsMode Movesets { get; init; } = MovesetsMode.Unchanged;

    /// <summary>Guarantees at least one damaging move at level 1 (otherwise some starts are impossible).</summary>
    [JsonPropertyName("MovesetsGuaranteeDamagingStart")]
    public bool ShouldGuaranteeDamagingStart { get; init; } = true;

    // --- Wild Pokémon ---
    /// <summary>How wild Pokémon are randomized.</summary>
    public WildPokemonMode WildPokemon { get; init; } = WildPokemonMode.Unchanged;

    /// <summary>Replaces with Pokémon of comparable power (stat total within ±15%).</summary>
    [JsonPropertyName("WildSimilarStrength")]
    public bool ShouldWildPokemonKeepSimilarStrength { get; init; } = true;

    /// <summary>True if legendary Pokémon are excluded from wild encounters.</summary>
    [JsonPropertyName("WildNoLegendaries")]
    public bool ShouldExcludeWildLegendaries { get; init; } = true;

    /// <summary>Level multiplier for wild Pokémon, in % (100 = unchanged).</summary>
    public int WildLevelPercent { get; init; } = 100;

    /// <summary>"Catch 'em all": every species appears at least once before another one repeats
    /// (Random and 1-to-1 per area modes; the global 1-to-1 mode already guarantees it).</summary>
    [JsonPropertyName("WildCatchEmAll")]
    public bool ShouldMakeAllSpeciesCatchable { get; init; }

    // --- Trainers ---
    /// <summary>How trainers' Pokémon are randomized.</summary>
    public TrainerPokemonMode TrainerPokemon { get; init; } = TrainerPokemonMode.Unchanged;

    /// <summary>True if replacement trainer Pokémon have a similar strength to the original ones.</summary>
    [JsonPropertyName("TrainerSimilarStrength")]
    public bool ShouldTrainersKeepSimilarStrength { get; init; } = true;

    /// <summary>True if legendary Pokémon are excluded from trainer teams.</summary>
    [JsonPropertyName("TrainerNoLegendaries")]
    public bool ShouldExcludeTrainerLegendaries { get; init; } = true;

    /// <summary>Level multiplier for trainers' Pokémon, in % (100 = unchanged).</summary>
    public int TrainerLevelPercent { get; init; } = 100;

    // --- Items ---
    /// <summary>How found items are randomized.</summary>
    public FieldItemsMode FieldItems { get; init; } = FieldItemsMode.Unchanged;

    /// <summary>A TM on the ground stays a TM (and no other item becomes a TM).</summary>
    [JsonPropertyName("FieldItemsKeepTms")]
    public bool ShouldKeepFieldItemTms { get; init; } = true;

    /// <summary>How shop items are randomized.</summary>
    public ShopItemsMode ShopItems { get; init; } = ShopItemsMode.Unchanged;

    /// <summary>True if the held items of wild Pokémon are randomized.</summary>
    [JsonPropertyName("RandomizeWildHeldItems")]
    public bool ShouldRandomizeWildHeldItems { get; init; }

    /// <summary>True if the held items of trainers' Pokémon are randomized.</summary>
    [JsonPropertyName("RandomizeTrainerHeldItems")]
    public bool ShouldRandomizeTrainerHeldItems { get; init; }

    // --- Static Pokémon and rivals ---
    /// <summary>How static Pokémon are randomized.</summary>
    public StaticPokemonMode StaticPokemon { get; init; } = StaticPokemonMode.Unchanged;

    /// <summary>Level multiplier for static Pokémon, in % (100 = unchanged).</summary>
    public int StaticLevelPercent { get; init; } = 100;

    /// <summary>Rivals' Pokémon from a starter line follow the new starters.</summary>
    [JsonPropertyName("RivalCarriesStarter")]
    public bool ShouldRivalCarryStarter { get; init; }

    // --- In-game trades and move tutors ---
    /// <summary>How in-game trades are randomized.</summary>
    public InGameTradesMode InGameTrades { get; init; } = InGameTradesMode.Unchanged;

    /// <summary>True if in-game trade Pokémon get random nicknames.</summary>
    [JsonPropertyName("TradesRandomNicknames")]
    public bool ShouldRandomizeTradeNicknames { get; init; } = true;

    /// <summary>True if in-game trades get random original trainer names.</summary>
    [JsonPropertyName("TradesRandomOtNames")]
    public bool ShouldRandomizeTradeOtNames { get; init; }

    /// <summary>True if in-game trade Pokémon get random IVs.</summary>
    [JsonPropertyName("TradesRandomIvs")]
    public bool ShouldRandomizeTradeIvs { get; init; }

    /// <summary>True if in-game trade Pokémon get random held items.</summary>
    [JsonPropertyName("TradesRandomItems")]
    public bool ShouldRandomizeTradeItems { get; init; }

    /// <summary>How move tutor moves are randomized.</summary>
    public TutorMovesMode TutorMoves { get; init; } = TutorMovesMode.Unchanged;

    /// <summary>The tutors' field moves (Rock Smash, Draco Meteor…) stay in place.</summary>
    [JsonPropertyName("TutorKeepFieldMoves")]
    public bool ShouldKeepTutorFieldMoves { get; init; } = true;

    /// <summary>How move tutor compatibility is randomized.</summary>
    public TmCompatibilityMode TutorCompatibility { get; init; } = TmCompatibilityMode.Unchanged;

    /// <summary>Percentage of compatible species for tutors in random compatibility modes, from 0 to 100.</summary>
    public int TutorCompatibilityPercent { get; init; } = 50;

    // --- Miscellaneous ---
    /// <summary>Minimum catch rate (0 = unchanged; 255 = near-guaranteed capture).</summary>
    public int MinimumCatchRate { get; init; }

    /// <summary>Shiny rate: 1 chance in N (0 = unchanged; see
    /// <see cref="PokeDsStudio.Core.Pokemon.ShinyRate"/>).</summary>
    public int ShinyOdds { get; init; }

    /// <summary>Growth speed in % (0 = unchanged; 200 = twice as fast; see
    /// <see cref="PokeDsStudio.Core.Tweaks.ExperienceRate"/>).</summary>
    public int ExperiencePercent { get; init; }

    /// <summary>Gen 4 and 5: text is displayed all at once (see
    /// <see cref="PokeDsStudio.Core.Tweaks.InstantText"/>).</summary>
    [JsonPropertyName("InstantText")]
    public bool HasInstantText { get; init; }

    /// <summary>Gen 4: TMs are no longer consumed after use.</summary>
    [JsonPropertyName("ReusableTms")]
    public bool HasReusableTms { get; init; }

    /// <summary>Gen 4 and 5: the Pokédex received is directly the National Pokédex.</summary>
    [JsonPropertyName("NationalDexAtStart")]
    public bool HasNationalDexAtStart { get; init; }

    // --- Allowed species (wild, trainers, starters, static Pokémon, trades) ---
    /// <summary>Allowed generations (1 to 5); empty = all. Example: [1] for "Gen 1 Pokémon only".</summary>
    public int[] AllowedGenerations { get; init; } = [];

    /// <summary>
    /// Imposed type ("Monotype"): only species of that type (after type randomization).
    /// -1 = none; <see cref="RandomMonotype"/> = a type drawn at random from the seed.
    /// </summary>
    public int MonotypeType { get; init; } = -1;

    /// <summary>Value of the monotype setting that means a type drawn at random from the seed.</summary>
    public const int RandomMonotype = -2;

    private static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Serializes the settings to JSON.</summary>
    public string ToJson()
    {
        return JsonSerializer.Serialize(this, s_json);
    }

    /// <summary>
    /// Seeds of a batch randomization, derived from the starting seed (the first is the seed itself):
    /// the whole batch is reproducible from a single seed.
    /// </summary>
    public static long[] BatchSeeds(long seed, int count)
    {
        var rng = new Random(unchecked((int)(seed ^ (seed >> 32))) ^ 0x5EED);
        long[] seeds = new long[count];
        if (count > 0)
        {
            seeds[0] = seed;
        }

        for (int i = 1; i < count; i++)
        {
            seeds[i] = rng.NextInt64(1, 1_000_000_000_000);
        }

        return seeds;
    }

    /// <summary>Value equality, arrays included (two equal settings give the same ROM).</summary>
    public bool Equals(RandomizerSettings? other)
    {
        return other is not null && ToJson() == other.ToJson();
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return ToJson().GetHashCode();
    }

    /// <summary>Reads settings from JSON, returning default settings if the result is null.</summary>
    public static RandomizerSettings FromJson(string json)
    {
        return JsonSerializer.Deserialize<RandomizerSettings>(json, s_json) ?? new RandomizerSettings();
    }

    /// <summary>
    /// Share code: compressed JSON (Deflate) in URL-safe Base64. Only the options that differ from the default
    /// values are included (the seed always), to keep the code short; when reading, absent options
    /// take their default value.
    /// </summary>
    public string ToShareCode()
    {
        var compact = new JsonSerializerOptions(s_json) { WriteIndented = false };
        JsonObject mine = JsonSerializer.SerializeToNode(this, compact)!.AsObject();
        JsonObject defaults = JsonSerializer.SerializeToNode(new RandomizerSettings(), compact)!.AsObject();
        foreach ((string key, JsonNode? value) in defaults)
        {
            if (key != nameof(Seed) && System.Text.Json.Nodes.JsonNode.DeepEquals(mine[key], value))
            {
                mine.Remove(key);
            }
        }

        byte[] bytes = Encoding.UTF8.GetBytes(mine.ToJsonString(compact));
        using (var ms = new MemoryStream())
        {
            using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                z.Write(bytes);
            }

            return "PDS1-" + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }

    /// <summary>Decodes settings from a share code starting with PDS1-; throws FormatException if invalid.</summary>
    public static RandomizerSettings FromShareCode(string code)
    {
        code = code.Trim();
        if (!code.StartsWith("PDS1-", StringComparison.Ordinal))
        {
            throw new FormatException("Code de partage invalide (préfixe PDS1- attendu).");
        }

        string b64 = code[5..].Replace('-', '+').Replace('_', '/');
        b64 += new string('=', (4 - b64.Length % 4) % 4);
        using (var input = new DeflateStream(new MemoryStream(Convert.FromBase64String(b64)), CompressionMode.Decompress))
        {
            using (var reader = new StreamReader(input, Encoding.UTF8))
            {
                return FromJson(reader.ReadToEnd());
            }
        }
    }
}
