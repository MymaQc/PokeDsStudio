using System.Globalization;
using System.Text;
using PokeDsStudio.Core.Games;

namespace PokeDsStudio.Core.Scripts;

/// <summary>What the value of a script parameter stands for.</summary>
public enum ScriptArgumentType
{
    /// <summary>Plain number.</summary>
    Number,
    /// <summary>Line of the text bank of the area.</summary>
    Message,
    /// <summary>Character of the map (255 = the player).</summary>
    Object,
    /// <summary>Slot of the variable texts (0 for the first one).</summary>
    Slot,
    /// <summary>Item.</summary>
    Item,
    /// <summary>Move.</summary>
    Move,
    /// <summary>Pokémon species.</summary>
    Species,
    /// <summary>Pokémon level.</summary>
    Level,
    /// <summary>Trainer.</summary>
    Trainer,
    /// <summary>Flag: something that happened or not, kept in the save file.</summary>
    Flag,
    /// <summary>Variable.</summary>
    Variable,
    /// <summary>Variable in which the command writes its answer.</summary>
    Result,
    /// <summary>Command of the same file.</summary>
    Line,
    /// <summary>Movement of the same file.</summary>
    Movement,
    /// <summary>Comparison result expected by a conditional jump.</summary>
    Condition,
    /// <summary>Gen 5 comparison between two values.</summary>
    Operator,
    /// <summary>Script shared by every area (2000 and above).</summary>
    Common,
    /// <summary>Area (map header).</summary>
    Zone,
    /// <summary>Direction.</summary>
    Direction,
    /// <summary>0 or 1.</summary>
    Bool,
    /// <summary>Music or jingle.</summary>
    Music,
    /// <summary>Gen 4 screen color (15 bits).</summary>
    Color,
}

/// <summary>Name and type of a command parameter.</summary>
public sealed record ScriptArgument(string Name, ScriptArgumentType Type);

/// <summary>Readable description of a script command.</summary>
public sealed record ScriptCommandInfo(string Key, ushort Opcode, string Category, string Name, IReadOnlyList<ScriptArgument> Arguments);

/// <summary>
/// Readable names of the script commands of a game (Resources/script_catalog.txt). The commands whose role is not known
/// are not listed: they are shown with their number.
/// </summary>
public sealed class ScriptCatalog
{
    private static readonly Dictionary<GameFamily, ScriptCatalog> s_cache = [];

    private readonly Dictionary<ushort, ScriptCommandInfo> _byOpcode = [];
    private readonly Dictionary<string, ScriptCommandInfo> _byKey = [];

    /// <summary>Known commands, grouped by category.</summary>
    public IReadOnlyList<ScriptCommandInfo> Commands { get; }

    private ScriptCatalog(GameFamily family)
    {
        var table = ScriptCommandTable.For(family);
        int column = family switch
        {
            GameFamily.DiamondPearl or GameFamily.Platinum => 1,
            GameFamily.HeartGoldSoulSilver => 2,
            GameFamily.BlackWhite => 3,
            _ => 4,
        };
        var commands = new List<ScriptCommandInfo>();
        string category = "";
        foreach (string line in ReadLines())
        {
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (line[0] == '[')
            {
                category = line.Trim('[', ']');
                continue;
            }

            string[] parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts[column] == "-")
            {
                continue;
            }

            ushort opcode = ushort.Parse(parts[column], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            ScriptArgument[] arguments = [.. parts[6].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(ParseArgument)];
            if (!table.IsKnown(opcode) || table.Parameters(opcode)!.Length != arguments.Length)
            {
                if (family == GameFamily.DiamondPearl)
                {
                    continue; // same column as Platinum, which has a few more commands
                }

                throw new InvalidDataException($"Commande de script mal décrite : {parts[0]}.");
            }

            var info = new ScriptCommandInfo(parts[0], opcode, category, parts[5], arguments);
            commands.Add(info);
            _byOpcode[opcode] = info;
            _byKey[info.Key] = info;
        }

        Commands = commands;
    }

    private static IEnumerable<string> ReadLines()
    {
        using (Stream stream = typeof(ScriptCatalog).Assembly.GetManifestResourceStream("PokeDsStudio.Core.Resources.script_catalog.txt")
            ?? throw new InvalidOperationException("Noms des commandes de script introuvables."))
        {
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                while (reader.ReadLine() is { } line)
                {
                    yield return line;
                }
            }
        }
    }

    private static ScriptArgument ParseArgument(string token)
    {
        string[] parts = token.Split(':');
        return new ScriptArgument(parts[0].Trim(), parts.Length > 1 ? Enum.Parse<ScriptArgumentType>(parts[1], ignoreCase: true) : ScriptArgumentType.Number);
    }

    /// <summary>Catalog of a game family (loaded once).</summary>
    public static ScriptCatalog For(GameFamily family)
    {
        lock (s_cache)
        {
            if (!s_cache.TryGetValue(family, out ScriptCatalog? catalog))
            {
                catalog = new ScriptCatalog(family);
                s_cache[family] = catalog;
            }

            return catalog;
        }
    }

    /// <summary>Description of a command, or null if its role is not known.</summary>
    public ScriptCommandInfo? Find(ushort opcode)
    {
        return _byOpcode.GetValueOrDefault(opcode);
    }

    /// <summary>Description of a command from its key, or null if the game does not have it.</summary>
    public ScriptCommandInfo? Find(string key)
    {
        return _byKey.GetValueOrDefault(key);
    }

    /// <summary>Opcode of a command from its key; throws if the game does not have it.</summary>
    public ushort Opcode(string key)
    {
        return Find(key)?.Opcode ?? throw new InvalidOperationException($"Ce jeu n'a pas la commande « {key} ».");
    }
}
