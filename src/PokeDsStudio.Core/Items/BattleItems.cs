namespace PokeDsStudio.Core.Items;

/// <summary>
/// Held items that are really useful in battle for a given Pokémon (item numbers shared by Gen 4 and Gen 5):
/// general items, items boosting one of its types, items specific to its species. Harmful items (Flame Orb,
/// Iron Ball…), items with no battle effect (Exp. Share…) or reserved for another species are excluded.
/// </summary>
public static class BattleItems
{
    private static readonly int[] s_general =
    [
        // Berries: Cheri to Sitrus, Figy to Iapapa, pinch Berries (Liechi to Enigma), Micle, Custap, Jaboca, Rowap.
        149, 150, 151, 152, 153, 154, 155, 156, 157, 158, 201, 202, 203, 204, 205, 206, 207, 208, 209, 210, 211, 212,
        213, 214, 217, 219, 220, 221, 230, 232, 234, 253, 255, 265, 266, 267, 268, 269, 270, 271, 275, 276, 277,
        280, 287, 295, 296, 297, 326, 327,
    ];

    private static readonly int[] s_generalGen5 = [538, 539, 540, 541, 542, 547];

    /// <summary>Items boosting a type (Gen 4 type index: 9 = ???, 10 = Fire…).</summary>
    private static readonly Dictionary<int, int[]> s_byType = new()
    {
        [0] = [251],
        [1] = [241, 303],
        [2] = [244, 306],
        [3] = [245, 304, 281],
        [4] = [237, 305],
        [5] = [238, 309, 315],
        [6] = [222, 308],
        [7] = [247, 310],
        [8] = [233, 313],
        [10] = [249, 298],
        [11] = [243, 299, 254, 317],
        [12] = [239, 301, 318],
        [13] = [242, 300],
        [14] = [248, 307, 314],
        [15] = [246, 302],
        [16] = [250, 311],
        [17] = [240, 312],
    };

    /// <summary>Gen 5 Gems, same type index.</summary>
    private static readonly Dictionary<int, int> s_gems = new()
    {
        [10] = 548,
        [11] = 549,
        [13] = 550,
        [12] = 551,
        [15] = 552,
        [1] = 553,
        [3] = 554,
        [4] = 555,
        [2] = 556,
        [14] = 557,
        [6] = 558,
        [5] = 559,
        [7] = 560,
        [16] = 561,
        [17] = 562,
        [8] = 563,
        [0] = 564,
    };

    private static readonly Dictionary<int, int[]> s_bySpecies = new()
    {
        [25] = [236],
        [83] = [259],
        [104] = [258],
        [105] = [258],
        [113] = [256],
        [132] = [257, 274],
        [366] = [226, 227],
        [380] = [225],
        [381] = [225],
        [483] = [135],
        [484] = [136],
    };

    /// <summary>Items useful to this Pokémon and present in the game; those of its species appear three times (drawn
    /// more often).</summary>
    public static List<int> For(ItemCatalog catalog, int generation, int species, int type1, int type2)
    {
        IEnumerable<int> all = generation == 5 ? s_general.Concat(s_generalGen5) : s_general;
        foreach (int type in new[] { type1, type2 }.Distinct())
        {
            int t = generation == 5 && type >= 9 ? type + 1 : type;
            all = all.Concat(s_byType.GetValueOrDefault(t, []));
            if (generation == 5 && s_gems.TryGetValue(t, out int gem))
            {
                all = all.Append(gem);
            }
        }

        foreach (int item in s_bySpecies.GetValueOrDefault(species, []))
        {
            all = all.Concat([item, item, item]);
        }

        return all.Where(catalog.IsValid).ToList();
    }
}
