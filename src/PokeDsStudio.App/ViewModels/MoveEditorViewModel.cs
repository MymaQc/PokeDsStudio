using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Items;
using PokeDsStudio.Core.Moves;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Move editor: filterable list and detail record.</summary>
public partial class MoveEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly List<MoveEntryViewModel> _all;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private MoveEntryViewModel? _selected;

    public ObservableCollection<MoveEntryViewModel> Entries { get; }
    public IReadOnlyList<string> TypeNames { get; }
    public IReadOnlyList<string> Categories { get; } = ["Physique", "Spéciale", "Statut"];

    public int Generation
    {
        get
        {
            return _project.Game.Generation;
        }
    }

    public bool IsGen5
    {
        get
        {
            return Generation == 5;
        }
    }

    public bool IsGen4
    {
        get
        {
            return Generation == 4;
        }
    }

    internal MoveTexts Texts { get; }

    public bool HasDescriptions
    {
        get
        {
            return Texts.HasDescriptions;
        }
    }

    public int MaxNameLength
    {
        get
        {
            return Texts.MaxNameLength;
        }
    }

    public MoveEditorViewModel(RomProject project)
    {
        _project = project;
        TypeNames = project.TypeNames.ToList();
        Texts = MoveTexts.Load(project);
        IReadOnlyList<string> names = project.MoveNames;
        // Entries beyond the names (Gen 4: 468-470) are internal moves with no name.
        _all = project.LoadMoves()
            .Where(m => m.Index > 0 && m.IsValid)
            .Select(m => new MoveEntryViewModel(this, m,
                m.Index < names.Count ? names[m.Index] : $"Capacité #{m.Index}", m.Index < names.Count))
            .ToList();
        Entries = new ObservableCollection<MoveEntryViewModel>(_all);
        Selected = Entries.FirstOrDefault();
    }

    partial void OnFilterChanged(string value)
    {
        Entries.Clear();
        foreach (MoveEntryViewModel e in _all.Where(e => e.Matches(value)))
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

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
    }

    internal string TypeName(int type)
    {
        return type >= 0 && type < TypeNames.Count ? TypeNames[type] : $"Type {type}";
    }

    public void ApplyChanges()
    {
        var modified = _all.Where(e => e.IsModified).Select(e => e.Data).ToList();
        if (modified.Count > 0)
        {
            _project.SaveMoves(modified);
        }
    }
}

/// <summary>Check box for a move flag.</summary>
public partial class MoveFlagViewModel : ObservableObject
{
    private readonly MoveEntryViewModel _owner;
    public string Name { get; }
    public uint Mask { get; }

    public MoveFlagViewModel(MoveEntryViewModel owner, string name, uint mask)
    {
        _owner = owner;
        Name = name;
        Mask = mask;
    }

    public bool IsChecked
    {
        get
        {
            return (_owner.Data.Flags & Mask) != 0;
        }
        set
        {
            if (value == IsChecked)
            {
                return;
            }

            _owner.SetFlags(value ? _owner.Data.Flags | Mask : _owner.Data.Flags & ~Mask);
            OnPropertyChanged();
        }
    }
}

public partial class MoveEntryViewModel : ObservableObject
{
    private readonly MoveEditorViewModel _owner;

    public MoveData Data { get; }
    private string _name;

    /// <summary>The move has a line in the name and description banks (it is not an internal move).</summary>
    public bool HasText { get; }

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

    public bool IsModified { get; private set; }
    public IReadOnlyList<MoveFlagViewModel> FlagItems { get; }

    public MoveEntryViewModel(MoveEditorViewModel owner, MoveData data, string name, bool hasText)
    {
        _owner = owner;
        Data = data;
        HasText = hasText;
        _name = string.IsNullOrWhiteSpace(name) ? $"#{data.Index}" : name;
        FlagItems = MoveFlags.For(data.Generation)
            .Select((n, i) => new MoveFlagViewModel(this, n, 1u << i)).ToList();
    }

    /// <summary>Name shown in the game (editable).</summary>
    public string Name
    {
        get
        {
            return _name;
        }
        set
        {
            value = value.Trim();
            if (!HasText || value.Length == 0 || value == _name)
            {
                return;
            }

            _name = value;
            _owner.Texts.SetName(Index, value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(NameWarning));
        }
    }

    public string NameWarning
    {
        get
        {
            return Name.Length > _owner.MaxNameLength
                ? $"⚠ {Name.Length} caractères : le plus long nom d'origine en compte {_owner.MaxNameLength}, il risque d'être coupé à l'écran."
                : "";
        }
    }

    /// <summary>Game description, with real line breaks ("\n" in the game texts).</summary>
    public string Description
    {
        get
        {
            return HasText ? s_escapedNewLine.Replace(_owner.Texts.Description(Index), "\n") : "";
        }
        set
        {
            if (!HasText || value == Description)
            {
                return;
            }

            _owner.Texts.SetDescription(Index, value.Replace("\r\n", "\n").Replace("\r", "").Replace("\n", @"\n"));
            OnPropertyChanged();
        }
    }

    /// <summary>A "\n" not preceded by a backslash ("\\n" is a literal "\" followed by an n).</summary>
    private static readonly System.Text.RegularExpressions.Regex s_escapedNewLine = new(@"(?<!\\)\\n");

    public bool Matches(string filter)
    {
        return string.IsNullOrWhiteSpace(filter) ||
            Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ||
            Index.ToString() == filter.Trim().TrimStart('#');
    }

    private void Changed(string? property = null)
    {
        IsModified = true;
        OnPropertyChanged(property);
        OnPropertyChanged(nameof(TypeBrush));
        OnPropertyChanged(nameof(TypeName));
        OnPropertyChanged(nameof(CategoryName));
        OnPropertyChanged(nameof(Summary));
        _owner.NotifyModified();
    }

    internal void SetFlags(uint flags)
    {
        Data.Flags = flags;
        Changed(nameof(FlagsHex));
    }

    private static byte B(int v)
    {
        return (byte)Math.Clamp(v, 0, 255);
    }

    public IBrush TypeBrush
    {
        get
        {
            return Imaging.TypeBrush(Data.Generation, Data.Type);
        }
    }

    public string TypeName
    {
        get
        {
            return _owner.TypeName(Data.Type);
        }
    }

    public string CategoryName
    {
        get
        {
            return Data.Category switch
            {
                MoveCategory.Physical => "Physique",
                MoveCategory.Special => "Spéciale",
                _ => "Statut",
            };
        }
    }

    public string Summary
    {
        get
        {
            return Data.Category == MoveCategory.Status
                ? $"{CategoryName} · {Data.PP} PP"
                : $"{CategoryName} · Puissance {Data.Power} · {Data.PP} PP";
        }
    }

    public string FlagsHex
    {
        get
        {
            return $"0x{Data.Flags:X}";
        }
    }

    public int Type
    {
        get
        {
            return Data.Type;
        }
        set
        {
            if (value >= 0 && value != Data.Type)
            {
                Data.Type = (byte)value;
                Changed();
            }
        }
    }

    public int Category
    {
        get
        {
            return (int)Data.Category;
        }
        set
        {
            if (value >= 0 && value <= 2 && value != (int)Data.Category)
            {
                Data.Category = (MoveCategory)value;
                Changed();
            }
        }
    }

    public int Power
    {
        get
        {
            return Data.Power;
        }
        set
        {
            if (B(value) != Data.Power)
            {
                Data.Power = B(value);
                Changed();
            }
        }
    }

    /// <summary>Accuracy in % (0 = never misses).</summary>
    public int Accuracy
    {
        get
        {
            return Data.Accuracy;
        }
        set
        {
            if (B(value) != Data.Accuracy)
            {
                Data.Accuracy = B(value);
                Changed();
            }
        }
    }

    public int PP
    {
        get
        {
            return Data.PP;
        }
        set
        {
            if (B(value) != Data.PP)
            {
                Data.PP = B(value);
                Changed();
            }
        }
    }

    public int Priority
    {
        get
        {
            return Data.Priority;
        }
        set
        {
            sbyte v = (sbyte)Math.Clamp(value, -7, 7);
            if (v != Data.Priority)
            {
                Data.Priority = v;
                Changed();
            }
        }
    }

    public int EffectChance
    {
        get
        {
            return Data.EffectChance;
        }
        set
        {
            if (B(value) != Data.EffectChance)
            {
                Data.EffectChance = B(value);
                Changed();
            }
        }
    }

    public int Effect
    {
        get
        {
            return Data.Effect;
        }
        set
        {
            ushort v = (ushort)Math.Clamp(value, 0, 65535);
            if (v != Data.Effect)
            {
                Data.Effect = v;
                Changed();
            }
        }
    }

    public int Target
    {
        get
        {
            return Data.Target;
        }
        set
        {
            ushort v = (ushort)Math.Clamp(value, 0, 65535);
            if (v != Data.Target)
            {
                Data.Target = v;
                Changed();
            }
        }
    }

    // Gen 5 only
    public int CritStage
    {
        get
        {
            return Data.CritStage;
        }
        set
        {
            if (B(value) != Data.CritStage)
            {
                Data.CritStage = B(value);
                Changed();
            }
        }
    }

    public int FlinchChance
    {
        get
        {
            return Data.FlinchChance;
        }
        set
        {
            if (B(value) != Data.FlinchChance)
            {
                Data.FlinchChance = B(value);
                Changed();
            }
        }
    }

    public int MinHits
    {
        get
        {
            return Data.MinHits;
        }
        set
        {
            byte v = (byte)Math.Clamp(value, 0, 15);
            if (v != Data.MinHits)
            {
                Data.MinHits = v;
                Changed();
            }
        }
    }

    public int MaxHits
    {
        get
        {
            return Data.MaxHits;
        }
        set
        {
            byte v = (byte)Math.Clamp(value, 0, 15);
            if (v != Data.MaxHits)
            {
                Data.MaxHits = v;
                Changed();
            }
        }
    }

    public int Recoil
    {
        get
        {
            return Data.Recoil;
        }
        set
        {
            sbyte v = (sbyte)Math.Clamp(value, -128, 127);
            if (v != Data.Recoil)
            {
                Data.Recoil = v;
                Changed();
            }
        }
    }

    public int Heal
    {
        get
        {
            return Data.Heal;
        }
        set
        {
            if (B(value) != Data.Heal)
            {
                Data.Heal = B(value);
                Changed();
            }
        }
    }

    public int InflictedStatus
    {
        get
        {
            return Data.InflictedStatus;
        }
        set
        {
            ushort v = (ushort)Math.Clamp(value, 0, 65535);
            if (v != Data.InflictedStatus)
            {
                Data.InflictedStatus = v;
                Changed();
            }
        }
    }

    // Gen 4 only
    public int ContestType
    {
        get
        {
            return Data.ContestType;
        }
        set
        {
            if (B(value) != Data.ContestType)
            {
                Data.ContestType = B(value);
                Changed();
            }
        }
    }

    public int ContestEffect
    {
        get
        {
            return Data.ContestEffect;
        }
        set
        {
            if (B(value) != Data.ContestEffect)
            {
                Data.ContestEffect = B(value);
                Changed();
            }
        }
    }
}
