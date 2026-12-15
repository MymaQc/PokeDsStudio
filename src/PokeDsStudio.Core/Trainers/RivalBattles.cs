using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Trainers;

/// <summary>A rival's Pokémon derived from a starter's line (starter index 0..2, stage 0..2).</summary>
public sealed record RivalSlot(int Trainer, int Slot, int StarterIndex, int Stage);

/// <summary>A rival: all their battles (one trainer per starter variant and per battle).</summary>
public sealed record RivalGroup(string Name, int TrainerClass, IReadOnlyList<int> Trainers, IReadOnlyList<RivalSlot> Slots);

/// <summary>
/// Detects rivals without a hard-coded list: a rival is a trainer name (same class) whose
/// teams contain Pokémon from at least two different starter lines — the game picks the
/// battle variant based on the player's starter (Barry, Silver, Cheren, Bianca, Hugh…).
/// The analysis runs on the trainers as they are in the .nds file (before any in-memory
/// modification) and is cached: it remains valid after the trainers are randomized.
/// </summary>
public static class RivalBattles
{
    // Weak table: the cache does not keep the project (and its ROM) alive once it is no longer used.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RomProject, List<RivalGroup>> s_cache = new();

    /// <summary>Original line of each starter (the Gen 4/5 starters and their evolutions follow one another).</summary>
    public static int[][] OriginalLines(GameFamily family)
    {
        return [.. Starters.Originals(family).Select(s => new[] { s, s + 1, s + 2 })];
    }

    /// <summary>Returns the detected rival groups of the ROM, cached per project.</summary>
    public static IReadOnlyList<RivalGroup> Find(RomProject p)
    {
        lock (s_cache)
        {
            if (s_cache.TryGetValue(p, out List<RivalGroup>? known))
            {
                return known;
            }

            List<RivalGroup> result = Analyse(p);
            s_cache.AddOrUpdate(p, result);
            return result;
        }
    }

    private static List<RivalGroup> Analyse(RomProject p)
    {
        if (!p.Has(GameFile.TrainerData) || !p.Has(GameFile.TrainerPokemon))
        {
            return [];
        }

        var data = Narc.Parse(p.Rom.GetFile(p.Paths[GameFile.TrainerData]));
        var teams = Narc.Parse(p.Rom.GetFile(p.Paths[GameFile.TrainerPokemon]));
        IReadOnlyList<string> names;
        try
        {
            names = p.TrainerNames().Lines;
        }
        catch (Exception)
        {
            names = [];
        }

        var lineOf = new Dictionary<int, (int Starter, int Stage)>();
        int[][] lines = OriginalLines(p.Game.Family);
        for (int i = 0; i < lines.Length; i++)
        {
            for (int k = 0; k < lines[i].Length; k++)
            {
                lineOf[lines[i][k]] = (i, k);
            }
        }

        var byRival = new Dictionary<(int Class, string Name), List<RivalSlot>>();
        var trainersOf = new Dictionary<(int, string), List<int>>();
        for (int t = 0; t < Math.Min(data.Count, teams.Count); t++)
        {
            Trainer trainer;
            try
            {
                trainer = Trainer.Read(p.Game, t, data[t], teams[t]);
            }
            catch (Exception)
            {
                continue;
            }

            var slots = new List<RivalSlot>();
            for (int s = 0; s < trainer.Team.Count; s++)
            {
                if (lineOf.TryGetValue(trainer.Team[s].Species, out (int Starter, int Stage) l))
                {
                    slots.Add(new RivalSlot(t, s, l.Starter, l.Stage));
                }
            }

            if (slots.Count == 0)
            {
                continue;
            }

            (int, string) key = ((int)trainer.Class, names.ElementAtOrDefault(t)?.Trim() ?? "");
            if (!byRival.TryGetValue(key, out List<RivalSlot>? list))
            {
                byRival[key] = list = [];
                trainersOf[key] = [];
            }

            list.AddRange(slots);
            trainersOf[key].Add(t);
        }

        return [.. byRival
            .Where(kv => kv.Value.Select(s => s.StarterIndex).Distinct().Count() >= 2)
            .Select(kv => new RivalGroup(kv.Key.Name, kv.Key.Class, trainersOf[kv.Key], kv.Value))];
    }

    /// <summary>
    /// Line of a species following the first evolution (at most <paramref name="maxStages"/> stages):
    /// used to give the rival the matching stage of the new starter.
    /// </summary>
    public static List<int> LineFrom(int species, IEnumerable<(int From, int To)> evolutionLinks, int maxStages = 3)
    {
        var next = new Dictionary<int, int>();
        foreach ((int from, int to) in evolutionLinks)
        {
            next.TryAdd(from, to);
        }

        var line = new List<int> { species };
        while (line.Count < maxStages && next.TryGetValue(line[^1], out int n) && !line.Contains(n))
        {
            line.Add(n);
        }

        return line;
    }
}
