using System.Buffers.Binary;

namespace PokeDsStudio.Core.Pokemon;

/// <summary>Evolution methods (unified Gen 4/5 list; the raw codes differ by generation).</summary>
public enum EvolutionMethod
{
    None,
    Friendship,
    FriendshipDay,
    FriendshipNight,
    Level,
    Trade,
    TradeItem,
    /// <summary>Trade for a specific species (Karrablast/Shelmet, Gen 5 only).</summary>
    TradeSpecies,
    UseItem,
    LevelAttackHigher,
    LevelAttackDefenseEqual,
    LevelDefenseHigher,
    LevelSilcoon,
    LevelCascoon,
    LevelNinjask,
    LevelShedinja,
    Beauty,
    UseItemMale,
    UseItemFemale,
    HeldItemDay,
    HeldItemNight,
    KnowsMove,
    PartySpecies,
    LevelMale,
    LevelFemale,
    LevelMagneticField,
    LevelMossRock,
    LevelIceRock,
    /// <summary>Unknown raw code (kept as is).</summary>
    Unknown,
}

/// <summary>Kind of the parameter associated with an evolution method.</summary>
public enum EvolutionParameterKind { None, Level, Item, Move, Species, Value }

public static class EvolutionMethods
{
    // Gen 4: codes 0 to 26. Gen 5: "trade for a species" is inserted at 7, the rest is shifted by 1.
    private static readonly EvolutionMethod[] Gen4 =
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

    private static readonly EvolutionMethod[] Gen5 =
        [.. Gen4[..7], EvolutionMethod.TradeSpecies, .. Gen4[7..]];

    private static EvolutionMethod[] Table(int generation) => generation == 4 ? Gen4 : Gen5;

    public static EvolutionMethod FromCode(int generation, int code)
    {
        var table = Table(generation);
        return code >= 0 && code < table.Length ? table[code] : EvolutionMethod.Unknown;
    }

    public static int ToCode(int generation, EvolutionMethod method)
    {
        int code = Array.IndexOf(Table(generation), method);
        if (code < 0)
            throw new NotSupportedException($"La méthode « {method.Label()} » n'existe pas en Gen {generation}.");
        return code;
    }

    /// <summary>Methods available for a generation, in game code order.</summary>
    public static IReadOnlyList<EvolutionMethod> Available(int generation) => Table(generation);

    public static EvolutionParameterKind ParameterKind(this EvolutionMethod method) => method switch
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

    public static string Label(this EvolutionMethod method) => method switch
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

/// <summary>An evolution: raw method code (kept for the round trip), parameter and target species.</summary>
public sealed class Evolution
{
    public int MethodCode { get; set; }
    public int Parameter { get; set; }
    public int Target { get; set; }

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
    public const int SlotCount = 7;

    private readonly byte[] _raw;

    public int Index { get; }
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

    public EvolutionMethod MethodOf(Evolution e) => EvolutionMethods.FromCode(Generation, e.MethodCode);

    public static EvolutionSet Read(int generation, int index, ReadOnlySpan<byte> data)
    {
        var list = new List<Evolution>();
        for (int i = 0; i < SlotCount && (i + 1) * 6 <= data.Length; i++)
        {
            var s = data.Slice(i * 6, 6);
            int method = BinaryPrimitives.ReadUInt16LittleEndian(s);
            if (method == 0)
                continue;
            list.Add(new Evolution(method, BinaryPrimitives.ReadUInt16LittleEndian(s[2..]), BinaryPrimitives.ReadUInt16LittleEndian(s[4..])));
        }
        return new EvolutionSet(generation, index, data.ToArray(), list);
    }

    public byte[] Write()
    {
        if (Evolutions.Count > SlotCount)
            throw new InvalidOperationException($"Au plus {SlotCount} évolutions par espèce.");
        int size = Math.Max(_raw.Length, SlotCount * 6);
        var data = new byte[size];
        _raw.CopyTo(data, 0);

        // Faithful rewrite: if the evolutions have not changed, the empty slots in between stay in place.
        if (Matches(Read(Generation, Index, _raw)))
            return data;

        data.AsSpan(0, SlotCount * 6).Clear();
        for (int i = 0; i < Evolutions.Count; i++)
        {
            var e = Evolutions[i];
            var s = data.AsSpan(i * 6, 6);
            BinaryPrimitives.WriteUInt16LittleEndian(s, (ushort)e.MethodCode);
            BinaryPrimitives.WriteUInt16LittleEndian(s[2..], (ushort)e.Parameter);
            BinaryPrimitives.WriteUInt16LittleEndian(s[4..], (ushort)e.Target);
        }
        return data;
    }

    private bool Matches(EvolutionSet other) =>
        other.Evolutions.Count == Evolutions.Count &&
        other.Evolutions.Zip(Evolutions).All(p =>
            p.First.MethodCode == p.Second.MethodCode && p.First.Parameter == p.Second.Parameter && p.First.Target == p.Second.Target);
}
