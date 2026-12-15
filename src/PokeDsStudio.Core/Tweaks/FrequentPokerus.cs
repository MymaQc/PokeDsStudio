using PokeDsStudio.Core.Items;

namespace PokeDsStudio.Core.Tweaks;

/// <summary>
/// Pokérus from the first battle (all games). After a battle, the game draws a number out of 65,536 and infects a
/// party Pokémon only for three values (0x4000, 0x8000, 0xC000). The first comparison, "equal to 0x4000:
/// infect", becomes an unconditional jump: a single byte changes (<c>beq</c> → <c>b</c>, same destination).
/// The rest is the game's own: random Pokémon pick, strain, duration, spread to neighbors, immunity afterwards.
/// </summary>
public static class FrequentPokerus
{
    /// <summary>Gen 4 (draw in r0, constants in r1); the jump is at +6.</summary>
    private const string Gen4Pattern = "01 21 89 03 88 42 06 ?? 49 00 88 42 03 D0 03 21 89 03 88 42 ?? D1";

    /// <summary>Gen 5 (draw in r4, constants in r0).</summary>
    private const string Gen5Pattern = "01 20 80 03 84 42 06 ?? 40 00 84 42 03 D0 03 20 80 03 84 42 ?? D1";

    private const int Branch = 7;
    private const byte IfEqual = 0xD0;
    private const byte Always = 0xE0;

    /// <summary>Position of the jump in the ARM9, or null if the code is not recognized.</summary>
    internal static int? FindSite(byte[] arm9, int generation)
    {
        var hits = Thumb.FindAll(arm9, generation == 4 ? Gen4Pattern : Gen5Pattern).Where(o => arm9[o + Branch] is IfEqual or Always).ToList();
        return hits.Count == 1 ? hits[0] + Branch : null;
    }

    /// <summary>True if the Pokérus draw code was recognized in this ROM.</summary>
    public static bool IsSupported(RomProject p)
    {
        return FindSite(p.GetArm9View(), p.Game.Generation) is not null;
    }

    /// <summary>True if the Pokérus patch is currently applied.</summary>
    public static bool IsEnabled(RomProject p)
    {
        return p.GetArm9View() is var a && FindSite(a, p.Game.Generation) is { } o && a[o] == Always;
    }

    /// <summary>
    /// Applies or removes the Pokérus patch, and throws NotSupportedException if the draw code is not recognized.
    /// </summary>
    public static void SetEnabled(RomProject p, bool isEnabled)
    {
        int o = FindSite(p.GetArm9View(), p.Game.Generation)
            ?? throw new NotSupportedException("Pokérus : code du tirage non reconnu dans cette ROM.");
        p.Rom.DecompressArm9();
        p.Rom.Arm9[o] = isEnabled ? Always : IfEqual;
    }
}
