using System.Buffers.Binary;
using PokeDsStudio.Core.Encounters;

namespace PokeDsStudio.Core.Pokemon;

/// <summary>
/// Appearance rate of shiny Pokémon (Gen 4 and 5).
/// <para>
/// The game considers a Pokémon shiny if <c>(ID ^ secret ID ^ PID high ^ PID low) &lt; 8</c>, that is 8 chances in
/// 65,536 (1 in 8,192). This test is compiled to Thumb: three <c>eors</c> close together then <c>cmp rN, #8</c>
/// followed by a conditional branch. It is found by pattern in the ARM9 (the test function, and in Gen 4 an "inline"
/// copy in the Pokémon creation). The threshold becomes 8 × 8192 / N:
/// up to 255, the constant of the <c>cmp</c> is simply changed; beyond that, <c>cmp rN, #threshold</c> becomes
/// <c>lsrs rN, rN, #log2(threshold)</c> and the "≥ threshold" branch becomes "≠ 0" (the result is identical).
/// </para>
/// <para>
/// The maximum rate is 1 in 8: several game routines roll a new PID or ID "while the Pokémon is
/// shiny" (NPC Pokémon…); with 100% shinies, they would loop forever.
/// </para>
/// </summary>
public static class ShinyRate
{
    /// <summary>Original rate: 1 chance in 8,192.</summary>
    public const int OriginalOdds = 8192;

    /// <summary>Rates offered (1 chance in N), from rarest to most frequent.</summary>
    public static readonly IReadOnlyList<int> SupportedOdds = [8192, 4096, 2048, 1024, 512, 256, 128, 64, 32, 16, 8];

    /// <summary>Label of a rate: "1 sur 4096 (0,024 %)".</summary>
    public static string Describe(int odds)
    {
        string percent = (100.0 / odds).ToString(odds >= 1000 ? "0.000" : odds >= 100 ? "0.00" : "0.#");
        return $"1 sur {odds} ({percent} %)" + (odds == OriginalOdds ? " — d'origine" : odds == 4096 ? " — comme en Gen 6+" : "");
    }

    /// <summary>Location of a test in the decompressed ARM9.</summary>
    /// <param name="Offset">Offset of the <c>cmp</c>/<c>lsrs</c> instruction.</param>
    /// <param name="Register">Register compared.</param>
    /// <param name="IsShinyBranch">true if the following branch is taken when the Pokémon is shiny
    /// ("while shiny" loop); false if it is taken when it is not.</param>
    /// <param name="Threshold">Current threshold (8 originally).</param>
    public sealed record Site(int Offset, int Register, bool IsShinyBranch, int Threshold);

    /// <summary>Returns true if the game's ARM9 contains a shiny check that can be patched.</summary>
    public static bool IsSupported(RomProject p)
    {
        return FindSites(Arm9(p)).Any(s => !s.IsShinyBranch);
    }

    /// <summary>Current rate (1 chance in N), or null if the test cannot be found in this ROM.</summary>
    public static int? GetOdds(RomProject p)
    {
        Site? main = FindSites(Arm9(p)).FirstOrDefault(s => !s.IsShinyBranch);
        return main is null || main.Threshold <= 0 ? null : 65536 / main.Threshold;
    }

    /// <summary>Applies the rate "1 chance in <paramref name="odds"/>". Returns the number of tests modified.</summary>
    public static int SetOdds(RomProject p, int odds)
    {
        if (!SupportedOdds.Contains(odds))
        {
            throw new ArgumentOutOfRangeException(nameof(odds), $"Taux non pris en charge : 1 sur {odds}.");
        }

        IReadOnlyList<Site> sites = FindSites(Arm9(p));
        if (!sites.Any(s => !s.IsShinyBranch))
        {
            throw new NotSupportedException("Test des Pokémon chromatiques introuvable dans cette ROM.");
        }

        int threshold = 65536 / odds;
        if (sites.All(s => s.Threshold == threshold))
        {
            return 0;
        }

        p.Rom.DecompressArm9();
        byte[] arm9 = p.Rom.Arm9;
        foreach (Site site in sites)
        {
            Write(arm9, site, threshold);
        }

        return sites.Count;
    }

    private static byte[] Arm9(RomProject p)
    {
        return EncounterLocations.DecompressedArm9Copy(p.Rom);
    }

    // ------------------------------------------------------------------ Thumb pattern

    /// <summary>Finds the tests: three <c>eors rN, …</c> close together, then the threshold test and its
    /// branch.</summary>
    public static IReadOnlyList<Site> FindSites(byte[] arm9)
    {
        var sites = new List<Site>();
        for (int i = 10; i + 4 <= arm9.Length; i += 2)
        {
            int op = U16(arm9, i);
            int branch = U16(arm9, i + 2);
            int reg;
            int threshold;
            bool isShinyBranch;
            if ((op & 0xF800) == 0x2800)
            {
                // cmp rN, #imm ; bcs (not shiny) or bcc (shiny)
                reg = (op >> 8) & 7;
                threshold = op & 0xFF;
                int cond = (branch >> 8) & 0xF;
                if ((branch & 0xF000) != 0xD000 || cond is not (2 or 3) || threshold == 0)
                {
                    continue;
                }

                isShinyBranch = cond == 3;
            }
            else if ((op & 0xF800) == 0x0800)
            {
                // lsrs rN, rN, #s ; bne (not shiny) or beq (shiny) — form written by PokeDsStudio
                reg = op & 7;
                int shift = (op >> 6) & 0x1F;
                int cond = (branch >> 8) & 0xF;
                if (((op >> 3) & 7) != reg || shift is < 8 or > 15 || (branch & 0xF000) != 0xD000 || cond is not (0 or 1))
                {
                    continue;
                }

                threshold = 1 << shift;
                isShinyBranch = cond == 0;
            }
            else
            {
                continue;
            }

            // Three "eors rN, …" among the five preceding instructions (the compiler sometimes interleaves one).
            int eors = 0;
            for (int k = 1; k <= 5 && i - 2 * k >= 0; k++)
            {
                int e = U16(arm9, i - 2 * k);
                if ((e & 0xFFC0) == 0x4040 && (e & 7) == reg)
                {
                    eors++;
                }
            }

            if (eors >= 3)
            {
                sites.Add(new Site(i, reg, isShinyBranch, threshold));
            }
        }

        return sites;
    }

    private static void Write(byte[] arm9, Site site, int threshold)
    {
        int branch = U16(arm9, site.Offset + 2);
        int target = branch & 0xFF;
        int op;
        int cond;
        if (threshold <= 0xFF)
        {
            op = 0x2800 | site.Register << 8 | threshold;
            cond = site.IsShinyBranch ? 3 : 2; // bcc / bcs
        }
        else
        {
            int shift = System.Numerics.BitOperations.Log2((uint)threshold);
            op = 0x0800 | shift << 6 | site.Register << 3 | site.Register;
            cond = site.IsShinyBranch ? 0 : 1; // beq / bne
        }

        BinaryPrimitives.WriteUInt16LittleEndian(arm9.AsSpan(site.Offset), (ushort)op);
        BinaryPrimitives.WriteUInt16LittleEndian(arm9.AsSpan(site.Offset + 2), (ushort)(0xD000 | cond << 8 | target));
    }

    private static int U16(byte[] a, int o)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(a.AsSpan(o));
    }
}
