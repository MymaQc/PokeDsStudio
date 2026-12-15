using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Pokemon;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.App.ViewModels;

public partial class PokemonEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly List<PokemonEntryViewModel> _all;

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private PokemonEntryViewModel? _selected;
    [ObservableProperty] private bool _showShiny;
    [ObservableProperty] private bool _isSpriteBack;
    [ObservableProperty] private bool _shouldRecalculateShiny = true;
    [ObservableProperty] private string _spriteStatus = "";

    public ObservableCollection<PokemonEntryViewModel> Entries { get; }
    public IReadOnlyList<string> TypeNames { get; }
    public IReadOnlyList<string> AbilityNames { get; }
    public IReadOnlyList<string> ItemNames { get; }
    public IReadOnlyList<string> GrowthRates { get; } =
        ["Moyenne", "Erratique", "Fluctuante", "Parabolique", "Rapide", "Lente"];
    public PokemonSprites Sprites { get; }
    public PokemonIcons Icons { get; }
    public PokemonSpriteEditor SpriteEditor { get; }

    public int Generation
    {
        get
        {
            return _project.Game.Generation;
        }
    }

    public bool HasHiddenAbility
    {
        get
        {
            return Generation == 5;
        }
    }

    public bool HasSprites
    {
        get
        {
            return Sprites.IsSupported;
        }
    }

    public bool CanEditSprites
    {
        get
        {
            return SpriteEditor.IsSupported;
        }
    }

    /// <summary>True if the sprites are animated in battle (Gen 5).</summary>
    public bool HasAnimations
    {
        get
        {
            return SpriteEditor.IsSupported && SpriteEditor.HasAnimatedSheet;
        }
    }

    [ObservableProperty] private bool _isSpriteAnimated = true;
    [ObservableProperty] private bool _keepAnimation;

    /// <summary>Pokédex (height, weight, category, description); null if not found in this ROM.</summary>
    internal Pokedex? Pokedex { get; }

    public bool HasPokedex
    {
        get
        {
            return Pokedex is not null;
        }
    }

    private bool _isPokedexModified;

    internal void PokedexModified()
    {
        _isPokedexModified = true;
    }

    public PokemonEditorViewModel(RomProject project)
    {
        _project = project;
        Sprites = new PokemonSprites(project);
        Icons = new PokemonIcons(project);
        SpriteEditor = new PokemonSpriteEditor(project, Sprites);
        TypeNames = project.TypeNames.ToList();
        AbilityNames = project.AbilityNames.ToList();
        ItemNames = project.ItemNames.ToList();
        try
        {
            Pokedex = Pokedex.Load(project);
        }
        catch (Exception)
        {
            Pokedex = null;
        }

        IReadOnlyList<string> names = project.PokemonNames;
        _all = project.LoadPersonal()
            .Where(p => p.Index > 0)
            .Select(p => new PokemonEntryViewModel(this, p,
                p.Index < names.Count ? names[p.Index] : $"Forme #{p.Index}"))
            .ToList();
        Entries = new ObservableCollection<PokemonEntryViewModel>(_all);
        Selected = Entries.FirstOrDefault();
    }

    partial void OnFilterChanged(string value)
    {
        Entries.Clear();
        foreach (PokemonEntryViewModel e in _all.Where(e => e.Matches(value)))
        {
            Entries.Add(e);
        }
    }

    partial void OnShowShinyChanged(bool value)
    {
        foreach (PokemonEntryViewModel e in _all)
        {
            e.RefreshSprite();
        }
    }

    /// <summary>Exports the displayed sprite (front or back depending on <see cref="IsSpriteBack"/>) as an indexed
    /// PNG.</summary>
    public void ExportSprite(string path)
    {
        if (Selected is not { } e)
        {
            return;
        }

        try
        {
            File.WriteAllBytes(path, SpriteEditor.ExportPng(e.Index, IsSpriteBack, ShowShiny));
            SpriteStatus = $"Exporté : {Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            SpriteStatus = $"Export impossible : {ex.Message}";
        }
    }

    /// <summary>Replaces the selected Pokémon's sprite (and normal palette) with a PNG.</summary>
    public void ImportSprite(string path)
    {
        if (Selected is not { } e)
        {
            return;
        }

        try
        {
            SpriteImportResult result = SpriteEditor.ImportPng(e.Index, IsSpriteBack, File.ReadAllBytes(path),
                ShouldRecalculateShiny ? ShinyPaletteMode.Recalculate : ShinyPaletteMode.Keep, keepAnimation: KeepAnimation);
            SpriteStatus = result.Message;
            e.RefreshSprite();
        }
        catch (Exception ex)
        {
            SpriteStatus = $"Import impossible : {ex.Message}";
        }
    }

    /// <summary>Exports the sheet of the animated parts (Gen 5).</summary>
    public void ExportAnimatedSheet(string path)
    {
        if (Selected is not { } e)
        {
            return;
        }

        try
        {
            File.WriteAllBytes(path, SpriteEditor.ExportAnimatedSheet(e.Index, IsSpriteBack, ShowShiny));
            SpriteStatus = $"Planche animée exportée : {Path.GetFileName(path)}. Redessinez chaque morceau à sa place, puis importez l'image.";
        }
        catch (Exception ex)
        {
            SpriteStatus = $"Export impossible : {ex.Message}";
        }
    }

    partial void OnIsSpriteBackChanged(bool value)
    {
        Selected?.RefreshSprite();
    }

    partial void OnIsSpriteAnimatedChanged(bool value)
    {
        Selected?.RefreshSprite();
    }

    partial void OnSelectedChanged(PokemonEntryViewModel? value)
    {
        SpriteStatus = "";
        if (ShowCompare && value is not null)
        {
            PlaceInComparison(value);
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

    public void ApplyChanges()
    {
        var modified = _all.Where(e => e.IsModified).Select(e => e.Data).ToList();
        if (modified.Count > 0)
        {
            _project.SavePersonal(modified);
        }
        // After the records: in Gen 5, height and weight are also there (same values, updated below).
        if (_isPokedexModified && Pokedex is not null)
        {
            Pokedex.Save(_project);
            _isPokedexModified = false;
        }
    }
}

public partial class PokemonEntryViewModel : ObservableObject
{
    private readonly PokemonEditorViewModel _owner;
    private Bitmap? _sprite;
    private bool _isSpriteLoaded;
    private Bitmap? _icon;
    private bool _isIconLoaded;

    public PokemonPersonal Data { get; }
    public string Name { get; }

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

    public PokemonEntryViewModel(PokemonEditorViewModel owner, PokemonPersonal data, string name)
    {
        _owner = owner;
        Data = data;
        Name = string.IsNullOrWhiteSpace(name) ? $"#{data.Index}" : name;
    }

    public bool Matches(string filter)
    {
        return string.IsNullOrWhiteSpace(filter) ||
            Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ||
            Index.ToString() == filter.Trim().TrimStart('#');
    }

    // ------------------------------------------------------------------ Pokédex

    private PokedexEntry? Dex
    {
        get
        {
            return _owner.Pokedex is { } d && Index < d.Entries.Count && Index <= d.SpeciesCount ? d.Entries[Index] : null;
        }
    }

    public bool HasDex
    {
        get
        {
            return Dex is not null;
        }
    }

    private void DexChanged(string property)
    {
        _owner.PokedexModified();
        OnPropertyChanged(property);
        OnPropertyChanged(nameof(DexSummary));
    }

    /// <summary>Height in meters (to the nearest decimeter).</summary>
    public decimal DexHeight
    {
        get
        {
            return (Dex?.Height ?? 0) / 10m;
        }
        set
        {
            if (Dex is not { } d)
            {
                return;
            }

            int v = (int)Math.Clamp(Math.Round(value * 10), 1, 65535);
            if (v == d.Height)
            {
                return;
            }

            d.Height = v;
            if (Data.Generation == 5)
            {
                Data.Height = (ushort)v;
                Changed();
            } // the Gen 5 record also contains the height

            DexChanged(nameof(DexHeight));
        }
    }

    /// <summary>Weight in kilograms (to the nearest 100 g).</summary>
    public decimal DexWeight
    {
        get
        {
            return (Dex?.Weight ?? 0) / 10m;
        }
        set
        {
            if (Dex is not { } d)
            {
                return;
            }

            int v = (int)Math.Clamp(Math.Round(value * 10), 1, 65535);
            if (v == d.Weight)
            {
                return;
            }

            d.Weight = v;
            if (Data.Generation == 5)
            {
                Data.Weight = (ushort)v;
                Changed();
            }

            DexChanged(nameof(DexWeight));
        }
    }

    public string DexCategory
    {
        get
        {
            return Dex?.Category ?? "";
        }
        set
        {
            if (Dex is not { } d || value == d.Category)
            {
                return;
            }

            d.Category = value;
            DexChanged(nameof(DexCategory));
        }
    }

    /// <summary>Description, with real line breaks ("\n" in the game texts).</summary>
    public string DexDescription
    {
        get
        {
            return Dex is { } d ? s_escapedNewLine.Replace(d.Description, "\n") : "";
        }
        set
        {
            if (Dex is not { } d)
            {
                return;
            }

            string v = value.Replace("\r\n", "\n").Replace("\r", "").Replace("\n", @"\n");
            if (v == d.Description)
            {
                return;
            }

            d.Description = v;
            DexChanged(nameof(DexDescription));
        }
    }

    public string DexSummary
    {
        get
        {
            return Dex is { } d ? $"{d.HeightText} · {d.WeightText}" : "";
        }
    }

    private static readonly System.Text.RegularExpressions.Regex s_escapedNewLine = new(@"(?<!\\)\\n");

    public Bitmap? Sprite
    {
        get
        {
            if (!_isSpriteLoaded)
            {
                _sprite = Imaging.ToBitmap(_owner.Sprites.GetFront(Index, _owner.ShowShiny));
                _isSpriteLoaded = true;
            }

            return _sprite;
        }
    }

    /// <summary>Sprite shown in the record: front or back depending on the editor's choice.</summary>
    public Bitmap? DetailSprite
    {
        get
        {
            return _owner.IsSpriteBack
                ? Imaging.ToBitmap(_owner.Sprites.GetBack(Index, _owner.ShowShiny))
                : Sprite;
        }
    }

    /// <summary>Animated battle sprite (Gen 5), or null: the still image is then shown.</summary>
    public AnimatedSprite? Animation
    {
        get
        {
            return _owner.IsSpriteAnimated ? _owner.SpriteEditor.GetAnimation(Index, _owner.IsSpriteBack, _owner.ShowShiny) : null;
        }
    }

    public bool HasAnimation
    {
        get
        {
            return Animation is not null;
        }
    }

    /// <summary>32x32 menu icon (or the reduced sprite if the game has none).</summary>
    public Bitmap? Icon
    {
        get
        {
            if (!_isIconLoaded)
            {
                _icon = _owner.Icons.IsSupported ? Imaging.ToBitmap(_owner.Icons.GetIcon(Index)) : null;
                _icon ??= Sprite;
                _isIconLoaded = true;
            }

            return _icon;
        }
    }

    public void RefreshSprite()
    {
        _isSpriteLoaded = false;
        OnPropertyChanged(nameof(Sprite));
        OnPropertyChanged(nameof(DetailSprite));
        OnPropertyChanged(nameof(Animation));
        OnPropertyChanged(nameof(HasAnimation));
    }

    private void Changed(string? property = null)
    {
        IsModified = true;
        OnPropertyChanged(property);
        OnPropertyChanged(nameof(Total));
        OnPropertyChanged(nameof(Type1Brush));
        OnPropertyChanged(nameof(Type2Brush));
        OnPropertyChanged(nameof(Type1Name));
        OnPropertyChanged(nameof(Type2Name));
        OnPropertyChanged(nameof(IsDualType));
        _owner.NotifyModified();
    }

    private int GetStat(StatIndex s)
    {
        return Data.BaseStats[(int)s];
    }

    private void SetStat(StatIndex s, int v, string name)
    {
        v = Math.Clamp(v, 1, 255);
        if (Data.BaseStats[(int)s] == v)
        {
            return;
        }

        Data.BaseStats[(int)s] = (byte)v;
        Changed(name);
    }

    public int Hp
    {
        get
        {
            return GetStat(StatIndex.Hp);
        }
        set
        {
            SetStat(StatIndex.Hp, value, nameof(Hp));
        }
    }

    public int Attack
    {
        get
        {
            return GetStat(StatIndex.Attack);
        }
        set
        {
            SetStat(StatIndex.Attack, value, nameof(Attack));
        }
    }

    public int Defense
    {
        get
        {
            return GetStat(StatIndex.Defense);
        }
        set
        {
            SetStat(StatIndex.Defense, value, nameof(Defense));
        }
    }

    public int SpAttack
    {
        get
        {
            return GetStat(StatIndex.SpAttack);
        }
        set
        {
            SetStat(StatIndex.SpAttack, value, nameof(SpAttack));
        }
    }

    public int SpDefense
    {
        get
        {
            return GetStat(StatIndex.SpDefense);
        }
        set
        {
            SetStat(StatIndex.SpDefense, value, nameof(SpDefense));
        }
    }

    public int Speed
    {
        get
        {
            return GetStat(StatIndex.Speed);
        }
        set
        {
            SetStat(StatIndex.Speed, value, nameof(Speed));
        }
    }

    public int Total
    {
        get
        {
            return Data.BaseStatTotal;
        }
    }

    public int Type1
    {
        get
        {
            return Data.Type1;
        }
        set
        {
            if (value >= 0 && value != Data.Type1)
            {
                Data.Type1 = (byte)value;
                Changed();
            }
        }
    }

    public int Type2
    {
        get
        {
            return Data.Type2;
        }
        set
        {
            if (value >= 0 && value != Data.Type2)
            {
                Data.Type2 = (byte)value;
                Changed();
            }
        }
    }

    public string Type1Name
    {
        get
        {
            return _owner.TypeNames.ElementAtOrDefault(Data.Type1) ?? "?";
        }
    }

    public string Type2Name
    {
        get
        {
            return _owner.TypeNames.ElementAtOrDefault(Data.Type2) ?? "?";
        }
    }

    public bool IsDualType
    {
        get
        {
            return Data.Type1 != Data.Type2;
        }
    }

    public IBrush Type1Brush
    {
        get
        {
            return Imaging.TypeBrush(_owner.Generation, Data.Type1);
        }
    }

    public IBrush Type2Brush
    {
        get
        {
            return Imaging.TypeBrush(_owner.Generation, Data.Type2);
        }
    }

    public int Ability1
    {
        get
        {
            return Data.Abilities[0];
        }
        set
        {
            if (value >= 0 && value != Data.Abilities[0])
            {
                Data.Abilities[0] = (byte)value;
                Changed();
            }
        }
    }

    public int Ability2
    {
        get
        {
            return Data.Abilities[1];
        }
        set
        {
            if (value >= 0 && value != Data.Abilities[1])
            {
                Data.Abilities[1] = (byte)value;
                Changed();
            }
        }
    }

    public int HiddenAbility
    {
        get
        {
            return Data.Abilities[2];
        }
        set
        {
            if (value >= 0 && value != Data.Abilities[2])
            {
                Data.Abilities[2] = (byte)value;
                Changed();
            }
        }
    }

    public int HeldItem1
    {
        get
        {
            return Data.HeldItems[0];
        }
        set
        {
            if (value >= 0 && value != Data.HeldItems[0])
            {
                Data.HeldItems[0] = (ushort)value;
                Changed();
            }
        }
    }

    public int HeldItem2
    {
        get
        {
            return Data.HeldItems[1];
        }
        set
        {
            if (value >= 0 && value != Data.HeldItems[1])
            {
                Data.HeldItems[1] = (ushort)value;
                Changed();
            }
        }
    }

    public int CatchRate
    {
        get
        {
            return Data.CatchRate;
        }
        set
        {
            value = Math.Clamp(value, 0, 255);
            if (value != Data.CatchRate)
            {
                Data.CatchRate = (byte)value;
                Changed();
            }
        }
    }

    public int BaseExp
    {
        get
        {
            return Data.BaseExp;
        }
        set
        {
            value = Math.Clamp(value, 0, _owner.Generation == 4 ? 255 : 65535);
            if (value != Data.BaseExp)
            {
                Data.BaseExp = (ushort)value;
                Changed();
            }
        }
    }

    public int GrowthRate
    {
        get
        {
            return Data.GrowthRate;
        }
        set
        {
            if (value >= 0 && value != Data.GrowthRate)
            {
                Data.GrowthRate = (byte)value;
                Changed();
            }
        }
    }

    public int GenderRatio
    {
        get
        {
            return Data.GenderRatio;
        }
        set
        {
            value = Math.Clamp(value, 0, 255);
            if (value != Data.GenderRatio)
            {
                Data.GenderRatio = (byte)value;
                Changed();
                OnPropertyChanged(nameof(GenderText));
            }
        }
    }

    public int BaseFriendship
    {
        get
        {
            return Data.BaseFriendship;
        }
        set
        {
            value = Math.Clamp(value, 0, 255);
            if (value != Data.BaseFriendship)
            {
                Data.BaseFriendship = (byte)value;
                Changed();
            }
        }
    }

    public int EggCycles
    {
        get
        {
            return Data.EggCycles;
        }
        set
        {
            value = Math.Clamp(value, 0, 255);
            if (value != Data.EggCycles)
            {
                Data.EggCycles = (byte)value;
                Changed();
            }
        }
    }

    public string GenderText
    {
        get
        {
            return Data.GenderRatio switch
            {
                255 => "Asexué",
                254 => "100 % femelle",
                0 => "100 % mâle",
                var r => $"{(254 - r) * 100 / 254} % mâle",
            };
        }
    }
}
