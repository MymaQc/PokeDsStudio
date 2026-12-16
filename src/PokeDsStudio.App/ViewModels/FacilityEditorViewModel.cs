using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Facilities;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Trades;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.App.ViewModels;

/// <summary>"Installations" tab: choice of the facility (Battle Subway, PWT…) and its editor.</summary>
public partial class FacilitiesViewModel : ObservableObject
{
    [ObservableProperty] private FacilityEditorViewModel _selected;

    public FacilitiesViewModel(RomProject project, PokemonSprites sprites)
    {
        List<BattleFacility> all = BattleFacility.LoadAll(project);
        if (all.Count == 0)
        {
            throw new NotSupportedException("format des installations de combat inattendu");
        }

        Editors = [.. all.Select(f => new FacilityEditorViewModel(project, sprites, f))];
        _selected = Editors[0];
    }

    public IReadOnlyList<FacilityEditorViewModel> Editors { get; }

    public bool HasSeveral
    {
        get
        {
            return Editors.Count > 1;
        }
    }

    public void ApplyChanges()
    {
        foreach (FacilityEditorViewModel e in Editors)
        {
            e.ApplyChanges();
        }
    }
}

/// <summary>
/// Battle facility editor (Battle Tower, Battle Subway): editable Pokémon sets
/// (species, moves, item, nature) and read-only trainers.
/// </summary>
public partial class FacilityEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly BattleFacility _data;
    private readonly List<FacilitySetViewModel> _allSets;
    private readonly List<FacilityTrainerViewModel> _allTrainers;
    private readonly PokemonIcons _icons;
    private readonly Dictionary<int, Bitmap?> _iconCache = [];

    [ObservableProperty] private string _setFilter = "";
    [ObservableProperty] private string _trainerFilter = "";
    [ObservableProperty] private FacilitySetViewModel? _selectedSet;
    [ObservableProperty] private FacilityTrainerViewModel? _selectedTrainer;

    /// <summary>Inner tab: 0 = Pokémon sets, 1 = trainers.</summary>
    [ObservableProperty] private int _selectedTab;

    public ObservableCollection<FacilitySetViewModel> Sets { get; }
    public ObservableCollection<FacilityTrainerViewModel> Trainers { get; }
    public IReadOnlyList<string> PokemonNames { get; }
    public IReadOnlyList<string> MoveNames { get; }
    public IReadOnlyList<string> ItemNames { get; }
    public IReadOnlyList<string> Natures { get; } = InGameTrade.NatureNames;
    public PokemonSprites Sprites { get; }
    public string Title { get; }
    public string Help { get; }
    public string Status { get; }
    public int SpeciesCount { get; }

    public FacilityEditorViewModel(RomProject project, PokemonSprites sprites, BattleFacility data)
    {
        _project = project;
        Sprites = sprites;
        _icons = new PokemonIcons(project);
        _data = data;
        PokemonNames = project.PokemonNames.ToList();
        MoveNames = project.MoveNames.ToList();
        ItemNames = project.ItemNames.ToList();
        SpeciesCount = GameFiles.SpeciesCount(project.Game);
        Title = data.Source.Name;
        Help = data.Source.Help;
        var classes = project.TrainerClassNames().Select(TrainerEditorViewModel.CleanName).ToList();

        // Trainers that use each set.
        List<BattleFacility.FacilityTrainer>[] users = _data.Pokemon.Select(_ => new List<BattleFacility.FacilityTrainer>()).ToArray();
        foreach (BattleFacility.FacilityTrainer t in _data.Trainers)
        {
            foreach (int i in t.PokemonIndices.Distinct())
            {
                users[i].Add(t);
            }
        }

        // PWT: trainers absent from this series all have the same filler team.
        HashSet<int>? filler = data.Source.HasClasses ? null : _data.Trainers.GroupBy(t => string.Join(",", t.PokemonIndices.Skip(1))).MaxBy(g => g.Count())?.Select(t => t.Index).ToHashSet();
        _allSets = _data.Pokemon.Where(m => m.Index > 0 && (m.Species > 0 || data.Source.IsMainFacility))
            .Select(m => new FacilitySetViewModel(this, m, users[m.Index])).ToList();
        var byIndex = _allSets.ToDictionary(s => s.Index);
        _allTrainers = _data.Trainers.Where(t => t.PokemonIndices.Any(i => i > 0) && filler?.Contains(t.Index) != true)
            .Select(t => new FacilityTrainerViewModel(this, t, data.Source.HasClasses ? classes.ElementAtOrDefault(t.Class) ?? $"Classe {t.Class}" : "",
                t.PokemonIndices.Where(byIndex.ContainsKey).Select(i => byIndex[i]).ToList()))
            .ToList();
        Sets = new ObservableCollection<FacilitySetViewModel>(_allSets);
        Trainers = new ObservableCollection<FacilityTrainerViewModel>(_allTrainers);
        Status = $"{_allSets.Count} jeux de Pokémon · {_allTrainers.Count} dresseurs · "
            + $"{data.Source.PokemonPath}, {string.Join(", ", data.Source.TrainerPaths)}";
        SelectedSet = Sets.FirstOrDefault();
        SelectedTrainer = Trainers.FirstOrDefault();
    }

    internal string SpeciesName(int species)
    {
        return species == 0 ? "(aucun)" : PokemonNames.ElementAtOrDefault(species) ?? $"#{species}";
    }

    internal string MoveName(int move)
    {
        return MoveNames.ElementAtOrDefault(move) ?? $"#{move}";
    }

    internal string ItemName(int item)
    {
        return item == 0 ? "" : ItemNames.ElementAtOrDefault(item) ?? $"#{item}";
    }

    internal Bitmap? Icon(int species)
    {
        if (!_iconCache.TryGetValue(species, out Bitmap? bmp))
        {
            try
            {
                bmp = _icons.IsSupported ? Imaging.ToBitmap(_icons.GetIcon(species)) : null;
            }
            catch (Exception)
            {
                bmp = null;
            }

            _iconCache[species] = bmp;
        }

        return bmp;
    }

    partial void OnSetFilterChanged(string value)
    {
        Sets.Clear();
        foreach (FacilitySetViewModel s in _allSets.Where(s => s.Matches(value)))
        {
            Sets.Add(s);
        }
    }

    partial void OnTrainerFilterChanged(string value)
    {
        Trainers.Clear();
        foreach (FacilityTrainerViewModel t in _allTrainers.Where(t => t.Matches(value)))
        {
            Trainers.Add(t);
        }
    }

    /// <summary>Opens a Pokémon set from a trainer's record.</summary>
    [RelayCommand]
    private void OpenSet(FacilitySetViewModel? set)
    {
        if (set is null)
        {
            return;
        }

        if (!Sets.Contains(set))
        {
            SetFilter = "";
        }

        SelectedSet = set;
        SelectedTab = 0;
    }

    public int ModifiedCount
    {
        get
        {
            return _allSets.Count(s => s.IsModified);
        }
    }

    /// <summary>Warning shown when a trainer has too few different species or items left (empty otherwise).</summary>
    public string DrawWarning
    {
        get
        {
            List<BattleFacility.FacilityTrainer> stuck = ModifiedCount == 0 ? [] : _data.TrainersWithTooFewChoices();
            if (stuck.Count == 0)
            {
                return "";
            }

            string names = string.Join(", ", stuck.Take(3).Select(t => _allTrainers.FirstOrDefault(v => v.Data == t)?.Display ?? $"n° {t.Index}"));
            return $"⚠ {stuck.Count} dresseur(s) n'ont plus assez d'espèces ou d'objets différents ({names}{(stuck.Count > 3 ? "…" : "")}) : le jeu se bloquerait en composant leur équipe. Gardez au moins 3 espèces et 3 objets différents par dresseur.";
        }
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(DrawWarning));
    }

    /// <summary>Writes the modified Pokémon sets into the project; the ROM is written on save.</summary>
    public void ApplyChanges()
    {
        if (ModifiedCount == 0)
        {
            return;
        }

        _data.Save(_project);
        foreach (FacilitySetViewModel s in _allSets)
        {
            s.MarkSaved();
        }

        NotifyModified();
    }
}

/// <summary>A Pokémon set of a battle facility.</summary>
public partial class FacilitySetViewModel : ObservableObject
{
    private byte[] _original;
    private Bitmap? _sprite;
    private int _spriteSpecies = -1;

    public FacilityEditorViewModel Owner { get; }
    public BattleFacility.FacilityPokemon Data { get; }
    public IReadOnlyList<FacilityMoveViewModel> Moves { get; }

    /// <summary>Trainers that can use this set (text).</summary>
    public string UsedBy { get; }

    public FacilitySetViewModel(FacilityEditorViewModel owner, BattleFacility.FacilityPokemon data,
        IReadOnlyList<BattleFacility.FacilityTrainer> users)
    {
        Owner = owner;
        Data = data;
        _original = data.Write();
        Moves = Enumerable.Range(0, BattleFacility.MoveCount).Select(i => new FacilityMoveViewModel(this, i)).ToList();
        UsedBy = users.Count == 0
            ? "Aucun dresseur n'utilise ce jeu."
            : $"Utilisé par {users.Count} dresseur(s) : "
            + string.Join(", ", users.Take(12).Select(t => string.IsNullOrEmpty(t.Name) ? $"#{t.Index}" : t.Name))
            + (users.Count > 12 ? "…" : "");
    }

    public int Index
    {
        get
        {
            return Data.Index;
        }
    }

    public string Number
    {
        get
        {
            return $"#{Data.Index:D3}";
        }
    }

    public string Display
    {
        get
        {
            return Owner.SpeciesName(Data.Species);
        }
    }

    public string Summary
    {
        get
        {
            return Data.Item > 0 ? Owner.ItemName(Data.Item) : "sans objet";
        }
    }

    public string MovesSummary
    {
        get
        {
            return string.Join(" / ", Data.Moves.Where(m => m > 0).Select(Owner.MoveName));
        }
    }

    public string EvText
    {
        get
        {
            return BattleFacility.EvText(Data.EvFlags);
        }
    }

    public string FormText
    {
        get
        {
            return Data.Form == 0 ? "" : $"Forme {Data.Form}";
        }
    }

    public bool IsModified
    {
        get
        {
            return !_original.AsSpan().SequenceEqual(Data.Write());
        }
    }

    public Bitmap? Icon
    {
        get
        {
            return Owner.Icon(Data.Species);
        }
    }

    public Bitmap? Sprite
    {
        get
        {
            if (_spriteSpecies != Data.Species)
            {
                _sprite = Imaging.ToBitmap(Owner.Sprites.GetFront(Data.Species));
                _spriteSpecies = Data.Species;
            }

            return _sprite;
        }
    }

    public bool Matches(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        string f = filter.Trim();
        return Display.Contains(f, StringComparison.CurrentCultureIgnoreCase)
            || Summary.Contains(f, StringComparison.CurrentCultureIgnoreCase)
            || Index.ToString() == f.TrimStart('#').TrimStart('0');
    }

    internal void MarkSaved()
    {
        _original = Data.Write();
    }

    internal void Changed(params string[] names)
    {
        foreach (string n in names)
        {
            OnPropertyChanged(n);
        }

        OnPropertyChanged(nameof(MovesSummary));
        Owner.NotifyModified();
    }

    public int Species
    {
        get
        {
            return Data.Species;
        }
        set
        {
            if (value < 1 || value > Owner.SpeciesCount || value == Data.Species)
            {
                return;
            }

            Data.Species = value;
            Data.Form = 0;
            Changed(nameof(Species), nameof(Display), nameof(Sprite), nameof(Icon), nameof(FormText));
        }
    }

    public int Item
    {
        get
        {
            return Data.Item;
        }
        set
        {
            if (value < 0 || value >= Owner.ItemNames.Count || value == Data.Item)
            {
                return;
            }

            Data.Item = value;
            Changed(nameof(Item), nameof(Summary));
        }
    }

    public int Nature
    {
        get
        {
            return Data.Nature;
        }
        set
        {
            if (value < 0 || value >= Owner.Natures.Count || value == Data.Nature)
            {
                return;
            }

            Data.Nature = value;
            Changed(nameof(Nature));
        }
    }
}

/// <summary>One of the 4 moves of a Pokémon set.</summary>
public partial class FacilityMoveViewModel : ObservableObject
{
    private readonly FacilitySetViewModel _set;
    private readonly int _slot;

    public FacilityMoveViewModel(FacilitySetViewModel set, int slot)
    {
        _set = set;
        _slot = slot;
    }

    public string Label
    {
        get
        {
            return $"Capacité {_slot + 1}";
        }
    }

    public IReadOnlyList<string> MoveNames
    {
        get
        {
            return _set.Owner.MoveNames;
        }
    }

    public int Move
    {
        get
        {
            return _set.Data.Moves[_slot];
        }
        set
        {
            if (value < 0 || value >= _set.Owner.MoveNames.Count || value == _set.Data.Moves[_slot])
            {
                return;
            }

            _set.Data.Moves[_slot] = value;
            OnPropertyChanged();
            _set.Changed();
        }
    }
}

/// <summary>A battle facility trainer (read-only) and the sets from which their team is drawn.</summary>
public partial class FacilityTrainerViewModel : ObservableObject
{
    public FacilityEditorViewModel Owner { get; }
    public BattleFacility.FacilityTrainer Data { get; }
    public string ClassName { get; }
    public IReadOnlyList<FacilitySetViewModel> Sets { get; }

    public FacilityTrainerViewModel(FacilityEditorViewModel owner, BattleFacility.FacilityTrainer data, string className,
        IReadOnlyList<FacilitySetViewModel> sets)
    {
        Owner = owner;
        Data = data;
        ClassName = className;
        Sets = sets;
    }

    public string Number
    {
        get
        {
            return $"#{Data.Index:D3}";
        }
    }

    public string Display
    {
        get
        {
            return $"{ClassName} {Data.Name}".Trim();
        }
    }

    public string Summary
    {
        get
        {
            return $"{Sets.Count} jeu(x) de Pokémon";
        }
    }

    public bool Matches(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        string f = filter.Trim();
        return Display.Contains(f, StringComparison.CurrentCultureIgnoreCase)
            || Data.Index.ToString() == f.TrimStart('#').TrimStart('0')
            || Sets.Any(s => s.Display.Equals(f, StringComparison.CurrentCultureIgnoreCase));
    }
}
