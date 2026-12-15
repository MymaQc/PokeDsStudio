using PokeDsStudio.Core.Items;

namespace PokeDsStudio.Core.Tweaks;

/// <summary>
/// Reusable TMs (Gen 4: DP, Pt, HGSS; in Gen 5 TMs are already not consumed).
/// <para>
/// After a move is learned from a TM/HM, the party screen does:
/// <c>if (item != 0 &amp;&amp; !IsHM(move)) RemoveFromBag(bag, item, 1, heap);</c>.
/// The "is an HM" test walks a table of 8 moves (Cut, Fly, Surf…); this small function is recognized by
/// its code, then the call followed by <c>cmp r0,#0 ; bne</c> and <c>movs r2,#1</c> (quantity removed).
/// The tweak turns that <c>bne</c> into <c>b</c> (same displacement): the item is never removed.
/// The bag display (quantity "×1" under the TM) is not modified.
/// </para>
/// </summary>
public static class ReusableTms
{
    /// <summary>Function "is the move an HM?" (loop over 8 u16 entries), literal excluded.</summary>
    private const string IsHmMovePattern =
        "?? 4A 00 23 59 00 51 18 ?? 31 09 88 88 42 01 D1 01 20 70 47 59 1C 09 06 0B 0E 08 2B F2 D3 00 20 70 47";

    /// <summary>Site: offset of the branch (original bne, b once tweaked).</summary>
    internal sealed record Site(int Offset, bool IsPatched);

    /// <summary>True if the game is Gen 4 and the TM consumption code was recognized.</summary>
    public static bool IsSupported(RomProject p)
    {
        return p.Game.Generation == 4 && Find(p.GetArm9View()) is not null;
    }

    /// <summary>True if the game is Gen 4 and the reusable TM patch is applied.</summary>
    public static bool IsEnabled(RomProject p)
    {
        return p.Game.Generation == 4 && Find(p.GetArm9View()) is { IsPatched: true };
    }

    /// <summary>Makes TMs reusable or restores the original behavior (original byte restored).</summary>
    public static void SetEnabled(RomProject p, bool isEnabled)
    {
        Site site = (p.Game.Generation == 4 ? Find(p.GetArm9View()) : null)
            ?? throw new NotSupportedException("CT réutilisables non prises en charge pour cette ROM (code introuvable).");
        if (site.IsPatched == isEnabled)
        {
            return;
        }

        p.Rom.DecompressArm9();
        p.Rom.Arm9[site.Offset + 1] = isEnabled ? (byte)0xE0 : (byte)0xD1; // b / bne, same positive displacement
    }

    internal static Site? Find(byte[] arm9)
    {
        List<int> isHm = Thumb.FindAll(arm9, IsHmMovePattern, 4);
        if (isHm.Count != 1)
        {
            return null;
        }

        int func = isHm[0];
        Site? found = null;
        for (int o = 0; o + 14 <= arm9.Length; o += 2)
        {
            if (Thumb.BlTarget(arm9, o) != func)
            {
                continue;
            }

            int cmp = o + 4;
            int branch = o + 6;
            // cmp r0,#0 ; bne/b +d (d small and positive) ; then, in the skipped area, movs r2,#1 and a call.
            if (Thumb.U16(arm9, cmp) != 0x2800 || arm9[branch + 1] is not (0xD1 or 0xE0) || arm9[branch] is 0 or > 0x10)
            {
                continue;
            }

            int skipped = arm9[branch] * 2 + 2; // bytes skipped after the branch
            var zone = Enumerable.Range(0, skipped / 2).Select(k => branch + 2 + 2 * k).ToList();
            if (!zone.Any(z => Thumb.U16(arm9, z) == 0x2201) || !zone.Any(z => Thumb.BlTarget(arm9, z) is not null))
            {
                continue;
            }

            if (found is not null)
            {
                return null; // ambiguous
            }

            found = new Site(branch, arm9[branch + 1] == 0xE0);
        }

        return found;
    }
}
