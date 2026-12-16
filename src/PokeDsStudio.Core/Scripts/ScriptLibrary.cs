using System.Buffers.Binary;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Maps;
using PokeDsStudio.Core.Text;
using PokeDsStudio.Nds.Archives;

namespace PokeDsStudio.Core.Scripts;

/// <summary>Script file of a ROM: the areas that use it and their text bank (-1 for a file shared by every area).</summary>
public sealed record ScriptFileInfo(int Index, int ScriptCount, int TextBank, IReadOnlyList<MapHeader> Maps, string Name);

/// <summary>
/// Script files of a project, with what is needed to understand them: the areas, characters and texts linked to each
/// script, and how often each flag is used.
/// </summary>
public sealed class ScriptLibrary
{
    private const int FirstStoryFlag = 100;

    private readonly RomProject _project;
    private readonly MapWorld? _world;
    private Dictionary<int, int>? _flagUses;

    /// <summary>Files that contain scripts, by number.</summary>
    public IReadOnlyList<ScriptFileInfo> Files { get; }

    /// <summary>Command sizes of the game.</summary>
    public ScriptCommandTable Table { get; }

    /// <summary>Command names of the game.</summary>
    public ScriptCatalog Catalog { get; }

    /// <summary>Opens the script files of a project. Throws if the game data does not have any.</summary>
    public ScriptLibrary(RomProject project)
    {
        _project = project;
        Table = ScriptCommandTable.For(project.Game.Family);
        Catalog = ScriptCatalog.For(project.Game.Family);
        _world = MapWorld.Load(project);
        ILookup<int, MapHeader> maps = (_world?.Headers ?? []).ToLookup(h => h.ScriptFile);
        Narc scripts = project.GetNarc(GameFile.Scripts);
        var files = new List<ScriptFileInfo>();
        for (int i = 0; i < scripts.Count; i++)
        {
            int count = CountScripts(scripts[i]);
            if (count == 0)
            {
                continue;
            }

            MapHeader[] used = [.. maps[i]];
            files.Add(new ScriptFileInfo(i, count, used.Length > 0 ? used[0].TextBank : -1, used, Describe(used)));
        }

        Files = files;
    }

    private string Describe(MapHeader[] maps)
    {
        if (maps.Length == 0)
        {
            return "Scripts communs";
        }

        string[] names = [.. maps.Select(m => _world!.LocationName(m)).Distinct()];
        return names.Length > 2 ? $"{names[0]}, {names[1]}…" : string.Join(", ", names);
    }

    /// <summary>Number of scripts announced by the header of a file (0 if it holds no script).</summary>
    public static int CountScripts(byte[] data)
    {
        for (int at = 0; at + 2 <= data.Length; at += 4)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at)) == 0xFD13)
            {
                return at / 4;
            }

            if (at + 4 > data.Length || at + 4 + (long)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at)) >= data.Length)
            {
                return 0;
            }
        }

        return 0;
    }

    /// <summary>Raw content of a script file.</summary>
    public byte[] GetBytes(int file)
    {
        return _project.GetNarc(GameFile.Scripts)[file];
    }

    /// <summary>Opens a script file for editing (independent of the project until <see cref="Save"/>).</summary>
    public ScriptDocument? Open(int file)
    {
        return ScriptDocument.Parse(GetBytes(file), Table);
    }

    /// <summary>Writes an edited file into the project. Throws if it would crash the game.</summary>
    public void Save(int file, ScriptDocument document)
    {
        if (document.Check().FirstOrDefault(i => i.Level == ScriptIssueLevel.Error) is { } issue)
        {
            throw new InvalidOperationException(issue.Message);
        }

        _project.GetNarc(GameFile.Scripts)[file] = document.ToBytes();
        _project.MarkDirty(GameFile.Scripts);
        _flagUses = null;
    }

    // ------------------------------------------------------------------ Texts

    private GameFile TextFile
    {
        get
        {
            return _project.Game.Generation == 5 ? GameFile.TextStory : GameFile.TextSystem;
        }
    }

    /// <summary>Texts of the area that uses a file, or null (shared scripts).</summary>
    public TextBank? Texts(ScriptFileInfo file)
    {
        return file.TextBank >= 0 && file.TextBank < _project.GetNarc(TextFile).Count ? _project.GetText(file.TextBank, TextFile) : null;
    }

    /// <summary>Replaces the texts of the area that uses a file (lines can be added at the end).</summary>
    public void SaveTexts(ScriptFileInfo file, IReadOnlyList<string> lines)
    {
        if (Texts(file) is not { } bank || bank.Lines.SequenceEqual(lines))
        {
            return;
        }

        bank.Lines.Clear();
        bank.Lines.AddRange(lines);
        _project.MarkTextDirty(file.TextBank, TextFile);
    }

    // ------------------------------------------------------------------ Links with the maps

    /// <summary>Events of the maps that run a script (number 1 = first script of the file).</summary>
    public List<(MapHeader Map, MapEvent Event)> EventsOf(ScriptFileInfo file, int script)
    {
        var list = new List<(MapHeader, MapEvent)>();
        foreach (MapHeader map in file.Maps)
        {
            foreach (MapEvent e in _world?.GetEvents(map.EventFile)?.Events ?? [])
            {
                if (e.Kind != MapEventKind.Warp && e.Script == script)
                {
                    list.Add((map, e));
                }
            }
        }

        return list;
    }

    /// <summary>Number of times each flag is named by a script or by an event of the maps.</summary>
    public IReadOnlyDictionary<int, int> FlagUses
    {
        get
        {
            return _flagUses ??= CountFlags();
        }
    }

    private Dictionary<int, int> CountFlags()
    {
        var uses = new Dictionary<int, int>();
        var commands = Catalog.Commands
            .Where(c => c.Arguments.Any(a => a.Type == ScriptArgumentType.Flag))
            .ToDictionary(c => c.Opcode, c => c.Arguments.TakeWhile(a => a.Type != ScriptArgumentType.Flag).Count());
        foreach (ScriptFileInfo file in Files)
        {
            var script = ScriptFile.Parse(GetBytes(file.Index), Table);
            foreach (ScriptCommand c in script.Commands)
            {
                if (commands.TryGetValue(c.Opcode, out int argument))
                {
                    Add(script.ReadParam(c, argument));
                }
            }
        }

        for (int i = 0; i < (_world?.EventFileCount ?? 0); i++)
        {
            foreach (MapEvent e in _world!.GetEvents(i)?.Events ?? [])
            {
                if (e.Kind == MapEventKind.Npc)
                {
                    Add(e.Flag);
                }
            }
        }

        return uses;

        void Add(int flag)
        {
            uses[flag] = uses.GetValueOrDefault(flag) + 1;
        }
    }

    /// <summary>
    /// Last flag that can belong to the story. The next ones are raised by the game itself when a trainer is beaten
    /// (first trainer flag + trainer number), then come the found items and the daily events.
    /// </summary>
    public int LastStoryFlag
    {
        get
        {
            return _project.Game.Family switch
            {
                GameFamily.Black2White2 => 1519,
                GameFamily.BlackWhite => 1411, // last flag named by a script before the trainers
                _ => 1359
            };
        }
    }

    /// <summary>
    /// A story flag that no script and no character uses: the middle of the longest unused range, where a flag
    /// used by the code of the game is the least likely.
    /// </summary>
    public int SuggestFreeFlag()
    {
        int best = FirstStoryFlag;
        int bestLength = 0;
        int start = FirstStoryFlag;
        int last = LastStoryFlag;
        for (int flag = FirstStoryFlag; flag <= last; flag++)
        {
            if (FlagUses.ContainsKey(flag))
            {
                start = flag + 1;
            }
            else if (flag - start + 1 > bestLength)
            {
                bestLength = flag - start + 1;
                best = start;
            }
        }

        return best + bestLength / 2;
    }
}
