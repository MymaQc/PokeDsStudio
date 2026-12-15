using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Trainers;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Projects;

/// <summary>Replaced sprites, for the "Comparaison" tab.</summary>
internal static class SpriteDiff
{
    public static IEnumerable<DiffEntry> Compare(RomProject original, RomProject current, Func<int, string> speciesName)
    {
        if (current.Has(GameFile.PokemonSprites))
        {
            int per = current.Game.Generation == 4 ? 6 : 20;
            foreach ((int index, List<int> parts) in Changed(original.GetNarc(GameFile.PokemonSprites), current.GetNarc(GameFile.PokemonSprites), per))
            {
                yield return new DiffEntry(speciesName(index), Describe(parts, per));
            }
        }

        IReadOnlyList<string> classes = current.TrainerClassNames();
        var sprites = new TrainerSprites(current);
        foreach (bool isBack in new[] { false, true })
        {
            string path = TrainerSpriteEditor.PathsOf(current, isBack)[0];
            if (!current.Rom.FileExists(path) || !original.Rom.FileExists(path))
            {
                continue;
            }

            var now = Narc.Parse(current.Rom.GetFile(path));
            int per = TrainerSpriteEditor.PerSprite(current, now);
            if (per == 0)
            {
                continue;
            }

            foreach ((int index, List<int> _) in Changed(Narc.Parse(original.Rom.GetFile(path)), now, per))
            {
                List<string> users = isBack ? [] : Enumerable.Range(0, classes.Count).Where(c => sprites.SpriteIndexOf(c) == index)
                    .Select(c => classes[c]).Distinct().Take(4).ToList();
                string title = isBack ? $"Dos de dresseur n° {index}" : $"Dresseur n° {index}{(users.Count > 0 ? $" ({string.Join(", ", users)})" : "")}";
                yield return new DiffEntry(title, ["Sprite remplacé"]);
            }
        }
    }

    /// <summary>Groups of files that differ, with the position of the changed files within the group.</summary>
    private static IEnumerable<(int Index, List<int> Parts)> Changed(Narc before, Narc after, int per)
    {
        int count = Math.Min(before.Count, after.Count) / per;
        for (int i = 0; i < count; i++)
        {
            var parts = Enumerable.Range(0, per).Where(k => !before[i * per + k].AsSpan().SequenceEqual(after[i * per + k])).ToList();
            if (parts.Count > 0)
            {
                yield return (i, parts);
            }
        }
    }

    private static List<string> Describe(List<int> parts, int per)
    {
        var list = new List<string>();
        bool Any(int from, int to)
        {
            return parts.Any(p => p >= from && p <= to);
        }
        // Gen 4: back (0-1), front (2-3), palettes (4-5). Gen 5: front (0-8), back (9-17), palettes (18-19).
        if (per == 6 ? Any(2, 3) : Any(0, 8))
        {
            list.Add("Sprite de face remplacé");
        }

        if (per == 6 ? Any(0, 1) : Any(9, 17))
        {
            list.Add("Sprite de dos remplacé");
        }

        if (parts.Contains(per - 2))
        {
            list.Add("Couleurs changées");
        }

        if (parts.Contains(per - 1))
        {
            list.Add("Couleurs chromatiques changées");
        }

        return list;
    }
}
