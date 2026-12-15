using System.Buffers.Binary;
using System.Text;

namespace PokeDsStudio.Core.Text;

/// <summary>
/// Gen 5 text (BW, B2W2). File: [u16 sections][u16 entries][u32 size][u32 0][u32 section offsets],
/// each section: [u32 size] + table (u32 offset, u16 length, u16 flags) + encrypted UTF-16 strings.
/// </summary>
public sealed class Gen5TextCodec : ITextCodec
{
    /// <summary>Shared instance of the Gen 5 text codec.</summary>
    public static readonly Gen5TextCodec Instance = new();

    private const ushort Terminator = 0xFFFF;
    private const ushort NewLine = 0xFFFE;
    private const ushort CommandMarker = 0xF000;
    private const ushort CompressedMarker = 0xF100;
    private const ushort ScrollCommand = 0xBE01;
    private const ushort ClearCommand = 0xBE00;
    private const ushort MaleCode = 0x246D;
    private const ushort FemaleCode = 0x246E;

    private Gen5TextCodec() { }

    /// <inheritdoc />
    public TextBank Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            return new TextBank([]);
        }

        int sectionCount = BinaryPrimitives.ReadUInt16LittleEndian(data);
        int entryCount = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
        var sections = new List<List<string>>(sectionCount);
        var flags = new List<ushort>(entryCount);

        for (int s = 0; s < sectionCount; s++)
        {
            int sectionOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(data[(12 + s * 4)..]);
            var lines = new List<string>(entryCount);
            for (int e = 0; e < entryCount; e++)
            {
                int entry = sectionOffset + 4 + e * 8;
                int offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(data[entry..]);
                int length = BinaryPrimitives.ReadUInt16LittleEndian(data[(entry + 4)..]);
                if (s == 0)
                {
                    flags.Add(BinaryPrimitives.ReadUInt16LittleEndian(data[(entry + 6)..]));
                }

                int start = sectionOffset + offset;
                if (start + length * 2L > data.Length)
                {
                    throw new InvalidDataException($"Entrée de texte {e} invalide.");
                }

                ushort[] chars = new ushort[length];
                for (int c = 0; c < length; c++)
                {
                    chars[c] = BinaryPrimitives.ReadUInt16LittleEndian(data[(start + c * 2)..]);
                }

                Decrypt(chars);
                lines.Add(CharsToString(chars));
            }

            sections.Add(lines);
        }

        if (sections.Count == 0)
        {
            return new TextBank([]);
        }

        return new TextBank(sections[0]) { ExtraSections = sections.Skip(1).ToList(), EntryFlags = flags };
    }

    /// <inheritdoc />
    public byte[] Encode(TextBank bank)
    {
        var sections = new List<List<string>> { bank.Lines };
        sections.AddRange(bank.ExtraSections);
        int entryCount = bank.Lines.Count;

        var encodedSections = new List<byte[]>();
        foreach (List<string> lines in sections)
        {
            if (lines.Count != entryCount)
            {
                throw new InvalidOperationException("Toutes les sections doivent avoir le même nombre d'entrées.");
            }

            var encoded = lines.Select((l, i) => Encrypt(StringToChars(l), i)).ToList();
            int tableSize = 4 + entryCount * 8;
            // As in the games: contiguous strings (2-byte aligned), section padded to 4 bytes.
            int size = Align4(tableSize + encoded.Sum(e => e.Length * 2));
            byte[] sec = new byte[size];
            BinaryPrimitives.WriteUInt32LittleEndian(sec, (uint)size);
            int offset = tableSize;
            for (int i = 0; i < entryCount; i++)
            {
                ushort[] chars = encoded[i];
                BinaryPrimitives.WriteUInt32LittleEndian(sec.AsSpan(4 + i * 8), (uint)offset);
                BinaryPrimitives.WriteUInt16LittleEndian(sec.AsSpan(8 + i * 8), (ushort)chars.Length);
                ushort f = i < bank.EntryFlags.Count ? bank.EntryFlags[i] : (ushort)0;
                BinaryPrimitives.WriteUInt16LittleEndian(sec.AsSpan(10 + i * 8), f);
                for (int c = 0; c < chars.Length; c++)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(sec.AsSpan(offset + c * 2), chars[c]);
                }

                offset += chars.Length * 2;
            }

            encodedSections.Add(sec);
        }

        int headerSize = 12 + sections.Count * 4;
        int total = headerSize + encodedSections.Sum(s => s.Length);
        byte[] data = new byte[total];
        BinaryPrimitives.WriteUInt16LittleEndian(data, (ushort)sections.Count);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), (ushort)entryCount);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)encodedSections.Max(s => s.Length));
        int pos = headerSize;
        for (int s = 0; s < encodedSections.Count; s++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(12 + s * 4), (uint)pos);
            encodedSections[s].CopyTo(data, pos);
            pos += encodedSections[s].Length;
        }

        return data;
    }

    private static int Align4(int v)
    {
        return (v + 3) & ~3;
    }

    /// <summary>The key is deduced from the last character (always 0xFFFF in clear), then the string is worked
    /// backwards.</summary>
    private static void Decrypt(Span<ushort> chars)
    {
        if (chars.IsEmpty)
        {
            return;
        }

        ushort key = (ushort)(chars[^1] ^ 0xFFFF);
        for (int i = chars.Length - 1; i >= 0; i--)
        {
            chars[i] ^= key;
            key = (ushort)((key >> 3) | (key << 13));
        }
    }

    private static ushort[] Encrypt(ushort[] chars, int index)
    {
        ushort[] result = (ushort[])chars.Clone();
        ushort key = (ushort)(0x7C89 + index * 0x2983);
        for (int i = 0; i < result.Length; i++)
        {
            result[i] ^= key;
            key = (ushort)((key << 3) | (key >> 13));
        }

        return result;
    }

    internal static string CharsToString(ReadOnlySpan<ushort> chars)
    {
        var sb = new StringBuilder(chars.Length);
        for (int i = 0; i < chars.Length; i++)
        {
            ushort c = chars[i];
            switch (c)
            {
                case Terminator:
                {
                    return sb.ToString();
                }
                case NewLine:
                {
                    sb.Append(@"\n");
                    break;
                }
                case CommandMarker when i + 2 < chars.Length:
                {
                    ushort id = chars[++i];
                    int argc = Math.Min(chars[++i], chars.Length - i - 1);
                    if (argc == 0 && id == ScrollCommand)
                    {
                        sb.Append(@"\r");
                    }
                    else if (argc == 0 && id == ClearCommand)
                    {
                        sb.Append(@"\f");
                    }
                    else
                    {
                        TextSyntax.AppendCommand(sb, id, chars.Slice(i + 1, argc));
                    }

                    i += argc;
                    break;
                }
                case CompressedMarker:
                {
                    AppendCompressed(sb, chars[(i + 1)..]);
                    return sb.ToString();
                }
                case MaleCode:
                {
                    sb.Append('♂');
                    break;
                }
                case FemaleCode:
                {
                    sb.Append('♀');
                    break;
                }
                default:
                {
                    if (c is '♂' or '♀' || char.IsSurrogate((char)c) || c < 0x20)
                    {
                        TextSyntax.AppendRaw(sb, c);
                    }
                    else
                    {
                        TextSyntax.AppendChar(sb, (char)c);
                    }

                    break;
                }
            }
        }

        return sb.ToString();
    }

    private static void AppendCompressed(StringBuilder sb, ReadOnlySpan<ushort> words)
    {
        int container = 0;
        int bits = 0;
        foreach (ushort w in words)
        {
            container |= w << bits;
            bits += 16;
            while (bits >= 9)
            {
                int v = container & 0x1FF;
                container >>= 9;
                bits -= 9;
                if (v == 0x1FF)
                {
                    return;
                }

                TextSyntax.AppendChar(sb, (char)v);
            }
        }
    }

    internal static ushort[] StringToChars(string text)
    {
        var result = new List<ushort>(text.Length + 1);
        foreach (TextSyntax.Token token in TextSyntax.Parse(text))
        {
            switch (token)
            {
                case TextSyntax.CharToken(var ch):
                {
                    result.Add(ch switch { '♂' => MaleCode, '♀' => FemaleCode, _ => ch });
                    break;
                }
                case TextSyntax.RawToken(var raw):
                {
                    result.Add(raw);
                    break;
                }
                case TextSyntax.NewLineToken:
                {
                    result.Add(NewLine);
                    break;
                }
                case TextSyntax.ScrollToken:
                {
                    result.AddRange([CommandMarker, ScrollCommand, 0]);
                    break;
                }
                case TextSyntax.ClearToken:
                {
                    result.AddRange([CommandMarker, ClearCommand, 0]);
                    break;
                }
                case TextSyntax.CommandToken(var id, var args):
                {
                    result.Add(CommandMarker);
                    result.Add(id);
                    result.Add((ushort)args.Length);
                    result.AddRange(args);
                    break;
                }
            }
        }

        result.Add(Terminator);
        return result.ToArray();
    }
}
