using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Projects;

namespace PokeDsStudio.Core.Scripts;

/// <summary>Changes made to the event scripts, file by file (for the comparison with the original ROM).</summary>
public static class ScriptDiff
{
    /// <summary>One entry per changed script file: added scripts and commands, or changed values.</summary>
    public static List<DiffEntry> Compare(RomProject original, RomProject current)
    {
        var result = new List<DiffEntry>();
        if (!original.Has(GameFile.Scripts) || !current.Has(GameFile.Scripts))
        {
            return result;
        }

        ScriptLibrary? before = null;
        ScriptLibrary? after = null;
        int count = Math.Min(original.GetNarc(GameFile.Scripts).Count, current.GetNarc(GameFile.Scripts).Count);
        for (int i = 0; i < count; i++)
        {
            if (original.GetNarc(GameFile.Scripts)[i].AsSpan().SequenceEqual(current.GetNarc(GameFile.Scripts)[i]))
            {
                continue;
            }

            before ??= new ScriptLibrary(original);
            after ??= new ScriptLibrary(current);
            if (before.Open(i) is not { } old || after.Open(i) is not { } now)
            {
                continue;
            }

            string name = after.Files.FirstOrDefault(f => f.Index == i)?.Name ?? "Scripts";
            result.Add(new DiffEntry($"{name} (fichier n°{i})", Changes(old, now, after.Catalog)));
        }

        return result;
    }

    private static List<string> Changes(ScriptDocument old, ScriptDocument now, ScriptCatalog catalog)
    {
        var changes = new List<string>();
        ScriptCommandNode[] a = [.. old.Commands];
        ScriptCommandNode[] b = [.. now.Commands];
        if (old.Entries.Count != now.Entries.Count)
        {
            changes.Add($"scripts : {old.Entries.Count} → {now.Entries.Count}");
        }

        if (!a.Select(c => c.Opcode).SequenceEqual(b.Select(c => c.Opcode)))
        {
            changes.Add(a.Length == b.Length ? "commandes remplacées ou déplacées" : $"commandes : {a.Length} → {b.Length}");
            return changes;
        }

        for (int i = 0; i < a.Length; i++)
        {
            for (int k = 0; k < Math.Min(a[i].Values.Length, b[i].Values.Length); k++)
            {
                // The addresses change when something moves: only the real values are compared.
                if (k != a[i].TargetIndex && a[i].Values[k] != b[i].Values[k])
                {
                    ScriptCommandInfo? info = catalog.Find(b[i].Opcode);
                    string parameter = info is not null && k < info.Arguments.Count ? info.Arguments[k].Name : $"valeur {k + 1}";
                    changes.Add($"ligne {i + 1}, {info?.Name ?? $"commande 0x{b[i].Opcode:X4}"}, {parameter} : {a[i].Values[k]} → {b[i].Values[k]}");
                }
            }
        }

        if (changes.Count == 0)
        {
            changes.Add("déplacements ou destinations des sauts modifiés");
        }

        return changes;
    }
}
