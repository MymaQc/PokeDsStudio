namespace PokeDsStudio.Core.Randomizer;

/// <summary>A randomizer preset: a starting point that can then be adjusted.</summary>
public sealed record RandomizerPreset(string Name, string Description, Func<RandomizerSettings> Create);

/// <summary>Presets offered in the Randomizer tab (the seed is not part of them).</summary>
public static class RandomizerPresets
{
    public static IReadOnlyList<RandomizerPreset> All { get; } =
    [
        new("Découverte",
            "Le jeu d'origine avec une touche de nouveauté : starters, Pokémon sauvages et dresseurs aléatoires, " +
            "de puissance comparable. Idéal pour une première partie randomisée.",
            () => new RandomizerSettings
            {
                Starters = StartersMode.RandomThreeStage,
                RivalCarriesStarter = true,
                WildPokemon = WildPokemonMode.AreaOneToOne,
                TrainerPokemon = TrainerPokemonMode.KeepTypeTheme,
                FixImpossibleEvolutions = true,
            }),

        new("Aventure aléatoire",
            "Équilibré et complet : en plus de « Découverte », attaques apprises, CT, objets trouvés, " +
            "Pokémon fixes et échanges aléatoires. Les statistiques et les types restent ceux d'origine.",
            () => new RandomizerSettings
            {
                Starters = StartersMode.RandomThreeStage,
                RivalCarriesStarter = true,
                WildPokemon = WildPokemonMode.AreaOneToOne,
                WildCatchEmAll = true,
                TrainerPokemon = TrainerPokemonMode.KeepTypeTheme,
                Movesets = MovesetsMode.PreferSameType,
                TmMoves = TmMovesMode.Random,
                TmCompatibility = TmCompatibilityMode.PreferSameType,
                FieldItems = FieldItemsMode.Shuffle,
                StaticPokemon = StaticPokemonMode.LegendaryForLegendary,
                InGameTrades = InGameTradesMode.RandomGiven,
                TutorMoves = TutorMovesMode.Random,
                FixImpossibleEvolutions = true,
            }),

        new("Nuzlocke",
            "Pensé pour le défi Nuzlocke : chaque zone a des Pokémon différents (1 pour 1, toutes les espèces " +
            "présentes), captures plus faciles, évolutions impossibles corrigées, plus faciles (niveau 40 au plus) " +
            "et sans moment de la journée, dresseurs un peu plus forts, plafonds de niveau selon les badges (Gen 4).",
            () => new RandomizerSettings
            {
                Starters = StartersMode.RandomThreeStage,
                RivalCarriesStarter = true,
                WildPokemon = WildPokemonMode.AreaOneToOne,
                WildCatchEmAll = true,
                WildNoLegendaries = true,
                TrainerPokemon = TrainerPokemonMode.KeepTypeTheme,
                TrainerLevelPercent = 110,
                Movesets = MovesetsMode.PreferSameType,
                MovesetsBanBrokenMoves = true,
                FixImpossibleEvolutions = true,
                RemoveTimeBasedEvolutions = true,
                EvolutionsMaxLevel = 40,
                MinimumCatchRate = 60,
                LevelCaps = true,
            }),

        new("Difficile",
            "Dresseurs à +30 % de niveau avec des équipes à thème, un Pokémon de plus (deux pour les champions, " +
            "rivaux…), complètement évolués dès le niveau 40, attaques apprises favorisant le type, " +
            "IA experte pour tous les dresseurs, aucun légendaire chez les sauvages et pas d'objets tenus en plus.",
            () => new RandomizerSettings
            {
                Starters = StartersMode.Random,
                WildPokemon = WildPokemonMode.AreaOneToOne,
                WildNoLegendaries = true,
                TrainerPokemon = TrainerPokemonMode.KeepTypeTheme,
                TrainerSimilarStrength = true,
                TrainerLevelPercent = 130,
                TrainersSmartAi = true,
                TrainerExtraPokemon = 1,
                TrainerExtraPokemonImportant = 2,
                TrainerForceFullyEvolvedLevel = 40,
                Movesets = MovesetsMode.PreferSameType,
                FixImpossibleEvolutions = true,
            }),

        new("Chaos total",
            "Tout est aléatoire : statistiques, types, talents, évolutions, attaques (et leurs données), dresseurs, sauvages, objets… " +
            "Les garde-fous restent actifs (CS, évolutions impossibles, attaque offensive au départ).",
            () => new RandomizerSettings
            {
                BaseStats = BaseStatsMode.RandomKeepTotal,
                Types = TypesMode.Random,
                Abilities = AbilitiesMode.Random,
                Evolutions = EvolutionsMode.Random,
                EvolutionsNoWeaker = false,
                FixImpossibleEvolutions = true,
                Starters = StartersMode.Random,
                RivalCarriesStarter = true,
                Movesets = MovesetsMode.Random,
                TmMoves = TmMovesMode.Random,
                TmCompatibility = TmCompatibilityMode.Random,
                TrainerPokemon = TrainerPokemonMode.Random,
                TrainerSimilarStrength = false,
                WildPokemon = WildPokemonMode.Random,
                WildSimilarStrength = false,
                RandomizeHiddenGrottoes = true,
                FieldItems = FieldItemsMode.Random,
                ShopItems = ShopItemsMode.Random,
                RandomizeWildHeldItems = true,
                RandomizeTrainerHeldItems = true,
                StaticPokemon = StaticPokemonMode.Random,
                InGameTrades = InGameTradesMode.RandomGivenAndRequested,
                TradesRandomIvs = true,
                TradesRandomItems = true,
                TutorMoves = TutorMovesMode.Random,
                TutorCompatibility = TmCompatibilityMode.Random,
                RandomizeMovePower = true,
                RandomizeMoveAccuracy = true,
                RandomizeMovePP = true,
                RandomizeMoveTypes = true,
                RandomizeMoveCategories = true,
                ShinyOdds = 256,
            }),

        new("Monotype",
            "Un seul type pour toute l'aventure, tiré au sort d'après la graine (modifiable dans « Espèces autorisées ») : " +
            "starters, Pokémon sauvages, dresseurs, Pokémon fixes et échanges sont tous de ce type.",
            () => new RandomizerSettings
            {
                MonotypeType = RandomizerSettings.RandomMonotype,
                Starters = StartersMode.Random,
                RivalCarriesStarter = true,
                WildPokemon = WildPokemonMode.AreaOneToOne,
                WildNoLegendaries = true,
                TrainerPokemon = TrainerPokemonMode.Random,
                TrainerSimilarStrength = true,
                StaticPokemon = StaticPokemonMode.SimilarStrength,
                InGameTrades = InGameTradesMode.RandomGiven,
                Movesets = MovesetsMode.PreferSameType,
                FixImpossibleEvolutions = true,
            }),

        new("Pokémon de Gen 1 uniquement",
            "Les 151 Pokémon d'origine partout : starters à 3 stades, sauvages (toutes les espèces présentes), " +
            "dresseurs de puissance comparable, Pokémon fixes et échanges.",
            () => new RandomizerSettings
            {
                AllowedGenerations = [1],
                Starters = StartersMode.RandomThreeStage,
                RivalCarriesStarter = true,
                WildPokemon = WildPokemonMode.AreaOneToOne,
                WildCatchEmAll = true,
                WildNoLegendaries = true,
                TrainerPokemon = TrainerPokemonMode.KeepTypeTheme,
                TrainerSimilarStrength = true,
                StaticPokemon = StaticPokemonMode.LegendaryForLegendary,
                InGameTrades = InGameTradesMode.RandomGiven,
                FixImpossibleEvolutions = true,
            }),
    ];

    /// <summary>Applies a preset while keeping the current seed.</summary>
    public static RandomizerSettings Apply(RandomizerPreset preset, long seed) => preset.Create() with { Seed = seed };
}
