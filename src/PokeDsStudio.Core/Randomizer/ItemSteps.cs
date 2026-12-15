using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.Core.Randomizer;

/// <summary>Found items (Poké Balls on the ground and hidden items).</summary>
public enum FieldItemsMode
{
    /// <summary>Found items are left as they are.</summary>
    Unchanged,
    /// <summary>The original items are redistributed among the slots.</summary>
    Shuffle,
    /// <summary>Each slot receives a randomly drawn item.</summary>
    Random,
}

/// <summary>Shop items.</summary>
public enum ShopItemsMode
{
    /// <summary>Shop contents are left as they are.</summary>
    Unchanged,
    /// <summary>Items drawn at random (Poké Ball and Potion are always kept).</summary>
    Random,
}

/// <summary>Settings of the "item" steps (to be carried over into <see cref="RandomizerSettings"/>).</summary>
public sealed record ItemRandomizerSettings
{
    /// <summary>How found items are randomized.</summary>
    public FieldItemsMode FieldItems { get; init; } = FieldItemsMode.Unchanged;

    /// <summary>A TM on the ground stays a TM (and no other item ever becomes a TM).</summary>
    public bool ShouldKeepFieldItemTms { get; init; } = true;

    /// <summary>How shop items are randomized.</summary>
    public ShopItemsMode ShopItems { get; init; } = ShopItemsMode.Unchanged;

    /// <summary>Items held by wild Pokémon (HeldItems field of the base data).</summary>
    public bool ShouldRandomizeWildHeldItems { get; init; }

    /// <summary>Items held by trainers' Pokémon (only trainers that already have some).</summary>
    public bool ShouldRandomizeTrainerHeldItems { get; init; }
}

/// <summary>
/// Factory for the "item" steps. The selector reads the settings from <see cref="RandomizerSettings"/>
/// (once the properties are added): <c>new Randomizer(ItemSteps.Create(s => new ItemRandomizerSettings { … }))</c>.
/// </summary>
public static class ItemSteps
{
    /// <summary>
    /// Creates the item steps, reading their settings from the randomizer settings with the given selector.
    /// </summary>
    public static IReadOnlyList<IRandomizerStep> Create(Func<RandomizerSettings, ItemRandomizerSettings> select)
    {
        return [
                new FieldItemsStep(select),
                new ShopItemsStep(select),
                new WildHeldItemsStep(select),
                new TrainerHeldItemsStep(select),
            ];
    }

    /// <summary>Creates the item steps using fixed item settings.</summary>
    public static IReadOnlyList<IRandomizerStep> Create(ItemRandomizerSettings settings)
    {
        return Create(_ => settings);
    }
}

/// <summary>
/// Found items: only "ordinary" items move. Rare items, HMs, Mail and event
/// items stay in place (progression intact). With "keep TMs", a TM stays a TM.
/// </summary>
internal sealed class FieldItemsStep(Func<RandomizerSettings, ItemRandomizerSettings> select) : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Objets trouvés";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return select(s).FieldItems != FieldItemsMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        ItemRandomizerSettings opt = select(ctx.Settings);
        if (!FieldItemData.IsSupported(ctx.Project))
        {
            ctx.Log.Warn("Objets trouvés introuvables dans cette ROM : étape ignorée.");
            return;
        }

        var cat = ItemCatalog.Load(ctx.Project);
        List<FieldItem> items = ctx.Project.LoadFieldItems(shouldIncludeLocations: false);
        var movable = items.Where(i => cat.IsOrdinary(i.Item)).ToList();
        int kept = items.Count - movable.Count;

        if (opt.FieldItems == FieldItemsMode.Shuffle)
        {
            // With "keep TMs", TMs and other items are shuffled separately.
            List<List<FieldItem>> groups = opt.ShouldKeepFieldItemTms
                ? movable.GroupBy(i => cat.IsTm(i.Item)).Select(g => g.ToList()).ToList()
                : [movable];
            foreach (List<FieldItem> group in groups)
            {
                var pairs = group.Select(i => (i.Item, i.Quantity)).OrderBy(_ => ctx.Rng.Next()).ToList();
                for (int k = 0; k < group.Count; k++)
                {
                    (group[k].Item, group[k].Quantity) = pairs[k];
                }
            }
        }
        else
        {
            List<int> tms = cat.Tms();
            List<int> others = cat.FieldPool(includeTms: !opt.ShouldKeepFieldItemTms);
            var tmBag = new List<int>();
            foreach (FieldItem it in movable)
            {
                if (opt.ShouldKeepFieldItemTms && cat.IsTm(it.Item))
                {
                    // Drawing without replacement whenever possible: never the same TM twice.
                    if (tmBag.Count == 0)
                    {
                        tmBag = tms.OrderBy(_ => ctx.Rng.Next()).ToList();
                    }

                    it.Item = tmBag[^1];
                    tmBag.RemoveAt(tmBag.Count - 1);
                }
                else
                {
                    it.Item = ctx.Pick(others);
                }

                if (cat.IsTm(it.Item))
                {
                    it.Quantity = 1;
                }

                it.Quantity = Math.Clamp(it.Quantity, 1, it.MaxQuantity);
            }
        }

        foreach (FieldItem it in movable)
        {
            ctx.Log.Line($"{(it.IsHidden ? "Caché" : "Visible")} n°{it.Index,-4} {cat.Name(it.OriginalItem)} → {cat.Name(it.Item)} ×{it.Quantity}");
        }

        ctx.Log.Line($"{kept} objet(s) rare(s)/CS/spécial(aux) laissé(s) en place.");
        ctx.Project.SaveFieldItems(items);
    }
}

/// <summary>
/// Shops: each item is replaced by a different sellable item, except Poké Ball and Potion,
/// which are always kept (you can always catch and heal). No Master Ball, TM or rare item.
/// </summary>
internal sealed class ShopItemsStep(Func<RandomizerSettings, ItemRandomizerSettings> select) : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Boutiques";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return select(s).ShopItems != ShopItemsMode.Unchanged;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (ShopSet.UnsupportedReason(ctx.Project) is { } reason)
        {
            ctx.Log.Warn(reason);
            return;
        }

        ShopSet? shops = ctx.Project.LoadShops();
        if (shops is null)
        {
            ctx.Log.Warn("Boutiques introuvables dans cette ROM : étape ignorée.");
            return;
        }

        var cat = ItemCatalog.Load(ctx.Project);
        var pool = cat.ShopPool().Where(i => i != ItemCatalog.PokeBall && i != ItemCatalog.Potion).ToList();
        foreach (Shop shop in shops.Shops)
        {
            var used = shop.Entries.Select(e => e.Item).Where(IsEssential).ToHashSet();
            foreach (ShopEntry entry in shop.Entries.Where(e => !IsEssential(e.Item)))
            {
                var choices = pool.Where(i => !used.Contains(i)).ToList();
                entry.Item = choices.Count > 0 ? ctx.Pick(choices) : ctx.Pick(pool);
                used.Add(entry.Item);
            }

            ctx.Log.Line($"{shop.Name} : {string.Join(", ", shop.Entries.Select(e => cat.Name(e.Item)))}");
        }

        ctx.Project.SaveShops(shops);
    }

    private static bool IsEssential(int item)
    {
        return item is ItemCatalog.PokeBall or ItemCatalog.Potion;
    }
}

/// <summary>
/// Items held by wild Pokémon: only slots that are already filled change;
/// two identical slots (item held for sure) stay identical.
/// </summary>
internal sealed class WildHeldItemsStep(Func<RandomizerSettings, ItemRandomizerSettings> select) : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Objets tenus (Pokémon sauvages)";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return select(s).ShouldRandomizeWildHeldItems;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.PokemonPersonal))
        {
            ctx.Log.Warn("Données de base des Pokémon introuvables : étape ignorée.");
            return;
        }

        var cat = ItemCatalog.Load(ctx.Project);
        List<int> pool = cat.HeldPool();
        int changed = 0;
        for (int index = 1; index < ctx.Personal.Count; index++)
        {
            ushort[] held = ctx.Personal[index].HeldItems;
            if (held.All(h => h == 0))
            {
                continue;
            }

            var map = new Dictionary<ushort, ushort>();
            for (int k = 0; k < held.Length; k++)
            {
                if (held[k] == 0)
                {
                    continue;
                }

                if (!map.TryGetValue(held[k], out ushort replacement))
                {
                    map[held[k]] = replacement = (ushort)ctx.Pick(pool);
                }

                held[k] = replacement;
            }

            changed++;
            ctx.Log.Line($"{ctx.SpeciesName(index <= ctx.SpeciesCount ? index : 0),-12} (#{index}) : {string.Join(" / ", held.Select(h => h == 0 ? "—" : cat.Name(h)))}");
        }

        if (changed > 0)
        {
            ctx.IsPersonalModified = true;
        }
    }
}

/// <summary>
/// Items held by trainers' Pokémon: only trainers whose team already has
/// items (the format without items is never converted) and only items already present.
/// </summary>
internal sealed class TrainerHeldItemsStep(Func<RandomizerSettings, ItemRandomizerSettings> select) : IRandomizerStep
{
    public string Name
    {
        get
        {
            return "Objets tenus (dresseurs)";
        }
    }

    public bool IsEnabled(RandomizerSettings s)
    {
        return select(s).ShouldRandomizeTrainerHeldItems;
    }

    public void Apply(RandomizerContext ctx)
    {
        if (!ctx.Project.Has(GameFile.TrainerData) || !ctx.Project.Has(GameFile.TrainerPokemon))
        {
            ctx.Log.Warn("Fichiers des dresseurs introuvables : étape ignorée.");
            return;
        }

        var cat = ItemCatalog.Load(ctx.Project);
        List<int> pool = cat.HeldPool();
        List<Trainer> trainers = ctx.Project.LoadTrainers();
        int count = 0;
        foreach (Trainer trainer in trainers.Where(t => t.HasItems && t.Team.Count > 0))
        {
            bool hasAny = false;
            foreach (TrainerPokemon mon in trainer.Team.Where(m => m.HeldItem != 0))
            {
                mon.HeldItem = (ushort)ctx.Pick(pool);
                hasAny = true;
            }

            if (!hasAny)
            {
                continue;
            }

            count++;
            ctx.Log.Line($"#{trainer.Index,-4} : {string.Join(", ", trainer.Team.Select(m => $"{ctx.SpeciesName(m.Species)} @ {(m.HeldItem == 0 ? "—" : cat.Name(m.HeldItem))}"))}");
        }

        ctx.Log.Line($"{count} dresseur(s) modifié(s).");
        ctx.Project.SaveTrainers(trainers);
    }
}

/// <summary>
/// Items of the Pickup Ability: the common list is drawn from ordinary items (without TMs),
/// the rare list from ordinary items and TMs. No item appears twice in a list.
/// </summary>
public sealed class PickupItemsStep : IRandomizerStep
{
    /// <inheritdoc />
    public string Name
    {
        get
        {
            return "Objets du Ramassage";
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(RandomizerSettings s)
    {
        return s.ShouldRandomizePickupItems;
    }

    /// <inheritdoc />
    public void Apply(RandomizerContext ctx)
    {
        if (PickupItems.LoadWithSource(ctx.Project) is not { } pickup)
        {
            ctx.Log.Warn("Listes du Ramassage introuvables : étape ignorée.");
            return;
        }

        var cat = ItemCatalog.Load(ctx.Project);
        void Fill(int[] list, List<int> pool, string label)
        {
            var bag = pool.OrderBy(_ => ctx.Rng.Next()).ToList();
            var before = list.Select(cat.Name).ToList();
            for (int k = 0; k < list.Length; k++)
            {
                list[k] = bag.Count > k ? bag[k] : ctx.Pick(pool);
            }

            ctx.Log.Line($"{label} : {string.Join(", ", list.Select(cat.Name))}");
            ctx.Log.Line($"  (avant : {string.Join(", ", before)})");
        }

        Fill(pickup.Common, cat.FieldPool(includeTms: false), "Objets courants");
        Fill(pickup.Rare, cat.FieldPool(includeTms: true), "Objets rares");
        pickup.Save(ctx.Project);
    }
}
