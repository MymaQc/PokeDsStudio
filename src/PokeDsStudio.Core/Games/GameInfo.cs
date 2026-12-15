namespace PokeDsStudio.Core.Games;

/// <summary>The Pokémon games supported, one value per version.</summary>
public enum GameVersion
{
    /// <summary>Pokémon Diamond.</summary>
    Diamond,
    /// <summary>Pokémon Pearl.</summary>
    Pearl,
    /// <summary>Pokémon Platinum.</summary>
    Platinum,
    /// <summary>Pokémon HeartGold.</summary>
    HeartGold,
    /// <summary>Pokémon SoulSilver.</summary>
    SoulSilver,
    /// <summary>Pokémon Black.</summary>
    Black,
    /// <summary>Pokémon White.</summary>
    White,
    /// <summary>Pokémon Black 2.</summary>
    Black2,
    /// <summary>Pokémon White 2.</summary>
    White2,
}

/// <summary>Family of games sharing the same data formats.</summary>
public enum GameFamily
{
    /// <summary>Diamond and Pearl.</summary>
    DiamondPearl,
    /// <summary>Platinum.</summary>
    Platinum,
    /// <summary>HeartGold and SoulSilver.</summary>
    HeartGoldSoulSilver,
    /// <summary>Black and White.</summary>
    BlackWhite,
    /// <summary>Black 2 and White 2.</summary>
    Black2White2,
}

/// <summary>Language of a ROM.</summary>
public enum GameLanguage
{
    /// <summary>Language could not be determined.</summary>
    Unknown,
    /// <summary>Japanese.</summary>
    Japanese,
    /// <summary>English.</summary>
    English,
    /// <summary>French.</summary>
    French,
    /// <summary>German.</summary>
    German,
    /// <summary>Italian.</summary>
    Italian,
    /// <summary>Spanish.</summary>
    Spanish,
    /// <summary>Korean.</summary>
    Korean,
}

/// <summary>Identification of a ROM: version, family, generation and language.</summary>
public sealed record GameInfo(GameVersion Version, GameLanguage Language, string GameCode, byte Revision)
{
    /// <summary>Game family of the version.</summary>
    public GameFamily Family
    {
        get
        {
            return Version switch
            {
                GameVersion.Diamond or GameVersion.Pearl => GameFamily.DiamondPearl,
                GameVersion.Platinum => GameFamily.Platinum,
                GameVersion.HeartGold or GameVersion.SoulSilver => GameFamily.HeartGoldSoulSilver,
                GameVersion.Black or GameVersion.White => GameFamily.BlackWhite,
                _ => GameFamily.Black2White2,
            };
        }
    }

    /// <summary>Game generation, 5 for Black, White, Black 2 and White 2, otherwise 4.</summary>
    public int Generation
    {
        get
        {
            return Family is GameFamily.BlackWhite or GameFamily.Black2White2 ? 5 : 4;
        }
    }

    /// <summary>French display name of the game version.</summary>
    public string DisplayName
    {
        get
        {
            return Version switch
            {
                GameVersion.Diamond => "Pokémon Diamant",
                GameVersion.Pearl => "Pokémon Perle",
                GameVersion.Platinum => "Pokémon Platine",
                GameVersion.HeartGold => "Pokémon Or HeartGold",
                GameVersion.SoulSilver => "Pokémon Argent SoulSilver",
                GameVersion.Black => "Pokémon Noir",
                GameVersion.White => "Pokémon Blanc",
                GameVersion.Black2 => "Pokémon Noir 2",
                GameVersion.White2 => "Pokémon Blanc 2",
                _ => Version.ToString(),
            };
        }
    }

    /// <summary>French display name of the ROM language.</summary>
    public string LanguageName
    {
        get
        {
            return Language switch
            {
                GameLanguage.Japanese => "Japonais",
                GameLanguage.English => "Anglais",
                GameLanguage.French => "Français",
                GameLanguage.German => "Allemand",
                GameLanguage.Italian => "Italien",
                GameLanguage.Spanish => "Espagnol",
                GameLanguage.Korean => "Coréen",
                _ => "Inconnue",
            };
        }
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return $"{DisplayName} ({LanguageName}, {GameCode}, rév. {Revision})";
    }
}

/// <summary>Identifies a ROM's game from its header game code.</summary>
public static class GameDetector
{
    private static readonly Dictionary<string, GameVersion> s_prefixes = new()
    {
        ["ADA"] = GameVersion.Diamond,
        ["APA"] = GameVersion.Pearl,
        ["CPU"] = GameVersion.Platinum,
        ["IPK"] = GameVersion.HeartGold,
        ["IPG"] = GameVersion.SoulSilver,
        ["IRB"] = GameVersion.Black,
        ["IRA"] = GameVersion.White,
        ["IRE"] = GameVersion.Black2,
        ["IRD"] = GameVersion.White2,
    };

    /// <summary>Returns the game info for a 4-character game code and revision, or null if unsupported.</summary>
    public static GameInfo? Detect(string gameCode, byte revision = 0)
    {
        if (gameCode.Length != 4 || !s_prefixes.TryGetValue(gameCode[..3], out GameVersion version))
        {
            return null;
        }

        GameLanguage language = gameCode[3] switch
        {
            'J' => GameLanguage.Japanese,
            'E' or 'P' or 'O' => GameLanguage.English,
            'F' => GameLanguage.French,
            'D' => GameLanguage.German,
            'I' => GameLanguage.Italian,
            'S' => GameLanguage.Spanish,
            'K' => GameLanguage.Korean,
            _ => GameLanguage.Unknown,
        };
        return new GameInfo(version, language, gameCode, revision);
    }

    /// <summary>The first three characters of the game codes that are supported.</summary>
    public static IReadOnlyCollection<string> SupportedPrefixes
    {
        get
        {
            return s_prefixes.Keys;
        }
    }
}
