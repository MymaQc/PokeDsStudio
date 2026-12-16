using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.App.ViewModels;

/// <summary>Trainer editor: list, record (class, name, battle, items, AI) and team.</summary>
public partial class TrainerEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly List<TrainerEntryViewModel> _all;
    private bool _areNamesModified;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private TrainerEntryViewModel? _selected;

    public ObservableCollection<TrainerEntryViewModel> Entries { get; }
    public IReadOnlyList<string> ClassNames { get; }
    public IReadOnlyList<string> PokemonNames { get; }
    public IReadOnlyList<string> MoveNames { get; }
    public IReadOnlyList<string> ItemNames { get; }
    public IReadOnlyList<string> BattleTypes { get; }
    public PokemonSprites Sprites { get; }
    public TrainerSprites TrainerSprites { get; }
    internal Core.Text.TextBank Names { get; }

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

    public TrainerEditorViewModel(RomProject project, PokemonSprites sprites)
    {
        _project = project;
        Sprites = sprites;
        TrainerSprites = new TrainerSprites(project);
        ClassNames = project.TrainerClassNames().Select(CleanName).ToList();
        PokemonNames = project.PokemonNames.ToList();
        MoveNames = project.MoveNames.ToList();
        ItemNames = project.ItemNames.ToList();
        BattleTypes = Generation == 4
            ? ["Simple", "Double"]
            : ["Simple", "Double", "Triple", "Rotatif"];
        Names = project.TrainerNames();

        _all = project.LoadTrainers().Select(t => new TrainerEntryViewModel(this, t)).ToList();
        Entries = new ObservableCollection<TrainerEntryViewModel>(_all);
        Selected = Entries.Skip(1).FirstOrDefault() ?? Entries.FirstOrDefault();
    }

    /// <summary>Replaces the game's "PKMN" glyphs (2 special characters) with readable text.</summary>
    internal static string CleanName(string s)
    {
        return s.Replace("⒆⒇", "PKMN").Replace("₧₦", "PKMN");
    }

    internal string ClassName(int classId)
    {
        return ClassNames.ElementAtOrDefault(classId) ?? $"Classe {classId}";
    }

    internal string TrainerName(int index)
    {
        return index < Names.Count ? Names[index] : "";
    }

    internal void SetTrainerName(int index, string name)
    {
        if (index >= Names.Count || Names[index] == name)
        {
            return;
        }

        Names.Lines[index] = name;
        _areNamesModified = true;
    }

    public IReadOnlyList<TrainerAiLevel> AiLevels
    {
        get
        {
            return TrainerAi.Levels;
        }
    }

    /// <summary>Result of the last copy of an AI to other trainers.</summary>
    [ObservableProperty] private string _aiMessage = "";

    internal void CopyAi(TrainerEntryViewModel source, bool isClassOnly)
    {
        // Each trainer keeps its own double battle bit.
        uint flags = source.Data.AiFlags & ~TrainerAi.DoubleFlag;
        int count = _all.Count(e => e != source && TrainerAi.CanChange(e.Data) && (!isClassOnly || e.Data.Class == source.Data.Class)
            && e.ReplaceAi(flags | (e.Data.AiFlags & TrainerAi.DoubleFlag)));
        if (count > 0)
        {
            NotifyModified();
        }

        AiMessage = count == 0 ? "Tous ces Dresseurs ont déjà cette IA." : $"{count} autre(s) Dresseur(s) modifié(s).";
    }

    partial void OnFilterChanged(string value)
    {
        TrainerEntryViewModel? selected = Selected; // clearing the list clears the selection
        Entries.Clear();
        foreach (TrainerEntryViewModel e in _all.Where(e => e.Matches(value) && (!IsAlertFilterOn || e.HasAlert)
            && (!IsRematchFilterOn || e.IsRematch)))
        {
            Entries.Add(e);
        }

        if (selected is not null && Entries.Contains(selected))
        {
            Selected = selected;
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
        RefreshAlerts();
    }

    /// <summary>Writes the modified trainers (and names) into the project; the ROM is written on save.</summary>
    public void ApplyChanges()
    {
        var modified = _all.Where(e => e.IsModified).Select(e => e.Data).ToList();
        if (modified.Count > 0)
        {
            _project.SaveTrainers(modified);
        }

        if (_areNamesModified)
        {
            _project.MarkTrainerNamesDirty();
        }
    }
}

public partial class TrainerEntryViewModel : ObservableObject
{
    private readonly TrainerEditorViewModel _owner;
    private IReadOnlyList<TrainerAiFlagViewModel>? _aiFlags;
    private ObservableCollection<TrainerPokemonViewModel>? _team;
    private Bitmap? _sprite;
    private int _spriteClass = -1;

    public Trainer Data { get; }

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

    public TrainerEditorViewModel Owner
    {
        get
        {
            return _owner;
        }
    }

    public TrainerEntryViewModel(TrainerEditorViewModel owner, Trainer data)
    {
        _owner = owner;
        Data = data;
    }

    public bool Matches(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            return true;
        }

        string f = filter.Trim();
        return Display.Contains(f, StringComparison.CurrentCultureIgnoreCase) ||
            Index.ToString() == f.TrimStart('#');
    }

    internal void Changed(string? property = null)
    {
        IsModified = true;
        if (property is not null)
        {
            OnPropertyChanged(property);
        }

        RefreshSummary();
        _owner.NotifyModified();
    }

    // ---------------------------------------------------------------- Identity

    public string Name
    {
        get
        {
            return _owner.TrainerName(Index);
        }
        set
        {
            if (value == Name)
            {
                return;
            }

            _owner.SetTrainerName(Index, value ?? "");
            OnPropertyChanged();
            OnPropertyChanged(nameof(Display));
            _owner.NotifyModified();
        }
    }

    public string ClassName
    {
        get
        {
            return _owner.ClassName(Data.Class);
        }
    }

    public string Display
    {
        get
        {
            return string.IsNullOrWhiteSpace(Name) ? ClassName : $"{ClassName} {Name}";
        }
    }

    public int Class
    {
        get
        {
            return Data.Class;
        }
        set
        {
            if (value < 0 || value > 255 || value == Data.Class)
            {
                return;
            }

            Data.Class = (byte)value;
            Changed();
            OnPropertyChanged(nameof(ClassName));
            OnPropertyChanged(nameof(Display));
            OnPropertyChanged(nameof(Sprite));
            _owner.RefreshSprites();
        }
    }

    public Bitmap? Sprite
    {
        get
        {
            if (_spriteClass != Data.Class)
            {
                _sprite = Imaging.ToBitmap(_owner.TrainerSprites.GetFront(Data.Class));
                _spriteClass = Data.Class;
            }

            return _sprite;
        }
    }

    // ---------------------------------------------------------------- Battle

    public int BattleType
    {
        get
        {
            return Math.Min((int)Data.BattleType, _owner.BattleTypes.Count - 1);
        }
        set
        {
            if (value < 0 || value >= _owner.BattleTypes.Count || value == BattleType)
            {
                return;
            }

            Data.BattleType = (BattleType)value;
            Changed();
        }
    }

    private int GetItem(int i)
    {
        return Data.Items[i];
    }

    private void SetItem(int i, int value, string name)
    {
        if (value < 0 || value == Data.Items[i])
        {
            return;
        }

        Data.Items[i] = (ushort)value;
        Changed(name);
    }

    public int Item1
    {
        get
        {
            return GetItem(0);
        }
        set
        {
            SetItem(0, value, nameof(Item1));
        }
    }

    public int Item2
    {
        get
        {
            return GetItem(1);
        }
        set
        {
            SetItem(1, value, nameof(Item2));
        }
    }

    public int Item3
    {
        get
        {
            return GetItem(2);
        }
        set
        {
            SetItem(2, value, nameof(Item3));
        }
    }

    public int Item4
    {
        get
        {
            return GetItem(3);
        }
        set
        {
            SetItem(3, value, nameof(Item4));
        }
    }

    /// <summary>Overall skill of the AI; null = the trainer has a combination of its own.</summary>
    public TrainerAiLevel? AiLevel
    {
        get
        {
            return TrainerAi.LevelOf(Data.AiFlags);
        }
        set
        {
            if (value is not null)
            {
                SetAi((Data.AiFlags & ~TrainerAi.LevelMask) | value.Flags);
            }
        }
    }

    /// <summary>Behaviors of the AI, one by one.</summary>
    public IReadOnlyList<TrainerAiFlagViewModel> AiFlags
    {
        get
        {
            return _aiFlags ??= [.. TrainerAi.Flags(Data.Generation).Select(f => new TrainerAiFlagViewModel(this, f))];
        }
    }

    internal void SetAi(uint flags)
    {
        if (ReplaceAi(flags))
        {
            _owner.NotifyModified();
        }
    }

    /// <summary>Changes the AI without refreshing the list; returns false if it already was this one.</summary>
    internal bool ReplaceAi(uint flags)
    {
        if (flags == Data.AiFlags)
        {
            return false;
        }

        Data.AiFlags = flags;
        IsModified = true;
        OnPropertyChanged(nameof(AiLevel));
        foreach (TrainerAiFlagViewModel f in _aiFlags ?? [])
        {
            f.Refresh();
        }

        return true;
    }

    /// <summary>Gives the AI of this trainer to the trainers of the same class.</summary>
    [RelayCommand]
    private void CopyAiToClass()
    {
        Owner.CopyAi(this, isClassOnly: true);
    }

    /// <summary>Gives the AI of this trainer to all the trainers.</summary>
    [RelayCommand]
    private void CopyAiToAll()
    {
        Owner.CopyAi(this, isClassOnly: false);
    }

    public bool IsHealer
    {
        get
        {
            return Data.Healer != 0;
        }
        set
        {
            if (value == IsHealer)
            {
                return;
            }

            Data.Healer = (byte)(value ? 1 : 0);
            Changed(nameof(IsHealer));
        }
    }

    public int Money
    {
        get
        {
            return Data.Money;
        }
        set
        {
            value = Math.Clamp(value, 0, 255);
            if (value == Data.Money)
            {
                return;
            }

            Data.Money = (byte)value;
            Changed(nameof(Money));
        }
    }

    public int PrizeItem
    {
        get
        {
            return Data.PrizeItem;
        }
        set
        {
            if (value < 0 || value == Data.PrizeItem)
            {
                return;
            }

            Data.PrizeItem = (ushort)value;
            Changed(nameof(PrizeItem));
        }
    }

    // ---------------------------------------------------------------- Team

    public bool HasMoves
    {
        get
        {
            return Data.HasMoves;
        }
        set
        {
            if (value == Data.HasMoves)
            {
                return;
            }

            Data.HasMoves = value;
            Changed(nameof(HasMoves));
            foreach (TrainerPokemonViewModel p in Team)
            {
                p.RefreshFlags();
            }
        }
    }

    public bool HasItems
    {
        get
        {
            return Data.HasItems;
        }
        set
        {
            if (value == Data.HasItems)
            {
                return;
            }

            Data.HasItems = value;
            Changed(nameof(HasItems));
            foreach (TrainerPokemonViewModel p in Team)
            {
                p.RefreshFlags();
            }
        }
    }

    public ObservableCollection<TrainerPokemonViewModel> Team
    {
        get
        {
            return _team ??= new ObservableCollection<TrainerPokemonViewModel>(
                Data.Team.Select(p => new TrainerPokemonViewModel(this, p)));
        }
    }

    public bool CanAddPokemon
    {
        get
        {
            return Data.Team.Count < Trainer.MaxTeamSize;
        }
    }

    public string TeamHeader
    {
        get
        {
            return $"Équipe ({Data.Team.Count}/{Trainer.MaxTeamSize})";
        }
    }

    [RelayCommand]
    private void AddPokemon()
    {
        if (!CanAddPokemon)
        {
            return;
        }
        // The new Pokémon copies the last one of the team (or a no. 1 Pokémon at Lv. 5 if the team is empty).
        TrainerPokemon p = Data.Team.LastOrDefault()?.Clone() ?? new TrainerPokemon { Species = 1, Level = 5 };
        Data.Team.Add(p);
        Team.Add(new TrainerPokemonViewModel(this, p));
        TeamChanged();
    }

    internal void RemovePokemon(TrainerPokemonViewModel vm)
    {
        // The game expects at least one Pokémon per trainer.
        if (Data.Team.Count <= 1)
        {
            return;
        }

        Data.Team.Remove(vm.Data);
        Team.Remove(vm);
        TeamChanged();
    }

    private void TeamChanged()
    {
        Changed();
        OnPropertyChanged(nameof(CanAddPokemon));
        OnPropertyChanged(nameof(TeamHeader));
        foreach (TrainerPokemonViewModel p in Team)
        {
            p.RefreshFlags();
        }
    }

    public bool CanRemovePokemon
    {
        get
        {
            return Data.Team.Count > 1;
        }
    }
}

public partial class TrainerPokemonViewModel : ObservableObject
{
    private readonly TrainerEntryViewModel _trainer;
    private Bitmap? _sprite;
    private int _spriteSpecies = -1;

    public TrainerPokemon Data { get; }

    public TrainerEditorViewModel Editor
    {
        get
        {
            return _trainer.Owner;
        }
    }

    public TrainerPokemonViewModel(TrainerEntryViewModel trainer, TrainerPokemon data)
    {
        _trainer = trainer;
        Data = data;
    }

    public bool HasMoves
    {
        get
        {
            return _trainer.HasMoves;
        }
    }

    public bool HasItems
    {
        get
        {
            return _trainer.HasItems;
        }
    }

    public bool CanRemove
    {
        get
        {
            return _trainer.CanRemovePokemon;
        }
    }

    internal void RefreshFlags()
    {
        OnPropertyChanged(nameof(HasMoves));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(CanRemove));
    }

    private void Changed(string name)
    {
        OnPropertyChanged(name);
        _trainer.Changed();
    }

    public int Species
    {
        get
        {
            return Data.Species;
        }
        set
        {
            // Gen 4: the species fits in 10 bits.
            int max = Editor.Generation == 4 ? 1023 : 65535;
            if (value < 0 || value > max || value == Data.Species)
            {
                return;
            }

            Data.Species = value;
            Changed(nameof(Species));
            OnPropertyChanged(nameof(Sprite));
            OnPropertyChanged(nameof(SpeciesName));
        }
    }

    public string SpeciesName
    {
        get
        {
            return Editor.PokemonNames.ElementAtOrDefault(Data.Species) ?? $"#{Data.Species}";
        }
    }

    public Bitmap? Sprite
    {
        get
        {
            if (_spriteSpecies != Data.Species)
            {
                _sprite = Imaging.ToBitmap(Editor.Sprites.GetFront(Data.Species));
                _spriteSpecies = Data.Species;
            }

            return _sprite;
        }
    }

    public int Level
    {
        get
        {
            return Data.Level;
        }
        set
        {
            value = Math.Clamp(value, 1, 100);
            if (value == Data.Level)
            {
                return;
            }

            Data.Level = value;
            Changed(nameof(Level));
        }
    }

    public int Form
    {
        get
        {
            return Data.Form;
        }
        set
        {
            // Gen 4: the form fits in 6 bits.
            value = Math.Clamp(value, 0, Editor.Generation == 4 ? 63 : 65535);
            if (value == Data.Form)
            {
                return;
            }

            Data.Form = value;
            Changed(nameof(Form));
        }
    }

    public int HeldItem
    {
        get
        {
            return Data.HeldItem;
        }
        set
        {
            if (value < 0 || value == Data.HeldItem)
            {
                return;
            }

            Data.HeldItem = (ushort)value;
            Changed(nameof(HeldItem));
        }
    }

    private void SetMove(int i, int value, string name)
    {
        if (value < 0 || value == Data.Moves[i])
        {
            return;
        }

        Data.Moves[i] = (ushort)value;
        Changed(name);
    }

    public int Move1
    {
        get
        {
            return Data.Moves[0];
        }
        set
        {
            SetMove(0, value, nameof(Move1));
        }
    }

    public int Move2
    {
        get
        {
            return Data.Moves[1];
        }
        set
        {
            SetMove(1, value, nameof(Move2));
        }
    }

    public int Move3
    {
        get
        {
            return Data.Moves[2];
        }
        set
        {
            SetMove(2, value, nameof(Move3));
        }
    }

    public int Move4
    {
        get
        {
            return Data.Moves[3];
        }
        set
        {
            SetMove(3, value, nameof(Move4));
        }
    }

    /// <summary>"Difficulté" 0-255: sets the IVs (0 → 0, 255 → 31).</summary>
    public int Difficulty
    {
        get
        {
            return Data.Difficulty;
        }
        set
        {
            value = Math.Clamp(value, 0, 255);
            if (value == Data.Difficulty)
            {
                return;
            }

            Data.Difficulty = (byte)value;
            Changed(nameof(Difficulty));
            OnPropertyChanged(nameof(IvText));
        }
    }

    public string IvText
    {
        get
        {
            return $"IV : {Data.Ivs}";
        }
    }

    [RelayCommand]
    private void Remove()
    {
        _trainer.RemovePokemon(this);
    }
}

/// <summary>Behavior of a trainer's AI (check box).</summary>
public sealed class TrainerAiFlagViewModel(TrainerEntryViewModel owner, TrainerAiFlag flag) : ObservableObject
{
    public string Name { get; } = flag.Name;

    public string Description { get; } = flag.Description;

    public bool IsChecked
    {
        get
        {
            return (owner.Data.AiFlags & flag.Mask) != 0;
        }
        set
        {
            owner.SetAi(value ? owner.Data.AiFlags | flag.Mask : owner.Data.AiFlags & ~flag.Mask);
        }
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(IsChecked));
    }
}
