using System.Text;
using PokeDsStudio.Core.Games;

namespace PokeDsStudio.Core.Text;

/// <summary>A text search result: the file, bank number, line number and text of the match.</summary>
public sealed record TextHit(GameFile File, int Bank, int Line, string Text)
{
    /// <summary>Readable location, e.g. "Dialogues 12:3".</summary>
    public string Location
    {
        get
        {
            return $"{(File == GameFile.TextStory ? "Dialogues" : "Système")} {Bank}:{Line}";
        }
    }
}

/// <summary>
/// Tools over the whole set of texts: search, global replace and CSV export/import
/// (to correct, rewrite or translate the entire game in a spreadsheet).
/// </summary>
public static class TextTools
{
    /// <summary>Returns the text files of the project that exist in the ROM.</summary>
    public static IEnumerable<GameFile> TextFiles(RomProject p)
    {
        return new[] { GameFile.TextSystem, GameFile.TextStory }.Where(p.Has);
    }

    /// <summary>Searches every line of every text bank and returns the matches, case-insensitive by default.</summary>
    public static IEnumerable<TextHit> Search(RomProject p, string query, bool isCaseSensitive = false)
    {
        StringComparison cmp = isCaseSensitive ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase;
        foreach (GameFile file in TextFiles(p))
        {
            int banks = p.GetNarc(file).Count;
            for (int b = 0; b < banks; b++)
            {
                TextBank bank;
                try
                {
                    bank = p.GetText(b, file);
                }
                catch (InvalidDataException)
                {
                    continue;
                }

                for (int i = 0; i < bank.Count; i++)
                {
                    if (bank[i].Contains(query, cmp))
                    {
                        yield return new TextHit(file, b, i, bank[i]);
                    }
                }
            }
        }
    }

    /// <summary>Replaces everywhere; returns the number of modified lines.</summary>
    public static int ReplaceAll(RomProject p, string find, string replacement, bool isCaseSensitive = false)
    {
        if (string.IsNullOrEmpty(find))
        {
            return 0;
        }

        StringComparison cmp = isCaseSensitive ? StringComparison.Ordinal : StringComparison.CurrentCultureIgnoreCase;
        int changed = 0;
        foreach (TextHit hit in Search(p, find, isCaseSensitive).ToList())
        {
            TextBank bank = p.GetText(hit.Bank, hit.File);
            bank[hit.Line] = bank[hit.Line].Replace(find, replacement, cmp);
            p.MarkTextDirty(hit.Bank, hit.File);
            changed++;
        }

        return changed;
    }

    /// <summary>Exports all texts to a semicolon-separated CSV file in UTF-8 with a byte order mark.</summary>
    public static void ExportCsv(RomProject p, string path)
    {
        using (var w = new StreamWriter(path, false, new UTF8Encoding(true)))
        {
            w.WriteLine("fichier;banque;ligne;texte");
            foreach (GameFile file in TextFiles(p))
            {
                int banks = p.GetNarc(file).Count;
                for (int b = 0; b < banks; b++)
                {
                    TextBank bank;
                    try
                    {
                        bank = p.GetText(b, file);
                    }
                    catch (InvalidDataException)
                    {
                        continue;
                    }

                    for (int i = 0; i < bank.Count; i++)
                    {
                        w.WriteLine($"{FileTag(file)};{b};{i};{Quote(bank[i])}");
                    }
                }
            }
        }
    }

    /// <summary>Imports an exported (and possibly edited) CSV; returns the number of changed lines.</summary>
    public static int ImportCsv(RomProject p, string path)
    {
        int changed = 0;
        foreach (List<string> fields in ReadCsv(File.ReadAllText(path, Encoding.UTF8)).Skip(1))
        {
            if (fields.Count < 4 || !int.TryParse(fields[1], out int b) || !int.TryParse(fields[2], out int i))
            {
                continue;
            }

            GameFile file = fields[0] == "dialogues" ? GameFile.TextStory : GameFile.TextSystem;
            if (!p.Has(file) || b >= p.GetNarc(file).Count)
            {
                continue;
            }

            TextBank bank = p.GetText(b, file);
            if (i >= bank.Count || bank[i] == fields[3])
            {
                continue;
            }

            bank[i] = fields[3];
            p.MarkTextDirty(b, file);
            changed++;
        }

        return changed;
    }

    private static string FileTag(GameFile f)
    {
        return f == GameFile.TextStory ? "dialogues" : "systeme";
    }

    private static string Quote(string s)
    {
        return "\"" + s.Replace("\"", "\"\"") + "\"";
    }

    internal static IEnumerable<List<string>> ReadCsv(string content)
    {
        var row = new List<string>();
        var field = new StringBuilder();
        bool isQuoted = false;
        for (int i = 0; i < content.Length; i++)
        {
            char c = content[i];
            if (isQuoted)
            {
                if (c == '"' && i + 1 < content.Length && content[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    isQuoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                isQuoted = true;
            }
            else if (c == ';')
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < content.Length && content[i + 1] == '\n')
                {
                    i++;
                }

                row.Add(field.ToString());
                field.Clear();
                yield return row;
                row = [];
            }
            else
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            yield return row;
        }
    }
}
