using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Projects;

/// <summary>Files, archives and texts.</summary>
public sealed partial class ProjectTransfer
{
    private void TransferFiles()
    {
        var roles = _original.Paths.GroupBy(kv => kv.Value).ToDictionary(g => g.Key, g => g.First().Key);
        bool areTrainersChanged = false;
        foreach (NitroFile file in _original.Rom.FileSystem.AllFiles)
        {
            byte[] before = _original.Rom.GetFile(file.Id);
            byte[] after = _source.Rom.GetFile(file.Id);
            if (ReferenceEquals(before, after) || before.AsSpan().SequenceEqual(after))
            {
                continue;
            }

            string path = file.Path;
            GameFile? role = roles.TryGetValue(path, out GameFile known) ? known : null;
            if (role is { } r && _target.Paths.TryGetValue(r, out string? targetPath))
            {
                path = targetPath;
            }

            string category = role is { } l ? s_labels[l] : "Autres fichiers";
            if (!_target.Rom.FileExists(path))
            {
                _report.Add(category, $"{path} (absent de cette version)", TransferOutcome.Skipped);
                continue;
            }

            if (role is GameFile.TrainerData or GameFile.TrainerPokemon)
            {
                areTrainersChanged = true;
                continue;
            }

            byte[] current = _target.Rom.GetFile(path);
            if (Narc.IsNarc(before) && Narc.IsNarc(after) && Narc.IsNarc(current))
            {
                TransferArchive(role, category, path, Narc.Parse(before), Narc.Parse(after), Narc.Parse(current));
            }
            else if (Combine(role, category, path, before, after, current) is { } result)
            {
                _target.Rom.SetFile(path, result);
            }
        }

        if (areTrainersChanged)
        {
            TransferTrainers();
        }
    }

    private void TransferArchive(GameFile? role, string category, string path, Narc before, Narc after, Narc current)
    {
        bool isChanged = role is GameFile.TextSystem or GameFile.TextStory
            ? _shouldTransferTexts && TransferTexts(role.Value, category, before, after, current)
            : TransferMembers(role, category, path, before, after, current);
        if (isChanged)
        {
            _target.Rom.SetFile(path, current.ToBytes());
        }
    }

    private bool TransferMembers(GameFile? role, string category, string path, Narc before, Narc after, Narc current)
    {
        bool isChanged = false;
        bool hasSameCount = before.Count == current.Count;
        for (int i = 0; i < after.Count; i++)
        {
            string name = role is null ? $"{path}, n° {i}" : $"n° {i}";
            if (i >= before.Count)
            {
                if (hasSameCount)
                {
                    current.Files.Add(after[i]);
                    _report.Add(category, $"{name} (ajouté)", TransferOutcome.Applied);
                    isChanged = true;
                }
                else
                {
                    _report.Add(category, $"{name} (ajouté, mais la numérotation diffère dans cette version)", TransferOutcome.Skipped);
                }

                continue;
            }

            if (before[i].AsSpan().SequenceEqual(after[i]))
            {
                continue;
            }

            if (i >= current.Count)
            {
                _report.Add(category, $"{name} (absent de cette version)", TransferOutcome.Skipped);
            }
            else if (Combine(role, category, name, before[i], after[i], current[i]) is { } result)
            {
                current[i] = result;
                isChanged = true;
            }
        }

        return isChanged;
    }

    /// <summary>
    /// Content of the target once the change was applied, or null if it was not. Same original content: plain copy.
    /// Otherwise only the changed values are written, if the layout allows it.
    /// </summary>
    private byte[]? Combine(GameFile? role, string category, string name, byte[] before, byte[] after, byte[] current)
    {
        if (before.AsSpan().SequenceEqual(current) || after.AsSpan().SequenceEqual(current))
        {
            _report.Add(category, name, TransferOutcome.Applied);
            return after;
        }

        bool hasSameLayout = before.Length == after.Length && before.Length == current.Length;
        if (role == GameFile.Scripts || role is null && before.Length == after.Length && !hasSameLayout && !IsCompressed(after))
        {
            // Commands may have moved: each change is placed by what surrounds it.
            if (before.Length == after.Length)
            {
                byte[] relocated = (byte[])current.Clone();
                return Relocate(category, name, before, after, relocated) ? relocated : null;
            }

            _report.Add(category, $"{name} (contenu différent dans cette version)", TransferOutcome.Skipped);
            return null;
        }

        if (hasSameLayout && (role is not null || !IsCompressed(after) && ChangedShare(before, after) <= MaxMergedShare))
        {
            _report.Add(category, name, TransferOutcome.Adapted);
            return Merge(before, after, current);
        }

        // Compressed or replaced file (picture), or record of variable length (team, learnset): all or nothing.
        if (role is { } r ? s_selfContained.Contains(r) : hasSameLayout || IsCompressed(after) && IsCompressed(current))
        {
            _report.Add(category, name, TransferOutcome.Adapted);
            return after;
        }

        _report.Add(category, $"{name} (contenu différent dans cette version)", TransferOutcome.Skipped);
        return null;
    }

    private static bool IsCompressed(byte[] data)
    {
        return data.Length > 4 && data[0] is 0x10 or 0x11;
    }

    private static double ChangedShare(byte[] before, byte[] after)
    {
        return (double)CodeRelocator.Changes(before, after).Sum(c => c.Length) / Math.Max(1, before.Length);
    }

    /// <summary>Target with the 16-bit values that the user changed.</summary>
    private static byte[] Merge(byte[] before, byte[] after, byte[] current)
    {
        byte[] merged = (byte[])current.Clone();
        for (int i = 0; i < before.Length; i += 2)
        {
            int size = Math.Min(2, before.Length - i);
            if (!before.AsSpan(i, size).SequenceEqual(after.AsSpan(i, size)))
            {
                after.AsSpan(i, size).CopyTo(merged.AsSpan(i));
            }
        }

        return merged;
    }

    /// <summary>
    /// Trainers: the record says how the team is stored (moves, items), so both go together. If the target has another
    /// version of the trainer, the one of the project replaces it entirely.
    /// </summary>
    private void TransferTrainers()
    {
        GameFile[] files = [GameFile.TrainerData, GameFile.TrainerPokemon];
        Narc[] before = [.. files.Select(f => Narc.Parse(_original.Rom.GetFile(_original.Paths[f])))];
        Narc[] after = [.. files.Select(f => Narc.Parse(_source.Rom.GetFile(_source.Paths[f])))];
        Narc[] current = [.. files.Select(f => Narc.Parse(_target.Rom.GetFile(_target.Paths[f])))];
        string category = s_labels[GameFile.TrainerData];
        for (int i = 0; i < after.Max(n => n.Count); i++)
        {
            if (after.Concat(before).All(n => i < n.Count) && files.Index().All(f => before[f.Index][i].AsSpan().SequenceEqual(after[f.Index][i])))
            {
                continue;
            }

            if (after.Concat(current).Any(n => i >= n.Count))
            {
                _report.Add(category, $"n° {i} (absent de cette version)", TransferOutcome.Skipped);
                continue;
            }

            bool isSame = true;
            for (int f = 0; f < files.Length; f++)
            {
                isSame &= before[f][i].AsSpan().SequenceEqual(current[f][i]);
                current[f][i] = after[f][i];
            }

            _report.Add(category, $"n° {i}", isSame ? TransferOutcome.Applied : TransferOutcome.Adapted);
        }

        for (int f = 0; f < files.Length; f++)
        {
            _target.Rom.SetFile(_target.Paths[files[f]], current[f].ToBytes());
        }
    }

    // ------------------------------------------------------------------ Texts

    private bool TransferTexts(GameFile file, string category, Narc before, Narc after, Narc current)
    {
        bool isChanged = false;
        int[]? banks = null;
        for (int i = 0; i < after.Count; i++)
        {
            if (i < before.Count && before[i].AsSpan().SequenceEqual(after[i]))
            {
                continue;
            }

            string name = $"banque {i}";
            try
            {
                banks ??= MapBanks(file, before, current);
                if (i >= banks.Length || banks[i] < 0)
                {
                    _report.Add(category, $"{name} (banque introuvable dans cette version)", TransferOutcome.Skipped);
                    continue;
                }

                TextBank target = _target.TextCodec.Decode(current[banks[i]]);
                if (TransferLines(category, name, _original.TextCodec.Decode(before[i]), _source.TextCodec.Decode(after[i]), target))
                {
                    current[banks[i]] = _target.TextCodec.Encode(target);
                    isChanged = true;
                }
            }
            catch (Exception ex)
            {
                _report.Add(category, $"{name} ({ex.Message})", TransferOutcome.Skipped);
            }
        }

        return isChanged;
    }

    private bool TransferLines(string category, string name, TextBank before, TextBank after, TextBank target)
    {
        bool hasSameCount = before.Count == target.Count;
        int written = 0;
        int lost = 0;
        for (int line = 0; line < after.Count; line++)
        {
            if (line < before.Count && before[line] == after[line])
            {
                continue;
            }

            if (line < before.Count && line < target.Count)
            {
                target[line] = after[line];
                written++;
            }
            else if (hasSameCount)
            {
                target.Lines.Add(after[line]);
                written++;
            }
            else
            {
                lost++;
            }
        }

        if (written > 0)
        {
            _report.Add(category, $"{name}, {written} ligne(s)", TransferOutcome.Applied);
        }

        if (lost > 0)
        {
            _report.Add(category, $"{name}, {lost} ligne(s) (nombre de lignes différent dans cette version)", TransferOutcome.Skipped);
        }

        return written > 0;
    }

    /// <summary>
    /// Bank of the target that corresponds to each bank of the source, or -1. Some languages have a few more or fewer
    /// banks: both lists are then aligned on the number of lines of their banks.
    /// </summary>
    private int[] MapBanks(GameFile file, Narc before, Narc current)
    {
        int[] map = before.Count == current.Count
            ? [.. Enumerable.Range(0, before.Count)]
            : Align(LineCounts(_original, before), LineCounts(_target, current));
        if (file == GameFile.TextSystem)
        {
            TextBankIndices s = _original.TextBanks;
            TextBankIndices t = _target.TextBanks;
            (int From, int To)[] known =
            [
                (s.PokemonNames, t.PokemonNames), (s.MoveNames, t.MoveNames), (s.ItemNames, t.ItemNames), (s.AbilityNames, t.AbilityNames),
                (s.TypeNames, t.TypeNames), (s.TrainerNames, t.TrainerNames), (s.TrainerClasses, t.TrainerClasses),
            ];
            foreach ((int from, int to) in known.Where(k => k.From < map.Length && k.To < current.Count))
            {
                map[from] = to;
            }
        }

        return map;
    }

    private static int[] LineCounts(RomProject project, Narc narc)
    {
        int[] counts = new int[narc.Count];
        for (int i = 0; i < counts.Length; i++)
        {
            try
            {
                counts[i] = project.TextCodec.Decode(narc[i]).Count;
            }
            catch (Exception)
            {
                counts[i] = -1; // not a text bank
            }
        }

        return counts;
    }

    /// <summary>Longest common subsequence: position in the second list of each matched element of the first, or
    /// -1.</summary>
    internal static int[] Align(int[] first, int[] second)
    {
        int[,] best = new int[first.Length + 1, second.Length + 1];
        for (int i = first.Length - 1; i >= 0; i--)
        {
            for (int j = second.Length - 1; j >= 0; j--)
            {
                best[i, j] = first[i] == second[j] ? best[i + 1, j + 1] + 1 : Math.Max(best[i + 1, j], best[i, j + 1]);
            }
        }

        int[] map = new int[first.Length];
        Array.Fill(map, -1);
        int a = 0;
        int b = 0;
        while (a < first.Length && b < second.Length)
        {
            if (first[a] == second[b])
            {
                map[a++] = b++;
            }
            else if (best[a + 1, b] >= best[a, b + 1])
            {
                a++;
            }
            else
            {
                b++;
            }
        }

        return map;
    }
}
