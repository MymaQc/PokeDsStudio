using PokeDsStudio.Core.Tweaks;

namespace PokeDsStudio.Core.Trainers;

/// <summary>A stage of the adventure: trainers fought with <see cref="Badges"/> badges.</summary>
/// <param name="Badges">Number of badges the player has (0 to 8, or 16 for HGSS; the last tier includes the
/// League).</param>
/// <param name="AverageLevel">Average level of the Pokémon of the tier's regular trainers (0 if there are
/// none).</param>
/// <param name="MaxLevel">Highest level among those regular trainers.</param>
/// <param name="TrainerCount">Number of regular trainers in the tier.</param>
/// <param name="BossLevel">Level of the strongest Pokémon of the Gym Leader (or League) that closes the tier, 0 if
/// unknown.</param>
public sealed record CurveSegment(int Badges, double AverageLevel, int MaxLevel, int TrainerCount, int BossLevel)
{
    /// <summary>Returns the display label of the stage, given the total number of stages.</summary>
    public string Label(int count)
    {
        return Badges == count - 1 ? "Ligue et après" : Badges == 0 ? "0 badge" : $"{Badges} badge{(Badges > 1 ? "s" : "")}";
    }
}

/// <summary>
/// Difficulty curve: trainer levels over the course of the adventure.
/// <para>
/// The order of the adventure is not stored in the ROM: each trainer is placed in a tier based on the level of
/// their strongest Pokémon, compared with that of the Gym Leaders (known trainers of each game, see
/// <see cref="LevelCaps.DefaultCaps"/>): a level 18 trainer between a level 14 Leader and a level 22 one
/// is fought with 1 badge. The Leaders themselves are placed in their own tier. The player's partners and
/// trainers without Pokémon are ignored.
/// </para>
/// </summary>
public static class DifficultyCurve
{
    /// <summary>Tier of each trainer (index = trainer no.), -1 if ignored.</summary>
    public static int[] SegmentOf(RomProject p, IReadOnlyList<Trainer> trainers, TrainerRoles? roles = null)
    {
        (int[][] groups, int[] thresholds) = Bosses(p, trainers);
        var bossSegment = new Dictionary<int, int>();
        for (int i = 0; i < groups.Length; i++)
        {
            foreach (int t in groups[i])
            {
                bossSegment.TryAdd(t, i);
            }
        }

        roles ??= SafeRoles(p);
        int[] result = new int[trainers.Count];
        for (int i = 0; i < trainers.Count; i++)
        {
            Trainer t = trainers[i];
            if (t.Team.Count == 0 || roles?.RoleOf(t.Index) == TrainerRole.Partner)
            {
                result[i] = -1;
                continue;
            }

            if (bossSegment.TryGetValue(t.Index, out int seg))
            {
                result[i] = seg;
                continue;
            }

            int level = t.Team.Max(m => m.Level);
            int s = Array.FindIndex(thresholds, th => level <= th);
            result[i] = s < 0 ? thresholds.Length - 1 : s;
        }

        return result;
    }

    /// <summary>
    /// Current curve; with <paramref name="startPercent"/> / <paramref name="endPercent"/>, the curve that would be
    /// obtained after <see cref="Apply"/> (preview, nothing is modified).
    /// </summary>
    public static IReadOnlyList<CurveSegment> Compute(RomProject p, IReadOnlyList<Trainer> trainers, int startPercent = 100, int endPercent = 100, TrainerRoles? roles = null)
    {
        int[] segments = SegmentOf(p, trainers, roles);
        (int[][] groups, int[] _) = Bosses(p, trainers);
        int count = groups.Length;
        var bossSet = groups.SelectMany(g => g).ToHashSet();
        var result = new List<CurveSegment>();
        for (int s = 0; s < count; s++)
        {
            int seg = s;
            int Scaled(int level)
            {
                return ScaleLevel(level, Factor(seg, count, startPercent, endPercent));
            }

            var regular = Enumerable.Range(0, trainers.Count).Where(i => segments[i] == seg && !bossSet.Contains(trainers[i].Index)).ToList();
            var levels = regular.SelectMany(i => trainers[i].Team.Select(m => Scaled(m.Level))).ToList();
            int boss = groups[s].Where(t => t < trainers.Count && segments[t] >= 0).SelectMany(t => trainers[t].Team).Select(m => Scaled(m.Level)).DefaultIfEmpty(0).Max();
            result.Add(new CurveSegment(s, levels.Count == 0 ? 0 : levels.Average(), levels.DefaultIfEmpty(0).Max(), regular.Count, boss));
        }

        return result;
    }

    /// <summary>
    /// Multiplies the levels of each trainer's Pokémon by a percentage that goes linearly from
    /// <paramref name="startPercent"/> (0 badges) to <paramref name="endPercent"/> (League). Returns the number of
    /// trainers modified. </summary>
    public static int Apply(RomProject p, IReadOnlyList<Trainer> trainers, int startPercent, int endPercent, TrainerRoles? roles = null)
    {
        if (startPercent == 100 && endPercent == 100)
        {
            return 0;
        }

        int[] segments = SegmentOf(p, trainers, roles);
        int count = Bosses(p, trainers).Groups.Length;
        int changed = 0;
        for (int i = 0; i < trainers.Count; i++)
        {
            if (segments[i] < 0)
            {
                continue;
            }

            double f = Factor(segments[i], count, startPercent, endPercent);
            bool hasAny = false;
            foreach (TrainerPokemon m in trainers[i].Team)
            {
                int level = ScaleLevel(m.Level, f);
                hasAny |= level != m.Level;
                m.Level = level;
            }

            if (hasAny)
            {
                changed++;
            }
        }

        return changed;
    }

    /// <summary>
    /// Returns the level multiplier of a stage, interpolated linearly between the start and end percentages.
    /// </summary>
    public static double Factor(int segment, int count, int startPercent, int endPercent)
    {
        return (startPercent + (endPercent - startPercent) * (count <= 1 ? 0.0 : segment / (double)(count - 1))) / 100.0;
    }

    /// <summary>Multiplies a level by a factor and returns it rounded and limited to 1 to 100.</summary>
    public static int ScaleLevel(int level, double factor)
    {
        return Math.Clamp((int)Math.Round(level * factor), 1, 100);
    }

    /// <summary>Gym Leaders of each tier and the level cap of each tier (ascending).</summary>
    internal static (int[][] Groups, int[] Thresholds) Bosses(RomProject p, IReadOnlyList<Trainer> trainers)
    {
        int count = LevelCaps.CapCount(p);
        (int[][] groups, int[] fallback) = LevelCaps.DefaultsOf(p.Game.Family, count);
        if (groups.Length != count)
        {
            groups = [.. Enumerable.Range(0, count).Select(_ => Array.Empty<int>())];
        }

        int[] thresholds = new int[count];
        for (int i = 0; i < count; i++)
        {
            int best = groups[i].Where(t => t < trainers.Count).SelectMany(t => trainers[t].Team).Select(m => m.Level).DefaultIfEmpty(0).Max();
            thresholds[i] = Math.Max(best > 0 ? best : fallback[i], i > 0 ? thresholds[i - 1] : 1);
        }

        return (groups, thresholds);
    }

    private static TrainerRoles? SafeRoles(RomProject p)
    {
        try
        {
            return TrainerRoles.Analyse(p);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
