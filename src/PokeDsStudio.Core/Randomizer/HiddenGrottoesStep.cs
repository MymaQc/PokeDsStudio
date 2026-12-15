using PokeDsStudio.Core.Encounters;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>B2W2: replaces the Pokémon of the Hidden Grottoes (identical slots within a group stay
/// identical).</summary>
public sealed class HiddenGrottoesStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Trouées Cachées";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.ShouldRandomizeHiddenGrottoes;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        if (HiddenGrottoes.Load(ctx.Project) is not { } data)
        {
            ctx.Log.Line("Pas de Trouées Cachées dans ce jeu (N2/B2 uniquement) : étape ignorée.");
            return;
        }

        RandomizerSettings s = ctx.Settings;
        IReadOnlyList<string> names = ctx.Project.PokemonNames;
        string Name(int sp)
        {
            return sp > 0 && sp < names.Count ? names[sp] : $"#{sp}";
        }

        List<int> pool = ctx.Restrict(ctx.AllSpecies.Where(x => !s.ShouldExcludeWildLegendaries || !RandomizerContext.IsLegendary(x)).ToList(),
            "Trouées Cachées");
        int Scale(int level)
        {
            return Math.Clamp((int)Math.Round(level * s.WildLevelPercent / 100.0), 1, 100);
        }

        for (int g = 0; g < data.Grottoes.Count; g++)
        {
            var parts = new List<string>();
            for (int v = 0; v < HiddenGrottoes.Versions; v++)
            {
                for (int k = 0; k < HiddenGrottoes.Groups; k++)
                {
                    var map = new Dictionary<int, int>();
                    foreach (HiddenGrottoes.Slot slot in data.Grottoes[g].Groups[v, k].Slots)
                    {
                        if (slot.Species > 0)
                        {
                            if (!map.TryGetValue(slot.Species, out int chosen))
                            {
                                map[slot.Species] = chosen = ctx.PickSimilar(slot.Species, pool, s.ShouldWildPokemonKeepSimilarStrength);
                            }

                            slot.Species = chosen;
                            slot.Form = 0;
                        }

                        if (s.WildLevelPercent != 100)
                        {
                            slot.MinLevel = Scale(slot.MinLevel);
                            slot.MaxLevel = Math.Max(slot.MinLevel, Scale(slot.MaxLevel));
                        }
                    }

                    parts.Add(string.Join("/", data.Grottoes[g].Groups[v, k].Slots.Select(x => x.Species).Distinct().Select(Name)));
                }
            }

            ctx.Log.Line($"Trouée {g + 1} : {string.Join(" · ", parts)}");
        }

        data.Save(ctx.Project);
    }
}
