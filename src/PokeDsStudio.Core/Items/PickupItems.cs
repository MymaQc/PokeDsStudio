using System.Buffers.Binary;
using PokeDsStudio.Core.Encounters;

namespace PokeDsStudio.Core.Items;

/// <summary>
/// Items found through the Pickup Ability: a list of 18 "common" items and one of 11 "rare" items
/// (u16), chosen according to the Pokémon's level. Gen 4: battle overlay (DP: 11, HGSS: 12);
/// Gen 5: overlay 92 (BW) or 166 (B2W2).
/// The lists are found by their original content (identical in the 9 games for the first items):
/// a ROM whose Pickup has already been modified is therefore no longer recognized.
/// </summary>
public sealed class PickupItems
{
    public const int CommonCount = 18, RareCount = 11;

    /// <summary>Start of the common list: Potion, Antidote, Super Potion, Great Ball, Repel, Escape Rope, Full Heal,
    /// Hyper Potion, Ultra Ball, Revive, Rare Candy.</summary>
    private static readonly ushort[] CommonSignature = [17, 18, 26, 3, 79, 78, 27, 25, 2, 28, 50];
    /// <summary>Start of the rare list: Hyper Potion, Nugget, King's Rock, Full Restore, Ether.</summary>
    private static readonly ushort[] RareSignature = [25, 92, 221, 23, 38];

    public int Overlay { get; }
    public int CommonOffset { get; }
    public int RareOffset { get; }
    public int[] Common { get; }
    public int[] Rare { get; }

    private PickupItems(int overlay, int commonOffset, int rareOffset, int[] common, int[] rare)
    {
        Overlay = overlay;
        CommonOffset = commonOffset;
        RareOffset = rareOffset;
        Common = common;
        Rare = rare;
    }

    public static bool IsSupported(RomProject p) => Load(p) is not null;

    /// <summary>Reads the two lists, or null if they are not found (or found several times).</summary>
    public static PickupItems? Load(RomProject p)
    {
        int itemCount = p.ItemNames.Count;
        PickupItems? found = null;
        foreach (var (id, data) in Modules(p))
        {
            var commons = Find(data, CommonSignature, CommonCount, itemCount);
            if (commons.Count == 0)
                continue;
            var rares = Find(data, RareSignature, RareCount, itemCount);
            if (commons.Count != 1 || rares.Count != 1 || found is not null)
                return null;
            found = new PickupItems(id, commons[0], rares[0], Read(data, commons[0], CommonCount), Read(data, rares[0], RareCount));
        }
        return found;
    }

    /// <summary>
    /// Lists read in <paramref name="other"/> at the same locations (same game): recovers the lists of an already
    /// modified ROM from those of its original ROM.
    /// </summary>
    public PickupItems ReadFrom(RomProject other)
    {
        var data = Overlay < 0 ? EncounterLocations.DecompressedArm9Copy(other.Rom) : other.Rom.GetOverlay(Overlay);
        return new PickupItems(Overlay, CommonOffset, RareOffset, Read(data, CommonOffset, CommonCount), Read(data, RareOffset, RareCount));
    }

    /// <summary>Lists of the project, recovered if needed thanks to the original ROM (if Pickup has already been
    /// modified).</summary>
    public static PickupItems? LoadWithSource(RomProject p)
    {
        if (Load(p) is { } found)
            return found;
        if (!File.Exists(p.SourcePath))
            return null;
        try { return Load(RomProject.Open(p.SourcePath))?.ReadFrom(p); }
        catch (Exception) { return null; }
    }

    public void Save(RomProject p)
    {
        if (Common.Length != CommonCount || Rare.Length != RareCount)
            throw new InvalidOperationException("Le Ramassage compte 18 objets courants et 11 objets rares.");
        var data = Overlay < 0 ? EncounterLocations.DecompressedArm9Copy(p.Rom) : (byte[])p.Rom.GetOverlay(Overlay).Clone();
        var before = (byte[])data.Clone();
        Write(data, CommonOffset, Common);
        Write(data, RareOffset, Rare);
        if (data.AsSpan().SequenceEqual(before))
            return;
        if (Overlay < 0)
        {
            p.Rom.DecompressArm9();
            data.CopyTo(p.Rom.Arm9, 0);
        }
        else
        {
            p.Rom.SetOverlay(Overlay, data);
        }
    }

    private static IEnumerable<(int Id, byte[] Data)> Modules(RomProject p)
    {
        yield return (-1, EncounterLocations.DecompressedArm9Copy(p.Rom));
        foreach (var entry in p.Rom.Arm9Overlays)
        {
            byte[] data;
            try { data = p.Rom.GetOverlay((int)entry.Id); }
            catch (Exception) { continue; }
            yield return ((int)entry.Id, data);
        }
    }

    /// <summary>Positions (2-aligned) where <paramref name="signature"/> starts, followed by valid items up to
    /// <paramref name="length"/>.</summary>
    private static List<int> Find(byte[] data, ushort[] signature, int length, int itemCount)
    {
        var result = new List<int>();
        for (int i = 0; i + length * 2 <= data.Length; i += 2)
        {
            bool match = true;
            for (int k = 0; k < signature.Length && match; k++)
                match = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i + k * 2)) == signature[k];
            if (!match)
                continue;
            for (int k = signature.Length; k < length && match; k++)
            {
                int item = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i + k * 2));
                match = item > 0 && item < itemCount;
            }
            if (match)
                result.Add(i);
        }
        return result;
    }

    private static int[] Read(byte[] data, int offset, int count) =>
        Enumerable.Range(0, count).Select(k => (int)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset + k * 2))).ToArray();

    private static void Write(byte[] data, int offset, int[] items)
    {
        for (int k = 0; k < items.Length; k++)
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset + k * 2), (ushort)items[k]);
    }
}
