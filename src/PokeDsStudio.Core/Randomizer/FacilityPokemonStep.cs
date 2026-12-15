using PokeDsStudio.Core.Facilities;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Pokemon;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>
/// Battle facilities (Battle Tower or Subway, Black Tower or White Treehollow, Pokémon World Tournament): each Pokémon
/// set receives a randomly drawn species (form 0), moves that this species learns by level or by TM/HM (at least one
/// damaging if possible) and an item drawn from those of the original sets. Nature and EVs are kept; sets without an
/// item stay without one. The game refuses two Pokémon of the same species or with the same item in an opposing team:
/// species and items stay distinct within each trainer's list whenever possible.
/// </summary>
public sealed class FacilityPokemonStep : IRandomizerStep
{
    /// <summary>Struggle (165) is never handed out.</summary>
    private static readonly HashSet<int> s_banned = [0, 165];

    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Installations de combat";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.ShouldRandomizeFacilityPokemon;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        List<BattleFacility> all = BattleFacility.LoadAll(ctx.Project);
        if (all.Count == 0)
        {
            ctx.Log.Line("Pas d'installation de combat reconnue dans ce jeu : étape ignorée.");
        }

        foreach (BattleFacility data in all)
        {
            Apply(ctx, data);
        }
    }

    private static void Apply(RandomizerContext ctx, BattleFacility data)
    {
        RomProject project = ctx.Project;
        RandomizerSettings s = ctx.Settings;
        string facility = data.Source.Name;
        if (BattleFacility.IsUnverified(ctx.Game))
        {
            ctx.Log.Warn($"{facility} : fichiers non vérifiés pour {ctx.Game.DisplayName}.");
        }

        var originals = data.Pokemon.Where(m => m.Species >= 1 && m.Species <= ctx.SpeciesCount).ToList();
        // Legendaries are only offered if the original sets contain some.
        bool hadLegendaries = originals.Any(m => RandomizerContext.IsLegendary(m.Species));
        List<int> pool = ctx.Restrict(ctx.AllSpecies.Where(x => hadLegendaries || !RandomizerContext.IsLegendary(x)).ToList(),
            "Pokémon des installations de combat");
        var items = originals.Select(m => m.Item).Where(i => i > 0).Distinct().Order().ToList();

        Dictionary<int, Learnset> learnsets = project.Has(GameFile.Learnsets)
            ? project.LoadLearnsets().GroupBy(l => l.Index).ToDictionary(g => g.Key, g => g.First())
            : [];
        IReadOnlyList<int>? machines = ctx.MachineMoves;
        IReadOnlyList<int>? types = ctx.MoveTypes;
        IReadOnlyList<int>? powers = ctx.MovePowers;

        // Trainers that can draw each set, and what is already assigned in their list.
        List<int>[] owners = data.Pokemon.Select(_ => new List<int>()).ToArray();
        foreach (BattleFacility.FacilityTrainer t in data.Trainers)
        {
            foreach (int idx in t.PokemonIndices.Distinct())
            {
                owners[idx].Add(t.Index);
            }
        }

        HashSet<int>[] usedSpecies = data.Trainers.Select(_ => new HashSet<int>()).ToArray();
        HashSet<int>[] usedItems = data.Trainers.Select(_ => new HashSet<int>()).ToArray();

        ctx.Log.Line($"{facility} : {originals.Count} jeux de Pokémon, {data.Trainers.Count} dresseurs"
            + (hadLegendaries ? "." : " (pas de légendaires, comme à l'origine)."));
        foreach (BattleFacility.FacilityPokemon mon in originals)
        {
            List<int> mine = owners[mon.Index];
            int old = mon.Species;
            mon.Species = ctx.PickSimilar(old, pool, s.ShouldFacilitiesKeepSimilarStrength,
                sp => mine.All(t => !usedSpecies[t].Contains(sp)));
            mon.Form = 0;

            List<int> candidates = LegalMoves(ctx, mon.Species, learnsets, machines);
            var chosen = new List<int>();
            List<int> damaging = powers is null ? [] : candidates.Where(m => m < powers.Count && powers[m] > 0).ToList();
            if (damaging.Count > 0)
            {
                PokemonPersonal? p = ctx.Personal.ElementAtOrDefault(mon.Species);
                List<int> stab = types is null || p is null
                    ? []
                    : damaging.Where(m => m < types.Count && (types[m] == p.Type1 || types[m] == p.Type2)).ToList();
                chosen.Add(ctx.Pick(stab.Count > 0 ? stab : damaging));
            }

            while (chosen.Count < BattleFacility.MoveCount)
            {
                var rest = candidates.Where(m => !chosen.Contains(m)).ToList();
                if (rest.Count == 0)
                {
                    break;
                }

                chosen.Add(ctx.Pick(rest));
            }

            if (chosen.Count == 0)
            {
                chosen.Add(33); // Tackle
            }

            for (int i = 0; i < BattleFacility.MoveCount; i++)
            {
                mon.Moves[i] = i < chosen.Count ? chosen[i] : 0;
            }

            if (mon.Item > 0 && items.Count > 0)
            {
                var free = items.Where(it => mine.All(t => !usedItems[t].Contains(it))).ToList();
                mon.Item = ctx.Pick(free.Count > 0 ? free : items);
            }

            foreach (int t in mine)
            {
                usedSpecies[t].Add(mon.Species);
                if (mon.Item > 0)
                {
                    usedItems[t].Add(mon.Item);
                }
            }

            string item = mon.Item > 0 ? $" @ {project.ItemNames.ElementAtOrDefault(mon.Item)}" : "";
            ctx.Log.Line($"#{mon.Index,-4} {ctx.SpeciesName(old)} → {ctx.SpeciesName(mon.Species)}{item} : "
                + string.Join(" / ", mon.Moves.Where(m => m > 0).Select(m => project.MoveNames.ElementAtOrDefault(m))));
        }

        data.Save(project);
    }

    /// <summary>Moves learned by level (all) or by TM/HM (current compatibility), without duplicates.</summary>
    private static List<int> LegalMoves(RandomizerContext ctx, int species, Dictionary<int, Learnset> learnsets,
        IReadOnlyList<int>? machines)
    {
        var result = new List<int>();
        if (learnsets.TryGetValue(species, out Learnset? ls))
        {
            result.AddRange(ls.Entries.Select(e => e.Move));
        }

        if (machines is not null && species < ctx.Personal.Count)
        {
            bool[] compat = ctx.Personal[species].TmCompatibility;
            for (int m = 0; m < machines.Count && m < compat.Length; m++)
            {
                if (compat[m])
                {
                    result.Add(machines[m]);
                }
            }
        }

        return result.Where(m => m >= 1 && m <= ctx.MoveCount && !s_banned.Contains(m)).Distinct().ToList();
    }
}
