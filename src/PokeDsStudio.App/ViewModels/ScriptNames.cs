using System.Globalization;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Maps;
using PokeDsStudio.Core.Scripts;
using PokeDsStudio.Core.Sound;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Value offered in a list, with its name.</summary>
public sealed record ScriptChoice(int Value, string Name)
{
    public override string ToString()
    {
        return Name;
    }
}

/// <summary>Names of the values found in the scripts: items, species, areas, directions…</summary>
public sealed class ScriptNames
{
    private static readonly ScriptChoice[] s_conditions =
    [
        new(0, "plus petit"), new(1, "égal"), new(2, "plus grand"), new(3, "plus petit ou égal"), new(4, "plus grand ou égal"), new(5, "différent"),
    ];

    private static readonly ScriptChoice[] s_operators =
    [
        .. s_conditions, new(6, "l'un ou l'autre est vrai"), new(7, "les deux sont vrais"),
    ];

    private static readonly ScriptChoice[] s_directions = [new(0, "haut"), new(1, "bas"), new(2, "gauche"), new(3, "droite")];
    private static readonly ScriptChoice[] s_bool = [new(0, "non"), new(1, "oui")];

    private readonly Dictionary<ScriptArgumentType, IReadOnlyList<ScriptChoice>> _choices = [];
    private readonly Dictionary<ScriptArgumentType, Dictionary<int, string>> _names = [];

    public ScriptNames(RomProject project, MapWorld? world)
    {
        Set(ScriptArgumentType.Item, Numbered(project.ItemNames));
        Set(ScriptArgumentType.Move, Numbered(project.MoveNames));
        Set(ScriptArgumentType.Species, Numbered(project.PokemonNames));
        Set(ScriptArgumentType.Trainer, TrainerNames(project));
        Set(ScriptArgumentType.Zone, (world?.Headers ?? []).Select(h => new ScriptChoice(h.Index, $"{world!.LocationName(h)} (carte {h.Index})")));
        Set(ScriptArgumentType.Direction, s_directions);
        Set(ScriptArgumentType.Bool, s_bool);
        Set(ScriptArgumentType.Operator, s_operators);
        Set(ScriptArgumentType.Condition, project.Game.Generation == 5 ? [.. s_conditions, new(255, "le calcul est faux")] : s_conditions);
        if (SdatInfo.Load(project) is { } sounds)
        {
            Set(ScriptArgumentType.Music, sounds.Sequences.Where(s => s is not null).Select(s => new ScriptChoice(s!.Id, s.DisplayName)));
        }
    }

    private void Set(ScriptArgumentType type, IEnumerable<ScriptChoice> choices)
    {
        List<ScriptChoice> list = [.. choices];
        _choices[type] = list;
        var names = new Dictionary<int, string>(list.Count);
        foreach (ScriptChoice c in list)
        {
            names.TryAdd(c.Value, c.Name);
        }

        _names[type] = names;
    }

    private static IEnumerable<ScriptChoice> Numbered(IReadOnlyList<string> names)
    {
        return names.Select((n, i) => new ScriptChoice(i, string.IsNullOrWhiteSpace(n) ? $"n°{i}" : n));
    }

    private static List<ScriptChoice> TrainerNames(RomProject project)
    {
        try
        {
            return [.. project.GetText(project.TextBanks.TrainerNames).Lines.Select((n, i) => new ScriptChoice(i, $"{n} (n°{i})"))];
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException)
        {
            return [];
        }
    }

    /// <summary>Values offered for a type, or null if it has no list.</summary>
    public IReadOnlyList<ScriptChoice>? Choices(ScriptArgumentType type)
    {
        return _choices.GetValueOrDefault(type);
    }

    /// <summary>True if the value is a variable number rather than a plain number.</summary>
    public static bool IsVariable(ScriptParameter parameter, int value)
    {
        return parameter.Size == 2 && parameter.Kind != ScriptParameterKind.Number && value is >= 0x4000 and < 0x9000;
    }

    /// <summary>Text of a value ("Potion", "variable 0x800C", "le joueur"…).</summary>
    public string Describe(ScriptArgument argument, ScriptParameter parameter, int value)
    {
        if (argument.Type is ScriptArgumentType.Variable or ScriptArgumentType.Result || IsVariable(parameter, value))
        {
            return $"variable 0x{value:X4}";
        }

        if (_names.TryGetValue(argument.Type, out Dictionary<int, string>? names) && names.TryGetValue(value, out string? name))
        {
            return name;
        }

        return argument.Type switch
        {
            ScriptArgumentType.Object => value == 255 ? "le joueur" : $"personnage n°{value}",
            ScriptArgumentType.Flag => $"drapeau n°{value}",
            ScriptArgumentType.Level => $"niveau {value}",
            ScriptArgumentType.Message => $"texte n°{value}",
            ScriptArgumentType.Common => $"script commun n°{value}",
            ScriptArgumentType.Color => value == 0 ? "noir" : value == 0x7FFF ? "blanc" : $"0x{value:X4}",
            _ => value.ToString(CultureInfo.CurrentCulture),
        };
    }

    /// <summary>Writes a value as it can be typed: hexadecimal for variables, decimal otherwise.</summary>
    public static string Format(ScriptArgumentType type, ScriptParameter parameter, int value)
    {
        return type is ScriptArgumentType.Variable or ScriptArgumentType.Result || IsVariable(parameter, value)
            ? $"0x{value:X4}"
            : value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Reads a typed value (decimal, or hexadecimal with "0x"), or null if it is not valid for the size.</summary>
    public static int? Parse(string? text, int size)
    {
        text = text?.Trim() ?? "";
        long value;
        bool isRead = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value)
            : long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        long max = size switch
        {
            1 => 0xFF,
            2 => 0xFFFF,
            _ => int.MaxValue,
        };
        return isRead && value >= (size == 4 ? int.MinValue : 0) && value <= max ? (int)value : null;
    }
}
