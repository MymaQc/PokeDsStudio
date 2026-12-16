using PokeDsStudio.Core.Encounters;
using PokeDsStudio.Core.Facilities;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Moves;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Core.Statics;
using PokeDsStudio.Core.Trades;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Core.Tutors;
using PokeDsStudio.Core.Tweaks;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Projects;

/// <summary>A modified item (a Pokémon, a trainer, a zone…) and the readable list of its changes.</summary>
/// <param name="Title">Name of the modified item.</param>
/// <param name="Changes">One line per change, ready to be displayed.</param>
/// <param name="Species">Species to illustrate (sprite), 0 if none.</param>
public sealed record DiffEntry(string Title, IReadOnlyList<string> Changes, int Species = 0);

/// <summary>A comparison category (Pokémon, Trainers, Text…).</summary>
public sealed record DiffGroup(string Name, IReadOnlyList<DiffEntry> Entries)
{
    /// <summary>Total number of individual changes in all entries of the category.</summary>
    public int ChangeCount
    {
        get
        {
            return Entries.Sum(e => e.Changes.Count);
        }
    }
}

/// <summary>
/// Readable comparison between the original ROM and the project: for each data category, what changed,
/// using the game's names (Pokémon, moves, items, types) rather than numbers.
/// Categories that a game does not have are skipped; a read error does not prevent the others.
/// </summary>
public static class RomDiff
{
    /// <summary>Beyond this, an item's changes are summarized ("… and 12 more").</summary>
    public const int MaxChangesPerEntry = 40;

    /// <summary>Compares the two projects and returns the changes grouped by data category.</summary>
    public static List<DiffGroup> Compare(RomProject original, RomProject current)
    {
        current.Flush();
        var n = new Names(current);
        var groups = new List<DiffGroup>();
        var errors = new List<string>();

        void Add(string name, Func<IEnumerable<DiffEntry>> build)
        {
            try
            {
                var entries = build().Where(e => e.Changes.Count > 0).Select(Trim).ToList();
                if (entries.Count > 0)
                {
                    groups.Add(new DiffGroup(name, entries));
                }
            }
            catch (Exception ex)
            {
                errors.Add($"{name} : comparaison impossible ({ex.Message})");
            }
        }

        if (current.Has(GameFile.PokemonPersonal))
        {
            Add("Pokémon", () => Personal(original, current, n));
        }

        if (current.Has(GameFile.Learnsets))
        {
            Add("Attaques apprises", () => Learnsets(original, current, n));
        }

        if (current.Has(GameFile.Evolutions))
        {
            Add("Évolutions", () => Evolutions(original, current, n));
        }

        if (current.Has(GameFile.Moves))
        {
            Add("Capacités", () => Moves(original, current, n));
        }

        Add("CT / CS", () => Machines(original, current, n));
        if (current.Has(GameFile.Items))
        {
            Add("Objets", () => Items(original, current, n));
        }

        if (current.Has(GameFile.TrainerData))
        {
            Add("Dresseurs", () => Trainers(original, current, n));
        }

        if (current.Has(GameFile.WildEncounters))
        {
            Add("Rencontres sauvages", () => Encounters(original, current, n));
        }

        Add("Starters", () => StarterDiff(original, current, n));
        Add("Pokémon fixes", () => Statics(original, current, n));
        Add("Échanges", () => Trades(original, current, n));
        Add("Objets trouvés", () => FieldItemDiff(original, current, n));
        Add("Boutiques", () => Shops(original, current, n));
        Add("Ramassage", () => Pickup(original, current, n));
        if (current.Has(GameFile.HiddenGrottoes))
        {
            Add("Trouées Cachées", () => Grottoes(original, current, n));
        }

        if (current.Has(GameFile.FacilityPokemon))
        {
            Add("Installations de combat", () => Facilities(original, current, n));
        }

        Add("Tuteurs", () => Tutors(original, current, n));
        Add("Pokédex", () => PokedexDiff(original, current, n));
        Add("Table des types", () => TypeChartDiff(original, current, n));
        Add("Retouches du jeu", () => Tweaks(original, current));
        Add("Objets de départ", () => StartingItemDiff(original, current, n));
        Add("Cartes", () => Maps.MapDiff.Compare(original, current));
        Add("Scripts", () => Scripts.ScriptDiff.Compare(original, current));
        Add("Musique", () => Sound.MapMusicTable.Diff(original, current));
        Add("Musique de combat", () => Sound.BattleMusicTable.Diff(original, current));
        Add("Zones", () => Maps.ZoneSettingsTable.Diff(original, current));
        Add("Lieux spéciaux", () => Places.SpecialPlaces.Diff(original, current));
        Add("Sprites", () => SpriteDiff.Compare(original, current, n.Species));
        if (current.Has(GameFile.TextSystem))
        {
            Add("Textes", () => Texts(original, current));
        }

        if (errors.Count > 0)
        {
            groups.Add(new DiffGroup("⚠ Comparaisons impossibles", [new DiffEntry("Erreurs", errors)]));
        }

        return groups;
    }

    /// <summary>Comparison in Markdown format (to save it or share it).</summary>
    public static string ToMarkdown(IReadOnlyList<DiffGroup> groups, string title)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# {title}").AppendLine();
        if (groups.Count == 0)
        {
            sb.AppendLine("Aucune différence avec la ROM d'origine.");
        }

        foreach (DiffGroup g in groups)
        {
            sb.AppendLine($"## {g.Name} ({g.Entries.Count})").AppendLine();
            foreach (DiffEntry e in g.Entries)
            {
                sb.AppendLine($"### {e.Title}");
                foreach (string c in e.Changes)
                {
                    sb.AppendLine($"- {c}");
                }

                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    private static DiffEntry Trim(DiffEntry e)
    {
        return e.Changes.Count <= MaxChangesPerEntry
            ? e
            : e with { Changes = [.. e.Changes.Take(MaxChangesPerEntry), $"… et {e.Changes.Count - MaxChangesPerEntry} autre(s) changement(s)"] };
    }

    private static List<DiffEntry> StartingItemDiff(RomProject original, RomProject current, Names n)
    {
        var changes = new List<string>();
        string[] List(RomProject p)
        {
            return [.. StartingItems.Get(p).Select(i => $"{n.Item(i.Item)} × {i.Quantity}")];
        }

        ListDiff(changes, List(original), List(current));
        return [new DiffEntry("Sac au début de la partie", changes)];
    }

    // ------------------------------------------------------------------ Names

    private sealed class Names(RomProject p)
    {
        private readonly IReadOnlyList<string> _species = p.PokemonNames;
        private readonly IReadOnlyList<string> _moves = p.MoveNames;
        private readonly IReadOnlyList<string> _items = p.ItemNames;
        private readonly IReadOnlyList<string> _abilities = p.AbilityNames;
        private readonly IReadOnlyList<string> _types = p.TypeNames;
        public int Generation { get; } = p.Game.Generation;

        private static string Of(IReadOnlyList<string> list, int i, string fallback)
        {
            return i >= 0 && i < list.Count && !string.IsNullOrWhiteSpace(list[i]) ? list[i] : $"{fallback} #{i}";
        }

        public string Species(int i)
        {
            return i == 0 ? "(aucun)" : Of(_species, i, "Pokémon");
        }

        public string Move(int i)
        {
            return i == 0 ? "(aucune)" : Of(_moves, i, "Capacité");
        }

        public string Item(int i)
        {
            return i == 0 ? "(aucun)" : Of(_items, i, "Objet");
        }

        public string Ability(int i)
        {
            return i == 0 ? "(aucun)" : Of(_abilities, i, "Talent");
        }

        public string Type(int i)
        {
            return Of(_types, i, "Type");
        }
    }

    private static void Field<T>(List<string> changes, string label, T before, T after, Func<T, string>? format = null)
    {
        if (EqualityComparer<T>.Default.Equals(before, after))
        {
            return;
        }

        format ??= v => v?.ToString() ?? "";
        changes.Add($"{label} : {format(before)} → {format(after)}");
    }

    /// <summary>Difference of two lists (multisets): "+ x" and "− y".</summary>
    private static void ListDiff(List<string> changes, IEnumerable<string> before, IEnumerable<string> after, string? prefix = null)
    {
        var removed = before.ToList();
        var added = new List<string>();
        foreach (string a in after)
        {
            if (!removed.Remove(a))
            {
                added.Add(a);
            }
        }

        string p = prefix is null ? "" : prefix + " ";
        changes.AddRange(removed.Select(r => $"{p}− {r}"));
        changes.AddRange(added.Select(a => $"{p}+ {a}"));
    }

    // ------------------------------------------------------------------ Pokémon

    private static readonly string[] s_statNames = ["PV", "Attaque", "Défense", "Vitesse", "Atq. Spé.", "Déf. Spé."];

    private static IEnumerable<DiffEntry> Personal(RomProject o, RomProject c, Names n)
    {
        List<PokemonPersonal> before = o.LoadPersonal();
        List<PokemonPersonal> after = c.LoadPersonal();
        IReadOnlyList<ushort>? machines = null;
        try
        {
            machines = c.LoadMachines()?.Moves;
        }
        catch (Exception) { }

        int species = GameFiles.SpeciesCount(c.Game);
        for (int i = 1; i < Math.Min(before.Count, after.Count); i++)
        {
            (PokemonPersonal a, PokemonPersonal b) = (before[i], after[i]);
            var ch = new List<string>();
            for (int s = 0; s < 6; s++)
            {
                Field(ch, s_statNames[s], a.BaseStats[s], b.BaseStats[s]);
            }

            string Types(PokemonPersonal p)
            {
                return p.Type1 == p.Type2 ? n.Type(p.Type1) : $"{n.Type(p.Type1)}/{n.Type(p.Type2)}";
            }

            Field(ch, "Types", Types(a), Types(b));
            Field(ch, "Talents", string.Join(", ", a.Abilities.Where(x => x != 0).Select(x => n.Ability(x))),
                string.Join(", ", b.Abilities.Where(x => x != 0).Select(x => n.Ability(x))));
            Field(ch, "Taux de capture", a.CatchRate, b.CatchRate);
            Field(ch, "Expérience de base", a.BaseExp, b.BaseExp);
            Field(ch, "EV donnés", string.Join("/", a.EvYield), string.Join("/", b.EvYield));
            Field(ch, "Objets tenus", string.Join(", ", a.HeldItems.Select(x => n.Item(x))), string.Join(", ", b.HeldItems.Select(x => n.Item(x))));
            Field(ch, "Répartition des sexes", a.GenderRatio, b.GenderRatio);
            Field(ch, "Cycles d'éclosion", a.EggCycles, b.EggCycles);
            Field(ch, "Bonheur de base", a.BaseFriendship, b.BaseFriendship);
            Field(ch, "Courbe d'expérience", a.GrowthRate, b.GrowthRate);
            Field(ch, "Groupes Œuf", $"{a.EggGroup1}/{a.EggGroup2}", $"{b.EggGroup1}/{b.EggGroup2}");
            Field(ch, "Taux de fuite", a.EscapeRate, b.EscapeRate);
            Field(ch, "Couleur", a.Color, b.Color);
            Field(ch, "Taille", a.Height, b.Height);
            Field(ch, "Poids", a.Weight, b.Weight);
            var tm = new List<string>();
            for (int k = 0; k < a.TmCompatibility.Length; k++)
            {
                if (a.TmCompatibility[k] != b.TmCompatibility[k])
                {
                    string label = machines is not null && k < machines.Count ? $"{MachineLabel(c.Game.Generation, k)} {n.Move(machines[k])}" : $"bit {k}";
                    tm.Add((b.TmCompatibility[k] ? "+ " : "− ") + label);
                }
            }

            if (tm.Count > 0)
            {
                ch.Add($"Compatibilité CT/CS/tuteurs ({tm.Count}) : {string.Join(", ", tm.Take(12))}{(tm.Count > 12 ? "…" : "")}");
            }

            string title = i <= species ? $"#{i:D3} {n.Species(i)}" : $"Forme alternative (fiche {i})";
            yield return new DiffEntry(title, ch, i <= species ? i : 0);
        }
    }

    private static string MachineLabel(int generation, int index)
    {
        return MachineTable.LabelFor(generation, index);
    }

    private static IEnumerable<DiffEntry> Learnsets(RomProject o, RomProject c, Names n)
    {
        var before = o.LoadLearnsets().ToDictionary(l => l.Index);
        foreach (Learnset l in c.LoadLearnsets())
        {
            if (!before.TryGetValue(l.Index, out Learnset? old))
            {
                continue;
            }

            var ch = new List<string>();
            ListDiff(ch, old.Entries.Select(e => $"N{e.Level} {n.Move(e.Move)}"), l.Entries.Select(e => $"N{e.Level} {n.Move(e.Move)}"));
            yield return new DiffEntry(SpeciesTitle(c, n, l.Index), ch, SpeciesOrZero(c, l.Index));
        }
    }

    private static IEnumerable<DiffEntry> Evolutions(RomProject o, RomProject c, Names n)
    {
        var before = o.LoadEvolutions().ToDictionary(e => e.Index);
        string Describe(Evolution e)
        {
            EvolutionMethod method = EvolutionMethods.FromCode(n.Generation, e.MethodCode);
            string param = method.ParameterKind() switch
            {
                EvolutionParameterKind.Level => $" N{e.Parameter}",
                EvolutionParameterKind.Item => $" {n.Item(e.Parameter)}",
                EvolutionParameterKind.Move => $" {n.Move(e.Parameter)}",
                EvolutionParameterKind.Species => $" {n.Species(e.Parameter)}",
                EvolutionParameterKind.Value => $" {e.Parameter}",
                _ => "",
            };
            return $"→ {n.Species(e.Target)} ({method.Label()}{param})";
        }

        foreach (EvolutionSet set in c.LoadEvolutions())
        {
            if (!before.TryGetValue(set.Index, out EvolutionSet? old))
            {
                continue;
            }

            var ch = new List<string>();
            ListDiff(ch, old.Evolutions.Select(Describe), set.Evolutions.Select(Describe));
            yield return new DiffEntry(SpeciesTitle(c, n, set.Index), ch, SpeciesOrZero(c, set.Index));
        }
    }

    private static string SpeciesTitle(RomProject p, Names n, int index)
    {
        return index <= GameFiles.SpeciesCount(p.Game) ? $"#{index:D3} {n.Species(index)}" : $"Forme alternative (fiche {index})";
    }

    private static int SpeciesOrZero(RomProject p, int index)
    {
        return index <= GameFiles.SpeciesCount(p.Game) ? index : 0;
    }

    // ------------------------------------------------------------------ Moves, TMs, items

    private static IEnumerable<DiffEntry> Moves(RomProject o, RomProject c, Names n)
    {
        List<MoveData> before = o.LoadMoves();
        List<MoveData> after = c.LoadMoves();
        IReadOnlyList<string> oldNames = o.MoveNames;
        MoveTexts? oldTexts = null;
        MoveTexts? newTexts = null;
        try
        {
            oldTexts = MoveTexts.Load(o);
            newTexts = MoveTexts.Load(c);
        }
        catch (Exception) { }

        IReadOnlyList<string> oldTypes = o.TypeNames;
        for (int i = 1; i < Math.Min(before.Count, after.Count); i++)
        {
            (MoveData a, MoveData b) = (before[i], after[i]);
            var ch = new List<string>();
            if (i < oldNames.Count)
            {
                Field(ch, "Nom", oldNames[i], n.Move(i));
            }

            if (oldTexts is not null && newTexts is not null)
            {
                Field(ch, "Description", oldTexts.Description(i), newTexts.Description(i), v => $"« {v.Replace(@"\n", " ")} »");
            }

            Field(ch, "Type", a.Type, b.Type, t => n.Type(t));
            Field(ch, "Catégorie", a.Category, b.Category, v => v switch
            {
                MoveCategory.Physical => "Physique",
                MoveCategory.Special => "Spéciale",
                _ => "Statut",
            });
            Field(ch, "Puissance", a.Power, b.Power);
            Field(ch, "Précision", a.Accuracy, b.Accuracy);
            Field(ch, "PP", a.PP, b.PP);
            Field(ch, "Priorité", a.Priority, b.Priority);
            Field(ch, "Probabilité de l'effet", a.EffectChance, b.EffectChance);
            Field(ch, "Effet", a.Effect, b.Effect);
            Field(ch, "Cible", a.Target, b.Target);
            Field(ch, "Drapeaux", a.Flags, b.Flags, v => $"0x{v:X}");
            Field(ch, "Taux de critique", a.CritStage, b.CritStage);
            Field(ch, "Apeurement", a.FlinchChance, b.FlinchChance);
            Field(ch, "Coups", $"{a.MinHits}-{a.MaxHits}", $"{b.MinHits}-{b.MaxHits}");
            Field(ch, "Recul / absorption", a.Recoil, b.Recoil);
            Field(ch, "Soin", a.Heal, b.Heal);
            Field(ch, "Statut infligé", a.InflictedStatus, b.InflictedStatus);
            Field(ch, "Concours (type)", a.ContestType, b.ContestType);
            Field(ch, "Concours (effet)", a.ContestEffect, b.ContestEffect);
            yield return new DiffEntry($"#{i:D3} {n.Move(i)}", ch);
        }
    }

    private static IEnumerable<DiffEntry> Machines(RomProject o, RomProject c, Names n)
    {
        MachineTable? a = o.LoadMachines();
        MachineTable? b = c.LoadMachines();
        if (a is null || b is null)
        {
            yield break;
        }

        var ch = new List<string>();
        for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
        {
            Field(ch, MachineLabel(c.Game.Generation, i), a.Moves[i], b.Moves[i], m => n.Move(m));
        }

        yield return new DiffEntry("Capacités enseignées", ch);
    }

    private static IEnumerable<DiffEntry> Items(RomProject o, RomProject c, Names n)
    {
        List<ItemData> before = o.LoadItemData();
        List<ItemData> after = c.LoadItemData();
        for (int i = 0; i < Math.Min(before.Count, after.Count); i++)
        {
            (ItemData a, ItemData b) = (before[i], after[i]);
            var ch = new List<string>();
            Field(ch, "Prix", a.Price, b.Price);
            Field(ch, "Effet tenu", a.HoldEffect, b.HoldEffect);
            Field(ch, "Paramètre de l'effet tenu", a.HoldEffectParam, b.HoldEffectParam);
            Field(ch, "Effet de Picore", a.PluckEffect, b.PluckEffect);
            Field(ch, "Effet de Dégommage", a.FlingEffect, b.FlingEffect);
            Field(ch, "Puissance de Dégommage", a.FlingPower, b.FlingPower);
            Field(ch, "Puissance de Don Naturel", a.NaturalGiftPower, b.NaturalGiftPower);
            Field(ch, "Type de Don Naturel", a.NaturalGiftType, b.NaturalGiftType, t => n.Type(t));
            Field(ch, "Jetable", !a.IsTossPrevented, !b.IsTossPrevented, v => v ? "oui" : "non");
            Field(ch, "Enregistrable", a.CanRegister, b.CanRegister, v => v ? "oui" : "non");
            Field(ch, "Poche", a.Pocket, b.Pocket);
            Field(ch, "Poche en combat", a.BattlePocket, b.BattlePocket);
            Field(ch, "Utilisation hors combat", a.FieldUseFunction, b.FieldUseFunction);
            Field(ch, "Utilisation en combat", a.BattleUseCategory, b.BattleUseCategory);
            yield return new DiffEntry($"Fiche objet {i}", ch);
        }
    }

    // ------------------------------------------------------------------ Trainers and encounters

    private static IEnumerable<DiffEntry> Trainers(RomProject o, RomProject c, Names n)
    {
        var before = o.LoadTrainers().ToDictionary(t => t.Index);
        List<string> names = c.TrainerNames().Lines;
        List<string> oldNames = o.TrainerNames().Lines;
        IReadOnlyList<string> classes = c.TrainerClassNames();
        string Mon(TrainerPokemon m)
        {
            return $"{n.Species(m.Species)} N{m.Level}"
                + (m.HeldItem != 0 ? $" @{n.Item(m.HeldItem)}" : "")
                + (m.Moves.Any(x => x != 0) ? $" [{string.Join(", ", m.Moves.Where(x => x != 0).Select(x => n.Move(x)))}]" : "");
        }

        foreach (Trainer t in c.LoadTrainers())
        {
            if (!before.TryGetValue(t.Index, out Trainer? old))
            {
                continue;
            }

            var ch = new List<string>();
            Field(ch, "Nom", oldNames.ElementAtOrDefault(t.Index) ?? "", names.ElementAtOrDefault(t.Index) ?? "");
            Field(ch, "Classe", old.Class, t.Class, v => classes.ElementAtOrDefault(v) ?? $"#{v}");
            Field(ch, "Type de combat", old.BattleType, t.BattleType);
            Field(ch, "Objets", string.Join(", ", old.Items.Where(x => x != 0).Select(x => n.Item(x))),
                string.Join(", ", t.Items.Where(x => x != 0).Select(x => n.Item(x))));
            Field(ch, "IA", old.AiFlags, t.AiFlags, v => TrainerAi.Describe(v, n.Generation));
            for (int k = 0; k < Math.Max(old.Team.Count, t.Team.Count); k++)
            {
                string a = k < old.Team.Count ? Mon(old.Team[k]) : "(vide)";
                string b = k < t.Team.Count ? Mon(t.Team[k]) : "(vide)";
                Field(ch, $"Pokémon {k + 1}", a, b);
            }

            string cls = classes.ElementAtOrDefault(t.Class) ?? "";
            string title = $"#{t.Index} {cls} {names.ElementAtOrDefault(t.Index)}".Trim();
            yield return new DiffEntry(title, ch, t.Team.FirstOrDefault()?.Species ?? 0);
        }
    }

    private static IEnumerable<DiffEntry> Encounters(RomProject o, RomProject c, Names n)
    {
        var before = o.LoadEncounters(shouldIncludeLocationNames: false).ToDictionary(z => z.Index);
        foreach (EncounterZone zone in c.LoadEncounters())
        {
            if (!before.TryGetValue(zone.Index, out EncounterZone? old))
            {
                continue;
            }

            var ch = new List<string>();
            for (int t = 0; t < Math.Min(old.Tables.Count, zone.Tables.Count); t++)
            {
                for (int s = 0; s < Math.Min(old.Tables[t].Sections.Count, zone.Tables[t].Sections.Count); s++)
                {
                    (EncounterSection a, EncounterSection b) = (old.Tables[t].Sections[s], zone.Tables[t].Sections[s]);
                    string where = (zone.Tables.Count > 1 ? zone.Tables[t].Name + " · " : "") + b.Name;
                    Field(ch, $"{where} · taux", a.Rate, b.Rate);
                    for (int k = 0; k < Math.Min(a.Slots.Count, b.Slots.Count); k++)
                    {
                        string Slot(EncounterSlot x)
                        {
                            return x.Species == 0 ? "(vide)"
                                : $"{n.Species(x.Species)} N{x.MinLevel}{(x.HasLevelRange && x.MaxLevel != x.MinLevel ? $"-{x.MaxLevel}" : "")}";
                        }

                        Field(ch, $"{where} · emplacement {k + 1}", Slot(a.Slots[k]), Slot(b.Slots[k]));
                    }
                }
            }

            int first = zone.Tables.SelectMany(t => t.Sections).SelectMany(s => s.Slots).FirstOrDefault(x => x.Species > 0)?.Species ?? 0;
            yield return new DiffEntry($"Zone {zone.Index} — {zone.DisplayName}", ch, first);
        }
    }

    // ------------------------------------------------------------------ Events

    private static IEnumerable<DiffEntry> StarterDiff(RomProject o, RomProject c, Names n)
    {
        if (Starters.Load(o) is not { } a || Starters.Load(c) is not { } b)
        {
            yield break;
        }

        var ch = new List<string>();
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            Field(ch, $"Starter {i + 1}", a[i], b[i], s => n.Species(s));
        }

        yield return new DiffEntry("Pokémon de départ", ch, b.FirstOrDefault());
    }

    private static IEnumerable<DiffEntry> Statics(RomProject o, RomProject c, Names n)
    {
        List<StaticEncounter> before = o.LoadStaticEncounters();
        List<StaticEncounter> after = c.LoadStaticEncounters();
        foreach (StaticEncounter a in before)
        {
            if (after.FirstOrDefault(a.SamePlaceAs) is not { } b)
            {
                continue;
            }

            var ch = new List<string>();
            Field(ch, "Espèce", a.Species, b.Species, s => n.Species(s));
            Field(ch, "Niveau", a.Level, b.Level);
            Field(ch, "Forme", a.Form, b.Form);
            string place = string.IsNullOrWhiteSpace(b.Location) ? $"script {b.ScriptFile}" : b.Location;
            yield return new DiffEntry($"{b.Kind.Label()} — {place}", ch, b.Species);
        }
    }

    private static IEnumerable<DiffEntry> Trades(RomProject o, RomProject c, Names n)
    {
        if (!c.HasTrades())
        {
            yield break;
        }

        List<InGameTrade> before = o.LoadTrades();
        List<InGameTrade> after = c.LoadTrades();
        for (int i = 0; i < Math.Min(before.Count, after.Count); i++)
        {
            (InGameTrade a, InGameTrade b) = (before[i], after[i]);
            var ch = new List<string>();
            Field(ch, "Pokémon reçu", a.GivenSpecies, b.GivenSpecies, s => n.Species(s));
            Field(ch, "Pokémon demandé", a.RequestedSpecies, b.RequestedSpecies, s => n.Species(s));
            Field(ch, "Surnom", a.Nickname ?? "", b.Nickname ?? "");
            Field(ch, "Niveau", a.Level, b.Level);
            Field(ch, "Objet tenu", a.HeldItem, b.HeldItem, x => n.Item(x));
            Field(ch, "IV", string.Join("/", a.Ivs), string.Join("/", b.Ivs));
            yield return new DiffEntry($"Échange {i + 1}", ch, b.GivenSpecies);
        }
    }

    private static IEnumerable<DiffEntry> FieldItemDiff(RomProject o, RomProject c, Names n)
    {
        List<FieldItem> before = o.LoadFieldItems(shouldIncludeLocations: false);
        List<FieldItem> after = c.LoadFieldItems();
        var ch = new List<string>();
        for (int i = 0; i < Math.Min(before.Count, after.Count); i++)
        {
            (FieldItem a, FieldItem b) = (before[i], after[i]);
            if (a.Item == b.Item && a.Quantity == b.Quantity)
            {
                continue;
            }

            string Q(FieldItem f)
            {
                return n.Item(f.Item) + (f.Quantity > 1 ? $" ×{f.Quantity}" : "");
            }

            ch.Add($"{b.Location}{(b.IsHidden ? " (caché)" : "")} : {Q(a)} → {Q(b)}");
        }

        yield return new DiffEntry("Objets ramassables", ch);
    }

    private static IEnumerable<DiffEntry> Shops(RomProject o, RomProject c, Names n)
    {
        ShopSet? a = o.LoadShops();
        ShopSet? b = c.LoadShops();
        if (a is null || b is null)
        {
            yield break;
        }

        for (int i = 0; i < Math.Min(a.Shops.Count, b.Shops.Count); i++)
        {
            var ch = new List<string>();
            ListDiff(ch, a.Shops[i].Entries.Select(e => n.Item(e.Item)), b.Shops[i].Entries.Select(e => n.Item(e.Item)));
            yield return new DiffEntry(b.Shops[i].Name, ch);
        }
    }

    private static IEnumerable<DiffEntry> Pickup(RomProject o, RomProject c, Names n)
    {
        if (PickupItems.Load(o) is not { } a)
        {
            yield break;
        }

        PickupItems b = a.ReadFrom(c);
        var common = new List<string>();
        ListDiff(common, a.Common.Select(n.Item), b.Common.Select(n.Item));
        yield return new DiffEntry("Objets courants", common);
        var rare = new List<string>();
        ListDiff(rare, a.Rare.Select(n.Item), b.Rare.Select(n.Item));
        yield return new DiffEntry("Objets rares", rare);
    }

    private static IEnumerable<DiffEntry> Grottoes(RomProject o, RomProject c, Names n)
    {
        if (HiddenGrottoes.Load(o) is not { } a || HiddenGrottoes.Load(c) is not { } b)
        {
            yield break;
        }

        for (int g = 0; g < Math.Min(a.Grottoes.Count, b.Grottoes.Count); g++)
        {
            var ch = new List<string>();
            for (int v = 0; v < HiddenGrottoes.Versions; v++)
            {
                for (int k = 0; k < HiddenGrottoes.Groups; k++)
                {
                    (HiddenGrottoes.Group x, HiddenGrottoes.Group y) = (a.Grottoes[g].Groups[v, k], b.Grottoes[g].Groups[v, k]);
                    string label = $"{HiddenGrottoes.VersionName(v)} · groupe {k + 1}";
                    for (int i = 0; i < HiddenGrottoes.Slots; i++)
                    {
                        Field(ch, $"{label} · Pokémon {i + 1}", x.Slots[i].Species, y.Slots[i].Species, n.Species);
                    }

                    for (int i = 0; i < HiddenGrottoes.Slots; i++)
                    {
                        Field(ch, $"{label} · niv. min {i + 1}", x.Slots[i].MinLevel, y.Slots[i].MinLevel);
                        Field(ch, $"{label} · niv. max {i + 1}", x.Slots[i].MaxLevel, y.Slots[i].MaxLevel);
                    }
                }
            }

            yield return new DiffEntry($"Trouée {g + 1}", ch);
        }
    }

    private static IEnumerable<DiffEntry> Facilities(RomProject o, RomProject c, Names n)
    {
        foreach ((BattleFacility a, BattleFacility b) in BattleFacility.LoadAll(o).Zip(BattleFacility.LoadAll(c)))
        {
            for (int i = 0; i < Math.Min(a.Pokemon.Count, b.Pokemon.Count); i++)
            {
                (BattleFacility.FacilityPokemon x, BattleFacility.FacilityPokemon y) = (a.Pokemon[i], b.Pokemon[i]);
                if (x.Write().AsSpan().SequenceEqual(y.Write()))
                {
                    continue;
                }

                var ch = new List<string>();
                Field(ch, "Espèce", x.Species, y.Species, n.Species);
                Field(ch, "Forme", x.Form, y.Form);
                ListDiff(ch, x.Moves.Where(m => m > 0).Select(n.Move), y.Moves.Where(m => m > 0).Select(n.Move), "Capacité");
                Field(ch, "Objet", x.Item, y.Item, n.Item);
                Field(ch, "Nature", x.Nature, y.Nature, v => InGameTrade.NatureNames.ElementAtOrDefault(v) ?? $"#{v}");
                Field(ch, "EV", x.EvFlags, y.EvFlags, BattleFacility.EvText);
                if (ch.Count == 0)
                {
                    ch.Add("Ordre des capacités modifié");
                }

                yield return new DiffEntry($"{b.Source.Name} · Jeu #{i} · {n.Species(y.Species)}", ch, y.Species);
            }
        }
    }

    private static IEnumerable<DiffEntry> Tutors(RomProject o, RomProject c, Names n)
    {
        TutorTable? a = o.LoadTutors();
        TutorTable? b = c.LoadTutors();
        if (a is null || b is null)
        {
            yield break;
        }

        var ch = new List<string>();
        for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
        {
            Field(ch, $"Capacité {i + 1}", a.Moves[i].Move, b.Moves[i].Move, m => n.Move(m));
            for (int k = 0; k < a.CostNames.Count; k++)
            {
                Field(ch, $"Capacité {i + 1} · prix ({a.CostNames[k]})", a.Moves[i].Costs[k], b.Moves[i].Costs[k]);
            }
        }

        int compat = 0;
        for (int i = 0; i < Math.Min(a.Compatibility.Length, b.Compatibility.Length); i++)
        {
            compat += a.Compatibility[i].Zip(b.Compatibility[i]).Count(x => x.First != x.Second);
        }

        if (compat > 0)
        {
            ch.Add($"Compatibilités modifiées : {compat}");
        }

        yield return new DiffEntry("Donneurs de capacités", ch);
    }

    private static IEnumerable<DiffEntry> Tweaks(RomProject o, RomProject c)
    {
        var ch = new List<string>();
        int? Shiny(RomProject p)
        {
            try
            {
                return ShinyRate.GetOdds(p);
            }
            catch (Exception)
            {
                return null;
            }
        }

        Field(ch, "Pokémon chromatiques", Shiny(o), Shiny(c), v => v is { } x ? ShinyRate.Describe(x) : "inconnu");
        int? Xp(RomProject p)
        {
            try
            {
                return ExperienceRate.GetPercent(p);
            }
            catch (Exception)
            {
                return null;
            }
        }

        Field(ch, "Vitesse d'expérience", Xp(o), Xp(c), v => v is { } x ? ExperienceRate.Describe(x) : "modifiée par un autre outil");
        string OnOff(bool v)
        {
            return v ? "activé" : "désactivé";
        }

        void Bool(string label, Func<RomProject, bool> supported, Func<RomProject, bool> enabled)
        {
            try
            {
                if (supported(c))
                {
                    Field(ch, label, enabled(o), enabled(c), OnOff);
                }
            }
            catch (Exception) { }
        }

        Bool("Texte instantané", InstantText.IsSupported, InstantText.IsEnabled);
        Bool("CT réutilisables", ReusableTms.IsSupported, ReusableTms.IsEnabled);
        Bool("Pokédex National dès le départ", NationalDexAtStart.IsSupported, NationalDexAtStart.IsEnabled);
        Bool("Pokérus dès le premier combat", FrequentPokerus.IsSupported, FrequentPokerus.IsEnabled);
        if (DifficultyMode.IsSupported(c))
        {
            Field(ch, "Mode de difficulté", DifficultyMode.Get(o), DifficultyMode.Get(c), v => DifficultyMode.Labels[(int)v]);
        }

        try
        {
            static string Caps(RomProject p)
            {
                return LevelCaps.GetCaps(p) is { } caps
                    ? string.Join(", ", caps.Select((v, i) => $"{i} badge{(i > 1 ? "s" : "")} : niv. {v}"))
                    : "désactivés";
            }

            if (LevelCaps.IsSupported(c))
            {
                Field(ch, "Plafonds de niveau", Caps(o), Caps(c));
            }
        }
        catch (Exception) { }

        foreach ((string Name, Func<RomProject, string> Describe) extra in ExtraTweaks)
        {
            try
            {
                Field(ch, extra.Name, extra.Describe(o), extra.Describe(c));
            }
            catch (Exception) { }
        }

        yield return new DiffEntry("Code du jeu", ch);
    }

    private static IEnumerable<DiffEntry> PokedexDiff(RomProject o, RomProject c, Names n)
    {
        if (Pokedex.Load(o) is not { } a || Pokedex.Load(c) is not { } b)
        {
            yield break;
        }

        for (int i = 1; i <= Math.Min(a.SpeciesCount, b.SpeciesCount) && i < Math.Min(a.Entries.Count, b.Entries.Count); i++)
        {
            (PokedexEntry x, PokedexEntry y) = (a.Entries[i], b.Entries[i]);
            var ch = new List<string>();
            Field(ch, "Taille", x.HeightText, y.HeightText);
            Field(ch, "Poids", x.WeightText, y.WeightText);
            Field(ch, "Catégorie", x.Category, y.Category);
            Field(ch, "Description", x.Description, y.Description, v => $"« {Short(v)} »");
            yield return new DiffEntry($"#{i:D3} {n.Species(i)}", ch, i);
        }
    }

    private static IEnumerable<DiffEntry> TypeChartDiff(RomProject o, RomProject c, Names n)
    {
        if (Battle.TypeChart.Load(o) is not { } a || Battle.TypeChart.Load(c) is not { } b)
        {
            yield break;
        }

        static string M(Battle.Effectiveness e)
        {
            return $"×{Battle.TypeChart.Multiplier(e):0.#}";
        }

        var ch = new List<string>();
        foreach (int atk in b.Types)
        {
            foreach (int def in b.Types)
            {
                Field(ch, $"{n.Type(atk)} contre {n.Type(def)}", a.Get(atk, def), b.Get(atk, def), M);
            }
        }

        yield return new DiffEntry("Efficacités", ch);
    }

    /// <summary>Other tweaks to compare (name, description of a ROM's current state).</summary>
    public static List<(string Name, Func<RomProject, string> Describe)> ExtraTweaks { get; } = [];

    // ------------------------------------------------------------------ Text

    private static IEnumerable<DiffEntry> Texts(RomProject o, RomProject c)
    {
        foreach (GameFile file in new[] { GameFile.TextSystem, GameFile.TextStory })
        {
            if (!c.Has(file))
            {
                continue;
            }

            Narc a = o.GetNarc(file);
            Narc b = c.GetNarc(file);
            for (int bank = 0; bank < Math.Min(a.Count, b.Count); bank++)
            {
                if (a[bank].AsSpan().SequenceEqual(b[bank]))
                {
                    continue;
                }

                var ch = new List<string>();
                (Text.TextBank ta, Text.TextBank tb) = (o.GetText(bank, file), c.GetText(bank, file));
                for (int i = 0; i < Math.Max(ta.Count, tb.Count); i++)
                {
                    string x = i < ta.Count ? ta.Lines[i] : "";
                    string y = i < tb.Count ? tb.Lines[i] : "";
                    if (x != y)
                    {
                        ch.Add($"Ligne {i} : « {Short(x)} » → « {Short(y)} »");
                    }
                }

                string where = file == GameFile.TextStory ? "Dialogues" : "Textes";
                yield return new DiffEntry($"{where}, banque {bank}", ch);
            }
        }
    }

    private static string Short(string s)
    {
        s = s.Replace(@"\n", " ").Replace(@"\r", " ").Replace(@"\f", " ");
        return s.Length <= 90 ? s : s[..87] + "…";
    }
}
