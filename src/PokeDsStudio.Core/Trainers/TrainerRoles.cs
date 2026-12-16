using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Trainers;

/// <summary>Role of a trainer for the randomizer.</summary>
public enum TrainerRole
{
    /// <summary>Regular trainer (routes, caves, Gyms…).</summary>
    Regular,
    /// <summary>Gym Leader, Elite Four, Champion, rival, team leader or commander, "boss".</summary>
    Important,
    /// <summary>The player's partner in a multi battle, or the player's class: never modified.</summary>
    Partner,
}

/// <summary>
/// Detects important trainers and battles with several trainers, independently of the language:
/// <list type="bullet">
/// <item>trainer classes are numbers (identical in all languages of a given game);</item>
/// <item>rivals are also found by <see cref="RivalBattles"/> (teams built around the starters);</item>
/// <item>"multi" battles (two independent trainers facing the player, with or without a partner)
/// come from the lists of Universal Pokemon Randomizer ZX: these trainers must not exceed 3 Pokémon.</item>
/// </list>
/// Platinum keeps the classes of Diamond/Pearl and adds those of the Battle Frontier.
/// </summary>
public sealed class TrainerRoles
{
    private readonly HashSet<int> _importantTrainers;
    private readonly HashSet<int> _importantClasses;
    private readonly HashSet<int> _partnerClasses;
    private readonly HashSet<int> _alwaysMulti;
    private readonly HashSet<int> _potentialMulti;
    private readonly Dictionary<int, int> _classOf;

    private TrainerRoles(HashSet<int> importantTrainers, HashSet<int> importantClasses, HashSet<int> partnerClasses,
        HashSet<int> alwaysMulti, HashSet<int> potentialMulti, Dictionary<int, int> classOf)
    {
        _importantTrainers = importantTrainers;
        _importantClasses = importantClasses;
        _partnerClasses = partnerClasses;
        _alwaysMulti = alwaysMulti;
        _potentialMulti = potentialMulti;
        _classOf = classOf;
    }

    /// <summary>Analyzes the trainers as they are in the .nds file (the classes do not change afterwards).</summary>
    public static TrainerRoles Analyse(RomProject p)
    {
        var classOf = new Dictionary<int, int>();
        if (p.Has(GameFile.TrainerData))
        {
            var data = Narc.Parse(p.Rom.GetFile(p.Paths[GameFile.TrainerData]));
            for (int i = 0; i < data.Count; i++)
            {
                if (data[i].Length >= 2)
                {
                    classOf[i] = data[i][1];
                }
            }
        }

        var rivals = RivalBattles.Find(p).SelectMany(g => g.Trainers).ToHashSet();
        (HashSet<int> important, HashSet<int> partners) = ClassTables(p.Game.Family);
        (HashSet<int> always, HashSet<int> potential) = MultiBattles(p.Game);
        return new TrainerRoles(rivals, important, partners, always, potential, classOf);
    }

    /// <summary>Classes of important trainers and of partners (0 and 1 = the player, always partners).</summary>
    public static (HashSet<int> Important, HashSet<int> Partners) ClassTables(GameFamily family)
    {
        return family switch
        {
            // Gym Leaders 62, 64, 74-79; Elite Four 65-68; Champion 69; rival 63; commanders 72, 87, 88; Cyrus 86;
            // Tower Tycoon 97. Partners of two-player battles (90-94) and the Professor's assistant (95, 96).
            GameFamily.DiamondPearl => (
                [62, 63, 64, 65, 66, 67, 68, 69, 72, 74, 75, 76, 77, 78, 79, 86, 87, 88, 97],
                [0, 1, 90, 91, 92, 93, 94, 95, 96]),
            // Same classes, plus the Battle Frontier Brains 99-102.
            GameFamily.Platinum => (
                [62, 63, 64, 65, 66, 67, 68, 69, 72, 74, 75, 76, 77, 78, 79, 86, 87, 88, 97, 99, 100, 101, 102],
                [0, 1, 90, 91, 92, 93, 94, 95, 96]),
            // Johto/Kanto Gym Leaders 66-76, 98, 103-108, 110; Elite Four 87-89, 112; Lance 86; rival 23; Red 109;
            // Team Rocket Executives 114, 116-118; Giovanni 124; Battle Frontier Brains 97, 99-102.
            // Partners: 90-94, Lance as partner (123).
            GameFamily.HeartGoldSoulSilver => (
                [23, 66, 67, 70, 72, 73, 74, 75, 76, 86, 87, 88, 89, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107,
                    108, 109, 110, 112, 114, 116, 117, 118, 124],
                [0, 1, 90, 91, 92, 93, 94, 123]),
            // Gym Leaders 10-12, 19-23, 54-56; Elite Four 78-81; Champion 89; Cheren 37, Bianca 38; N 40, 47, 101;
            // Ghetis 82; Subway Bosses 88, 102; Cynthia 100.
            GameFamily.BlackWhite => (
                [10, 11, 12, 19, 20, 21, 22, 23, 37, 38, 40, 47, 54, 55, 56, 78, 79, 80, 81, 82, 88, 89, 100, 101, 102],
                [0, 1]),
            // Gym Leaders 112-119; Elite Four 78-81; Champion 193; rival 145; Bianca 38, Cheren 197; N 40; Ghetis 189;
            // Colress 186, 195, 235; Carmine 191; Shadow Triad 192; Rood 190; Cilan/Chili/Cress 10-12; Alder 89;
            // Cynthia 100; Subway Bosses 155, 165; Benga 227.
            _ => (
                [10, 11, 12, 38, 40, 78, 79, 80, 81, 89, 100, 112, 113, 114, 115, 116, 117, 118, 119, 145, 155, 165, 186,
                    189, 190, 191, 192, 193, 195, 197, 227, 235],
                [0, 1]),
        };
    }

    /// <summary>
    /// Trainers of multi battles (trainer no., identical in all languages): "always" (the
    /// script makes them fight together) and "possible" (two trainers that can spot you at the same time).
    /// Lists taken from UPR ZX (Gen4Constants/Gen5Constants).
    /// </summary>
    public static (HashSet<int> Always, HashSet<int> Potential) MultiBattles(GameInfo game)
    {
        HashSet<int> dpAlways = [414, 415, 419, 420, 426, 427, 521, 527, 528, 561, 590, 835, 836, 848, 849, 407];
        HashSet<int> dpPotential =
        [
            34, 35, 82, 83, 84, 85, 95, 96, 104, 106, 160, 186, 191, 201, 202, 203, 204, 205, 206, 278, 287, 337, 358,
            359, 360, 372, 373, 379, 383, 386, 388, 389, 390, 392, 393, 394, 395, 396, 397, 398, 399, 400, 443, 445,
            446, 447, 450, 452, 453, 454, 455, 459, 494, 496, 499, 500, 505, 506, 554, 555, 556, 560, 562, 566, 569,
            570, 571, 572, 575, 579, 580, 581, 582, 584, 585, 586, 589, 591, 594, 596, 599, 602, 606,
        ];
        switch (game.Family)
        {
            case GameFamily.DiamondPearl:
            {
                return (dpAlways, dpPotential);
            }
            case GameFamily.Platinum:
            {
                dpAlways.UnionWith([921, 922]);
                return (dpAlways, dpPotential);
            }
            case GameFamily.HeartGoldSoulSilver:
            {
                return ([120, 354, 355, 417, 479, 499, 679, 680, 733, 734], [147, 151, 423, 564, 567, 575, 576, 577, 579]);
            }
            case GameFamily.BlackWhite:
            {
                return ([62, 63, 401, 402], []);
            }
            default:
            {
                bool isBlack2 = game.Version == GameVersion.Black2;
                HashSet<int> always =
                [
                    342, 347, 356, 374, 375, 376, 377, 494, 495, 496, 614, 615, 643, 644, 704, 705, 797, 798, 799, 807, 809,
                ];
                HashSet<int> potential = [513, 522, 602, 603, 788, 790, 791, 792, 793];
                if (isBlack2)
                {
                    always.UnionWith([521, 789]);
                    potential.UnionWith([520, 786]);
                }
                else
                {
                    always.UnionWith([519, 787]);
                    potential.UnionWith([514, 521]);
                }

                return (always, potential);
            }
        }
    }

    /// <summary>Returns the trainer class number of a trainer, or -1 if unknown.</summary>
    public int ClassOf(int trainer)
    {
        return _classOf.TryGetValue(trainer, out int c) ? c : -1;
    }

    /// <summary>Returns the role of a trainer, such as partner or important trainer.</summary>
    public TrainerRole RoleOf(int trainer)
    {
        int cls = ClassOf(trainer);
        if (_partnerClasses.Contains(cls))
        {
            return TrainerRole.Partner;
        }

        if (_importantClasses.Contains(cls) || _importantTrainers.Contains(trainer))
        {
            return TrainerRole.Important;
        }

        return TrainerRole.Regular;
    }

    /// <summary>True if the trainer class is considered important, such as a Gym Leader or Elite Four member.</summary>
    public bool IsImportantClass(int cls)
    {
        return _importantClasses.Contains(cls);
    }

    /// <summary>True if the trainer class is one of an ally who fights beside the player.</summary>
    public bool IsPartnerClass(int cls)
    {
        return _partnerClasses.Contains(cls);
    }

    /// <summary>The trainer fights alongside another opposing trainer (always or sometimes): at most 3
    /// Pokémon.</summary>
    public bool IsMultiBattle(int trainer)
    {
        return _alwaysMulti.Contains(trainer) || _potentialMulti.Contains(trainer);
    }

    /// <summary>The trainer always fights alongside another trainer (scripted battle).</summary>
    public bool IsAlwaysMultiBattle(int trainer)
    {
        return _alwaysMulti.Contains(trainer);
    }
}
