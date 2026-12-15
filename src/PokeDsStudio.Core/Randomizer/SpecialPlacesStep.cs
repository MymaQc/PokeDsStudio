using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Places;

namespace PokeDsStudio.Core.Randomizer;

// Special places of the Gen 4 games (DP, HGSS).
public sealed partial record RandomizerSettings
{
    /// <summary>
    /// Pokémon of special places drawn at random: fossils and, in HGSS, Game Corner prizes, Headbutt trees, Safari
    /// Zone, Bug-Catching Contest and Pokéwalker. Same rules as wild Pokémon (legendaries, similar strength, levels).
    /// </summary>
    public bool RandomizeSpecialPlaces { get; init; }

    /// <summary>Berries of the trees at the start of the adventure (DP) or Apricorn of each tree (HGSS).</summary>
    public bool RandomizeTrees { get; init; }

    /// <summary>Game Corner prizes and, in HGSS, the Pokéathlon shop, Kurt's Poké Balls and Pokéwalker items. A TM
    /// stays a TM; prices do not change.</summary>
    public bool RandomizeSpecialPrizes { get; init; }
}

/// <summary>Pokémon and prizes of special places. Within a given place, a species always has the same
/// replacement.</summary>
public sealed class SpecialPlacesStep : IRandomizerStep
{
    public string Name => "Lieux spéciaux";
    public bool IsEnabled(RandomizerSettings s) => s.RandomizeSpecialPlaces || s.RandomizeSpecialPrizes || s.RandomizeTrees;

    public void Apply(RandomizerContext ctx)
    {
        if (SpecialPlaces.Load(ctx.Project) is not { } places)
        {
            ctx.Log.Line("Pas de lieux spéciaux modifiables dans ce jeu (DP et HGSS uniquement) : étape ignorée.");
            return;
        }
        if (ctx.Settings.RandomizeSpecialPlaces)
            Species(ctx, places);
        if (ctx.Settings.RandomizeSpecialPrizes)
            Prizes(ctx, places);
        if (ctx.Settings.RandomizeTrees)
            Trees(ctx, places);
        places.Save(ctx.Project);
    }

    private static void Species(RandomizerContext ctx, SpecialPlaces places)
    {
        var s = ctx.Settings;
        var pool = ctx.Restrict(ctx.AllSpecies.Where(x => !s.WildNoLegendaries || !RandomizerContext.IsLegendary(x)).ToList(), "Lieux spéciaux");
        foreach (var table in places.Tables)
            foreach (var group in table.Groups)
            {
                var map = new Dictionary<int, int>();
                var distinct = group.Sections.Where(x => x.DistinctSpecies).SelectMany(x => x.Rows).ToHashSet();
                foreach (var row in group.Rows.Where(r => r.Species is { Value: > 0 }))
                {
                    var species = row.Species!;
                    // Levels first: at the Pokéwalker, moves depend on the level.
                    if (s.WildLevelPercent != 100)
                    {
                        var levels = row.Fields.Where(f => f.Role is PlaceRole.Level or PlaceRole.MinLevel or PlaceRole.MaxLevel && f.Value > 0)
                            .Select(f => (Field: f, Level: (int)Math.Round(f.Value * s.WildLevelPercent / 100.0))).ToList();
                        foreach (var (field, level) in levels)
                            row.Set(field, level);
                    }
                    if (!map.TryGetValue(species.Value, out int chosen))
                    {
                        var from = distinct.Contains(row) ? pool.Where(x => !map.ContainsValue(x)).ToList() : pool;
                        map[species.Value] = chosen = ctx.PickSimilar(species.Value, from.Count > 0 ? from
                            : ctx.AllSpecies.Where(x => !map.ContainsValue(x)).ToList(), s.WildSimilarStrength);
                    }
                    row.Set(species, chosen);
                }
                if (map.Count > 0)
                    ctx.Log.Line($"{table.Name}, {group.Name} ({group.Detail}) : {string.Join(", ", map.Select(m => $"{ctx.SpeciesName(m.Key)} → {ctx.SpeciesName(m.Value)}"))}");
            }
    }

    private static void Trees(RandomizerContext ctx, SpecialPlaces places)
    {
        var names = new SpecialPlaces.ValueNames(ctx.Project);
        foreach (var table in places.Tables.Where(t => t.Content == PlaceContent.Trees))
            foreach (var group in table.Groups)
            {
                foreach (var row in group.Rows)
                    row.Set(row.Fields[0], ctx.Rng.Next(row.Fields[0].Min, row.Fields[0].Max + 1));
                ctx.Log.Line($"{table.Name}, {group.Name} : {string.Join(", ", group.Rows.Select(r => names.Text(r.Fields[0])))}");
            }
    }

    private static void Prizes(RandomizerContext ctx, SpecialPlaces places)
    {
        var catalog = ItemCatalog.Load(ctx.Project);
        var items = catalog.ShopPool();
        var tms = catalog.Tms();
        foreach (var table in places.Tables.Where(t => t.Content != PlaceContent.Trees))
            foreach (var group in table.Groups)
                foreach (var section in group.Sections)
                {
                    // No prize twice in a list.
                    var used = new HashSet<int>();
                    var log = new List<string>();
                    foreach (var row in section.Rows)
                    {
                        // Pokéwalker held items (row with a species) and rare items (data cards): unchanged.
                        if (row.Species is not null || row.Fields.FirstOrDefault(f => f.Kind == PlaceFieldKind.Item) is not { } item || !catalog.IsOrdinary(item.Value))
                            continue;
                        var from = (catalog.IsTm(item.Value) ? tms : items).Where(i => !used.Contains(i)).ToList();
                        int before = item.Value;
                        row.Set(item, ctx.Pick(from));
                        used.Add(item.Value);
                        log.Add($"{catalog.Name(before)} → {catalog.Name(item.Value)}");
                    }
                    if (log.Count > 0)
                        ctx.Log.Line($"{table.Name}, {group.Name}, {section.Title} : {string.Join(", ", log)}");
                }
    }
}
