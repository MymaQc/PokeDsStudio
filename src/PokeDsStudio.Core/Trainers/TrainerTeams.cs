using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Maps;
using PokeDsStudio.Core.Scripts;

namespace PokeDsStudio.Core.Trainers;

/// <summary>
/// Where each trainer is fought, and which entries are other teams of the same character: rematches, second visits
/// to the Pokémon League, battles after the League, teams that depend on the starter or on the difficulty.
/// </summary>
public sealed class TrainerTeams
{
    /// <summary>Script numbers of the characters that are trainers: 3000 + number, 5000 + number for the second
    /// member of a pair.</summary>
    private const int FirstTrainerScript = 3000;
    private const int LastTrainerScript = 6999;
    private const int PairOffset = 2000;

    /// <summary>Above this, the name is shared by many people ("Grunt").</summary>
    private const int MaxTeams = 40;

    /// <summary>A later team counts as a rematch if it is at least this many levels above the first one.</summary>
    private const int RematchGap = 5;

    private readonly Dictionary<int, List<string>> _places = [];
    private readonly Dictionary<int, int[]> _groups = [];
    private readonly HashSet<int> _rematches = [];

    /// <summary>Reads the battles of a game (from the original ROM: the story does not change).</summary>
    public TrainerTeams(RomProject project)
    {
        if (!project.Has(GameFile.TrainerData))
        {
            return;
        }

        ReadPlaces(project);
        IReadOnlyList<string> names = project.TrainerNames().Lines;
        IReadOnlyList<string> classes = [.. project.TrainerClassNames()];
        IEnumerable<IGrouping<(string, string), Trainer>> characters = project.LoadTrainers()
            .Where(t => t.Team.Count > 0 && t.Index < names.Count && !string.IsNullOrWhiteSpace(names[t.Index]))
            .GroupBy(t => (classes.ElementAtOrDefault(t.Class) ?? "", names[t.Index]));
        foreach (Trainer[] teams in characters.Select(g => g.OrderBy(t => t.Index).ToArray()).Where(g => g.Length is > 1 and <= MaxTeams))
        {
            int[] numbers = [.. teams.Select(t => t.Index)];
            int first = MaxLevel(teams[0]);
            foreach (Trainer t in teams)
            {
                _groups[t.Index] = numbers;
                if (MaxLevel(t) >= first + RematchGap)
                {
                    _rematches.Add(t.Index);
                }
            }
        }
    }

    /// <summary>Areas where a trainer is fought; empty if the game starts the battle itself (or never does).</summary>
    public IReadOnlyList<string> PlacesOf(int trainer)
    {
        return _places.GetValueOrDefault(trainer) ?? [];
    }

    /// <summary>All the entries of the same character, this one included; empty if there is only one.</summary>
    public IReadOnlyList<int> TeamsOf(int trainer)
    {
        return _groups.GetValueOrDefault(trainer) ?? [];
    }

    /// <summary>Returns true for a later and stronger team of a character already met.</summary>
    public bool IsRematch(int trainer)
    {
        return _rematches.Contains(trainer);
    }

    private static int MaxLevel(Trainer trainer)
    {
        return trainer.Team.Max(m => m.Level);
    }

    private void ReadPlaces(RomProject project)
    {
        if (!project.Has(GameFile.Scripts))
        {
            return;
        }

        var library = new ScriptLibrary(project);
        var battles = library.Catalog.Commands
            .Select(c => (c.Opcode, Trainers: c.Arguments.Index().Where(a => a.Item.Type == ScriptArgumentType.Trainer).Select(a => a.Index).ToArray()))
            .Where(c => c.Trainers.Length > 0)
            .ToDictionary(c => c.Opcode, c => c.Trainers);
        foreach (ScriptFileInfo file in library.Files.Where(f => f.Maps.Count > 0))
        {
            foreach (ScriptCommandNode c in library.Open(file.Index)?.Commands ?? [])
            {
                foreach (int argument in battles.GetValueOrDefault(c.Opcode) ?? [])
                {
                    Add(c.Values[argument], file.Name);
                }
            }
        }

        if (MapWorld.Load(project) is not { } world)
        {
            return;
        }

        int numberOffset = project.Game.Generation == 4 ? 1 : 0;
        foreach (MapHeader map in world.Headers)
        {
            foreach (MapEvent e in world.GetEvents(map.EventFile)?.OfKind(MapEventKind.Npc) ?? [])
            {
                if (e.Script is >= FirstTrainerScript and <= LastTrainerScript)
                {
                    Add((e.Script - FirstTrainerScript) % PairOffset + numberOffset, world.LocationName(map));
                }
            }
        }

        void Add(int trainer, string place)
        {
            if (trainer <= 0)
            {
                return;
            }

            if (!_places.TryGetValue(trainer, out List<string>? places))
            {
                _places[trainer] = places = [];
            }

            if (!places.Contains(place))
            {
                places.Add(place);
            }
        }
    }
}
