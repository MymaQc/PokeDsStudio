namespace PokeDsStudio.Core.Games;

/// <summary>Game data identified by a role rather than a path (which varies from game to game).</summary>
public enum GameFile
{
    /// <summary>Base stats and other per-species data.</summary>
    PokemonPersonal,
    /// <summary>Evolution data.</summary>
    Evolutions,
    /// <summary>Level-up move lists.</summary>
    Learnsets,
    /// <summary>Move data.</summary>
    Moves,
    /// <summary>Item data.</summary>
    Items,
    /// <summary>Trainer data.</summary>
    TrainerData,
    /// <summary>Trainers' Pokémon teams.</summary>
    TrainerPokemon,
    /// <summary>"System" text (Pokémon names, moves, items…). In Gen 4, all the text.</summary>
    TextSystem,
    /// <summary>Dialogue text (Gen 5 only).</summary>
    TextStory,
    /// <summary>Wild Pokémon encounters.</summary>
    WildEncounters,
    /// <summary>Script files.</summary>
    Scripts,
    /// <summary>Pokémon sprite graphics.</summary>
    PokemonSprites,
    /// <summary>Pokémon menu icon graphics.</summary>
    PokemonIcons,
    /// <summary>Item icon graphics.</summary>
    ItemIcons,
    /// <summary>
    /// Pokédex data. Gen 4: heights (file 0) and weights (file 1) as u32 per species, then sort lists
    /// (14 to 17: heaviest, lightest, tallest, shortest). Gen 5: sort lists only
    /// (6 to 9: tallest, shortest, heaviest, lightest), forms included.
    /// </summary>
    PokedexData,
    /// <summary>Platinum/HGSS: second set of Pokédex data, identical except for Giratina (other form).</summary>
    PokedexDataVariant,
    /// <summary>B2W2: Pokémon of the Hidden Grottoes (20 grottoes, see <c>Encounters.HiddenGrottoes</c>).</summary>
    HiddenGrottoes,
    /// <summary>
    /// Trainers of the battle facilities (Battle Tower in Gen 4, Battle Subway in Gen 5),
    /// see <c>Facilities.BattleFacility</c>.
    /// </summary>
    FacilityTrainers,
    /// <summary>Pokémon sets of the battle facilities (16 bytes each), see <c>Facilities.BattleFacility</c>.</summary>
    FacilityPokemon,
    /// <summary>Map events (NPCs, signposts, warps, triggers), see <c>Maps.MapEventFile</c>.</summary>
    MapEvents,
    /// <summary>Map matrices (assembly of 32×32-tile blocks), see <c>Maps.MapMatrix</c>.</summary>
    MapMatrices,
    /// <summary>32×32 terrain blocks (movement permissions, 3D model…), see <c>Maps.MapTerrain</c>.</summary>
    MapLand,
    /// <summary>Gen 5: map headers (file 0, 48 bytes per map). In Gen 4 they are in the ARM9.</summary>
    MapHeaders,
}

/// <summary>Indices of the useful text banks in <see cref="GameFile.TextSystem"/>.</summary>
public sealed record TextBankIndices(
    int PokemonNames,
    int MoveNames,
    int ItemNames,
    int AbilityNames,
    int TypeNames,
    int TrainerNames,
    int TrainerClasses);

/// <summary>
/// File paths in each game's NitroFS (Western versions).
/// ⚠️ Taken from community documentation: each entry must be validated on a real ROM
/// (the CLI's "pokeds info" command reports missing paths).
/// </summary>
public static class GameFiles
{
    private static readonly Dictionary<GameFile, string> s_diamondPearlCommon = new()
    {
        [GameFile.Evolutions] = "poketool/personal/evo.narc",
        [GameFile.Learnsets] = "poketool/personal/wotbl.narc",
        [GameFile.Moves] = "poketool/waza/waza_tbl.narc",
        [GameFile.Items] = "itemtool/itemdata/item_data.narc",
        [GameFile.TrainerData] = "poketool/trainer/trdata.narc",
        [GameFile.TrainerPokemon] = "poketool/trainer/trpoke.narc",
        [GameFile.TextSystem] = "msgdata/msg.narc",
        [GameFile.Scripts] = "fielddata/script/scr_seq_release.narc",
        [GameFile.PokemonSprites] = "poketool/pokegra/pokegra.narc",
        [GameFile.PokemonIcons] = "poketool/icongra/poke_icon.narc",
        [GameFile.ItemIcons] = "itemtool/itemdata/item_icon.narc",
        [GameFile.PokedexData] = "application/zukanlist/zkn_data/zukan_data.narc",
        [GameFile.FacilityTrainers] = "battle/b_tower/btdtr.narc",
        [GameFile.FacilityPokemon] = "battle/b_tower/btdpm.narc",
        [GameFile.MapEvents] = "fielddata/eventdata/zone_event_release.narc",
        [GameFile.MapMatrices] = "fielddata/mapmatrix/map_matrix.narc",
        [GameFile.MapLand] = "fielddata/land_data/land_data_release.narc",
    };

    private static readonly Dictionary<GameFile, string> s_platinum = new()
    {
        [GameFile.PokemonPersonal] = "poketool/personal/pl_personal.narc",
        [GameFile.Evolutions] = "poketool/personal/evo.narc",
        [GameFile.Learnsets] = "poketool/personal/wotbl.narc",
        [GameFile.Moves] = "poketool/waza/pl_waza_tbl.narc",
        [GameFile.Items] = "itemtool/itemdata/pl_item_data.narc",
        [GameFile.TrainerData] = "poketool/trainer/trdata.narc",
        [GameFile.TrainerPokemon] = "poketool/trainer/trpoke.narc",
        [GameFile.TextSystem] = "msgdata/pl_msg.narc",
        [GameFile.WildEncounters] = "fielddata/encountdata/pl_enc_data.narc",
        [GameFile.Scripts] = "fielddata/script/scr_seq.narc",
        [GameFile.PokemonSprites] = "poketool/pokegra/pl_pokegra.narc",
        [GameFile.PokemonIcons] = "poketool/icongra/pl_poke_icon.narc",
        [GameFile.ItemIcons] = "itemtool/itemdata/item_icon.narc",
        // Not verified on a real Platinum ROM (taken from the DP structure).
        [GameFile.PokedexData] = "application/zukanlist/zkn_data/zukan_data.narc",
        [GameFile.PokedexDataVariant] = "application/zukanlist/zkn_data/zukan_data_gira.narc",
        // Not verified on a real Platinum ROM (community documentation): the format is checked at load time.
        [GameFile.FacilityTrainers] = "battle/b_pl_tower/pl_btdtr.narc",
        [GameFile.FacilityPokemon] = "battle/b_pl_tower/pl_btdpm.narc",
        // Maps: not verified on a real Platinum ROM (names without "_release", per the documentation).
        [GameFile.MapEvents] = "fielddata/eventdata/zone_event.narc",
        [GameFile.MapMatrices] = "fielddata/mapmatrix/map_matrix.narc",
        [GameFile.MapLand] = "fielddata/land_data/land_data.narc",
    };

    private static readonly Dictionary<GameFile, string> s_heartGoldSoulSilver = new()
    {
        [GameFile.PokemonPersonal] = "a/0/0/2",
        [GameFile.Evolutions] = "a/0/3/4",
        [GameFile.Learnsets] = "a/0/3/3",
        [GameFile.Moves] = "a/0/1/1",
        [GameFile.Items] = "a/0/1/7",
        [GameFile.TrainerData] = "a/0/5/5",
        [GameFile.TrainerPokemon] = "a/0/5/6",
        [GameFile.TextSystem] = "a/0/2/7",
        [GameFile.Scripts] = "a/0/1/2",
        [GameFile.PokemonSprites] = "a/0/0/4",
        [GameFile.PokemonIcons] = "a/0/2/0",
        [GameFile.ItemIcons] = "a/0/1/8",
        [GameFile.PokedexData] = "a/0/7/4",
        [GameFile.PokedexDataVariant] = "a/2/1/4",
        [GameFile.FacilityTrainers] = "a/2/0/2",
        [GameFile.FacilityPokemon] = "a/2/0/3",
        [GameFile.MapEvents] = "a/0/3/2",
        [GameFile.MapMatrices] = "a/0/4/1",
        [GameFile.MapLand] = "a/0/6/5",
    };

    private static readonly Dictionary<GameFile, string> s_gen5Common = new()
    {
        [GameFile.PokemonPersonal] = "a/0/1/6",
        [GameFile.Learnsets] = "a/0/1/8",
        [GameFile.Evolutions] = "a/0/1/9",
        [GameFile.Moves] = "a/0/2/1",
        [GameFile.Items] = "a/0/2/4",
        [GameFile.TextSystem] = "a/0/0/2",
        [GameFile.TextStory] = "a/0/0/3",
        [GameFile.PokemonSprites] = "a/0/0/4",
        [GameFile.PokemonIcons] = "a/0/0/7",
        [GameFile.ItemIcons] = "a/0/2/5",
        [GameFile.MapLand] = "a/0/0/8",
        [GameFile.MapMatrices] = "a/0/0/9",
        [GameFile.MapHeaders] = "a/0/1/2",
    };

    /// <summary>Returns the NitroFS path of each game file for the given game.</summary>
    public static IReadOnlyDictionary<GameFile, string> For(GameInfo game)
    {
        Dictionary<GameFile, string> map = game.Family switch
        {
            GameFamily.DiamondPearl => new Dictionary<GameFile, string>(s_diamondPearlCommon)
            {
                [GameFile.PokemonPersonal] = game.Version == GameVersion.Pearl
                    ? "poketool/personal_pearl/personal.narc"
                    : "poketool/personal/personal.narc",
                [GameFile.WildEncounters] = game.Version == GameVersion.Pearl
                    ? "fielddata/encountdata/p_enc_data.narc"
                    : "fielddata/encountdata/d_enc_data.narc",
            },
            GameFamily.Platinum => new Dictionary<GameFile, string>(s_platinum),
            GameFamily.HeartGoldSoulSilver => new Dictionary<GameFile, string>(s_heartGoldSoulSilver)
            {
                [GameFile.WildEncounters] = game.Version == GameVersion.HeartGold ? "a/0/3/7" : "a/1/3/6",
            },
            GameFamily.BlackWhite => new Dictionary<GameFile, string>(s_gen5Common)
            {
                [GameFile.TrainerData] = "a/0/9/2",
                [GameFile.TrainerPokemon] = "a/0/9/3",
                [GameFile.WildEncounters] = "a/1/2/6",
                [GameFile.Scripts] = "a/0/5/7",
                [GameFile.PokedexData] = "a/0/9/8",
                // Battle Subway (a/1/6/8 and a/1/6/9 are leftovers of the HGSS data, unused).
                [GameFile.FacilityTrainers] = "a/2/1/5",
                [GameFile.FacilityPokemon] = "a/2/1/4",
                [GameFile.MapEvents] = "a/1/2/5",
            },
            _ => new Dictionary<GameFile, string>(s_gen5Common)
            {
                [GameFile.TrainerData] = "a/0/9/1",
                [GameFile.TrainerPokemon] = "a/0/9/2",
                [GameFile.WildEncounters] = "a/1/2/7",
                [GameFile.HiddenGrottoes] = "a/2/7/3",
                [GameFile.Scripts] = "a/0/5/6",
                [GameFile.PokedexData] = "a/0/9/7",
                // Battle Subway (White 2 not verified). The Pokémon World Tournament (a/2/4/8 onward) is not handled.
                [GameFile.FacilityTrainers] = "a/2/1/2",
                [GameFile.FacilityPokemon] = "a/2/1/1",
                [GameFile.MapEvents] = "a/1/2/6",
            },
        };
        return map;
    }

    /// <summary>Indices of the text banks (Western versions; to be confirmed for JP/KR).</summary>
    public static TextBankIndices TextBanks(GameInfo game)
    {
        return game.Family switch
        {
            GameFamily.DiamondPearl => new(PokemonNames: 362, MoveNames: 588, ItemNames: 344, AbilityNames: 552, TypeNames: 565, TrainerNames: 559, TrainerClasses: 560),
            GameFamily.Platinum => new(PokemonNames: 412, MoveNames: 647, ItemNames: 392, AbilityNames: 610, TypeNames: 624, TrainerNames: 618, TrainerClasses: 619),
            GameFamily.HeartGoldSoulSilver => new(PokemonNames: 237, MoveNames: 750, ItemNames: 222, AbilityNames: 720, TypeNames: 735, TrainerNames: 729, TrainerClasses: 730),
            GameFamily.BlackWhite => new(PokemonNames: 70, MoveNames: 203, ItemNames: 54, AbilityNames: 182, TypeNames: 199, TrainerNames: 190, TrainerClasses: 191),
            _ => new(PokemonNames: 90, MoveNames: 403, ItemNames: 64, AbilityNames: 374, TypeNames: 489, TrainerNames: 382, TrainerClasses: 383),
        };
    }

    /// <summary>Number of species of the generation (excluding alternate forms).</summary>
    public static int SpeciesCount(GameInfo game)
    {
        return game.Generation == 4 ? 493 : 649;
    }
}
