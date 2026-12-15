namespace PokeDsStudio.Core.Encounters;

/// <summary>Encounter kind (method and time).</summary>
public enum EncounterKind
{
    Grass,
    GrassMorning,
    GrassDay,
    GrassNight,
    Swarm,
    DayReplacement,
    NightReplacement,
    PokeRadar,
    DualSlotRuby,
    DualSlotSapphire,
    DualSlotEmerald,
    DualSlotFireRed,
    DualSlotLeafGreen,
    HoennSound,
    SinnohSound,
    Surf,
    RockSmash,
    OldRod,
    GoodRod,
    SuperRod,
    UnusedWater,
    GrassSwarm,
    SurfSwarm,
    FishSwarm,
    NightFishing,
    DarkGrass,
    ShakingGrass,
    SurfRipple,
    Fishing,
    FishingRipple,
}

public static class EncounterKindExtensions
{
    public static string DisplayName(this EncounterKind kind) => kind switch
    {
        EncounterKind.Grass => "Herbe",
        EncounterKind.GrassMorning => "Herbe (matin)",
        EncounterKind.GrassDay => "Herbe (jour)",
        EncounterKind.GrassNight => "Herbe (nuit)",
        EncounterKind.Swarm => "Essaim",
        EncounterKind.DayReplacement => "Remplacement (jour)",
        EncounterKind.NightReplacement => "Remplacement (nuit)",
        EncounterKind.PokeRadar => "Poké Radar",
        EncounterKind.DualSlotRuby => "Insertion GBA : Rubis",
        EncounterKind.DualSlotSapphire => "Insertion GBA : Saphir",
        EncounterKind.DualSlotEmerald => "Insertion GBA : Émeraude",
        EncounterKind.DualSlotFireRed => "Insertion GBA : Rouge Feu",
        EncounterKind.DualSlotLeafGreen => "Insertion GBA : Vert Feuille",
        EncounterKind.HoennSound => "Radio : sons de Hoenn",
        EncounterKind.SinnohSound => "Radio : sons de Sinnoh",
        EncounterKind.Surf => "Surf",
        EncounterKind.RockSmash => "Éclate-Roc",
        EncounterKind.OldRod => "Canne",
        EncounterKind.GoodRod => "Super Canne",
        EncounterKind.SuperRod => "Méga Canne",
        EncounterKind.UnusedWater => "Inutilisé (eau)",
        EncounterKind.GrassSwarm => "Essaim (herbe)",
        EncounterKind.SurfSwarm => "Essaim (surf)",
        EncounterKind.FishSwarm => "Essaim (pêche)",
        EncounterKind.NightFishing => "Pêche de nuit",
        EncounterKind.DarkGrass => "Herbe sombre (combats doubles)",
        EncounterKind.ShakingGrass => "Herbe qui bouge",
        EncounterKind.SurfRipple => "Eau qui ondule (surf)",
        EncounterKind.Fishing => "Pêche",
        EncounterKind.FishingRipple => "Eau qui ondule (pêche)",
        _ => kind.ToString(),
    };
}

/// <summary>One encounter slot: species (+ form) and levels.</summary>
public sealed class EncounterSlot
{
    public int Species { get; set; }
    /// <summary>Form (Gen 5: bits 11 to 15 of the species; always 0 in Gen 4).</summary>
    public int Form { get; set; }
    public int MinLevel { get; set; }
    public int MaxLevel { get; set; }

    /// <summary>False if the slot has no level of its own (replacement of a grass slot…).</summary>
    public bool HasLevels { get; init; } = true;
    /// <summary>True if the level is a min–max range; false if it is a single level (MinLevel = MaxLevel).</summary>
    public bool HasLevelRange { get; init; } = true;
    /// <summary>Probability of the slot in %, 0 if unknown or not applicable.</summary>
    public int Percent { get; init; }
}

/// <summary>A group of slots used by the same encounter method.</summary>
public sealed class EncounterSection
{
    public EncounterKind Kind { get; init; }
    /// <summary>Title shown in place of the method name (e.g. the Hidden Grotto groups).</summary>
    public string? Title { get; init; }
    public string Name => Title ?? Kind.DisplayName();
    /// <summary>Encounter rate of the method (null if the section has none).</summary>
    public int? Rate { get; set; }
    /// <summary>Note shown to the user (e.g. "Remplace les emplacements 1 et 2 de l'herbe").</summary>
    public string? Note { get; init; }
    public List<EncounterSlot> Slots { get; } = [];

    public bool IsEmpty => (Rate ?? 0) == 0 && Slots.All(s => s.Species == 0);
}

/// <summary>A complete table (Gen 5: one per season).</summary>
public sealed class EncounterTable
{
    public string Name { get; init; } = "";
    public List<EncounterSection> Sections { get; } = [];
}

/// <summary>An encounter zone = one file of the encounters archive.</summary>
public sealed class EncounterZone
{
    internal byte[] Raw { get; }

    public int Index { get; }
    public List<EncounterTable> Tables { get; } = [];
    /// <summary>Names of the locations that use this zone (empty if unknown).</summary>
    public List<string> LocationNames { get; } = [];

    public EncounterZone(int index, byte[] raw)
    {
        Index = index;
        Raw = raw;
    }

    public string DisplayName => LocationNames.Count == 0
        ? $"Zone n°{Index}"
        : $"{string.Join(", ", LocationNames)} (n°{Index})";

    public bool HasEncounters => Tables.Any(t => t.Sections.Any(s => !s.IsEmpty));

    public IEnumerable<EncounterSlot> AllSlots => Tables.SelectMany(t => t.Sections).SelectMany(s => s.Slots);
}
