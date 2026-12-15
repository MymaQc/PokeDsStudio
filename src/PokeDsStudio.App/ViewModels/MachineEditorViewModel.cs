using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Items;

namespace PokeDsStudio.App.ViewModels;

/// <summary>TM/HM table editor: each machine → move taught.</summary>
public partial class MachineEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly MachineTable? _table;

    public IReadOnlyList<string> MoveNames { get; }
    public IReadOnlyList<MachineEntryViewModel> Entries { get; }

    public bool IsAvailable
    {
        get
        {
            return _table is not null;
        }
    }

    public string Status
    {
        get
        {
            return _table is null
                ? "Table des CT/CS introuvable dans l'ARM9 de cette ROM."
                : $"{_table.Count} machines · table à l'offset 0x{_table.Arm9Offset:X} de l'ARM9";
        }
    }

    public MachineEditorViewModel(RomProject project)
    {
        _project = project;
        MoveNames = project.MoveNames.ToList();
        _table = project.LoadMachines();
        Entries = _table is null
            ? []
            : Enumerable.Range(0, _table.Count).Select(i => new MachineEntryViewModel(this, _table, i)).ToList();
    }

    public int ModifiedCount
    {
        get
        {
            return Entries.Count(e => e.IsModified);
        }
    }

    internal void NotifyModified()
    {
        OnPropertyChanged(nameof(ModifiedCount));
    }

    public void ApplyChanges()
    {
        if (_table is not null && ModifiedCount > 0)
        {
            _project.SaveMachines(_table);
        }
    }
}

public partial class MachineEntryViewModel : ObservableObject
{
    private readonly MachineEditorViewModel _owner;
    private readonly MachineTable _table;
    private readonly ushort _original;

    public int Index { get; }

    public string Label
    {
        get
        {
            return _table.Label(Index);
        }
    }

    public bool IsHm
    {
        get
        {
            return _table.IsHm(Index);
        }
    }

    public bool IsModified
    {
        get
        {
            return _table.Moves[Index] != _original;
        }
    }

    public MachineEntryViewModel(MachineEditorViewModel owner, MachineTable table, int index)
    {
        _owner = owner;
        _table = table;
        Index = index;
        _original = table.Moves[index];
    }

    /// <summary>Move taught (index in the name list; 0 not allowed).</summary>
    public int Move
    {
        get
        {
            return _table.Moves[Index];
        }
        set
        {
            if (value <= 0 || value >= _owner.MoveNames.Count || value == _table.Moves[Index])
            {
                return;
            }

            _table.Moves[Index] = (ushort)value;
            OnPropertyChanged();
            _owner.NotifyModified();
        }
    }
}
