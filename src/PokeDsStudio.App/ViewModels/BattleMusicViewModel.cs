using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Sound;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Battle music (second pane of the Music tab).</summary>
public partial class BattleMusicViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly BattleMusicTable? _table;
    private readonly List<BattleMusicEntryViewModel> _all = [];

    [ObservableProperty] private string _filter = "";

    public BattleMusicViewModel(RomProject project, SdatInfo? sdat)
    {
        _project = project;
        _table = BattleMusicTable.Load(project);
        if (_table is null)
        {
            return;
        }
        // Battle music tracks first, with the battle that uses them; then all the others.
        var hints = _table.Entries.GroupBy(e => e.Original).ToDictionary(g => g.Key, g => g.First().Label);
        Tracks = [.. (sdat?.BgmTracks() ?? []).Union(hints.Keys)
            .OrderBy(id => hints.ContainsKey(id) ? 0 : 1).ThenBy(id => id)
            .Select(id =>
            {
                string name = sdat?.Name(id) ?? $"Séquence {id}";
                return new MusicTrack(id, name, hints.TryGetValue(id, out string? h) ? $"{name} · {Shorten(h)}" : name);
            })];
        _all.AddRange(_table.Entries.Select(e => new BattleMusicEntryViewModel(this, e)));
        ApplyFilter();
    }

    public bool IsSupported
    {
        get
        {
            return _table is not null;
        }
    }

    public IReadOnlyList<MusicTrack> Tracks { get; } = [];
    public ObservableCollection<BattleMusicEntryViewModel> Trainers { get; } = [];
    public ObservableCollection<BattleMusicEntryViewModel> Wild { get; } = [];

    public int ModifiedCount
    {
        get
        {
            return _table?.Entries.Count(e => e.IsModified) ?? 0;
        }
    }

    public string Help
    {
        get
        {
            return _project.Game.Family switch
            {
                GameFamily.DiamondPearl => "La musique dépend de la classe du dresseur ou de l'espèce sauvage.",
                GameFamily.HeartGoldSoulSilver => "La musique dépend de la classe du dresseur ou de l'espèce sauvage. À Kanto, le jeu remplace lui-même les musiques SEQ_GS_VS_NORAPOKE et SEQ_GS_VS_TRAINER par leur version « KANTO » ; une autre musique est jouée telle quelle dans les deux régions.",
                GameFamily.BlackWhite => "La musique dépend de la classe du dresseur ou de l'espèce sauvage. Celle de Kyurem n'est pas modifiable : le jeu la calcule au lieu de la lire.",
                GameFamily.Black2White2 => "La musique dépend de la classe du dresseur ou de l'espèce sauvage. Au PWT et au Métro de Combat, le jeu choisit d'autres musiques, qui ne changent pas ici.",
                _ => "Les musiques de combat de Platine ne sont pas prises en charge.",
            };
        }
    }

    private static string Shorten(string s)
    {
        return s.Length > 40 ? s[..38] + "…" : s;
    }

    partial void OnFilterChanged(string value)
    {
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        foreach ((ObservableCollection<BattleMusicEntryViewModel> list, BattleMusicKind kind) in new[] { (Trainers, BattleMusicKind.Trainer), (Wild, BattleMusicKind.Wild) })
        {
            list.Clear();
            foreach (BattleMusicEntryViewModel e in _all.Where(e => e.Data.Kind == kind && e.Matches(Filter)))
            {
                list.Add(e);
            }
        }
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
    }

    public void ApplyChanges()
    {
        if (_table is not { IsModified: true })
        {
            return;
        }

        _table.Save(_project);
        foreach (BattleMusicEntryViewModel e in _all)
        {
            e.Refresh();
        }

        NotifyModified();
    }
}

/// <summary>A battle type and its music.</summary>
public partial class BattleMusicEntryViewModel(BattleMusicViewModel owner, BattleMusicEntry data) : ObservableObject
{
    public BattleMusicViewModel Owner { get; } = owner;
    internal BattleMusicEntry Data { get; } = data;

    public string Label
    {
        get
        {
            return Data.Label;
        }
    }

    public bool IsModified
    {
        get
        {
            return Data.IsModified;
        }
    }

    public MusicTrack? Track
    {
        get
        {
            return Owner.Tracks.FirstOrDefault(t => t.Id == Data.Music);
        }
        set
        {
            if (value is null || value.Id == Data.Music)
            {
                return;
            }

            Data.Music = value.Id;
            Refresh();
            Owner.NotifyModified();
        }
    }

    public bool Matches(string filter)
    {
        return string.IsNullOrWhiteSpace(filter) || Label.Contains(filter.Trim(), StringComparison.CurrentCultureIgnoreCase)
            || Track?.Name.Contains(filter.Trim(), StringComparison.CurrentCultureIgnoreCase) == true;
    }

    [RelayCommand]
    private void Reset()
    {
        Data.Music = Data.Original;
        Refresh();
        Owner.NotifyModified();
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Track));
        OnPropertyChanged(nameof(IsModified));
    }
}
