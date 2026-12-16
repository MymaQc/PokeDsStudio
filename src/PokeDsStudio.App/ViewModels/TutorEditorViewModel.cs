using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Tutors;

namespace PokeDsStudio.App.ViewModels;

/// <summary>
/// Move tutor editor (Platinum, HeartGold/SoulSilver, Black 2/White 2): moves, costs and compatibility.
/// In B2W2 the compatibility is stored in the personal records: apply this editor AFTER the Pokémon editor.
/// </summary>
public partial class TutorEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly TutorTable? _table;
    private readonly List<TutorPokemonViewModel> _allPokemon;
    private (int Move, int[] Costs)[] _originalMoves;
    private bool[][] _originalCompat;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private TutorPokemonViewModel? _selected;

    public IReadOnlyList<string> MoveNames { get; }
    public IReadOnlyList<TutorMoveViewModel> Moves { get; }
    public IReadOnlyList<TutorGroupViewModel> Groups { get; }
    public ObservableCollection<TutorPokemonViewModel> Pokemon { get; }
    public PokemonSprites? Sprites { get; }

    public bool IsAvailable
    {
        get
        {
            return _table is not null;
        }
    }

    public bool IsB2W2
    {
        get
        {
            return _table?.IsB2W2 == true;
        }
    }

    public string Status { get; }

    public TutorEditorViewModel(RomProject project, PokemonSprites? sprites = null)
    {
        _project = project;
        Sprites = sprites;
        MoveNames = project.MoveNames.ToList();
        _table = project.LoadTutors();

        if (_table is null)
        {
            Status = project.Game.Generation == 5
                ? "Noir et Blanc n'ont pas de Donneurs de capacités (seulement les capacités ultimes, non prises en charge)."
                : project.Game.Family == Core.Games.GameFamily.DiamondPearl
                    ? "Diamant et Perle n'ont pas de Donneurs de capacités."
                    : "Table des Donneurs de capacités introuvable dans cette ROM.";
            Moves = [];
            Groups = [];
            _allPokemon = [];
            Pokemon = [];
            _originalMoves = [];
            _originalCompat = [];
            return;
        }

        Status = $"{_table.Count} capacités · overlay {_table.Overlay}, offset 0x{_table.Offset:X}"
            + _table.Game.Family switch
            {
                Core.Games.GameFamily.Black2White2 => " · compatibilité dans les fiches personnelles",
                Core.Games.GameFamily.Platinum => " · prix en Tessons rouges, bleus, jaunes et verts",
                _ => $" · compatibilité dans {MoveTutorData.Gen4CompatibilityPath}",
            };
        Moves = _table.Moves.Select(m => new TutorMoveViewModel(this, _table, m)).ToList();
        Groups = Moves.GroupBy(m => m.Data.Group)
            .Select(g => new TutorGroupViewModel(_table.GroupName(g.Key), g.ToList()))
            .ToList();

        IReadOnlyList<string> names = project.PokemonNames;
        _allPokemon = Enumerable.Range(1, Math.Max(0, _table.Compatibility.Length - 1))
            .Where(i => _table.Compatibility[i].Length > 0)
            .Select(i => new TutorPokemonViewModel(this, _table, i,
                i < names.Count && !string.IsNullOrWhiteSpace(names[i]) ? names[i] : $"Forme (fiche {i})"))
            .ToList();
        Pokemon = new ObservableCollection<TutorPokemonViewModel>(_allPokemon);
        _originalMoves = Snapshot();
        _originalCompat = _table.Compatibility.Select(r => (bool[])r.Clone()).ToArray();
        Selected = Pokemon.FirstOrDefault();
    }

    private (int, int[])[] Snapshot()
    {
        return _table!.Moves.Select(m => (m.Move, (int[])m.Costs.Clone())).ToArray();
    }

    partial void OnFilterChanged(string value)
    {
        Pokemon.Clear();
        foreach (TutorPokemonViewModel p in _allPokemon.Where(p => p.Matches(value)))
        {
            Pokemon.Add(p);
        }
    }

    public int ModifiedCount
    {
        get
        {
            if (_table is null)
            {
                return 0;
            }

            int moves = _table.Moves.Where((m, i) => m.Move != _originalMoves[i].Move || !m.Costs.SequenceEqual(_originalMoves[i].Costs)).Count();
            int pokemon = _table.Compatibility.Where((r, i) => !r.AsSpan().SequenceEqual(_originalCompat[i])).Count();
            return moves + pokemon;
        }
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
    }

    /// <summary>Displayed name of a tutor move (follows the table's modifications).</summary>
    internal string MoveName(int move)
    {
        return MoveNames.ElementAtOrDefault(move) ?? $"Capacité {move}";
    }

    internal void MoveChanged()
    {
        foreach (TutorPokemonViewModel p in _allPokemon)
        {
            p.RefreshNames();
        }

        NotifyModified();
    }

    /// <summary>
    /// Writes the table (overlay) and the compatibility into the project; the ROM is written on save.
    /// B2W2: writes into the personal records, so call after the Pokémon editor.
    /// </summary>
    public void ApplyChanges()
    {
        if (_table is null || ModifiedCount == 0)
        {
            return;
        }

        _project.SaveTutors(_table);
        _originalMoves = Snapshot();
        _originalCompat = _table.Compatibility.Select(r => (bool[])r.Clone()).ToArray();
        NotifyModified();
    }
}

public sealed class TutorGroupViewModel(string name, IReadOnlyList<TutorMoveViewModel> moves)
{
    public string Name { get; } = name;
    public IReadOnlyList<TutorMoveViewModel> Moves { get; } = moves;
}

public partial class TutorMoveViewModel : ObservableObject
{
    private readonly TutorEditorViewModel _owner;
    private readonly TutorTable _table;

    public TutorMove Data { get; }

    public TutorEditorViewModel Owner
    {
        get
        {
            return _owner;
        }
    }

    public TutorMoveViewModel(TutorEditorViewModel owner, TutorTable table, TutorMove data)
    {
        _owner = owner;
        _table = table;
        Data = data;
        Costs = table.CostNames.Select((name, i) => new TutorCostViewModel(owner, data, i, name)).ToList();
    }

    /// <summary>One value per currency: four Shard colors in Platinum, a single cost elsewhere.</summary>
    public IReadOnlyList<TutorCostViewModel> Costs { get; }

    public int Move
    {
        get
        {
            return Data.Move;
        }
        set
        {
            if (value <= 0 || value >= _owner.MoveNames.Count || value == Data.Move)
            {
                return;
            }

            Data.Move = value;
            OnPropertyChanged();
            _owner.MoveChanged();
        }
    }
}

/// <summary>One cost of a move (1 byte in Gen 4).</summary>
public class TutorCostViewModel(TutorEditorViewModel owner, TutorMove data, int index, string name) : ObservableObject
{
    public string Name { get; } = name;

    public decimal? Value
    {
        get
        {
            return data.Costs[index];
        }
        set
        {
            int v = (int)Math.Clamp(value ?? 0, 0, 255);
            if (v == data.Costs[index])
            {
                return;
            }

            data.Costs[index] = v;
            OnPropertyChanged();
            owner.NotifyModified();
        }
    }
}

public partial class TutorPokemonViewModel : ObservableObject
{
    private readonly TutorEditorViewModel _owner;
    private readonly TutorTable _table;
    private Bitmap? _sprite;
    private bool _isSpriteLoaded;

    public int Index { get; }
    public string Name { get; }

    public string Number
    {
        get
        {
            return $"#{Index:D3}";
        }
    }

    public IReadOnlyList<TutorCompatViewModel> Moves { get; }

    public TutorPokemonViewModel(TutorEditorViewModel owner, TutorTable table, int index, string name)
    {
        _owner = owner;
        _table = table;
        Index = index;
        Name = name;
        Moves = table.Moves.Select(m => new TutorCompatViewModel(this, m)).ToList();
    }

    internal bool[] Row
    {
        get
        {
            return _table.Compatibility[Index];
        }
    }

    internal TutorEditorViewModel Owner
    {
        get
        {
            return _owner;
        }
    }

    public string CountText
    {
        get
        {
            return $"{Row.Count(b => b)} / {Row.Length}";
        }
    }

    public Bitmap? Sprite
    {
        get
        {
            if (!_isSpriteLoaded)
            {
                _isSpriteLoaded = true;
                // Indices beyond the species are forms: no reliable image.
                if (_owner.Sprites is { } s && Index <= (_owner.IsB2W2 ? 649 : 493))
                {
                    _sprite = Imaging.ToBitmap(s.GetFront(Index));
                }
            }

            return _sprite;
        }
    }

    public bool Matches(string filter)
    {
        return string.IsNullOrWhiteSpace(filter)
            || Name.Contains(filter.Trim(), StringComparison.CurrentCultureIgnoreCase)
            || Index.ToString() == filter.Trim();
    }

    internal void RefreshNames()
    {
        foreach (TutorCompatViewModel m in Moves)
        {
            m.RefreshName();
        }
    }

    internal void Changed()
    {
        OnPropertyChanged(nameof(CountText));
        _owner.NotifyModified();
    }

    [RelayCommand]
    private void CheckAll()
    {
        SetAll(true);
    }

    [RelayCommand]
    private void UncheckAll()
    {
        SetAll(false);
    }

    private void SetAll(bool value)
    {
        foreach (TutorCompatViewModel m in Moves)
        {
            m.IsChecked = value;
        }
    }
}

public partial class TutorCompatViewModel : ObservableObject
{
    private readonly TutorPokemonViewModel _pokemon;
    private readonly TutorMove _move;

    public TutorCompatViewModel(TutorPokemonViewModel pokemon, TutorMove move)
    {
        _pokemon = pokemon;
        _move = move;
    }

    public string MoveName
    {
        get
        {
            return _pokemon.Owner.MoveName(_move.Move);
        }
    }

    internal void RefreshName()
    {
        OnPropertyChanged(nameof(MoveName));
    }

    public bool IsChecked
    {
        get
        {
            return _pokemon.Row[_move.Index];
        }
        set
        {
            if (value == _pokemon.Row[_move.Index])
            {
                return;
            }

            _pokemon.Row[_move.Index] = value;
            OnPropertyChanged();
            _pokemon.Changed();
        }
    }
}
