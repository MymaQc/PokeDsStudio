using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Projects;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Places;

/// <summary>
/// Special places, apart from ordinary encounters.
/// <list type="bullet">
/// <item>HGSS: Headbutt trees, Safari Zone, Bug-Catching Contest, Pokéwalker, Pokéathlon
/// shop, Game Corner prizes, fossils, Apricorns, Kurt's Poké Balls, Berries.</item>
/// <item>DP: Underground, Game Corner prizes, fossils, Berry trees, Berries.</item>
/// </list>
/// The code tables are located by their structure or by the values that are not modified, never by a fixed
/// address: they remain readable after modification. A table that cannot be found is simply absent.
/// Platinum is not supported (no ROM to check against); Gen 5 does not have these places.
/// </summary>
public sealed partial class SpecialPlaces
{
    private SpecialPlaces(List<PlaceTable> tables)
    {
        Tables = tables;
    }

    /// <summary>Tables of special places available in the open game.</summary>
    public IReadOnlyList<PlaceTable> Tables { get; }

    /// <summary>True if at least one table has a modified place.</summary>
    public bool IsModified
    {
        get
        {
            return Tables.Any(t => t.ModifiedCount > 0);
        }
    }

    /// <summary>True if the game is Diamond, Pearl, HeartGold or SoulSilver (Platinum is not supported).</summary>
    public static bool IsSupported(RomProject p)
    {
        return p.Game.Family is GameFamily.DiamondPearl or GameFamily.HeartGoldSoulSilver;
    }

    /// <summary>Reads the special places of the project, or returns null if the game is not supported.</summary>
    public static SpecialPlaces? Load(RomProject p)
    {
        IEnumerable<PlaceTable?> tables = p.Game.Family switch
        {
            GameFamily.HeartGoldSoulSilver => [Headbutt(p), Safari(p), BugContest(p), Pokewalker(p), AthleteShop(p), HgssCasino(p), Fossils(p), Apricorns(p), KurtBalls(p), Berries(p)],
            GameFamily.DiamondPearl => [Underground(p), Casino(p), Fossils(p), BerryTrees(p), Berries(p)],
            _ => [],
        };
        var found = tables.OfType<PlaceTable>().Where(t => t.Groups.Count > 0).ToList();
        return found.Count > 0 ? new SpecialPlaces(found) : null;
    }

    /// <summary>Writes the modified values. The other data of the same files is read back, hence preserved.</summary>
    public void Save(RomProject p)
    {
        var modified = Tables.SelectMany(t => t.Rows).SelectMany(r => r.Fields).Where(f => f.IsModified).ToList();
        foreach (IGrouping<string?, PlaceField> weights in Tables.SelectMany(t => t.Rows).SelectMany(r => r.Fields).Where(f => f.ShareGroup is not null).GroupBy(f => f.ShareGroup))
        {
            if (weights.All(f => f.Value == 0))
            {
                throw new InvalidOperationException($"{weights.First().Label} : au moins un objet doit garder une chance d'être trouvé.");
            }
        }

        foreach (PlaceSection section in Tables.SelectMany(t => t.Groups).SelectMany(g => g.Sections).Where(s => s.HasDistinctSpecies && s.Rows.Any(r => r.IsModified)))
        {
            if (section.Rows.Select(r => r.Species!.Value).Distinct().Count() != section.Rows.Count)
            {
                throw new InvalidOperationException("Casino : deux lots d'un même comptoir ne peuvent pas être le même Pokémon (le jeu ne saurait pas quel prix appliquer).");
            }
        }

        UpdateCaptions(p, Tables.SelectMany(t => t.Rows));
        foreach (IGrouping<PlaceSource, PlaceField> bySource in modified.GroupBy(f => f.Source with { Index = f.Source.Path is null ? f.Source.Index : 0 }))
        {
            var fields = bySource.ToList();
            if (bySource.Key.Shared is { } shared)
            {
                Narc narc = p.GetNarc(shared);
                byte[] file = narc[bySource.Key.Index].ToArray();
                fields.ForEach(f => f.Write(file));
                narc[bySource.Key.Index] = file;
                p.MarkDirty(shared);
                continue;
            }

            if (bySource.Key.Path is { } path)
            {
                if (fields[0].Source.Index < 0)
                {
                    byte[] file = p.Rom.GetFile(path).ToArray();
                    fields.ForEach(f => f.Write(file));
                    p.Rom.SetFile(path, file);
                }
                else
                {
                    var narc = Narc.Parse(p.Rom.GetFile(path));
                    foreach (IGrouping<int, PlaceField> byFile in fields.GroupBy(f => f.Source.Index))
                    {
                        byte[] file = narc.Files[byFile.Key].ToArray();
                        foreach (PlaceField f in byFile)
                        {
                            f.Write(file);
                        }

                        narc.Files[byFile.Key] = file;
                    }

                    p.Rom.SetFile(path, narc.ToBytes());
                }
            }
            else if (bySource.Key.Index >= 0)
            {
                byte[] overlay = p.Rom.GetOverlay(bySource.Key.Index).ToArray();
                fields.ForEach(f => f.Write(overlay));
                p.Rom.SetOverlay(bySource.Key.Index, overlay);
            }
            else
            {
                p.Rom.DecompressArm9();
                fields.ForEach(f => f.Write(p.Rom.Arm9));
            }
        }

        modified.ForEach(f => f.MarkSaved());
    }

    /// <summary>Returns the differences between the special places of the original and the current project.</summary>
    public static IEnumerable<DiffEntry> Diff(RomProject original, RomProject current)
    {
        if (Load(original) is not { } before || Load(current) is not { } after)
        {
            yield break;
        }

        var names = new ValueNames(current);
        foreach ((PlaceTable ta, PlaceTable tb) in before.Tables.Zip(after.Tables))
        {
            foreach ((PlaceGroup ga, PlaceGroup gb) in ta.Groups.Zip(tb.Groups))
            {
                var changes = new List<string>();
                int species = 0;
                foreach ((PlaceSection sa, PlaceSection sb) in ga.Sections.Zip(gb.Sections))
                {
                    foreach ((PlaceRow ra, PlaceRow rb) in sa.Rows.Zip(sb.Rows))
                    {
                        foreach ((PlaceField fa, PlaceField fb) in ra.Fields.Zip(rb.Fields))
                        {
                            if (fa.Value != fb.Value)
                            {
                                changes.Add($"{sb.Title}, {rb.Label}, {fb.Label} : {names.Text(fa)} → {names.Text(fb)}");
                                if (species == 0 && fb.Kind == PlaceFieldKind.Species)
                                {
                                    species = fb.Value;
                                }
                            }
                        }
                    }
                }

                if (changes.Count > 0)
                {
                    yield return new DiffEntry($"{tb.Name} · {gb.Name}", changes, species);
                }
            }
        }
    }

    /// <summary>Text of a value, with the names from the ROM.</summary>
    public sealed class ValueNames(RomProject p)
    {
        private readonly IReadOnlyList<string> _species = p.PokemonNames;
        private readonly IReadOnlyList<string> _items = p.ItemNames;
        private readonly IReadOnlyList<string> _moves = p.MoveNames;

        /// <summary>
        /// Returns the text shown for a value: species, item, move or option name, or the number itself.
        /// </summary>
        public string Text(PlaceField f)
        {
            return f.Kind switch
            {
                PlaceFieldKind.Species => Of(_species, f.Value),
                PlaceFieldKind.Item => Of(_items, f.Value),
                PlaceFieldKind.Move => Of(_moves, f.Value),
                PlaceFieldKind.Option => f.Options.ElementAtOrDefault(f.Value) ?? f.Value.ToString(),
                _ => f.Value.ToString(),
            };
        }

        private static string Of(IReadOnlyList<string> names, int i)
        {
            return i == 0 ? "(aucun)" : names.ElementAtOrDefault(i) is { Length: > 0 } n ? n : $"#{i}";
        }
    }
}
