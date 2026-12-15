using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Battle;

namespace PokeDsStudio.App.ViewModels;

/// <summary>
/// Type chart editor: 17 × 17 grid (row = type of the move, column = type of the Pokémon receiving it).
/// One click cycles a cell from ×1 to ×2, ×½, ×0, then back to ×1.
/// </summary>
public partial class TypeChartEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly TypeChart _chart;
    private bool _isModified;

    /// <summary>Grid cells, row by row, headers included (18 × 18).</summary>
    public IReadOnlyList<TypeCellViewModel> Cells { get; }

    public int Columns
    {
        get
        {
            return _chart.Types.Count + 1;
        }
    }

    public bool HasCapacityLimit
    {
        get
        {
            return _chart.Generation == 4;
        }
    }

    [ObservableProperty] private string _status = "";

    /// <param name="project">Open project.</param>
    /// <param name="chart">Chart already read (reading can happen off the UI thread; not this constructor, which
    /// creates brushes).</param>
    public TypeChartEditorViewModel(RomProject project, TypeChart? chart)
    {
        _project = project;
        _chart = chart ?? throw new NotSupportedException("Table des types introuvable dans cette ROM.");
        IReadOnlyList<string> names = project.TypeNames;
        string Name(int t)
        {
            return names.ElementAtOrDefault(t) ?? $"Type {t}";
        }

        int gen = project.Game.Generation;

        var cells = new List<TypeCellViewModel> { TypeCellViewModel.Header("Att. ↓  Déf. →", Brushes.Transparent, isSmall: true) };
        cells.AddRange(_chart.Types.Select(t => TypeCellViewModel.Header(Short(Name(t)), Imaging.TypeBrush(gen, t), tip: Name(t))));
        foreach (int atk in _chart.Types)
        {
            cells.Add(TypeCellViewModel.Header(Name(atk), Imaging.TypeBrush(gen, atk)));
            cells.AddRange(_chart.Types.Select(def => new TypeCellViewModel(this, atk, def, $"{Name(atk)} contre {Name(def)}")));
        }

        Cells = cells;
        UpdateStatus();
    }

    private static string Short(string name)
    {
        return name.Length <= 5 ? name : name[..4] + ".";
    }

    internal Effectiveness Get(int atk, int def)
    {
        return _chart.Get(atk, def);
    }

    /// <summary>Moves to the next effectiveness. Returns false if there is no room left (Gen 4).</summary>
    internal bool Cycle(int atk, int def)
    {
        Effectiveness current = _chart.Get(atk, def);
        Effectiveness next = current switch
        {
            Effectiveness.Normal => Effectiveness.Super,
            Effectiveness.Super => Effectiveness.NotVery,
            Effectiveness.NotVery => Effectiveness.Immune,
            _ => Effectiveness.Normal,
        };
        if (current == Effectiveness.Normal && _chart.UsedEntries >= _chart.Capacity)
        {
            Status = $"⚠ Table pleine ({_chart.Capacity} combinaisons au plus dans ce jeu) : remettez d'abord une autre case à ×1.";
            return false;
        }

        _chart.Set(atk, def, next);
        _isModified = true;
        UpdateStatus();
        return true;
    }

    private void UpdateStatus()
    {
        Status = HasCapacityLimit
            ? $"{_chart.UsedEntries} combinaisons différentes de ×1, sur {_chart.Capacity} possibles dans ce jeu."
            : $"{_chart.UsedEntries} combinaisons différentes de ×1.";
    }

    public void ApplyChanges()
    {
        if (!_isModified)
        {
            return;
        }

        _chart.Save(_project);
        _isModified = false;
    }
}

public partial class TypeCellViewModel : ObservableObject
{
    private readonly TypeChartEditorViewModel? _owner;
    private readonly int _atk;
    private readonly int _def;

    public bool IsHeader
    {
        get
        {
            return _owner is null;
        }
    }

    public bool IsCell
    {
        get
        {
            return _owner is not null;
        }
    }

    public string Tip { get; }
    public IBrush HeaderBrush { get; } = Brushes.Transparent;
    public string HeaderText { get; } = "";
    public double HeaderFontSize { get; } = 11;

    private TypeCellViewModel(string text, IBrush brush, string tip, bool isSmall)
    {
        HeaderText = text;
        HeaderBrush = brush;
        Tip = tip;
        HeaderFontSize = isSmall ? 9 : 11;
    }

    public static TypeCellViewModel Header(string text, IBrush brush, string? tip = null, bool isSmall = false)
    {
        return new(text, brush, tip ?? text, isSmall);
    }

    public TypeCellViewModel(TypeChartEditorViewModel owner, int atk, int def, string tip)
    {
        _owner = owner;
        _atk = atk;
        _def = def;
        Tip = tip;
    }

    private Effectiveness Value
    {
        get
        {
            return _owner?.Get(_atk, _def) ?? Effectiveness.Normal;
        }
    }

    public string Text
    {
        get
        {
            return IsHeader ? HeaderText : Value switch
            {
                Effectiveness.Super => "2",
                Effectiveness.NotVery => "½",
                Effectiveness.Immune => "0",
                _ => "",
            };
        }
    }

    public IBrush Background
    {
        get
        {
            return IsHeader ? HeaderBrush : Value switch
            {
                Effectiveness.Super => new SolidColorBrush(Color.Parse("#4CAF50")),
                Effectiveness.NotVery => new SolidColorBrush(Color.Parse("#E57373")),
                Effectiveness.Immune => new SolidColorBrush(Color.Parse("#424242")),
                _ => new SolidColorBrush(Color.Parse("#18808080")),
            };
        }
    }

    public IBrush Foreground
    {
        get
        {
            return IsHeader || Value is Effectiveness.Super or Effectiveness.Immune or Effectiveness.NotVery
                ? Brushes.White
                : Brushes.Gray;
        }
    }

    public string ToolTip
    {
        get
        {
            return IsHeader ? Tip : $"{Tip} : ×{TypeChart.Multiplier(Value):0.#} (clic pour changer)";
        }
    }

    public void Click()
    {
        if (_owner?.Cycle(_atk, _def) == true)
        {
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(Background));
            OnPropertyChanged(nameof(Foreground));
            OnPropertyChanged(nameof(ToolTip));
        }
    }
}
