using PokeDsStudio.Core.Moves;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Official changes made to moves and base stats by later generations
/// (same lists as the "Update moves / base stats" option of Universal Pokemon Randomizer ZX).
/// Only public numeric values are listed; no game data is copied.
/// The English names (Black/White spelling) are used by the tests: numbers checked against the names read from the ROM.
/// </summary>
public static class ModernData
{
    /// <summary>Generation numbers whose official changes are available, from 6 to 9.</summary>
    public static IReadOnlyList<int> SupportedGenerations { get; } = [6, 7, 8, 9];

    /// <summary>
    /// Returns the display names of the games of the given generation, or a question mark if unknown.
    /// </summary>
    public static string GameNames(int generation)
    {
        return generation switch
        {
            5 => "Noir/Blanc",
            6 => "X/Y",
            7 => "Soleil/Lune",
            8 => "Épée/Bouclier",
            9 => "Écarlate/Violet",
            _ => "?",
        };
    }

    /// <summary>Move field changed by a later generation.</summary>
    public enum Field
    {
        /// <summary>Move power.</summary>
        Power,
        /// <summary>Move accuracy.</summary>
        Accuracy,
        /// <summary>Move PP.</summary>
        PP,
        /// <summary>Move type.</summary>
        Type,
    }

    /// <summary>"Never misses" accuracy (Gen 4: 0; Gen 5: 101).</summary>
    public const int NeverMisses = -1;

    /// <param name="Generation">Generation that introduced the change.</param>
    /// <param name="Move">Move number.</param>
    /// <param name="EnglishName">English name of the move.</param>
    /// <param name="Field">Field that changes.</param>
    /// <param name="Value">New value of the field.</param>
    /// <param name="OnlyForGame">0 = all DS games; 4 or 5 = only the games of that generation.</param>
    public sealed record MoveChange(int Generation, int Move, string EnglishName, Field Field, int Value, int OnlyForGame = 0);

    /// <summary>Base stat changes of one species in a later generation.</summary>
    public sealed record StatChange(int Generation, int Species, string EnglishName, (int Stat, int Value)[] Stats);

    // Stat indices in the records: HP, Attack, Defense, Speed, Sp. Atk, Sp. Def.
    private const int Hp = 0;
    private const int Atk = 1;
    private const int Def = 2;
    private const int Spe = 3;
    private const int SpA = 4;
    private const int SpD = 5;
    private const int Ghost = 7;

    private static MoveChange P(int gen, int move, string name, int value, int only = 0)
    {
        return new(gen, move, name, Field.Power, value, only);
    }

    private static MoveChange A(int gen, int move, string name, int value, int only = 0)
    {
        return new(gen, move, name, Field.Accuracy, value, only);
    }

    private static MoveChange PP(int gen, int move, string name, int value, int only = 0)
    {
        return new(gen, move, name, Field.PP, value, only);
    }

    /// <summary>Official move changes made by later generations.</summary>
    public static IReadOnlyList<MoveChange> MoveChanges { get; } =
    [
        // --- Generation 5 (only affects Gen 4 games) ---
        A(5, 20, "Bind", 85), PP(5, 26, "Jump Kick", 10), P(5, 26, "Jump Kick", 100),
        P(5, 33, "Tackle", 50), A(5, 33, "Tackle", 100), A(5, 35, "Wrap", 90),
        PP(5, 37, "Thrash", 10), P(5, 37, "Thrash", 120), A(5, 50, "Disable", 100),
        PP(5, 80, "Petal Dance", 10), P(5, 80, "Petal Dance", 120), A(5, 83, "Fire Spin", 85), P(5, 83, "Fire Spin", 35),
        A(5, 92, "Toxic", 90), A(5, 128, "Clamp", 85), PP(5, 128, "Clamp", 15),
        PP(5, 136, "Hi Jump Kick", 10), P(5, 136, "Hi Jump Kick", 130), A(5, 137, "Glare", 90),
        A(5, 139, "Poison Gas", 80), A(5, 152, "Crabhammer", 90),
        new(5, 174, "Curse", Field.Type, Ghost), A(5, 178, "Cotton Spore", 100), A(5, 184, "Scary Face", 100),
        A(5, 198, "Bone Rush", 90), P(5, 202, "Giga Drain", 75), P(5, 210, "Fury Cutter", 20),
        PP(5, 248, "Future Sight", 10), P(5, 248, "Future Sight", 100), A(5, 248, "Future Sight", 100),
        P(5, 250, "Whirlpool", 35), A(5, 250, "Whirlpool", 85), P(5, 253, "Uproar", 90),
        P(5, 328, "Sand Tomb", 35), A(5, 328, "Sand Tomb", 85), P(5, 331, "Bullet Seed", 25), P(5, 333, "Icicle Spear", 25),
        P(5, 343, "Covet", 60), A(5, 350, "Rock Blast", 90), P(5, 353, "Doom Desire", 140), A(5, 353, "Doom Desire", 100),
        P(5, 364, "Feint", 30, 4), P(5, 387, "Last Resort", 140, 4), PP(5, 409, "Drain Punch", 10, 4),
        P(5, 409, "Drain Punch", 75, 4), A(5, 463, "Magma Storm", 75, 4),

        // --- Generation 6 ---
        PP(6, 14, "Swords Dance", 20), A(6, 18, "Whirlwind", NeverMisses), PP(6, 22, "Vine Whip", 25), P(6, 22, "Vine Whip", 45),
        P(6, 42, "Pin Missile", 25), A(6, 42, "Pin Missile", 95), P(6, 53, "Flamethrower", 90), P(6, 56, "Hydro Pump", 110),
        P(6, 57, "Surf", 90), P(6, 58, "Ice Beam", 90), P(6, 59, "Blizzard", 110), PP(6, 74, "Growth", 20),
        P(6, 85, "Thunderbolt", 90), P(6, 87, "Thunder", 110), PP(6, 107, "Minimize", 10), PP(6, 112, "Barrier", 20),
        P(6, 122, "Lick", 30), P(6, 123, "Smog", 30), P(6, 126, "Fire Blast", 110), PP(6, 130, "Skull Bash", 10),
        P(6, 130, "Skull Bash", 130), A(6, 137, "Glare", 100), A(6, 139, "Poison Gas", 90), P(6, 145, "Bubble", 40),
        A(6, 149, "Psywave", 100), PP(6, 151, "Acid Armor", 20), P(6, 152, "Crabhammer", 100),
        PP(6, 168, "Thief", 25), P(6, 168, "Thief", 60), P(6, 173, "Snore", 50), P(6, 210, "Fury Cutter", 40),
        P(6, 248, "Future Sight", 120), P(6, 257, "Heat Wave", 95), A(6, 261, "Will-O-Wisp", 85),
        P(6, 265, "SmellingSalt", 70), P(6, 282, "Knock Off", 65), P(6, 309, "Meteor Mash", 90), A(6, 309, "Meteor Mash", 90),
        P(6, 314, "Air Cutter", 60), P(6, 315, "Overheat", 130), PP(6, 317, "Rock Tomb", 15), P(6, 317, "Rock Tomb", 60),
        A(6, 317, "Rock Tomb", 95), PP(6, 326, "Extrasensory", 20), P(6, 330, "Muddy Water", 90), PP(6, 343, "Covet", 25),
        P(6, 358, "Wake-Up Slap", 70), PP(6, 366, "Tailwind", 15), P(6, 372, "Assurance", 60), A(6, 375, "Psycho Shift", 100),
        P(6, 396, "Aura Sphere", 80), PP(6, 403, "Air Slash", 15), P(6, 406, "Dragon Pulse", 85), P(6, 408, "Power Gem", 80),
        P(6, 412, "Energy Ball", 90), P(6, 434, "Draco Meteor", 130), P(6, 437, "Leaf Storm", 130), A(6, 441, "Gunk Shot", 80),
        P(6, 448, "Chatter", 65), P(6, 463, "Magma Storm", 100),
        P(6, 485, "Synchronoise", 120, 5), P(6, 490, "Low Sweep", 65, 5), P(6, 506, "Hex", 65, 5), P(6, 510, "Incinerate", 60, 5),
        P(6, 518, "Water Pledge", 80, 5), P(6, 519, "Fire Pledge", 80, 5), P(6, 520, "Grass Pledge", 80, 5),
        P(6, 522, "Struggle Bug", 50, 5),
        // Frost Breath and Storm Throw: 60 in Gen 6, but critical hit ×1.5 instead of ×2 → 45 keeps the same damage.
        P(6, 524, "Frost Breath", 45, 5), P(6, 480, "Storm Throw", 45, 5),
        PP(6, 533, "Sacred Sword", 15, 5), P(6, 542, "Hurricane", 110, 5), P(6, 546, "Techno Blast", 120, 5),

        // --- Generation 7 ---
        P(7, 141, "Leech Life", 80), PP(7, 141, "Leech Life", 10), PP(7, 66, "Submission", 20), P(7, 33, "Tackle", 40),
        A(7, 86, "Thunder Wave", 90), A(7, 207, "Swagger", 85), PP(7, 282, "Knock Off", 20), A(7, 464, "Dark Void", 50),
        P(7, 389, "Sucker Punch", 70),

        // --- Generation 8 ---
        P(8, 229, "Rapid Spin", 50),

        // --- Generation 9 ---
        PP(9, 105, "Recover", 5), PP(9, 135, "Soft-Boiled", 5), PP(9, 156, "Rest", 5), PP(9, 208, "Milk Drink", 5),
        P(9, 295, "Luster Purge", 95), P(9, 296, "Mist Ball", 95), PP(9, 303, "Slack Off", 5), PP(9, 355, "Roost", 5),
    ];

    private static StatChange S(int gen, int species, string name, params (int, int)[] stats)
    {
        return new(gen, species, name, stats);
    }

    /// <summary>Official base stat changes made by later generations.</summary>
    public static IReadOnlyList<StatChange> StatChanges { get; } =
    [
        // --- Generation 6 ---
        S(6, 12, "Butterfree", (SpA, 90)), S(6, 15, "Beedrill", (Atk, 90)), S(6, 18, "Pidgeot", (Spe, 101)),
        S(6, 25, "Pikachu", (Def, 40), (SpD, 50)), S(6, 26, "Raichu", (Spe, 110)), S(6, 31, "Nidoqueen", (Atk, 92)),
        S(6, 34, "Nidoking", (Atk, 102)), S(6, 36, "Clefable", (SpA, 95)), S(6, 40, "Wigglytuff", (SpA, 85)),
        S(6, 45, "Vileplume", (SpA, 110)), S(6, 62, "Poliwrath", (Atk, 95)), S(6, 65, "Alakazam", (SpD, 95)),
        S(6, 71, "Victreebel", (SpD, 70)), S(6, 76, "Golem", (Atk, 120)), S(6, 181, "Ampharos", (Def, 85)),
        S(6, 182, "Bellossom", (Def, 95)), S(6, 184, "Azumarill", (SpA, 60)), S(6, 189, "Jumpluff", (SpD, 95)),
        S(6, 267, "Beautifly", (SpA, 100)), S(6, 295, "Exploud", (SpD, 73)), S(6, 398, "Staraptor", (SpD, 60)),
        S(6, 407, "Roserade", (Def, 65)), S(6, 508, "Stoutland", (Atk, 110)), S(6, 521, "Unfezant", (Atk, 115)),
        S(6, 526, "Gigalith", (SpD, 80)), S(6, 537, "Seismitoad", (Atk, 95)), S(6, 542, "Leavanny", (SpD, 80)),
        S(6, 545, "Scolipede", (Atk, 100)), S(6, 553, "Krookodile", (Def, 80)),

        // --- Generation 7 ---
        S(7, 24, "Arbok", (Atk, 95)), S(7, 51, "Dugtrio", (Atk, 100)), S(7, 83, "Farfetch'd", (Atk, 90)),
        S(7, 85, "Dodrio", (Spe, 110)), S(7, 101, "Electrode", (Spe, 150)), S(7, 103, "Exeggutor", (SpD, 75)),
        S(7, 164, "Noctowl", (SpA, 86)), S(7, 168, "Ariados", (SpD, 70)), S(7, 211, "Qwilfish", (Def, 85)),
        S(7, 219, "Magcargo", (Hp, 60), (SpA, 90)), S(7, 222, "Corsola", (Hp, 65), (Def, 95), (SpD, 95)),
        S(7, 226, "Mantine", (Hp, 85)), S(7, 277, "Swellow", (SpA, 75)), S(7, 279, "Pelipper", (SpA, 95)),
        S(7, 284, "Masquerain", (SpA, 100), (Spe, 80)), S(7, 301, "Delcatty", (Spe, 90)),
        S(7, 313, "Volbeat", (Def, 75), (SpD, 85)), S(7, 314, "Illumise", (Def, 75), (SpD, 85)),
        S(7, 337, "Lunatone", (Hp, 90)), S(7, 338, "Solrock", (Hp, 90)),
        S(7, 358, "Chimecho", (Hp, 75), (Def, 80), (SpD, 90)), S(7, 527, "Woobat", (Hp, 65)),
        S(7, 558, "Crustle", (Atk, 105)), S(7, 614, "Beartic", (Atk, 130)), S(7, 615, "Cryogonal", (Hp, 80), (Def, 50)),

        // --- Generation 8: only Aegislash changes (absent from the DS games) ---

        // --- Generation 9 ---
        S(9, 488, "Cresselia", (Def, 110), (SpD, 120)),
    ];

    /// <summary>
    /// Applies to the moves all the changes of the generations after the game's own, up to <paramref name="target"/>
    /// (in order: a Gen 7 value replaces the Gen 6 one). Returns the number of moves modified.
    /// </summary>
    public static int ApplyMoveUpdates(IReadOnlyList<MoveData> moves, int target, int gameGeneration)
    {
        var touched = new HashSet<int>();
        foreach (MoveChange c in MoveChanges.Where(c => c.Generation > gameGeneration && c.Generation <= target
            && (c.OnlyForGame == 0 || c.OnlyForGame == gameGeneration)).OrderBy(c => c.Generation))
        {
            if (c.Move >= moves.Count || !moves[c.Move].IsValid)
            {
                continue;
            }

            MoveData m = moves[c.Move];
            byte before = c.Field switch { Field.Power => m.Power, Field.Accuracy => m.Accuracy, Field.PP => m.PP, _ => m.Type };
            switch (c.Field)
            {
                case Field.Power:
                {
                    m.Power = (byte)c.Value;
                    break;
                }
                case Field.PP:
                {
                    m.PP = (byte)c.Value;
                    break;
                }
                case Field.Type:
                {
                    m.Type = (byte)c.Value;
                    break;
                }
                case Field.Accuracy:
                {
                    m.Accuracy = (byte)(c.Value == NeverMisses ? (gameGeneration == 4 ? 0 : 101) : c.Value);
                    break;
                }
            }

            byte after = c.Field switch { Field.Power => m.Power, Field.Accuracy => m.Accuracy, Field.PP => m.PP, _ => m.Type };
            if (before != after)
            {
                touched.Add(c.Move);
            }
        }

        return touched.Count;
    }

    /// <summary>New stats (species → changed stats) accumulated up to <paramref name="target"/>.</summary>
    public static IEnumerable<(int Species, (int Stat, int Value)[] Stats)> BaseStatsFor(int target, int gameGeneration)
    {
        return StatChanges.Where(c => c.Generation > gameGeneration && c.Generation <= target)
            .OrderBy(c => c.Generation)
            .Select(c => (c.Species, c.Stats));
    }
}
