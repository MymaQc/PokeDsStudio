namespace PokeDsStudio.Core.Games;

public enum GameVersion
{
    Diamond,
    Pearl,
    Platinum,
    HeartGold,
    SoulSilver,
    Black,
    White,
    Black2,
    White2,
}

/// <summary>Family of games sharing the same data formats.</summary>
public enum GameFamily
{
    DiamondPearl,
    Platinum,
    HeartGoldSoulSilver,
    BlackWhite,
    Black2White2,
}

public enum GameLanguage
{
    Unknown,
    Japanese,
    English,
    French,
    German,
    Italian,
    Spanish,
    Korean,
}

/// <summary>Identification of a ROM: version, family, generation and language.</summary>
public sealed record GameInfo(GameVersion Version, GameLanguage Language, string GameCode, byte Revision)
{
    public GameFamily Family => Version switch
    {
        GameVersion.Diamond or GameVersion.Pearl => GameFamily.DiamondPearl,
        GameVersion.Platinum => GameFamily.Platinum,
        GameVersion.HeartGold or GameVersion.SoulSilver => GameFamily.HeartGoldSoulSilver,
        GameVersion.Black or GameVersion.White => GameFamily.BlackWhite,
        _ => GameFamily.Black2White2,
    };

    public int Generation => Family is GameFamily.BlackWhite or GameFamily.Black2White2 ? 5 : 4;

    public string DisplayName => Version switch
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

    public string LanguageName => Language switch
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

    public override string ToString() => $"{DisplayName} ({LanguageName}, {GameCode}, rév. {Revision})";
}

public static class GameDetector
{
    private static readonly Dictionary<string, GameVersion> Prefixes = new()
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

    public static GameInfo? Detect(string gameCode, byte revision = 0)
    {
        if (gameCode.Length != 4 || !Prefixes.TryGetValue(gameCode[..3], out var version))
            return null;

        var language = gameCode[3] switch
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

    public static IReadOnlyCollection<string> SupportedPrefixes => Prefixes.Keys;
}
