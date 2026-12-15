using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PokeDsStudio.Core.Randomizer;

public enum BaseStatsMode { Unchanged, Shuffle, RandomKeepTotal }
public enum TypesMode { Unchanged, Random }
public enum AbilitiesMode { Unchanged, Random }
public enum TmCompatibilityMode { Unchanged, Random, PreferSameType, Full }
public enum StartersMode { Unchanged, Random, RandomThreeStage, Custom }
public enum TmMovesMode { Unchanged, Random }
public enum EvolutionsMode { Unchanged, Random, RandomSimilarStrength }
public enum MovesetsMode { Unchanged, Random, PreferSameType, MetronomeOnly }
public enum TrainerPokemonMode { Unchanged, Random, KeepTypeTheme }
public enum WildPokemonMode { Unchanged, Random, AreaOneToOne, GlobalOneToOne }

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
    public BaseStatsMode BaseStats { get; init; } = BaseStatsMode.Unchanged;
    public bool BaseStatsFollowEvolutions { get; init; } = true;
    public TypesMode Types { get; init; } = TypesMode.Unchanged;
    public bool TypesFollowEvolutions { get; init; } = true;
    /// <summary>Probability (0-100) that a randomized Pokémon has two types.</summary>
    public int DualTypePercent { get; init; } = 50;
    public AbilitiesMode Abilities { get; init; } = AbilitiesMode.Unchanged;
    public bool AbilitiesFollowEvolutions { get; init; } = true;
    public bool BanWonderGuard { get; init; } = true;
    public bool BanTrappingAbilities { get; init; } = true;
    public bool BanNegativeAbilities { get; init; } = true;

    // --- TMs/HMs ---
    /// <summary>Moves taught by TMs (HMs never change).</summary>
    public TmMovesMode TmMoves { get; init; } = TmMovesMode.Unchanged;
    public TmCompatibilityMode TmCompatibility { get; init; } = TmCompatibilityMode.Unchanged;
    /// <summary>Probability (0-100) of compatibility in random mode.</summary>
    public int TmCompatibilityPercent { get; init; } = 50;

    // --- Starters (Gen 4) ---
    public StartersMode Starters { get; init; } = StartersMode.Unchanged;
    /// <summary>Species chosen in custom mode (3 National Pokédex numbers).</summary>
    public int[] CustomStarters { get; init; } = [];

    // --- Evolutions ---
    public EvolutionsMode Evolutions { get; init; } = EvolutionsMode.Unchanged;
    /// <summary>
    /// Evolutions that are impossible without a 2nd player made possible: trade → level 37, trade with item →
    /// level up holding the item, Karrablast/Shelmet → level with the other in the party, locations absent from HGSS.
    /// </summary>
    public bool FixImpossibleEvolutions { get; init; }
    /// <summary>An evolution cannot have lower stats than its pre-evolution (within 10%).</summary>
    public bool EvolutionsNoWeaker { get; init; } = true;

    // --- Level-up moves ---
    public MovesetsMode Movesets { get; init; } = MovesetsMode.Unchanged;
    /// <summary>Guarantees at least one damaging move at level 1 (otherwise some starts are impossible).</summary>
    public bool MovesetsGuaranteeDamagingStart { get; init; } = true;

    // --- Wild Pokémon ---
    public WildPokemonMode WildPokemon { get; init; } = WildPokemonMode.Unchanged;
    /// <summary>Replaces with Pokémon of comparable power (stat total within ±15%).</summary>
    public bool WildSimilarStrength { get; init; } = true;
    public bool WildNoLegendaries { get; init; } = true;
    /// <summary>Level multiplier for wild Pokémon, in % (100 = unchanged).</summary>
    public int WildLevelPercent { get; init; } = 100;
    /// <summary>"Catch 'em all": every species appears at least once before another one repeats
    /// (Random and 1-to-1 per area modes; the global 1-to-1 mode already guarantees it).</summary>
    public bool WildCatchEmAll { get; init; }

    // --- Trainers ---
    public TrainerPokemonMode TrainerPokemon { get; init; } = TrainerPokemonMode.Unchanged;
    public bool TrainerSimilarStrength { get; init; } = true;
    public bool TrainerNoLegendaries { get; init; } = true;
    /// <summary>Level multiplier for trainers' Pokémon, in % (100 = unchanged).</summary>
    public int TrainerLevelPercent { get; init; } = 100;

    // --- Items ---
    public FieldItemsMode FieldItems { get; init; } = FieldItemsMode.Unchanged;
    /// <summary>A TM on the ground stays a TM (and no other item becomes a TM).</summary>
    public bool FieldItemsKeepTms { get; init; } = true;
    public ShopItemsMode ShopItems { get; init; } = ShopItemsMode.Unchanged;
    public bool RandomizeWildHeldItems { get; init; }
    public bool RandomizeTrainerHeldItems { get; init; }

    // --- Static Pokémon and rivals ---
    public StaticPokemonMode StaticPokemon { get; init; } = StaticPokemonMode.Unchanged;
    /// <summary>Level multiplier for static Pokémon, in % (100 = unchanged).</summary>
    public int StaticLevelPercent { get; init; } = 100;
    /// <summary>Rivals' Pokémon from a starter line follow the new starters.</summary>
    public bool RivalCarriesStarter { get; init; }

    // --- In-game trades and move tutors ---
    public InGameTradesMode InGameTrades { get; init; } = InGameTradesMode.Unchanged;
    public bool TradesRandomNicknames { get; init; } = true;
    public bool TradesRandomOtNames { get; init; }
    public bool TradesRandomIvs { get; init; }
    public bool TradesRandomItems { get; init; }
    public TutorMovesMode TutorMoves { get; init; } = TutorMovesMode.Unchanged;
    /// <summary>The tutors' field moves (Rock Smash, Draco Meteor…) stay in place.</summary>
    public bool TutorKeepFieldMoves { get; init; } = true;
    public TmCompatibilityMode TutorCompatibility { get; init; } = TmCompatibilityMode.Unchanged;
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
    public bool InstantText { get; init; }
    /// <summary>Gen 4: TMs are no longer consumed after use.</summary>
    public bool ReusableTms { get; init; }
    /// <summary>Gen 4 and 5: the Pokédex received is directly the National Pokédex.</summary>
    public bool NationalDexAtStart { get; init; }

    // --- Allowed species (wild, trainers, starters, static Pokémon, trades) ---
    /// <summary>Allowed generations (1 to 5); empty = all. Example: [1] for "Gen 1 Pokémon only".</summary>
    public int[] AllowedGenerations { get; init; } = [];
    /// <summary>
    /// Imposed type ("Monotype"): only species of that type (after type randomization).
    /// -1 = none; <see cref="RandomMonotype"/> = a type drawn at random from the seed.
    /// </summary>
    public int MonotypeType { get; init; } = -1;

    public const int RandomMonotype = -2;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>
    /// Seeds of a batch randomization, derived from the starting seed (the first is the seed itself):
    /// the whole batch is reproducible from a single seed.
    /// </summary>
    public static long[] BatchSeeds(long seed, int count)
    {
        var rng = new Random(unchecked((int)(seed ^ (seed >> 32))) ^ 0x5EED);
        var seeds = new long[count];
        if (count > 0)
            seeds[0] = seed;
        for (int i = 1; i < count; i++)
            seeds[i] = rng.NextInt64(1, 1_000_000_000_000);
        return seeds;
    }

    /// <summary>Value equality, arrays included (two equal settings give the same ROM).</summary>
    public bool Equals(RandomizerSettings? other) => other is not null && ToJson() == other.ToJson();
    public override int GetHashCode() => ToJson().GetHashCode();

    public static RandomizerSettings FromJson(string json) =>
        JsonSerializer.Deserialize<RandomizerSettings>(json, Json) ?? new RandomizerSettings();

    /// <summary>
    /// Share code: compressed JSON (Deflate) in URL-safe Base64. Only the options that differ from the default
    /// values are included (the seed always), to keep the code short; when reading, absent options
    /// take their default value.
    /// </summary>
    public string ToShareCode()
    {
        var compact = new JsonSerializerOptions(Json) { WriteIndented = false };
        var mine = JsonSerializer.SerializeToNode(this, compact)!.AsObject();
        var defaults = JsonSerializer.SerializeToNode(new RandomizerSettings(), compact)!.AsObject();
        foreach (var (key, value) in defaults)
            if (key != nameof(Seed) && System.Text.Json.Nodes.JsonNode.DeepEquals(mine[key], value))
                mine.Remove(key);
        var bytes = Encoding.UTF8.GetBytes(mine.ToJsonString(compact));
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            z.Write(bytes);
        return "PDS1-" + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static RandomizerSettings FromShareCode(string code)
    {
        code = code.Trim();
        if (!code.StartsWith("PDS1-", StringComparison.Ordinal))
            throw new FormatException("Code de partage invalide (préfixe PDS1- attendu).");
        var b64 = code[5..].Replace('-', '+').Replace('_', '/');
        b64 += new string('=', (4 - b64.Length % 4) % 4);
        using var input = new DeflateStream(new MemoryStream(Convert.FromBase64String(b64)), CompressionMode.Decompress);
        using var reader = new StreamReader(input, Encoding.UTF8);
        return FromJson(reader.ReadToEnd());
    }
}
