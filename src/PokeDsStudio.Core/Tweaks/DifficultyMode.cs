using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;

namespace PokeDsStudio.Core.Tweaks;

/// <summary>B2W2 difficulty mode setting.</summary>
public enum DifficultySetting
{
    /// <summary>As in the game: the modes unlock with the Easy and Challenge Keys, earned after the League.</summary>
    Original,
    /// <summary>Both Keys are usable from the first playthrough (title screen: "Unova Link", "Key System").</summary>
    Unlocked,
    /// <summary>Easy Mode is always active.</summary>
    Easy,
    /// <summary>Normal mode is always active.</summary>
    Normal,
    /// <summary>Challenge Mode is always active.</summary>
    Challenge,
}

/// <summary>
/// Easy and Challenge Modes of B2W2. The ARM9 reads the mode from the save (0 easy, 1 normal, 2 challenge) and checks
/// with another function that a Key is usable (0 Easy, 1 Challenge, then cities and rooms).
/// <list type="bullet">
/// <item>Forced mode: the first function always returns the same value.</item>
/// <item>Unlocked modes: the second one answers yes for Keys 0 and 1, leaving the others unchanged.</item>
/// </list>
/// The trainers' level gap depends on the zone: see <see cref="Maps.ZoneSettings.ModeLevels"/>.
/// </summary>
public static class DifficultyMode
{
    /// <summary>Display labels of the difficulty options, in the order of the settings.</summary>
    public static readonly IReadOnlyList<string> Labels =
        ["Comme dans le jeu (clés gagnées après la Ligue)", "Au choix dès le début", "Toujours Facile", "Toujours Normal", "Toujours Défi"];

    private const string ModePattern = "?? ?? ?? ?? 0B 1C 07 49 00 22 43 40 90 00 08 58 83 42 01 D1 10 1C 70 47 52 1C 03 2A F6 DB 01 20 70 47";

    /// <summary>Starts 32 bytes before the function: it jumps to the end of the previous one ("yes" then
    /// "no").</summary>
    private const string KeyPattern = "01 20 70 47 00 20 70 47 ?? ?? ?? ?? 8B 00 03 49 CA 58 41 6B C0 18 51 40 41 61 70 47 ?? ?? ?? ?? "
        + "?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? ?? 70 47";
    private const int KeyCode = 0x20;

    private static readonly byte[] s_originalMode = [0x81, 0x6A, 0x40, 0x6B];
    private static readonly byte[] s_originalKey =
        [0x8A, 0x00, 0x81, 0x18, 0x49, 0x69, 0x40, 0x6B, 0x41, 0x40, 0x04, 0x48, 0x80, 0x58, 0x81, 0x42, 0x01, 0xD1, 0x01, 0x20, 0x70, 0x47, 0x00, 0x20];

    /// <summary>cmp r1, 2 ; blo yes ; (original computation) ; cmp r1, r0 ; beq yes ; b no.</summary>
    private static readonly byte[] s_freeKey =
        [0x02, 0x29, 0xED, 0xD3, 0x8A, 0x00, 0x81, 0x18, 0x49, 0x69, 0x40, 0x6B, 0x41, 0x40, 0x03, 0x48, 0x80, 0x58, 0x81, 0x42, 0xE4, 0xD0, 0xE5, 0xE7];

    private static byte[] Forced(int mode)
    {
        return [(byte)mode, 0x20, 0x70, 0x47]; // mov r0, mode ; bx lr
    }

    private static (int Mode, int Key)? Find(RomProject p)
    {
        if (p.Game.Family != GameFamily.Black2White2)
        {
            return null;
        }

        byte[] a = p.GetArm9View();
        var modes = Thumb.FindAll(a, ModePattern).Where(o => Is(a, o, s_originalMode) || Enumerable.Range(0, 3).Any(m => Is(a, o, Forced(m)))).ToList();
        var keys = Thumb.FindAll(a, KeyPattern).Select(o => o + KeyCode).Where(o => Is(a, o, s_originalKey) || Is(a, o, s_freeKey)).ToList();
        return modes.Count == 1 && keys.Count == 1 ? (modes[0], keys[0]) : null;
    }

    private static bool Is(byte[] a, int o, byte[] code)
    {
        return a.AsSpan(o, code.Length).SequenceEqual(code);
    }

    /// <summary>True if the difficulty code was recognized in this ROM.</summary>
    public static bool IsSupported(RomProject p)
    {
        return Find(p) is not null;
    }

    /// <summary>Reads the difficulty setting currently applied to the ROM.</summary>
    public static DifficultySetting Get(RomProject p)
    {
        if (Find(p) is not { } at)
        {
            return DifficultySetting.Original;
        }

        byte[] a = p.GetArm9View();
        for (int m = 0; m < 3; m++)
        {
            if (Is(a, at.Mode, Forced(m)))
            {
                return DifficultySetting.Easy + m;
            }
        }

        return Is(a, at.Key, s_freeKey) ? DifficultySetting.Unlocked : DifficultySetting.Original;
    }

    /// <summary>
    /// Applies a difficulty setting to the ARM9 code, and throws NotSupportedException if the code is not recognized.
    /// </summary>
    public static void Set(RomProject p, DifficultySetting setting)
    {
        (int Mode, int Key) at = Find(p) ?? throw new NotSupportedException("Mode de difficulté : code non reconnu dans cette ROM.");
        if (Get(p) == setting)
        {
            return;
        }

        p.Rom.DecompressArm9();
        (setting >= DifficultySetting.Easy ? Forced(setting - DifficultySetting.Easy) : s_originalMode).CopyTo(p.Rom.Arm9, at.Mode);
        (setting == DifficultySetting.Unlocked ? s_freeKey : s_originalKey).CopyTo(p.Rom.Arm9, at.Key);
    }
}
