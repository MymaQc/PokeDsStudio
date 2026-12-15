namespace PokeDsStudio.Core.Text;

/// <summary>A text bank (one file of the text NARC): list of editable strings.</summary>
public sealed class TextBank
{
    public List<string> Lines { get; }

    /// <summary>Gen 5: extra sections (rare) and per-entry flags, kept as is.</summary>
    internal List<List<string>> ExtraSections { get; init; } = [];
    internal List<ushort> EntryFlags { get; init; } = [];
    internal ushort Gen4Seed { get; init; }

    public TextBank(List<string> lines) => Lines = lines;

    public int Count => Lines.Count;

    public string this[int index]
    {
        get => index >= 0 && index < Lines.Count ? Lines[index] : "";
        set => Lines[index] = value;
    }
}

public interface ITextCodec
{
    TextBank Decode(ReadOnlySpan<byte> data);
    byte[] Encode(TextBank bank);
}

public static class TextCodecs
{
    public static ITextCodec ForGeneration(int generation) => generation switch
    {
        4 => Gen4TextCodec.Instance,
        5 => Gen5TextCodec.Instance,
        _ => throw new NotSupportedException($"Génération {generation} non prise en charge."),
    };
}
