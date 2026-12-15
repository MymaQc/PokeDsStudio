using System.Buffers.Binary;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Tweaks;

/// <summary>
/// Pokémon progression speed ("experience multiplier").
/// <para>
/// Rather than modifying the computation of the experience gained (battle code), we modify the six experience curves
/// of the game ("level → total experience" table, 8 tables of 101 32-bit integers, levels 0 to 100):
/// dividing the required experience by 2 is exactly the same as doubling the experience gained, for the whole game
/// (battles, Rare Candies, Pokémon given at a set level…), without touching the code.
/// </para>
/// <para>
/// The curves are recomputed from the official formulas of the six growth groups (not from the
/// current values in the ROM): the setting is idempotent and going back to ×1 restores the original tables exactly.
/// </para>
/// </summary>
public static class ExperienceRate
{
    /// <summary>Offered multipliers, as percentages (100 = original game).</summary>
    public static readonly IReadOnlyList<int> SupportedPercents = [50, 100, 150, 200, 300, 400];

    /// <summary>Original experience rate, 100 percent.</summary>
    public const int OriginalPercent = 100;

    private const int Levels = 101;
    private const int TableSize = Levels * 4;

    /// <summary>Curve of each table (tables 6 and 7 are unused copies of the "medium fast" curve).</summary>
    private static readonly GrowthRate[] s_tableCurves =
    [
        GrowthRate.MediumFast, GrowthRate.Erratic, GrowthRate.Fluctuating, GrowthRate.MediumSlow,
        GrowthRate.Fast, GrowthRate.Slow, GrowthRate.MediumFast, GrowthRate.MediumFast,
    ];

    /// <summary>Experience growth curve of a species.</summary>
    public enum GrowthRate
    {
        /// <summary>Medium Fast growth curve.</summary>
        MediumFast,
        /// <summary>Erratic growth curve.</summary>
        Erratic,
        /// <summary>Fluctuating growth curve.</summary>
        Fluctuating,
        /// <summary>Medium Slow growth curve.</summary>
        MediumSlow,
        /// <summary>Fast growth curve.</summary>
        Fast,
        /// <summary>Slow growth curve.</summary>
        Slow,
    }

    /// <summary>Label of a multiplier: "×2 (deux fois plus rapide)".</summary>
    public static string Describe(int percent)
    {
        return percent switch
        {
            100 => "×1 — d'origine",
            50 => "×0,5 (deux fois plus lent)",
            150 => "×1,5",
            200 => "×2 (deux fois plus rapide)",
            300 => "×3",
            400 => "×4",
            _ => $"×{percent / 100.0:0.##}",
        };
    }

    /// <summary>Path of the curve archive (known, or found by its structure).</summary>
    public static string? FindPath(RomProject p)
    {
        string[] known = p.Game.Family switch
        {
            Games.GameFamily.DiamondPearl => ["poketool/personal/growtbl.narc"],
            Games.GameFamily.Platinum => ["poketool/personal/pl_growtbl.narc", "poketool/personal/growtbl.narc"],
            Games.GameFamily.HeartGoldSoulSilver => ["a/0/0/3"],
            _ => ["a/0/1/7"],
        };
        foreach (string path in known)
        {
            if (p.Rom.FileExists(path) && TryParse(p.Rom.GetFile(path)) is not null)
            {
                return path;
            }
        }

        return null;
    }

    private static Narc? TryParse(byte[] data)
    {
        try
        {
            var narc = Narc.Parse(data);
            if (narc.Count != s_tableCurves.Length || narc.Files.Any(f => f.Length != TableSize))
            {
                return null;
            }
            // Recognition by shape: level 1 at 0 and increasing curve.
            for (int t = 0; t < narc.Count; t++)
            {
                uint[] v = Read(narc[t]);
                if (v[1] != 0 || Enumerable.Range(2, Levels - 2).Any(l => v[l] <= v[l - 1]))
                {
                    return null;
                }
            }

            return narc;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>True if the experience tables were found in this ROM.</summary>
    public static bool IsSupported(RomProject p)
    {
        return FindPath(p) is not null;
    }

    /// <summary>Current multiplier (percentage), or null if the curves were modified in another way.</summary>
    public static int? GetPercent(RomProject p)
    {
        if (FindPath(p) is not { } path)
        {
            return null;
        }

        var narc = Narc.Parse(p.Rom.GetFile(path));
        foreach (int percent in SupportedPercents)
        {
            if (Enumerable.Range(0, narc.Count).All(t => Read(narc[t]).SequenceEqual(Table(s_tableCurves[t], percent))))
            {
                return percent;
            }
        }

        return null;
    }

    /// <summary>Applies the multiplier. Returns false if nothing changed.</summary>
    public static bool SetPercent(RomProject p, int percent)
    {
        if (!SupportedPercents.Contains(percent))
        {
            throw new ArgumentOutOfRangeException(nameof(percent), $"Multiplicateur non pris en charge : {percent} %.");
        }

        string path = FindPath(p) ?? throw new NotSupportedException("Courbes d'expérience introuvables dans cette ROM.");
        if (GetPercent(p) == percent)
        {
            return false;
        }

        var narc = Narc.Parse(p.Rom.GetFile(path));
        for (int t = 0; t < narc.Count; t++)
        {
            byte[] data = new byte[TableSize];
            uint[] values = Table(s_tableCurves[t], percent);
            for (int l = 0; l < Levels; l++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4 * l), values[l]);
            }

            narc[t] = data;
        }

        p.Rom.SetFile(path, narc.ToBytes());
        return true;
    }

    /// <summary>"Level → total experience" curve (levels 0 to 100) divided by the multiplier.</summary>
    public static uint[] Table(GrowthRate rate, int percent)
    {
        uint[] values = new uint[Levels];
        for (int level = 2; level < Levels; level++)
        {
            long v = Formula(rate, level) * 100 / percent;
            // Always strictly increasing, even for a high multiplier at the first levels.
            values[level] = (uint)Math.Max(v, values[level - 1] + 1);
        }

        return values;
    }

    /// <summary>Official growth group formulas (total experience needed to reach a level).</summary>
    public static long Formula(GrowthRate rate, int n)
    {
        if (n <= 1)
        {
            return 0;
        }

        long n3 = (long)n * n * n;
        return rate switch
        {
            GrowthRate.MediumFast => n3,
            GrowthRate.Fast => 4 * n3 / 5,
            GrowthRate.Slow => 5 * n3 / 4,
            GrowthRate.MediumSlow => 6 * n3 / 5 - 15L * n * n + 100L * n - 140,
            GrowthRate.Erratic => n switch
            {
                <= 50 => n3 * (100 - n) / 50,
                <= 68 => n3 * (150 - n) / 100,
                <= 98 => n3 * ((1911 - 10 * n) / 3) / 500,
                _ => n3 * (160 - n) / 100,
            },
            _ => n switch // Fluctuating
            {
                <= 15 => n3 * ((n + 1) / 3 + 24) / 50,
                <= 36 => n3 * (n + 14) / 50,
                _ => n3 * (n / 2 + 32) / 50,
            },
        };
    }

    private static uint[] Read(byte[] data)
    {
        return Enumerable.Range(0, Levels).Select(l => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4 * l))).ToArray();
    }
}
