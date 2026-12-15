namespace PokeDsStudio.Core.Statics;

/// <summary>Kind of a "static" Pokémon.</summary>
public enum StaticKind
{
    /// <summary>Scripted battle (legendary, Snorlax, Electrode…).</summary>
    Battle,
    /// <summary>Gift Pokémon.</summary>
    Gift,
    /// <summary>Gift Egg.</summary>
    Egg,
    /// <summary>Roaming Pokémon: it changes route and flees (Raikou, Mesprit, Tornadus…).</summary>
    Roaming,
}

/// <summary>Extension methods for the kind of a static encounter.</summary>
public static class StaticKindExtensions
{
    /// <summary>Returns the display label of a static encounter kind.</summary>
    public static string Label(this StaticKind kind)
    {
        return kind switch
        {
            StaticKind.Battle => "Combat",
            StaticKind.Gift => "Don",
            StaticKind.Roaming => "Errant",
            _ => "Œuf",
        };
    }
}

/// <summary>Location of a value (parameter or SetVar) in a script file.</summary>
public readonly record struct ScriptValueRef(int File, int Offset, int Size);

/// <summary>
/// A static Pokémon: species, level and form, possibly written in several places (version variants,
/// several identical statues…). The values are edited here, then
/// <see cref="StaticEncounterData.SaveStaticEncounters"/> writes them back in place in the scripts.
/// </summary>
public sealed class StaticEncounter
{
    internal List<ScriptValueRef> SpeciesRefs { get; } = [];
    internal List<(ScriptValueRef Ref, int Original)> LevelRefs { get; } = [];

    /// <summary>Forms written, with their original value (gift Deerling: one form per season).</summary>
    internal List<(ScriptValueRef Ref, int Original)> FormRefs { get; } = [];

    /// <summary>Gender of the images shown in the scripts (kept consistent with the species).</summary>
    internal List<ScriptValueRef> GenderRefs { get; } = [];

    /// <summary>Pokémon written in the game code rather than in a script (see <see cref="CodeStatics"/>); -1
    /// otherwise.</summary>
    internal int CodeSlot { get; init; } = -1;

    /// <summary>Highest species number possible at this location (255 for the HGSS Mystery Egg).</summary>
    public int MaxSpecies { get; init; } = int.MaxValue;

    /// <summary>Position of the encounter in the list of static encounters.</summary>
    public int Index { get; internal set; }

    /// <summary>Kind of encounter: scripted battle, gift, roaming Pokémon or Egg.</summary>
    public StaticKind Kind { get; init; }

    /// <summary>Script file (in the scripts archive) that holds the main command.</summary>
    public int ScriptFile { get; init; }

    /// <summary>Name of the place (empty if it could not be determined).</summary>
    public string Location { get; internal set; } = "";

    /// <summary>Number of places where the species is written (version variants, identical statues…).</summary>
    public int Occurrences
    {
        get
        {
            return SpeciesRefs.Count;
        }
    }

    /// <summary>Species number found in the ROM, before any edit.</summary>
    public int OriginalSpecies { get; init; }

    /// <summary>Level found in the ROM, before any edit.</summary>
    public int OriginalLevel { get; init; }

    /// <summary>Form number found in the ROM, before any edit.</summary>
    public int OriginalForm { get; init; }

    /// <summary>Species number of the Pokémon to give or fight.</summary>
    public int Species { get; set; }

    /// <summary>Level (0 = not editable: Egg or level computed by the game).</summary>
    public int Level { get; set; }

    /// <summary>Form number of the Pokémon.</summary>
    public int Form { get; set; }

    /// <summary>True if the level of this encounter can be edited.</summary>
    public bool HasLevel
    {
        get
        {
            return LevelRefs.Count > 0 || CodeSlot >= 0 && OriginalLevel > 0;
        }
    }

    /// <summary>True if the form of this encounter can be edited.</summary>
    public bool HasForm
    {
        get
        {
            return FormRefs.Count > 0;
        }
    }

    /// <summary>True if the species, level or form differs from the original.</summary>
    public bool IsModified
    {
        get
        {
            return Species != OriginalSpecies || Level != OriginalLevel || Form != OriginalForm;
        }
    }

    /// <summary>Same static Pokémon in another version of the ROM (the list order may change when two become
    /// identical).</summary>
    internal bool SamePlaceAs(StaticEncounter other)
    {
        return CodeSlot >= 0
            ? CodeSlot == other.CodeSlot
            : other.CodeSlot < 0 && Kind == other.Kind && SpeciesRefs.Count > 0 && other.SpeciesRefs.Contains(SpeciesRefs[0]);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        return $"{Kind.Label()} #{Species} N{Level} (script {ScriptFile})";
    }
}
