using PokeDsStudio.Core.Games;

namespace PokeDsStudio.Core.Maps;

/// <summary>
/// Names of the weather conditions and battle backgrounds, by game family. Weather conditions were observed in game one
/// by one on Diamond, Platinum, HeartGold and Black; backgrounds are named after the zones that use them. Black 2/White 2
/// reuse the names of Black/White. Values missing from these lists are not offered: some freeze the game (weather 15 in
/// Black). Platinum: the weather conditions marked ⚠ need a lot of memory and freeze the game in the places that are
/// already full, such as Twinleaf Town and Sandgem Town.
/// </summary>
public static class ZoneLabels
{
    private static readonly SortedDictionary<int, string> s_sinnohWeather = new()
    {
        [0] = "Aucune",
        [1] = "Temps couvert",
        [2] = "Pluie",
        [3] = "Forte pluie",
        [4] = "Orage",
        [5] = "Neige",
        [6] = "Neige soutenue",
        [7] = "Blizzard",
        [8] = "Temps clair",
        [9] = "Cendres volcaniques",
        [10] = "Tempête de sable",
        [11] = "Poudreuse scintillante",
        [12] = "Rochers en lévitation",
        [13] = "Colonnes Lances (calme)",
        [14] = "Brouillard",
        [15] = "Brouillard sombre",
        [16] = "Obscurité (Flash)",
        [22] = "Cendres et tempête",
    };

    private static readonly SortedDictionary<int, string> s_dpWeather = new(s_sinnohWeather)
    {
        [24] = "Selon la date (Route 212)",
        [25] = "Selon la date (Route 213)",
        [26] = "Selon la date (Route 216)",
        [27] = "Selon la date (Rive Savoir)",
        [28] = "Selon la date (Frimapic)",
    };

    private static readonly SortedDictionary<int, string> s_platinumWeather = new(s_sinnohWeather)
    {
        [7] = "Blizzard ⚠",
        [10] = "Tempête de sable ⚠",
        [18] = "Brume légère",
        [19] = "Brouillard blanc épais",
        [23] = "Sous-bois ⚠",
        [24] = "Nuit noire",
        [26] = "Pénombre bleue",
        [27] = "Voile bleuté",
        [28] = "Voile rouge",
        [29] = "Voile bleu foncé",
        [30] = "Voile gris foncé",
        [32] = "Selon la date (Route 212)",
        [33] = "Selon la date (Route 213)",
        [34] = "Selon la date (Route 216)",
        [35] = "Selon la date (Rive Savoir)",
        [36] = "Selon la date (Frimapic)",
    };

    private static readonly SortedDictionary<int, string> s_hgssWeather = new()
    {
        [0] = "Aucune",
        [1] = "Pluie",
        [2] = "Forte pluie",
        [3] = "Orage",
        [4] = "Neige légère",
        [5] = "Neige",
        [6] = "Forte neige",
        [8] = "Poudreuse scintillante",
        [9] = "Brouillard",
        [10] = "Brouillard épais",
        [11] = "Obscurité (Flash)",
        [12] = "Obscurité éclairée (Flash utilisé)",
        [13] = "Pénombre",
    };

    private static readonly SortedDictionary<int, string> s_gen5Weather = new()
    {
        [0] = "Aucune",
        [1] = "Neige",
        [2] = "Pluie",
        [3] = "Tempête de sable",
        [4] = "Blizzard",
        [5] = "Grêle",
        [6] = "Orage",
        [7] = "Pluie battante",
        [8] = "Poudreuse scintillante",
        [9] = "Brume",
        [10] = "Lumière sombre",
        [11] = "Lumière blanche",
        [12] = "Forte tempête de sable",
        [13] = "Lumière sombre (variante)",
        [14] = "Lumière blanche (variante)",
    };

    private static readonly SortedDictionary<int, string> s_gen4Background = new()
    {
        [0] = "Plaine",
        [1] = "Eau",
        [2] = "Ville",
        [3] = "Forêt",
        [4] = "Montagne",
        [5] = "Neige",
        [6] = "Intérieur 1",
        [7] = "Intérieur 2",
        [8] = "Intérieur 3",
        [9] = "Grotte 1",
        [10] = "Grotte 2",
        [11] = "Grotte 3",
    };

    private static readonly SortedDictionary<int, string> s_hgssBackground = new(s_gen4Background)
    {
        [12] = "Ligue : salle 1",
        [13] = "Ligue : salle 2",
        [14] = "Ligue : salle 3",
        [15] = "Ligue : salle 4",
        [16] = "Ligue : Maître",
    };

    private static readonly SortedDictionary<int, string> s_platinumBackground = new(s_hgssBackground)
    {
        [17] = "Monde Distorsion",
    };

    private static readonly SortedDictionary<int, string> s_gen5Background = new()
    {
        [0] = "Plaine",
        [1] = "Routes",
        [2] = "Ville 1",
        [3] = "Ville 2",
        [4] = "Grotte claire",
        [5] = "Grotte sombre",
        [6] = "Forêt",
        [7] = "Rochers et hauteurs",
        [8] = "Bord de mer",
        [9] = "Intérieur",
        [10] = "Désert",
        [11] = "Ligue : salle 1",
        [12] = "Ligue : salle 2",
        [13] = "Ligue : salle 3",
        [14] = "Ligue : salle 4",
        [15] = "Château de N",
        [16] = "Ligue : Maître",
        [17] = "Sommet de la Tour Dragospire",
    };

    /// <summary>Offered weather conditions (number → name).</summary>
    public static IReadOnlyDictionary<int, string> Weathers(GameFamily family)
    {
        return family switch
        {
            GameFamily.DiamondPearl => s_dpWeather,
            GameFamily.Platinum => s_platinumWeather,
            GameFamily.HeartGoldSoulSilver => s_hgssWeather,
            _ => s_gen5Weather,
        };
    }

    /// <summary>Offered battle backgrounds (number → name).</summary>
    public static IReadOnlyDictionary<int, string> Backgrounds(GameFamily family)
    {
        return family switch
        {
            GameFamily.DiamondPearl => s_gen4Background,
            GameFamily.Platinum => s_platinumBackground,
            GameFamily.HeartGoldSoulSilver => s_hgssBackground,
            _ => s_gen5Background,
        };
    }

    /// <summary>Returns the name of a weather value for a game family, or a placeholder if unknown.</summary>
    public static string Weather(GameFamily family, int value)
    {
        return Weathers(family).GetValueOrDefault(value) ?? $"Météo {value}";
    }

    /// <summary>Returns the name of a battle background for a game family, or a placeholder if unknown.</summary>
    public static string Background(GameFamily family, int value)
    {
        return Backgrounds(family).GetValueOrDefault(value) ?? $"Décor {value}";
    }
}
