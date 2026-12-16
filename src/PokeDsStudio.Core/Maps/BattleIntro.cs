using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.Core.Maps;

/// <summary>
/// Battle intro animation of Platinum and HeartGold/SoulSilver. The game picks the animation of ordinary battles from the
/// terrain, through a jump table that has no case for the League rooms and the Distortion World (terrains 12 to 23): the
/// animation number is then left undefined and the game freezes (observed in both games). The original game never gets
/// there, because the battles of these places have their own animation. The fix points these terrains to the animation
/// used on plain ground.
/// </summary>
public static class BattleIntro
{
    /// <summary>First battle background that needs the fix in ordinary battles.</summary>
    public const int FirstUnsafeBackground = 12;

    private const int FirstCase = 12;
    private const int CaseCount = 12;
    private const int TableStart = 16;
    private const int PlainCase = 0x30;

    // cmp rX, #24 ; bhi ; adds rX, rX, rX ; add rX, pc ; ldrh rX, [rX, #6] ; lsls ; asrs ; add pc, rX ; cases 0 to 11
    // (rX = r1 in Platinum, r0 in HeartGold/SoulSilver).
    private const string Pattern = "18 ?? ?? D8 ?? 18 ?? 44 ?? 88 ?? 04 ?? 14 ?? 44 "
        + "30 00 30 00 30 00 30 00 30 00 38 00 30 00 34 00 30 00 30 00 30 00 30 00";

    private static int? OverlayOf(GameFamily family)
    {
        return family switch
        {
            GameFamily.Platinum => 5,
            GameFamily.HeartGoldSoulSilver => 1,
            _ => null,
        };
    }

    /// <summary>True if ordinary battles on this background freeze the game without the fix.</summary>
    public static bool NeedsFix(GameFamily family, int background)
    {
        return OverlayOf(family) is not null && background >= FirstUnsafeBackground;
    }

    /// <summary>True if the fix is in the ROM.</summary>
    public static bool IsFixed(RomProject p)
    {
        if (OverlayOf(p.Game.Family) is not { } overlay)
        {
            return false;
        }

        byte[] code = p.Rom.GetOverlay(overlay);
        return Thumb.FindAll(code, Pattern) is [int start] && Thumb.U16(code, start + TableStart + FirstCase * 2) == PlainCase;
    }

    /// <summary>Applies the fix, with no effect if it is already there or if the game does not need it.</summary>
    public static void Fix(RomProject p)
    {
        if (OverlayOf(p.Game.Family) is not { } overlay || IsFixed(p))
        {
            return;
        }

        byte[] code = p.Rom.GetOverlay(overlay).ToArray();
        if (Thumb.FindAll(code, Pattern) is not [int start])
        {
            throw new InvalidOperationException("Décor de combat : code d'entrée en combat inattendu, aucune modification faite.");
        }

        for (int i = 0; i < CaseCount; i++)
        {
            Thumb.W16(code, start + TableStart + (FirstCase + i) * 2, PlainCase);
        }

        p.Rom.SetOverlay(overlay, code);
    }
}
