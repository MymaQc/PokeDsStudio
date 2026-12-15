using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Moves;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Base stats set to the values of a more recent generation. Placed first (before stat randomization);
/// no random draw, so the other steps give the same result for a given seed.
/// </summary>
public sealed class ModernBaseStatsStep : IRandomizerStep
{
    public string Name => "Stats de base mises à jour";
    public bool IsEnabled(RandomizerSettings s) => s.UpdateBaseStatsGeneration > 0;

    public void Apply(RandomizerContext ctx)
    {
        int target = ctx.Settings.UpdateBaseStatsGeneration;
        int changed = 0;
        foreach (var (species, stats) in ModernData.BaseStatsFor(target, ctx.Game.Generation))
        {
            if (species >= ctx.Personal.Count || species > ctx.SpeciesCount)
                continue;
            var p = ctx.Personal[species];
            var before = string.Join('/', p.BaseStats);
            foreach (var (stat, value) in stats)
                p.BaseStats[stat] = (byte)value;
            var after = string.Join('/', p.BaseStats);
            if (before == after)
                continue;
            ctx.PersonalModified = true;
            changed++;
            ctx.Log.Line($"{ctx.SpeciesName(species),-12} {before} → {after}");
        }
        ctx.Log.Line($"{changed} Pokémon mis aux stats de la {target}e génération.");
    }
}

/// <summary>
/// Moves: update to a recent generation, then random power, accuracy, PP, type and category.
/// Placed first so that the following steps ("same type" level-up moves, TMs…) see the new values.
/// Uses its own generator (derived from the seed): the other steps draw exactly the same numbers.
/// </summary>
public sealed class MoveDataStep : IRandomizerStep
{
    public const int Struggle = 165;

    /// <summary>One-hit KO moves (Guillotine, Horn Drill, Fissure, Sheer Cold): accuracy untouched.</summary>
    private static readonly HashSet<int> OneHitKo = [12, 32, 90, 329];

    /// <summary>
    /// Moves whose stored power means nothing (fixed or computed damage: Seismic Toss, Return,
    /// Low Kick, Hidden Power, Gyro Ball…): power unchanged.
    /// </summary>
    private static readonly HashSet<int> SpecialPower =
    [
        12, 32, 49, 67, 68, 69, 82, 90, 101, 117, 149, 162, 165, 167, 175, 179, 216, 217, 218, 222, 237, 243,
        251, 255, 283, 329, 360, 363, 368, 374, 376, 378, 386, 447, 462, 484, 486, 500, 515, 535,
    ];

    /// <summary>Multi-hit moves → average number of hits (the drawn power is divided by that amount).</summary>
    private static readonly Dictionary<int, int> MultiHit = new()
    {
        [3] = 3, [4] = 3, [24] = 2, [31] = 3, [41] = 2, [42] = 3, [131] = 3, [140] = 3, [154] = 3, [155] = 2,
        [198] = 3, [292] = 3, [331] = 3, [333] = 3, [350] = 3, [458] = 2, [530] = 2, [541] = 3, [544] = 2,
    };

    public string Name => "Données des capacités";

    public bool IsEnabled(RandomizerSettings s) =>
        s.UpdateMovesGeneration > 0 || s.RandomizeMovePower || s.RandomizeMoveAccuracy || s.RandomizeMovePP
        || s.RandomizeMoveTypes || s.RandomizeMoveCategories;

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.Moves))
        {
            ctx.Log.Warn("Fichier des capacités introuvable : étape ignorée.");
            return;
        }
        var s = ctx.Settings;
        var moves = ctx.Project.LoadMoves();
        var before = moves.Select(m => m.Write()).ToList();
        int count = Math.Min(ctx.MoveCount, moves.Count - 1);
        bool gen4 = ctx.Game.Generation == 4;

        if (s.UpdateMovesGeneration > 0)
        {
            int updated = ModernData.ApplyMoveUpdates(moves, s.UpdateMovesGeneration, ctx.Game.Generation);
            ctx.Log.Line($"{updated} capacités mises aux valeurs de la {s.UpdateMovesGeneration}e génération.");
        }

        var rng = new Random(unchecked((int)(s.Seed ^ (s.Seed >> 32))) ^ 0x3A7C15);
        for (int i = 1; i <= count; i++)
        {
            var m = moves[i];
            if (!m.IsValid || i == Struggle)
                continue;
            bool damaging = m.Category != MoveCategory.Status;

            if (s.RandomizeMovePower && damaging && !SpecialPower.Contains(i) && m.Power > 1)
            {
                // Sum of two draws: average values are more frequent than extremes (mean 85).
                int power = 20 + 5 * (rng.Next(14) + rng.Next(14));
                if (MultiHit.TryGetValue(i, out int hits))
                    power = Math.Max(10, (int)Math.Round(power / (double)hits / 5) * 5);
                m.Power = (byte)power;
            }

            bool neverMisses = gen4 ? m.Accuracy == 0 : m.Accuracy > 100;
            if (s.RandomizeMoveAccuracy && !neverMisses && !OneHitKo.Contains(i))
                m.Accuracy = (byte)(rng.Next(100) < 40 ? 100 : 50 + 5 * rng.Next(10));

            if (s.RandomizeMovePP)
                m.PP = (byte)(5 * (1 + rng.Next(8)));

            if (s.RandomizeMoveTypes)
                m.Type = (byte)ctx.ValidTypes[rng.Next(ctx.ValidTypes.Count)];

            if (s.RandomizeMoveCategories && damaging)
                m.Category = rng.Next(2) == 0 ? MoveCategory.Physical : MoveCategory.Special;
        }

        var changed = moves.Where((m, i) => !m.Write().AsSpan().SequenceEqual(before[i])).ToList();
        ctx.Project.SaveMoves(changed);
        ctx.MoveTypes = moves.Select(m => (int)m.Type).ToList();
        ctx.MovePowers = moves.Select(m => m.Category == MoveCategory.Status ? 0 : (int)m.Power).ToList();

        foreach (var m in changed)
        {
            var old = MoveData.Read(ctx.Game.Generation, m.Index, before[m.Index]);
            var parts = new List<string>();
            if (old.Power != m.Power) parts.Add($"puissance {old.Power} → {m.Power}");
            if (old.Accuracy != m.Accuracy) parts.Add($"précision {old.Accuracy} → {m.Accuracy}");
            if (old.PP != m.PP) parts.Add($"PP {old.PP} → {m.PP}");
            if (old.Type != m.Type) parts.Add($"type {ctx.TypeName(old.Type)} → {ctx.TypeName(m.Type)}");
            if (old.Category != m.Category) parts.Add($"{CategoryName(old.Category)} → {CategoryName(m.Category)}");
            if (parts.Count == 0) parts.Add("autres données");
            ctx.Log.Line($"{ctx.Project.MoveNames.ElementAtOrDefault(m.Index),-16} {string.Join(", ", parts)}");
        }
        ctx.Log.Line($"{changed.Count} capacités modifiées.");
    }

    private static string CategoryName(MoveCategory c) => c switch
    {
        MoveCategory.Physical => "physique",
        MoveCategory.Special => "spéciale",
        _ => "statut",
    };
}
