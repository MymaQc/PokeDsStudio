using System.Buffers.Binary;

namespace PokeDsStudio.Core.Pokemon;

/// <summary>Evolution methods (unified Gen 4/5 list; the raw codes differ by generation).</summary>
public enum EvolutionMethod
{
    /// <summary>No evolution.</summary>
    None,
    /// <summary>Evolves by friendship.</summary>
    Friendship,
    /// <summary>Evolves by friendship during the day.</summary>
    FriendshipDay,
    /// <summary>Evolves by friendship at night.</summary>
    FriendshipNight,
    /// <summary>Evolves at a given level.</summary>
    Level,
    /// <summary>Evolves by trade.</summary>
    Trade,
    /// <summary>Evolves by trade while holding an item.</summary>
    TradeItem,
    /// <summary>Trade for a specific species (Karrablast/Shelmet, Gen 5 only).</summary>
    TradeSpecies,
    /// <summary>Evolves by using an item.</summary>
    UseItem,
    /// <summary>Evolves at a given level if Attack is higher than Defense.</summary>
    LevelAttackHigher,
    /// <summary>Evolves at a given level if Attack equals Defense.</summary>
    LevelAttackDefenseEqual,
    /// <summary>Evolves at a given level if Defense is higher than Attack.</summary>
    LevelDefenseHigher,
    /// <summary>Silcoon branch of Wurmple's evolution at a given level.</summary>
    LevelSilcoon,
    /// <summary>Cascoon branch of Wurmple's evolution at a given level.</summary>
    LevelCascoon,
    /// <summary>Evolution of Nincada into Ninjask at a given level.</summary>
    LevelNinjask,
    /// <summary>Extra evolution of Nincada into Shedinja at a given level.</summary>
    LevelShedinja,
    /// <summary>Evolves with high enough Beauty.</summary>
    Beauty,
    /// <summary>Evolves by using an item, male only.</summary>
    UseItemMale,
    /// <summary>Evolves by using an item, female only.</summary>
    UseItemFemale,
    /// <summary>Evolves while holding an item during the day.</summary>
    HeldItemDay,
    /// <summary>Evolves while holding an item at night.</summary>
    HeldItemNight,
    /// <summary>Evolves when it knows a given move.</summary>
    KnowsMove,
    /// <summary>Evolves when a given species is in the party.</summary>
    PartySpecies,
    /// <summary>Evolves at a given level, male only.</summary>
    LevelMale,
    /// <summary>Evolves at a given level, female only.</summary>
    LevelFemale,
    /// <summary>Evolves at a given level in a magnetic field area.</summary>
    LevelMagneticField,
    /// <summary>Evolves at a given level near a Moss Rock.</summary>
    LevelMossRock,
    /// <summary>Evolves at a given level near an Ice Rock.</summary>
    LevelIceRock,
    /// <summary>Unknown raw code (kept as is).</summary>
    Unknown,
}

/// <summary>Kind of the parameter associated with an evolution method.</summary>
public enum EvolutionParameterKind
{
    /// <summary>No parameter.</summary>
    None,
    /// <summary>Parameter is a level.</summary>
    Level,
    /// <summary>Parameter is an item.</summary>
    Item,
    /// <summary>Parameter is a move.</summary>
    Move,
    /// <summary>Parameter is a species.</summary>
    Species,
    /// <summary>Parameter is a plain numeric value.</summary>
    Value,
}

/// <summary>Helpers to convert evolution methods between raw codes and the unified list.</summary>
public static class EvolutionMethods
{
    // Gen 4: codes 0 to 26. Gen 5: "trade for a species" is inserted at 7, the rest is shifted by 1.
    private static readonly EvolutionMethod[] s_gen4 =
    [
        EvolutionMethod.None, EvolutionMethod.Friendship, EvolutionMethod.FriendshipDay, EvolutionMethod.FriendshipNight,
        EvolutionMethod.Level, EvolutionMethod.Trade, EvolutionMethod.TradeItem, EvolutionMethod.UseItem,
        EvolutionMethod.LevelAttackHigher, EvolutionMethod.LevelAttackDefenseEqual, EvolutionMethod.LevelDefenseHigher,
        EvolutionMethod.LevelSilcoon, EvolutionMethod.LevelCascoon, EvolutionMethod.LevelNinjask, EvolutionMethod.LevelShedinja,
        EvolutionMethod.Beauty, EvolutionMethod.UseItemMale, EvolutionMethod.UseItemFemale,
        EvolutionMethod.HeldItemDay, EvolutionMethod.HeldItemNight, EvolutionMethod.KnowsMove, EvolutionMethod.PartySpecies,
        EvolutionMethod.LevelMale, EvolutionMethod.LevelFemale,
        EvolutionMethod.LevelMagneticField, EvolutionMethod.LevelMossRock, EvolutionMethod.LevelIceRock,
    ];

    private static readonly EvolutionMethod[] s_gen5 =
        [.. s_gen4[..7], EvolutionMethod.TradeSpecies, .. s_gen4[7..]];

    private static EvolutionMethod[] Table(int generation)
    {
        return generation == 4 ? s_gen4 : s_gen5;
    }

    /// <summary>
    /// Returns the method for a raw code of the given generation, or Unknown if the code is out of range.
    /// </summary>
    public static EvolutionMethod FromCode(int generation, int code)
    {
        EvolutionMethod[] table = Table(generation);
        return code >= 0 && code < table.Length ? table[code] : EvolutionMethod.Unknown;
    }

    /// <summary>
    /// Returns the raw code of the method in the given generation; throws if it does not exist there.
    /// </summary>
    public static int ToCode(int generation, EvolutionMethod method)
    {
        int code = Array.IndexOf(Table(generation), method);
        if (code < 0)
        {
            throw new NotSupportedException($"La méthode « {method.Label()} » n'existe pas en Gen {generation}.");
        }

        return code;
    }

    /// <summary>Methods available for a generation, in game code order.</summary>
    public static IReadOnlyList<EvolutionMethod> Available(int generation)
    {
        return Table(generation);
    }

    /// <summary>Returns the kind of parameter the method expects.</summary>
    public static EvolutionParameterKind ParameterKind(this EvolutionMethod method)
    {
        return method switch
        {
            EvolutionMethod.Level or EvolutionMethod.LevelAttackHigher or EvolutionMethod.LevelAttackDefenseEqual
                or EvolutionMethod.LevelDefenseHigher or EvolutionMethod.LevelSilcoon or EvolutionMethod.LevelCascoon
                or EvolutionMethod.LevelNinjask or EvolutionMethod.LevelShedinja or EvolutionMethod.LevelMale
                or EvolutionMethod.LevelFemale => EvolutionParameterKind.Level,
            EvolutionMethod.TradeItem or EvolutionMethod.UseItem or EvolutionMethod.UseItemMale
                or EvolutionMethod.UseItemFemale or EvolutionMethod.HeldItemDay or EvolutionMethod.HeldItemNight
                => EvolutionParameterKind.Item,
            EvolutionMethod.KnowsMove => EvolutionParameterKind.Move,
            EvolutionMethod.PartySpecies or EvolutionMethod.TradeSpecies => EvolutionParameterKind.Species,
            EvolutionMethod.Beauty or EvolutionMethod.Unknown => EvolutionParameterKind.Value,
            _ => EvolutionParameterKind.None,
        };
    }

    /// <summary>Returns the display label of the method.</summary>
    public static string Label(this EvolutionMethod method)
    {
        return method switch
        {
            EvolutionMethod.None => "Aucune",
            EvolutionMethod.Friendship => "Bonheur",
            EvolutionMethod.FriendshipDay => "Bonheur (jour)",
            EvolutionMethod.FriendshipNight => "Bonheur (nuit)",
            EvolutionMethod.Level => "Niveau",
            EvolutionMethod.Trade => "Échange",
            EvolutionMethod.TradeItem => "Échange en tenant un objet",
            EvolutionMethod.TradeSpecies => "Échange contre une espèce précise",
            EvolutionMethod.UseItem => "Utilisation d'un objet (pierre…)",
            EvolutionMethod.LevelAttackHigher => "Niveau (Attaque > Défense)",
            EvolutionMethod.LevelAttackDefenseEqual => "Niveau (Attaque = Défense)",
            EvolutionMethod.LevelDefenseHigher => "Niveau (Attaque < Défense)",
            EvolutionMethod.LevelSilcoon => "Niveau (personnalité : Armulys)",
            EvolutionMethod.LevelCascoon => "Niveau (personnalité : Blindalys)",
            EvolutionMethod.LevelNinjask => "Niveau (Ninjask)",
            EvolutionMethod.LevelShedinja => "Niveau (Munja : place libre + Poké Ball)",
            EvolutionMethod.Beauty => "Beauté",
            EvolutionMethod.UseItemMale => "Objet (mâle)",
            EvolutionMethod.UseItemFemale => "Objet (femelle)",
            EvolutionMethod.HeldItemDay => "Niveau en tenant un objet (jour)",
            EvolutionMethod.HeldItemNight => "Niveau en tenant un objet (nuit)",
            EvolutionMethod.KnowsMove => "Niveau en connaissant une capacité",
            EvolutionMethod.PartySpecies => "Niveau avec une espèce dans l'équipe",
            EvolutionMethod.LevelMale => "Niveau (mâle)",
            EvolutionMethod.LevelFemale => "Niveau (femelle)",
            EvolutionMethod.LevelMagneticField => "Niveau près d'un champ magnétique",
            EvolutionMethod.LevelMossRock => "Niveau près de la Pierre Mousse",
            EvolutionMethod.LevelIceRock => "Niveau près de la Pierre Glacée",
            _ => "Inconnue",
        };
    }
}

/// <summary>An evolution: raw method code (kept for the round trip), parameter and target species.</summary>
public sealed class Evolution
{
    /// <summary>Raw method code as stored in the ROM.</summary>
    public int MethodCode { get; set; }

    /// <summary>Parameter of the method, such as a level, item, move or species number.</summary>
    public int Parameter { get; set; }

    /// <summary>Species number the Pokémon evolves into.</summary>
    public int Target { get; set; }

    /// <summary>Creates an evolution from a raw method code, a parameter and a target species.</summary>
    public Evolution(int methodCode, int parameter, int target)
    {
        MethodCode = methodCode;
        Parameter = parameter;
        Target = target;
    }
}

/// <summary>
/// The 7 evolution slots of a species: 7 × (u16 method, u16 parameter, u16 target).
/// Gen 4: 44 bytes (2 padding bytes kept), Gen 5: 42 bytes.
/// </summary>
public sealed class EvolutionSet
{
    /// <summary>Number of evolution slots per species.</summary>
    public const int SlotCount = 7;

    private readonly byte[] _raw;

    /// <summary>Species number this set belongs to.</summary>
    public int Index { get; }

    /// <summary>Game generation, 4 or 5.</summary>
    public int Generation { get; }

    /// <summary>Slots in use (method ≠ 0), in order. At most 7.</summary>
    public List<Evolution> Evolutions { get; }

    private EvolutionSet(int generation, int index, byte[] raw, List<Evolution> evolutions)
    {
        Generation = generation;
        Index = index;
        _raw = raw;
        Evolutions = evolutions;
    }

    /// <summary>Returns the unified evolution method of the evolution.</summary>
    public EvolutionMethod MethodOf(Evolution e)
    {
        return EvolutionMethods.FromCode(Generation, e.MethodCode);
    }

    /// <summary>Reads the evolution slots of a species from raw data.</summary>
    public static EvolutionSet Read(int generation, int index, ReadOnlySpan<byte> data)
    {
        var list = new List<Evolution>();
        for (int i = 0; i < SlotCount && (i + 1) * 6 <= data.Length; i++)
        {
            ReadOnlySpan<byte> s = data.Slice(i * 6, 6);
            int method = BinaryPrimitives.ReadUInt16LittleEndian(s);
            if (method == 0)
            {
                continue;
            }

            list.Add(new Evolution(method, BinaryPrimitives.ReadUInt16LittleEndian(s[2..]), BinaryPrimitives.ReadUInt16LittleEndian(s[4..])));
        }

        return new EvolutionSet(generation, index, data.ToArray(), list);
    }

    /// <summary>Serializes the slots to bytes; throws if there are more than seven evolutions.</summary>
    public byte[] Write()
    {
        if (Evolutions.Count > SlotCount)
        {
            throw new InvalidOperationException($"Au plus {SlotCount} évolutions par espèce.");
        }

        int size = Math.Max(_raw.Length, SlotCount * 6);
        byte[] data = new byte[size];
        _raw.CopyTo(data, 0);

        // Faithful rewrite: if the evolutions have not changed, the empty slots in between stay in place.
        if (Matches(Read(Generation, Index, _raw)))
        {
            return data;
        }

        data.AsSpan(0, SlotCount * 6).Clear();
        for (int i = 0; i < Evolutions.Count; i++)
        {
            Evolution e = Evolutions[i];
            Span<byte> s = data.AsSpan(i * 6, 6);
            BinaryPrimitives.WriteUInt16LittleEndian(s, (ushort)e.MethodCode);
            BinaryPrimitives.WriteUInt16LittleEndian(s[2..], (ushort)e.Parameter);
            BinaryPrimitives.WriteUInt16LittleEndian(s[4..], (ushort)e.Target);
        }

        return data;
    }

    private bool Matches(EvolutionSet other)
    {
        return other.Evolutions.Count == Evolutions.Count &&
            other.Evolutions.Zip(Evolutions).All(p =>
                p.First.MethodCode == p.Second.MethodCode && p.First.Parameter == p.Second.Parameter && p.First.Target == p.Second.Target);
    }
}
