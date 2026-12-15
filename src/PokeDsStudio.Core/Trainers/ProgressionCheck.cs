namespace PokeDsStudio.Core.Trainers;

/// <summary>A trainer whose level no longer matches the point at which they are met.</summary>
/// <param name="Trainer">Trainer no.</param>
/// <param name="Badges">Badges obtained when fighting them, according to the original game.</param>
/// <param name="Level">Level of their strongest Pokémon.</param>
/// <param name="Reference">Level of the Gym Leader they are compared to (the next one if too strong, the previous one
/// if too weak).</param>
/// <param name="IsTooStrong">True if the trainer is too strong, false if too weak.</param>
/// <param name="IsBoss">True if the trainer is a Gym Leader or a Pokémon League member.</param>
public sealed record ProgressionAlert(int Trainer, int Badges, int Level, int Reference, bool IsTooStrong, bool IsBoss)
{
    /// <summary>
    /// Returns a message describing the mismatch between the trainer's level and the point where they are met.
    /// </summary>
    public string Text(int segments)
    {
        string moment = Badges >= segments - 1 ? "à la Ligue ou après" : Badges == 0 ? "avant le premier badge" : $"avec {Badges} badge{(Badges > 1 ? "s" : "")}";
        string subject = $"affronté {moment} (d'après ses niveaux d'origine), son Pokémon le plus fort est au niveau {Level}";
        return IsTooStrong
            ? $"Trop fort pour ce moment : {subject}, alors que {(IsBoss ? "le champion d'après" : "le prochain champion")} est au niveau {Reference}."
            : $"Trop faible pour ce moment : {subject}, en dessous du champion précédent (niveau {Reference}).";
    }
}

/// <summary>
/// Flags trainers that are too strong or too weak for their point in the adventure.
/// <para>
/// The point comes from the original ROM: a trainer is placed there between two Gym Leaders based on their levels
/// (<see cref="DifficultyCurve.SegmentOf"/>). Their current levels are then compared with the current levels
/// of the same Leaders: raising the whole game by 20% therefore triggers nothing, forgetting a trainer does.
/// </para>
/// </summary>
public static class ProgressionCheck
{
    /// <summary>Tolerated gap, in levels, before a trainer is flagged.</summary>
    public const int Margin = 2;

    /// <summary>Point of each trainer in the original game (number of badges, -1 if ignored).</summary>
    public static int[] MomentsOf(RomProject original)
    {
        return DifficultyCurve.SegmentOf(original, original.LoadTrainers());
    }

    /// <summary>
    /// Returns the trainers whose level does not fit their point in the adventure, indexed by trainer number.
    /// </summary>
    public static IReadOnlyDictionary<int, ProgressionAlert> Find(RomProject p, IReadOnlyList<Trainer> trainers, int[] moments)
    {
        (int[][] groups, int[] _) = DifficultyCurve.Bosses(p, trainers);
        var bosses = groups.SelectMany(g => g).ToHashSet();
        int[] boss = groups.Select(g => g.Where(t => t < trainers.Count).SelectMany(t => trainers[t].Team).Select(m => m.Level).DefaultIfEmpty(0).Max()).ToArray();
        var result = new Dictionary<int, ProgressionAlert>();
        foreach (Trainer t in trainers)
        {
            if (t.Index >= moments.Length || t.Team.Count == 0)
            {
                continue;
            }

            int moment = moments[t.Index];
            if (moment < 0 || moment >= boss.Length)
            {
                continue;
            }

            int level = t.Team.Max(m => m.Level);
            bool isBoss = bosses.Contains(t.Index);
            // A Gym Leader is compared with their neighbors, any other trainer with the Leader waiting for them.
            int next = isBoss ? boss.ElementAtOrDefault(moment + 1) : moment < boss.Length - 1 ? boss[moment] : 0;
            int previous = moment > 0 ? boss[moment - 1] : 0;
            if (next > 0 && level > next + Margin)
            {
                result[t.Index] = new ProgressionAlert(t.Index, moment, level, next, true, isBoss);
            }
            else if (previous > 0 && level < previous - Margin)
            {
                result[t.Index] = new ProgressionAlert(t.Index, moment, level, previous, false, isBoss);
            }
        }

        return result;
    }
}
