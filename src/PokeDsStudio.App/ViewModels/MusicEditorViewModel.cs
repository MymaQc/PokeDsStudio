using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Sound;

namespace PokeDsStudio.App.ViewModels;

/// <summary>A music track offered in the lists: sequence number and label ("SEQ_TOWN01_D · Twinleaf Town").</summary>
public sealed record MusicTrack(int Id, string Name, string Label);

/// <summary>Editor for zone music (map headers): one or more tracks per zone, depending on the period.</summary>
public partial class MusicEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly MapMusicTable? _table;
    private readonly List<MusicZoneViewModel> _all = [];
    private readonly Dictionary<int, int> _trackIndex = [];

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private MusicZoneViewModel? _selected;
    [ObservableProperty] private int _replaceFrom = -1;
    [ObservableProperty] private int _replaceTo = -1;
    [ObservableProperty] private string _replaceMessage = "";

    public ObservableCollection<MusicZoneViewModel> Zones { get; } = [];

    /// <summary>Second pane: battle music.</summary>
    public BattleMusicViewModel Battles { get; }
    public IReadOnlyList<MusicTrack> Tracks { get; }
    public IReadOnlyList<string> TrackLabels { get; }
    public IReadOnlyList<string> SlotNames { get; }

    public bool IsSupported
    {
        get
        {
            return _table is not null;
        }
    }

    public string Summary { get; }
    public string PeriodHelp { get; }

    public MusicEditorViewModel(RomProject project)
    {
        _project = project;
        _table = project.LoadMapMusic();
        var sdat = SdatInfo.Load(project);
        SlotNames = _table?.SlotNames ?? [];
        Battles = new BattleMusicViewModel(project, sdat);

        // Offered tracks: those of the sound archive (excluding fanfares), plus any value already used by a zone.
        var ids = new SortedSet<int>(sdat?.BgmTracks() ?? []);
        if (_table is not null)
        {
            foreach (MapMusicEntry e in _table.Entries)
            {
                ids.UnionWith(e.Music);
            }
        }
        // Readable hint: the location that uses each track the most.
        Dictionary<int, string> hints = _table?.Entries
            .Where(e => e.Location.Length > 0)
            .SelectMany(e => e.Music.Distinct().Select(m => (Music: m, e.Location)))
            .GroupBy(x => x.Music)
            .ToDictionary(g => g.Key, g => g.GroupBy(x => x.Location).OrderByDescending(l => l.Count()).First().Key)
            ?? [];
        Tracks = ids.Select(id =>
        {
            string name = sdat?.Name(id) ?? $"Séquence {id}";
            return new MusicTrack(id, name, hints.TryGetValue(id, out string? h) ? $"{name} · {h}" : name);
        }).ToList();
        TrackLabels = Tracks.Select(t => t.Label).ToList();
        for (int i = 0; i < Tracks.Count; i++)
        {
            _trackIndex[Tracks[i].Id] = i;
        }

        if (_table is not null)
        {
            foreach (MapMusicEntry e in _table.Entries)
            {
                _all.Add(new MusicZoneViewModel(this, e));
            }

            foreach (MusicZoneViewModel z in _all)
            {
                Zones.Add(z);
            }

            int used = _table.Entries.SelectMany(e => e.Music).Distinct().Count();
            Summary = $"{_table.Entries.Count} zones · {used} musiques utilisées · {Tracks.Count} musiques au choix"
                + (sdat is null ? " · archive son introuvable (numéros seulement)" : $" · {sdat.Path}");
        }
        else
        {
            Summary = "En-têtes de cartes introuvables dans cette ROM : musique non modifiable.";
        }

        PeriodHelp = project.Game.Generation == 5
            ? "Noir/Blanc et Noir 2/Blanc 2 : une musique par saison (presque toujours la même pour les quatre)."
            : project.Game.Family == Core.Games.GameFamily.HeartGoldSoulSilver
                ? "HeartGold/SoulSilver : musique de jour et de nuit (identiques presque partout)."
                : "Diamant/Perle/Platine : musique de jour et de nuit (les villes et routes ont une version nocturne).";
        Selected = Zones.FirstOrDefault();
    }

    partial void OnFilterChanged(string value)
    {
        MusicZoneViewModel? keep = Selected;
        Zones.Clear();
        foreach (MusicZoneViewModel z in _all.Where(z => z.Matches(value)))
        {
            Zones.Add(z);
        }

        Selected = keep is not null && Zones.Contains(keep) ? keep : Zones.FirstOrDefault();
    }

    public int ModifiedCount
    {
        get
        {
            return _table?.Entries.Count(e => e.IsModified) ?? 0;
        }
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
    }

    internal int IndexOf(int id)
    {
        return _trackIndex.TryGetValue(id, out int i) ? i : -1;
    }

    internal string TrackName(int id)
    {
        return _trackIndex.TryGetValue(id, out int i) ? Tracks[i].Name : $"Séquence {id}";
    }

    /// <summary>Number of zones currently using a music track (across all periods).</summary>
    internal int UsageCount(int id)
    {
        return _table?.Entries.Count(e => e.Music.Contains(id)) ?? 0;
    }

    /// <summary>Replaces one music track with another in all zones and all periods.</summary>
    [RelayCommand]
    private void ReplaceEverywhere()
    {
        if (_table is null || ReplaceFrom < 0 || ReplaceTo < 0 || ReplaceFrom >= Tracks.Count || ReplaceTo >= Tracks.Count)
        {
            ReplaceMessage = "Choisissez la musique à remplacer et la nouvelle musique.";
            return;
        }

        int from = Tracks[ReplaceFrom].Id;
        int to = Tracks[ReplaceTo].Id;
        if (from == to)
        {
            ReplaceMessage = "Les deux musiques sont identiques.";
            return;
        }

        int zones = 0;
        foreach (MusicZoneViewModel z in _all)
        {
            if (z.Replace(from, to))
            {
                zones++;
            }
        }

        ReplaceMessage = zones == 0
            ? $"Aucune zone n'utilise {Tracks[ReplaceFrom].Name}."
            : $"{Tracks[ReplaceFrom].Name} remplacée par {Tracks[ReplaceTo].Name} dans {zones} zone(s).";
        NotifyModified();
    }

    /// <summary>Writes the music into the project; the ROM is written on save.</summary>
    public void ApplyChanges()
    {
        Battles.ApplyChanges();
        if (_table is null || !_table.IsModified)
        {
            return;
        }

        _project.SaveMapMusic(_table);
        foreach (MusicZoneViewModel z in _all)
        {
            z.Refresh();
        }

        NotifyModified();
    }
}

/// <summary>A zone of the list: location and music per period.</summary>
public partial class MusicZoneViewModel : ObservableObject
{
    public MusicEditorViewModel Owner { get; }
    public MapMusicEntry Data { get; }
    public IReadOnlyList<MusicSlotViewModel> Slots { get; }

    public MusicZoneViewModel(MusicEditorViewModel owner, MapMusicEntry data)
    {
        Owner = owner;
        Data = data;
        Slots = Enumerable.Range(0, data.Music.Length).Select(k => new MusicSlotViewModel(this, k)).ToList();
    }

    public string Number
    {
        get
        {
            return $"#{Data.Zone:D3}";
        }
    }

    public string Title
    {
        get
        {
            return MapMusicTable.ZoneTitle(Data);
        }
    }

    public string Location
    {
        get
        {
            return Data.Location.Length > 0 ? Data.Location : "(lieu inconnu)";
        }
    }

    /// <summary>Distinct music tracks of the zone ("SEQ_CITY01_D / SEQ_CITY01_N").</summary>
    public string MusicSummary
    {
        get
        {
            return string.Join(" / ", Data.Music.Distinct().Select(Owner.TrackName));
        }
    }

    public bool IsModified
    {
        get
        {
            return Data.IsModified;
        }
    }

    public bool HasSeveralSlots
    {
        get
        {
            return Slots.Count > 1;
        }
    }

    public bool Matches(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        filter = filter.Trim();
        return Data.Location.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || MusicSummary.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
            || Data.Zone.ToString() == filter.TrimStart('#')
            || Data.Music.Any(m => m.ToString() == filter);
    }

    /// <summary>Copies the music of the first period to all the others.</summary>
    [RelayCommand]
    private void SameForAll()
    {
        for (int k = 1; k < Data.Music.Length; k++)
        {
            Data.Music[k] = Data.Music[0];
        }

        Changed();
    }

    internal bool Replace(int from, int to)
    {
        bool hasAny = false;
        for (int k = 0; k < Data.Music.Length; k++)
        {
            if (Data.Music[k] == from)
            {
                Data.Music[k] = to;
                hasAny = true;
            }
        }

        if (hasAny)
        {
            Changed();
        }

        return hasAny;
    }

    internal void Changed()
    {
        Refresh();
        Owner.NotifyModified();
    }

    internal void Refresh()
    {
        foreach (MusicSlotViewModel s in Slots)
        {
            s.Refresh();
        }

        OnPropertyChanged(nameof(MusicSummary));
        OnPropertyChanged(nameof(IsModified));
    }
}

/// <summary>Music of a zone for a period (day, night, season).</summary>
public partial class MusicSlotViewModel : ObservableObject
{
    private readonly int _slot;

    public MusicZoneViewModel Zone { get; }

    public MusicEditorViewModel Editor
    {
        get
        {
            return Zone.Owner;
        }
    }

    public MusicSlotViewModel(MusicZoneViewModel zone, int slot)
    {
        Zone = zone;
        _slot = slot;
    }

    public string Label
    {
        get
        {
            return Editor.SlotNames.ElementAtOrDefault(_slot) ?? $"Période {_slot + 1}";
        }
    }

    public int TrackIndex
    {
        get
        {
            return Editor.IndexOf(Zone.Data.Music[_slot]);
        }
        set
        {
            if (value < 0 || value >= Editor.Tracks.Count || Editor.Tracks[value].Id == Zone.Data.Music[_slot])
            {
                return;
            }

            Zone.Data.Music[_slot] = Editor.Tracks[value].Id;
            Zone.Changed();
        }
    }

    public string Details
    {
        get
        {
            int id = Zone.Data.Music[_slot];
            int original = Zone.Data.Original[_slot];
            string text = $"Séquence {id} · utilisée par {Editor.UsageCount(id)} zone(s)";
            return original != id ? $"{text} · avant modification : {Editor.TrackName(original)}" : text;
        }
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(TrackIndex));
        OnPropertyChanged(nameof(Details));
    }
}
