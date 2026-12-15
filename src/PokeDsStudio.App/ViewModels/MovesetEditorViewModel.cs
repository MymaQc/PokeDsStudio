using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Pokemon;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Editor for level-up moves, evolutions and Egg moves.</summary>
public partial class MovesetEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly PokemonSprites _sprites;
    private readonly List<MovesetSpeciesViewModel> _all;
    private readonly Dictionary<int, Bitmap?> _spriteCache = [];
    private readonly List<Learnset> _learnsets;
    private readonly List<EvolutionSet> _evolutions;
    private readonly EggMoveTable? _eggs;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private MovesetSpeciesViewModel? _selected;

    public ObservableCollection<MovesetSpeciesViewModel> Entries { get; }
    public IReadOnlyList<string> MoveNames { get; }
    public IReadOnlyList<string> ItemNames { get; }
    public IReadOnlyList<string> SpeciesNames { get; }

    /// <summary>Labels of the evolution methods, indexed by the game's code.</summary>
    public IReadOnlyList<string> MethodLabels { get; }

    public int Generation
    {
        get
        {
            return _project.Game.Generation;
        }
    }

    public int MaxLevel
    {
        get
        {
            return 100;
        }
    }

    public bool HasEggMoves
    {
        get
        {
            return _eggs is not null;
        }
    }

    public string EggMovesLocation { get; }

    public MovesetEditorViewModel(RomProject project, PokemonSprites sprites)
    {
        _project = project;
        _sprites = sprites;
        MoveNames = project.MoveNames.ToList();
        ItemNames = project.ItemNames.ToList();
        SpeciesNames = project.PokemonNames.ToList();
        MethodLabels = EvolutionMethods.Available(Generation).Select(m => m.Label()).ToList();

        _learnsets = project.LoadLearnsets();
        _evolutions = project.LoadEvolutions();
        MovesetData.EggMoveLocation? loc = project.FindEggMoves();
        _eggs = loc is null ? null : project.LoadEggMoves();
        EggMovesLocation = loc?.Description ?? "introuvables";

        IReadOnlyList<string> names = SpeciesNames;
        int count = Math.Min(_learnsets.Count, _evolutions.Count);
        _all = Enumerable.Range(1, Math.Max(0, count - 1))
            .Select(i => new MovesetSpeciesViewModel(this, i,
                i < names.Count && !string.IsNullOrWhiteSpace(names[i]) ? names[i] : $"Forme #{i}"))
            .ToList();
        Entries = new ObservableCollection<MovesetSpeciesViewModel>(_all);
        Selected = Entries.FirstOrDefault();
    }

    internal Learnset LearnsetOf(int species)
    {
        return _learnsets[species];
    }

    internal EvolutionSet EvolutionsOf(int species)
    {
        return _evolutions[species];
    }

    internal IReadOnlyList<int> EggMovesOf(int species)
    {
        return _eggs?.Get(species) ?? [];
    }

    internal Bitmap? SpriteOf(int species)
    {
        if (!_sprites.IsSupported || species <= 0)
        {
            return null;
        }

        if (!_spriteCache.TryGetValue(species, out Bitmap? bmp))
        {
            try
            {
                bmp = Imaging.ToBitmap(_sprites.GetFront(species));
            }
            catch
            {
                bmp = null;
            }

            _spriteCache[species] = bmp;
        }

        return bmp;
    }

    partial void OnFilterChanged(string value)
    {
        Entries.Clear();
        foreach (MovesetSpeciesViewModel e in _all.Where(e => e.Matches(value)))
        {
            Entries.Add(e);
        }
    }

    public int ModifiedCount
    {
        get
        {
            return _all.Count(e => e.IsModified);
        }
    }

    /// <summary>DP/Platinum: the Egg move table has a fixed size in the overlay.</summary>
    public string EggSpaceText
    {
        get
        {
            if (_eggs?.MaxGen4Bytes is not { } max)
            {
                return "";
            }

            int used = 2 + _all.Sum(e => e.EggBytes);
            return $"Place utilisée par les capacités Œuf : {used} / {max} octets";
        }
    }

    public bool IsEggSpaceExceeded
    {
        get
        {
            return _eggs?.MaxGen4Bytes is { } max && 2 + _all.Sum(e => e.EggBytes) > max;
        }
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
        OnPropertyChanged(nameof(EggSpaceText));
        OnPropertyChanged(nameof(IsEggSpaceExceeded));
    }

    /// <summary>Writes the changes into the project (the ROM is only really written on save).</summary>
    public void ApplyChanges()
    {
        var modified = _all.Where(e => e.IsModified).ToList();
        if (modified.Count == 0)
        {
            return;
        }

        if (IsEggSpaceExceeded)
        {
            throw new InvalidOperationException(
                "Trop de capacités Œuf pour la place disponible dans ce jeu : retirez-en quelques-unes avant d'enregistrer.");
        }

        var learnsets = modified.Where(e => e.IsLearnsetModified).Select(e => e.BuildLearnset()).ToList();
        if (learnsets.Count > 0)
        {
            _project.SaveLearnsets(learnsets);
            foreach (Learnset l in learnsets)
            {
                _learnsets[l.Index] = l;
            }
        }

        var evolutions = modified.Where(e => e.AreEvolutionsModified).Select(e => e.BuildEvolutions()).ToList();
        if (evolutions.Count > 0)
        {
            _project.SaveEvolutions(evolutions);
        }

        if (_eggs is not null)
        {
            var eggs = modified.Where(e => e.AreEggMovesModified).ToList();
            if (eggs.Count > 0)
            {
                foreach (MovesetSpeciesViewModel e in eggs)
                {
                    _eggs.Set(e.Index, e.EggMoves.Select(m => m.Move));
                }

                _project.SaveEggMoves(_eggs);
            }
        }

        foreach (MovesetSpeciesViewModel e in modified)
        {
            e.ClearModified();
        }

        NotifyModified();
    }
}

public partial class MovesetSpeciesViewModel : ObservableObject
{
    private readonly MovesetEditorViewModel _owner;
    private ObservableCollection<LevelMoveViewModel>? _levelMoves;
    private ObservableCollection<EvolutionViewModel>? _evolutions;
    private ObservableCollection<EggMoveViewModel>? _eggMoves;
    private Bitmap? _sprite;
    private bool _isSpriteLoaded;

    public MovesetEditorViewModel Owner
    {
        get
        {
            return _owner;
        }
    }

    public int Index { get; }
    public string Name { get; }

    public string Number
    {
        get
        {
            return $"#{Index:D3}";
        }
    }

    public bool IsLearnsetModified { get; private set; }
    public bool AreEvolutionsModified { get; private set; }
    public bool AreEggMovesModified { get; private set; }

    public bool IsModified
    {
        get
        {
            return IsLearnsetModified || AreEvolutionsModified || AreEggMovesModified;
        }
    }

    public MovesetSpeciesViewModel(MovesetEditorViewModel owner, int index, string name)
    {
        _owner = owner;
        Index = index;
        Name = name;
    }

    public bool Matches(string filter)
    {
        return string.IsNullOrWhiteSpace(filter) ||
            Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ||
            Index.ToString() == filter.Trim().TrimStart('#');
    }

    public Bitmap? Sprite
    {
        get
        {
            if (!_isSpriteLoaded)
            {
                _sprite = _owner.SpriteOf(Index);
                _isSpriteLoaded = true;
            }

            return _sprite;
        }
    }

    // ------------------------------------------------------------------ Level-up moves

    public ObservableCollection<LevelMoveViewModel> LevelMoves
    {
        get
        {
            return _levelMoves ??= new(_owner.LearnsetOf(Index).Entries.Select(e => new LevelMoveViewModel(this, e.Level, e.Move)));
        }
    }

    [RelayCommand]
    private void AddLevelMove()
    {
        int level = LevelMoves.Count > 0 ? LevelMoves[^1].Level : 1;
        LevelMoves.Add(new LevelMoveViewModel(this, level, 1));
        LearnsetChanged();
    }

    [RelayCommand]
    private void RemoveLevelMove(LevelMoveViewModel? item)
    {
        if (item is not null && LevelMoves.Remove(item))
        {
            LearnsetChanged();
        }
    }

    [RelayCommand]
    private void SortLevelMoves()
    {
        var sorted = LevelMoves.OrderBy(m => m.Level).ToList();
        if (sorted.SequenceEqual(LevelMoves))
        {
            return;
        }

        LevelMoves.Clear();
        foreach (LevelMoveViewModel m in sorted)
        {
            LevelMoves.Add(m);
        }

        LearnsetChanged();
    }

    internal void LearnsetChanged()
    {
        IsLearnsetModified = true;
        _owner.NotifyModified();
    }

    public Learnset BuildLearnset()
    {
        Learnset original = _owner.LearnsetOf(Index);
        return new Learnset(original.Generation, Index, LevelMoves.Select(m => new LearnsetEntry(m.Level, m.Move)).ToList());
    }

    // ------------------------------------------------------------------ Evolutions

    public ObservableCollection<EvolutionViewModel> Evolutions
    {
        get
        {
            return _evolutions ??= new(_owner.EvolutionsOf(Index).Evolutions.Select(e => new EvolutionViewModel(this, e.MethodCode, e.Parameter, e.Target)));
        }
    }

    public bool CanAddEvolution
    {
        get
        {
            return Evolutions.Count < EvolutionSet.SlotCount;
        }
    }

    [RelayCommand]
    private void AddEvolution()
    {
        if (!CanAddEvolution)
        {
            return;
        }

        int level = EvolutionMethods.ToCode(_owner.Generation, EvolutionMethod.Level);
        Evolutions.Add(new EvolutionViewModel(this, level, 16, Math.Min(Index + 1, _owner.SpeciesNames.Count - 1)));
        EvolutionsChanged();
    }

    [RelayCommand]
    private void RemoveEvolution(EvolutionViewModel? item)
    {
        if (item is not null && Evolutions.Remove(item))
        {
            EvolutionsChanged();
        }
    }

    internal void EvolutionsChanged()
    {
        AreEvolutionsModified = true;
        OnPropertyChanged(nameof(CanAddEvolution));
        _owner.NotifyModified();
    }

    public EvolutionSet BuildEvolutions()
    {
        EvolutionSet set = _owner.EvolutionsOf(Index);
        set.Evolutions.Clear();
        set.Evolutions.AddRange(Evolutions.Select(e => new Evolution(e.MethodCode, e.Parameter, e.Target)));
        return set;
    }

    // ------------------------------------------------------------------ Egg moves

    public ObservableCollection<EggMoveViewModel> EggMoves
    {
        get
        {
            return _eggMoves ??= new(_owner.EggMovesOf(Index).Select(m => new EggMoveViewModel(this, m)));
        }
    }

    /// <summary>Bytes used in a Gen 4 table (marker + moves), 0 if there are no moves.</summary>
    internal int EggBytes
    {
        get
        {
            int n = _eggMoves?.Count ?? _owner.EggMovesOf(Index).Count;
            return n == 0 ? 0 : 2 + 2 * n;
        }
    }

    [RelayCommand]
    private void AddEggMove()
    {
        EggMoves.Add(new EggMoveViewModel(this, 1));
        EggMovesChanged();
    }

    [RelayCommand]
    private void RemoveEggMove(EggMoveViewModel? item)
    {
        if (item is not null && EggMoves.Remove(item))
        {
            EggMovesChanged();
        }
    }

    internal void EggMovesChanged()
    {
        AreEggMovesModified = true;
        _owner.NotifyModified();
    }

    internal void ClearModified()
    {
        IsLearnsetModified = AreEvolutionsModified = AreEggMovesModified = false;
    }
}

public partial class LevelMoveViewModel : ObservableObject
{
    private readonly MovesetSpeciesViewModel _owner;
    private int _level;
    private int _move;

    public LevelMoveViewModel(MovesetSpeciesViewModel owner, int level, int move)
    {
        _owner = owner;
        _level = level;
        _move = move;
    }

    public int Level
    {
        get
        {
            return _level;
        }
        set
        {
            value = Math.Clamp(value, 1, 100);
            if (SetProperty(ref _level, value))
            {
                _owner.LearnsetChanged();
            }
        }
    }

    /// <summary>Move no. (= index in the move name list).</summary>
    public int Move
    {
        get
        {
            return _move;
        }
        set
        {
            if (value >= 0 && SetProperty(ref _move, value))
            {
                _owner.LearnsetChanged();
            }
        }
    }
}

public partial class EggMoveViewModel : ObservableObject
{
    private readonly MovesetSpeciesViewModel _owner;
    private int _move;

    public EggMoveViewModel(MovesetSpeciesViewModel owner, int move)
    {
        _owner = owner;
        _move = move;
    }

    public int Move
    {
        get
        {
            return _move;
        }
        set
        {
            if (value > 0 && SetProperty(ref _move, value))
            {
                _owner.EggMovesChanged();
            }
        }
    }
}

/// <summary>
/// An evolution. The parameter is exposed through one property per type (level, item, move, species, value):
/// only the one matching the current method modifies the data, so hidden controls cannot overwrite anything.
/// </summary>
public partial class EvolutionViewModel : ObservableObject
{
    private readonly MovesetSpeciesViewModel _owner;
    private int _methodCode;
    private int _parameter;
    private int _target;
    private Bitmap? _targetSprite;
    private bool _isTargetSpriteLoaded;

    public EvolutionViewModel(MovesetSpeciesViewModel owner, int methodCode, int parameter, int target)
    {
        _owner = owner;
        _methodCode = methodCode;
        _parameter = parameter;
        _target = target;
    }

    private int Generation
    {
        get
        {
            return _owner.Owner.Generation;
        }
    }

    public EvolutionMethod Method
    {
        get
        {
            return EvolutionMethods.FromCode(Generation, _methodCode);
        }
    }

    public EvolutionParameterKind Kind
    {
        get
        {
            return Method.ParameterKind();
        }
    }

    public int MethodCode
    {
        get
        {
            return _methodCode;
        }
        set
        {
            if (value < 0 || value == _methodCode)
            {
                return;
            }

            EvolutionParameterKind oldKind = Kind;
            _methodCode = value;
            if (Kind != oldKind)
            {
                _parameter = Kind == EvolutionParameterKind.Level ? 16 : 0;
            }

            OnPropertyChanged();
            NotifyParameter();
            _owner.EvolutionsChanged();
        }
    }

    public int Parameter
    {
        get
        {
            return _parameter;
        }
    }

    private void NotifyParameter()
    {
        foreach (string p in new[]
            {
                nameof(Method), nameof(Kind), nameof(IsLevel), nameof(IsItem), nameof(IsMove), nameof(IsSpecies),
                nameof(IsValue), nameof(LevelParameter), nameof(ItemParameter), nameof(MoveParameter),
                nameof(SpeciesParameter), nameof(ValueParameter), nameof(Parameter),
            })
        {
            OnPropertyChanged(p);
        }
    }

    private void SetParameter(EvolutionParameterKind kind, int value)
    {
        if (Kind != kind || value < 0 || value == _parameter)
        {
            return;
        }

        _parameter = value;
        NotifyParameter();
        _owner.EvolutionsChanged();
    }

    public bool IsLevel
    {
        get
        {
            return Kind == EvolutionParameterKind.Level;
        }
    }

    public bool IsItem
    {
        get
        {
            return Kind == EvolutionParameterKind.Item;
        }
    }

    public bool IsMove
    {
        get
        {
            return Kind == EvolutionParameterKind.Move;
        }
    }

    public bool IsSpecies
    {
        get
        {
            return Kind == EvolutionParameterKind.Species;
        }
    }

    public bool IsValue
    {
        get
        {
            return Kind == EvolutionParameterKind.Value;
        }
    }

    public int LevelParameter
    {
        get
        {
            return IsLevel ? Math.Clamp(_parameter, 0, 100) : 1;
        }
        set
        {
            SetParameter(EvolutionParameterKind.Level, Math.Clamp(value, 1, 100));
        }
    }

    public int ItemParameter
    {
        get
        {
            return IsItem ? _parameter : -1;
        }
        set
        {
            SetParameter(EvolutionParameterKind.Item, value);
        }
    }

    public int MoveParameter
    {
        get
        {
            return IsMove ? _parameter : -1;
        }
        set
        {
            SetParameter(EvolutionParameterKind.Move, value);
        }
    }

    public int SpeciesParameter
    {
        get
        {
            return IsSpecies ? _parameter : -1;
        }
        set
        {
            SetParameter(EvolutionParameterKind.Species, value);
        }
    }

    public int ValueParameter
    {
        get
        {
            return IsValue ? _parameter : 0;
        }
        set
        {
            SetParameter(EvolutionParameterKind.Value, Math.Clamp(value, 0, 65535));
        }
    }

    public int Target
    {
        get
        {
            return _target;
        }
        set
        {
            if (value <= 0 || !SetProperty(ref _target, value))
            {
                return;
            }

            _isTargetSpriteLoaded = false;
            OnPropertyChanged(nameof(TargetSprite));
            _owner.EvolutionsChanged();
        }
    }

    public Bitmap? TargetSprite
    {
        get
        {
            if (!_isTargetSpriteLoaded)
            {
                _targetSprite = _owner.Owner.SpriteOf(_target);
                _isTargetSpriteLoaded = true;
            }

            return _targetSprite;
        }
    }
}
