namespace PokeDsStudio.Core.Text;

/// <summary>A text bank (one file of the text NARC): list of editable strings.</summary>
public sealed class TextBank
{
    /// <summary>Editable strings of the bank, in file order.</summary>
    public List<string> Lines { get; }

    /// <summary>Gen 5: extra sections (rare) and per-entry flags, kept as is.</summary>
    internal List<List<string>> ExtraSections { get; init; } = [];
    internal List<ushort> EntryFlags { get; init; } = [];
    internal ushort Gen4Seed { get; init; }

    /// <summary>Creates a text bank from a list of strings, which is used directly without copying.</summary>
    public TextBank(List<string> lines)
    {
        Lines = lines;
    }

    /// <summary>Number of strings in the bank.</summary>
    public int Count
    {
        get
        {
            return Lines.Count;
        }
    }

    /// <summary>String at the index, or an empty string when reading an out-of-range index.</summary>
    public string this[int index]
    {
        get
        {
            return index >= 0 && index < Lines.Count ? Lines[index] : "";
        }
        set
        {
            Lines[index] = value;
        }
    }
}

/// <summary>Converter between binary text files and text banks.</summary>
public interface ITextCodec
{
    /// <summary>Decodes a binary text file into a text bank.</summary>
    TextBank Decode(ReadOnlySpan<byte> data);

    /// <summary>Encodes a text bank into the binary text file format.</summary>
    byte[] Encode(TextBank bank);
}

/// <summary>Provides the text codec of each game generation.</summary>
public static class TextCodecs
{
    /// <summary>
    /// Returns the codec for generation 4 or 5, and throws NotSupportedException for any other generation.
    /// </summary>
    public static ITextCodec ForGeneration(int generation)
    {
        return generation switch
        {
            4 => Gen4TextCodec.Instance,
            5 => Gen5TextCodec.Instance,
            _ => throw new NotSupportedException($"Génération {generation} non prise en charge."),
        };
    }
}
