namespace PokeDsStudio.Core.Encounters;

/// <summary>Encounter kind (method and time).</summary>
public enum EncounterKind
{
    /// <summary>Walking in tall grass, any time of day.</summary>
    Grass,
    /// <summary>Walking in tall grass in the morning.</summary>
    GrassMorning,
    /// <summary>Walking in tall grass during the day.</summary>
    GrassDay,
    /// <summary>Walking in tall grass at night.</summary>
    GrassNight,
    /// <summary>Swarm of Pokémon that replaces regular encounters.</summary>
    Swarm,
    /// <summary>Daytime replacement slots for grass encounters.</summary>
    DayReplacement,
    /// <summary>Night replacement slots for grass encounters.</summary>
    NightReplacement,
    /// <summary>Encounters from the Poké Radar.</summary>
    PokeRadar,
    /// <summary>Dual-slot encounters from an inserted Ruby cartridge.</summary>
    DualSlotRuby,
    /// <summary>Dual-slot encounters from an inserted Sapphire cartridge.</summary>
    DualSlotSapphire,
    /// <summary>Dual-slot encounters from an inserted Emerald cartridge.</summary>
    DualSlotEmerald,
    /// <summary>Dual-slot encounters from an inserted FireRed cartridge.</summary>
    DualSlotFireRed,
    /// <summary>Dual-slot encounters from an inserted LeafGreen cartridge.</summary>
    DualSlotLeafGreen,
    /// <summary>Pokémon heard through the Hoenn Sound.</summary>
    HoennSound,
    /// <summary>Pokémon heard through the Sinnoh Sound.</summary>
    SinnohSound,
    /// <summary>Encounters while surfing on water.</summary>
    Surf,
    /// <summary>Encounters from breaking rocks with Rock Smash.</summary>
    RockSmash,
    /// <summary>Fishing with the Old Rod.</summary>
    OldRod,
    /// <summary>Fishing with the Good Rod.</summary>
    GoodRod,
    /// <summary>Fishing with the Super Rod.</summary>
    SuperRod,
    /// <summary>Water slots that are unused.</summary>
    UnusedWater,
    /// <summary>Swarm encounters in grass.</summary>
    GrassSwarm,
    /// <summary>Swarm encounters while surfing.</summary>
    SurfSwarm,
    /// <summary>Swarm encounters while fishing.</summary>
    FishSwarm,
    /// <summary>Fishing at night.</summary>
    NightFishing,
    /// <summary>Encounters in dark grass.</summary>
    DarkGrass,
    /// <summary>Encounters from shaking grass.</summary>
    ShakingGrass,
    /// <summary>Encounters from rippling water while surfing.</summary>
    SurfRipple,
    /// <summary>Fishing encounters, any rod.</summary>
    Fishing,
    /// <summary>Encounters from rippling water while fishing.</summary>
    FishingRipple,
}

/// <summary>Extension methods for <see cref="EncounterKind"/>.</summary>
public static class EncounterKindExtensions
{
    /// <summary>Returns the French display name of the encounter kind, for the user interface.</summary>
    public static string DisplayName(this EncounterKind kind)
    {
        return kind switch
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
}

/// <summary>One encounter slot: species (+ form) and levels.</summary>
public sealed class EncounterSlot
{
    /// <summary>Species number of the slot, 0 if the slot is empty.</summary>
    public int Species { get; set; }

    /// <summary>Form (Gen 5: bits 11 to 15 of the species; always 0 in Gen 4).</summary>
    public int Form { get; set; }

    /// <summary>Minimum level of the wild Pokémon.</summary>
    public int MinLevel { get; set; }

    /// <summary>Maximum level of the wild Pokémon.</summary>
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
    /// <summary>Encounter method of this section.</summary>
    public EncounterKind Kind { get; init; }

    /// <summary>Title shown in place of the method name (e.g. the Hidden Grotto groups).</summary>
    public string? Title { get; init; }

    /// <summary>Section title if it has one, otherwise the display name of its kind.</summary>
    public string Name
    {
        get
        {
            return Title ?? Kind.DisplayName();
        }
    }

    /// <summary>Encounter rate of the method (null if the section has none).</summary>
    public int? Rate { get; set; }

    /// <summary>Note shown to the user (e.g. "Remplace les emplacements 1 et 2 de l'herbe").</summary>
    public string? Note { get; init; }

    /// <summary>Slots of this section.</summary>
    public List<EncounterSlot> Slots { get; } = [];

    /// <summary>True if the encounter rate is 0 or missing and every slot has species 0.</summary>
    public bool IsEmpty
    {
        get
        {
            return (Rate ?? 0) == 0 && Slots.All(s => s.Species == 0);
        }
    }
}

/// <summary>A complete table (Gen 5: one per season).</summary>
public sealed class EncounterTable
{
    /// <summary>Name of the table, such as the season in Gen 5.</summary>
    public string Name { get; init; } = "";

    /// <summary>Sections of the table, one per encounter method.</summary>
    public List<EncounterSection> Sections { get; } = [];
}

/// <summary>An encounter zone = one file of the encounters archive.</summary>
public sealed class EncounterZone
{
    internal byte[] Raw { get; }

    /// <summary>Index of the zone's file in the encounters archive.</summary>
    public int Index { get; }

    /// <summary>Tables of the zone; Gen 5 has one per season.</summary>
    public List<EncounterTable> Tables { get; } = [];

    /// <summary>Names of the locations that use this zone (empty if unknown).</summary>
    public List<string> LocationNames { get; } = [];

    /// <summary>Creates a zone from its file index and its raw file bytes.</summary>
    public EncounterZone(int index, byte[] raw)
    {
        Index = index;
        Raw = raw;
    }

    /// <summary>Display name built from the location names, or from the zone index if there are none.</summary>
    public string DisplayName
    {
        get
        {
            return LocationNames.Count == 0
                ? $"Zone n°{Index}"
                : $"{string.Join(", ", LocationNames)} (n°{Index})";
        }
    }

    /// <summary>True if at least one section of any table is not empty.</summary>
    public bool HasEncounters
    {
        get
        {
            return Tables.Any(t => t.Sections.Any(s => !s.IsEmpty));
        }
    }

    /// <summary>All slots of every section of every table of the zone.</summary>
    public IEnumerable<EncounterSlot> AllSlots
    {
        get
        {
            return Tables.SelectMany(t => t.Sections).SelectMany(s => s.Slots);
        }
    }
}
