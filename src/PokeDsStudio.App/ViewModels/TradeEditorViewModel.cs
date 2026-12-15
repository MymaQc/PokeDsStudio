using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using PokeDsStudio.Core;
using PokeDsStudio.Core.Graphics;
using PokeDsStudio.Core.Trades;

namespace PokeDsStudio.App.ViewModels;

/// <summary>In-game trade editor: Pokémon given, Pokémon requested, nickname, original trainer, IVs, item…</summary>
public partial class TradeEditorViewModel : ObservableObject
{
    private readonly RomProject _project;
    private readonly List<InGameTrade> _trades;

    [ObservableProperty] private TradeEntryViewModel? _selected;

    public ObservableCollection<TradeEntryViewModel> Entries { get; }
    public IReadOnlyList<string> PokemonNames { get; }
    public IReadOnlyList<string> ItemNames { get; }
    public PokemonSprites Sprites { get; }
    public bool IsAvailable { get; }

    public bool IsGen4
    {
        get
        {
            return _project.Game.Generation == 4;
        }
    }

    public bool IsGen5
    {
        get
        {
            return _project.Game.Generation == 5;
        }
    }

    public string Status { get; }

    /// <summary>Natures (Gen 5: "Aléatoire" last, value 0xFF).</summary>
    public IReadOnlyList<string> Natures { get; }
    public IReadOnlyList<string> Genders { get; } = ["Mâle", "Femelle", "Asexué", "Aléatoire"];
    public IReadOnlyList<string> RequestedGenders { get; } = ["Mâle", "Femelle", "Indifférent"];
    public IReadOnlyList<string> AbilitySlots { get; } = ["Talent 1", "Talent 2", "Talent caché"];
    public IReadOnlyList<string> OtGenders { get; } = ["Garçon", "Fille"];

    public TradeEditorViewModel(RomProject project, PokemonSprites sprites)
    {
        _project = project;
        Sprites = sprites;
        PokemonNames = project.PokemonNames.ToList();
        ItemNames = project.ItemNames.ToList();
        Natures = IsGen5 ? [.. InGameTrade.NatureNames, "Aléatoire"] : InGameTrade.NatureNames;

        IsAvailable = project.HasTrades();
        _trades = IsAvailable ? project.LoadTrades() : [];
        Entries = new ObservableCollection<TradeEntryViewModel>(_trades.Select(t => new TradeEntryViewModel(this, t)));
        Status = IsAvailable
            ? $"{_trades.Count} échange(s) · {TradeData.TradePath(project.Game)}"
            + (_trades.Any(t => t.Nickname is null) ? " · surnoms introuvables (non modifiables)" : "")
            : "Aucun échange en jeu reconnu dans cette ROM.";
        Selected = Entries.FirstOrDefault();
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

    internal string SpeciesName(int species)
    {
        return PokemonNames.ElementAtOrDefault(species) ?? $"#{species}";
    }

    /// <summary>Writes the trades (file + texts) into the project; the ROM is written on save.</summary>
    public void ApplyChanges()
    {
        if (IsAvailable && ModifiedCount > 0)
        {
            _project.SaveTrades(_trades);
            foreach (TradeEntryViewModel e in Entries)
            {
                e.MarkSaved();
            }

            NotifyModified();
        }
    }
}

public partial class TradeEntryViewModel : ObservableObject
{
    private byte[] _original;
    private string? _originalNick;
    private string? _originalOt;
    private Bitmap? _givenSprite;
    private Bitmap? _requestedSprite;
    private int _givenSpriteSpecies = -1;
    private int _requestedSpriteSpecies = -1;

    public TradeEditorViewModel Owner { get; }
    public InGameTrade Data { get; }

    public TradeEntryViewModel(TradeEditorViewModel owner, InGameTrade data)
    {
        Owner = owner;
        Data = data;
        _original = data.Write();
        _originalNick = data.Nickname;
        _originalOt = data.OtName;
        Ivs = Enumerable.Range(0, 6).Select(i => new TradeIvViewModel(this, i)).ToList();
    }

    public bool IsModified
    {
        get
        {
            return !_original.AsSpan().SequenceEqual(Data.Write())
                || _originalNick != Data.Nickname || _originalOt != Data.OtName;
        }
    }

    internal void MarkSaved()
    {
        _original = Data.Write();
        _originalNick = Data.Nickname;
        _originalOt = Data.OtName;
    }

    private void Changed(params string[] names)
    {
        foreach (string n in names)
        {
            OnPropertyChanged(n);
        }

        OnPropertyChanged(nameof(Display));
        OnPropertyChanged(nameof(Summary));
        Owner.NotifyModified();
    }

    public string Number
    {
        get
        {
            return $"#{Data.Index}";
        }
    }

    public string Display
    {
        get
        {
            return string.IsNullOrEmpty(Data.Nickname)
                ? Owner.SpeciesName(Data.GivenSpecies)
                : $"{Owner.SpeciesName(Data.GivenSpecies)} « {Data.Nickname} »";
        }
    }

    public string Summary
    {
        get
        {
            return $"contre {Owner.SpeciesName(Data.RequestedSpecies)}"
                + (Owner.IsGen5 ? $" · N. {Data.Level}" : "");
        }
    }

    public bool HasTexts
    {
        get
        {
            return Data.Nickname is not null;
        }
    }

    public Bitmap? GivenSprite
    {
        get
        {
            if (_givenSpriteSpecies != Data.GivenSpecies)
            {
                _givenSprite = Imaging.ToBitmap(Owner.Sprites.GetFront(Data.GivenSpecies));
                _givenSpriteSpecies = Data.GivenSpecies;
            }

            return _givenSprite;
        }
    }

    public Bitmap? RequestedSprite
    {
        get
        {
            if (_requestedSpriteSpecies != Data.RequestedSpecies)
            {
                _requestedSprite = Imaging.ToBitmap(Owner.Sprites.GetFront(Data.RequestedSpecies));
                _requestedSpriteSpecies = Data.RequestedSpecies;
            }

            return _requestedSprite;
        }
    }

    public int GivenSpecies
    {
        get
        {
            return Data.GivenSpecies;
        }
        set
        {
            if (value <= 0 || value >= Owner.PokemonNames.Count || value == Data.GivenSpecies)
            {
                return;
            }

            Data.GivenSpecies = value;
            Changed(nameof(GivenSpecies), nameof(GivenSprite));
        }
    }

    public int RequestedSpecies
    {
        get
        {
            return Data.RequestedSpecies;
        }
        set
        {
            if (value <= 0 || value >= Owner.PokemonNames.Count || value == Data.RequestedSpecies)
            {
                return;
            }

            Data.RequestedSpecies = value;
            Changed(nameof(RequestedSpecies), nameof(RequestedSprite));
        }
    }

    public string Nickname
    {
        get
        {
            return Data.Nickname ?? "";
        }
        set
        {
            if (Data.Nickname is null || value == Data.Nickname)
            {
                return;
            }

            Data.Nickname = value.Length > TradeData.MaxNicknameLength ? value[..TradeData.MaxNicknameLength] : value;
            Changed(nameof(Nickname));
        }
    }

    public string OtName
    {
        get
        {
            return Data.OtName ?? "";
        }
        set
        {
            if (Data.OtName is null || value == Data.OtName)
            {
                return;
            }

            Data.OtName = value.Length > TradeData.MaxOtNameLength ? value[..TradeData.MaxOtNameLength] : value;
            Changed(nameof(OtName));
        }
    }

    public int MaxNickname
    {
        get
        {
            return TradeData.MaxNicknameLength;
        }
    }

    public int MaxOtName
    {
        get
        {
            return TradeData.MaxOtNameLength;
        }
    }

    public decimal? OtId
    {
        get
        {
            return Data.OtId;
        }
        set
        {
            uint v = (uint)Math.Clamp(value ?? 0, 0, uint.MaxValue);
            if (v == Data.OtId)
            {
                return;
            }

            Data.OtId = v;
            Changed(nameof(OtId), nameof(PublicId));
        }
    }

    /// <summary>ID shown in game (low 16 bits).</summary>
    public string PublicId
    {
        get
        {
            return $"ID visible : {Data.OtId & 0xFFFF:D5}";
        }
    }

    public int OtGender
    {
        get
        {
            return Math.Clamp(Data.OtGender, 0, 1);
        }
        set
        {
            if (value < 0 || value > 1 || value == Data.OtGender)
            {
                return;
            }

            Data.OtGender = value;
            Changed(nameof(OtGender));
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
            if (value < 0 || value >= Owner.ItemNames.Count || value == Data.HeldItem)
            {
                return;
            }

            Data.HeldItem = value;
            Changed(nameof(HeldItem));
        }
    }

    /// <summary>Gen 4: nature derived from the PID (changed by adjusting the PID). Gen 5: direct field, 25 =
    /// random.</summary>
    public int Nature
    {
        get
        {
            return Owner.IsGen4 ? Data.EffectiveNature : Data.Nature == InGameTrade.Random ? 25 : Data.Nature;
        }
        set
        {
            if (value < 0 || value >= Owner.Natures.Count || value == Nature)
            {
                return;
            }

            if (Owner.IsGen4)
            {
                Data.SetGen4Nature(value);
            }
            else
            {
                Data.Nature = value == 25 ? InGameTrade.Random : value;
            }

            Changed(nameof(Nature), nameof(Pid));
        }
    }

    public decimal? Pid
    {
        get
        {
            return Data.Pid;
        }
        set
        {
            uint v = (uint)Math.Clamp(value ?? 0, 0, uint.MaxValue);
            if (v == Data.Pid)
            {
                return;
            }

            Data.Pid = v;
            Changed(nameof(Pid), nameof(Nature));
        }
    }

    // Gen 5 only
    public decimal? Level
    {
        get
        {
            return Data.Level;
        }
        set
        {
            int v = (int)Math.Clamp(value ?? 1, 1, 100);
            if (v == Data.Level)
            {
                return;
            }

            Data.Level = v;
            Changed(nameof(Level));
        }
    }

    public decimal? Form
    {
        get
        {
            return Data.Form;
        }
        set
        {
            int v = (int)Math.Clamp(value ?? 0, 0, 31);
            if (v == Data.Form)
            {
                return;
            }

            Data.Form = v;
            Changed(nameof(Form));
        }
    }

    public int Gender
    {
        get
        {
            return Data.Gender == InGameTrade.Random ? 3 : Math.Clamp(Data.Gender, 0, 2);
        }
        set
        {
            if (value < 0 || value > 3 || value == Gender)
            {
                return;
            }

            Data.Gender = value == 3 ? InGameTrade.Random : value;
            Changed(nameof(Gender));
        }
    }

    public int RequestedGender
    {
        get
        {
            return Math.Clamp(Data.RequestedGender, 0, 2);
        }
        set
        {
            if (value < 0 || value > 2 || value == Data.RequestedGender)
            {
                return;
            }

            Data.RequestedGender = value;
            Changed(nameof(RequestedGender));
        }
    }

    public int AbilitySlot
    {
        get
        {
            return Math.Clamp(Data.AbilitySlot, 0, 2);
        }
        set
        {
            if (value < 0 || value > 2 || value == Data.AbilitySlot)
            {
                return;
            }

            Data.AbilitySlot = value;
            Changed(nameof(AbilitySlot));
        }
    }

    public IReadOnlyList<TradeIvViewModel> Ivs { get; }

    internal void IvChanged()
    {
        Changed();
    }
}

/// <summary>An IV of a trade (0-31; in Gen 5, "random" is possible).</summary>
public partial class TradeIvViewModel : ObservableObject
{
    private static readonly string[] s_labels = ["PV", "Attaque", "Défense", "Vitesse", "Atq. Spé.", "Déf. Spé."];
    private readonly TradeEntryViewModel _entry;
    private readonly int _stat;

    public TradeIvViewModel(TradeEntryViewModel entry, int stat)
    {
        _entry = entry;
        _stat = stat;
    }

    public string Label
    {
        get
        {
            return s_labels[_stat];
        }
    }

    public bool CanBeRandom
    {
        get
        {
            return _entry.Owner.IsGen5;
        }
    }

    public bool IsRandom
    {
        get
        {
            return _entry.Data.Ivs[_stat] == InGameTrade.Random;
        }
        set
        {
            if (!CanBeRandom || value == IsRandom)
            {
                return;
            }

            _entry.Data.Ivs[_stat] = value ? InGameTrade.Random : 31;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Value));
            _entry.IvChanged();
        }
    }

    public decimal? Value
    {
        get
        {
            return IsRandom ? null : _entry.Data.Ivs[_stat];
        }
        set
        {
            if (value is null || IsRandom)
            {
                return;
            }

            int v = (int)Math.Clamp(value.Value, 0, 31);
            if (v == _entry.Data.Ivs[_stat])
            {
                return;
            }

            _entry.Data.Ivs[_stat] = v;
            OnPropertyChanged();
            _entry.IvChanged();
        }
    }
}
