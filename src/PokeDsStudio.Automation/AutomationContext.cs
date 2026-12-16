using System.Globalization;
using System.Text;
using PokeDsStudio.Core;

namespace PokeDsStudio.Automation;

/// <summary>
/// What a C# script sees: its members are used directly, without a prefix (<c>Print(Project.PokemonNames[25]);</c>).
/// </summary>
/// <param name="project">Project to change.</param>
/// <param name="output">Receives each line printed by the script.</param>
/// <param name="arguments">Arguments typed by the user.</param>
/// <param name="cancellation">Raised when the user stops the script.</param>
public sealed class AutomationContext(RomProject project, Action<string> output, IReadOnlyList<string>? arguments = null,
    CancellationToken cancellation = default)
{
    /// <summary>Open project: every Load…/Save… method of the editors can be called on it.</summary>
    public RomProject Project { get; } = project;

    /// <summary>Arguments typed by the user, separated by spaces.</summary>
    public IReadOnlyList<string> Arguments { get; } = arguments ?? [];

    /// <summary>Raised when the user stops the script; <see cref="Print"/> already checks it.</summary>
    public CancellationToken Cancellation { get; } = cancellation;

    /// <summary>Writes a line in the output. Also the place where a stopped script ends.</summary>
    public void Print(object? value = null)
    {
        Cancellation.ThrowIfCancellationRequested();
        output(Convert.ToString(value, CultureInfo.CurrentCulture) ?? "");
    }

    /// <summary>Argument as a number, or a default value if it is missing or is not a number.</summary>
    public int Number(int index, int defaultValue)
    {
        return index < Arguments.Count && int.TryParse(Arguments[index], out int value) ? value : defaultValue;
    }

    /// <summary>Number of a Pokémon from its name in the game.</summary>
    public int FindPokemon(string name)
    {
        return Find(Project.PokemonNames, name, "Pokémon");
    }

    /// <summary>Number of a move from its name in the game.</summary>
    public int FindMove(string name)
    {
        return Find(Project.MoveNames, name, "Capacité");
    }

    /// <summary>Number of an item from its name in the game.</summary>
    public int FindItem(string name)
    {
        return Find(Project.ItemNames, name, "Objet");
    }

    /// <summary>Number of a type from its name in the game.</summary>
    public int FindType(string name)
    {
        return Find(Project.TypeNames, name, "Type");
    }

    /// <summary>Number of an ability from its name in the game.</summary>
    public int FindAbility(string name)
    {
        return Find(Project.AbilityNames, name, "Talent");
    }

    /// <summary>Splits a line of arguments at the spaces, except inside double quotes ("Mr. Mime").</summary>
    public static IReadOnlyList<string> SplitArguments(string line)
    {
        var parts = new List<string>();
        var part = new StringBuilder();
        bool isQuoted = false;
        bool hasPart = false;
        foreach (char c in line)
        {
            if (c == '"')
            {
                isQuoted = !isQuoted;
                hasPart = true;
            }
            else if (char.IsWhiteSpace(c) && !isQuoted)
            {
                if (hasPart)
                {
                    parts.Add(part.ToString());
                }

                part.Clear();
                hasPart = false;
            }
            else
            {
                part.Append(c);
                hasPart = true;
            }
        }

        if (hasPart)
        {
            parts.Add(part.ToString());
        }

        return parts;
    }

    /// <summary>Case, accents and spaces are ignored: names are in capitals in some games.</summary>
    private static int Find(IReadOnlyList<string> names, string name, string kind)
    {
        string wanted = Simplify(name);
        for (int i = 0; i < names.Count; i++)
        {
            if (wanted.Length > 0 && Simplify(names[i]) == wanted)
            {
                return i;
            }
        }

        throw new ArgumentException($"{kind} introuvable dans ce jeu : « {name} ».");
    }

    private static string Simplify(string text)
    {
        IEnumerable<char> letters = text.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && c is not (' ' or '-' or '\'' or '’'));
        return new string([.. letters]).ToUpperInvariant();
    }
}
