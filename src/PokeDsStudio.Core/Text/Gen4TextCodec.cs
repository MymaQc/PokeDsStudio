using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace PokeDsStudio.Core.Text;

/// <summary>
/// Gen 4 text (DPPt/HGSS). File: [u16 count][u16 seed], encrypted table (offset, length),
/// then encrypted 16-bit character strings, encoded with a proprietary table.
/// </summary>
public sealed class Gen4TextCodec : ITextCodec
{
    /// <summary>Shared instance of the Gen 4 text codec.</summary>
    public static readonly Gen4TextCodec Instance = new();

    private const ushort Terminator = 0xFFFF;
    private const ushort CommandMarker = 0xFFFE;
    private const ushort CompressedMarker = 0xF100;
    private const ushort NewLine = 0xE000;
    private const ushort Scroll = 0x25BC;
    private const ushort Clear = 0x25BD;

    private readonly Dictionary<ushort, char> _decode = [];
    private readonly Dictionary<char, ushort> _encode = [];

    private Gen4TextCodec()
    {
        using (Stream stream = typeof(Gen4TextCodec).Assembly
            .GetManifestResourceStream("PokeDsStudio.Core.Resources.gen4_charmap.txt")
            ?? throw new InvalidOperationException("Table de caractères Gen 4 introuvable."))
        {
            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                while (reader.ReadLine() is { } line)
                {
                    if (line.Length < 6 || line[0] == '#' || line[4] != '=')
                    {
                        continue;
                    }

                    string value = line[5..];
                    if (value.Length != 1)
                    {
                        continue;   // characters outside the BMP (none in practice) are ignored
                    }

                    ushort code = ushort.Parse(line.AsSpan(0, 4), NumberStyles.HexNumber);
                    _decode[code] = value[0];
                    _encode.TryAdd(value[0], code);   // in case of duplicates, the first code wins
                }

                // Input aliases: keyboard characters missing from the game's font.
                _encode.TryAdd('\'', _encode['’']);
                _encode.TryAdd('"', _encode['”']);
                _encode.TryAdd('«', _encode['《']);
                _encode.TryAdd('»', _encode['》']);
            }
        }
    }

    /// <summary>True if the character exists in the Gen 4 character table.</summary>
    public bool CanEncode(char c)
    {
        return _encode.ContainsKey(c);
    }

    /// <inheritdoc />
    public TextBank Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
        {
            return new TextBank([]);
        }

        int count = BinaryPrimitives.ReadUInt16LittleEndian(data);
        ushort seed = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
        int baseKey = (seed * 0x2FD) & 0xFFFF;

        var lines = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            uint k = (uint)((baseKey * (i + 1)) & 0xFFFF);
            uint key = k | k << 16;
            int offset = (int)(BinaryPrimitives.ReadUInt32LittleEndian(data[(4 + i * 8)..]) ^ key);
            int length = (int)(BinaryPrimitives.ReadUInt32LittleEndian(data[(8 + i * 8)..]) ^ key);
            if (offset < 0 || length < 0 || offset + length * 2L > data.Length)
            {
                throw new InvalidDataException($"Entrée de texte {i} invalide.");
            }

            ushort[] chars = new ushort[length];
            int charKey = (0x91BD3 * (i + 1)) & 0xFFFF;
            for (int c = 0; c < length; c++)
            {
                chars[c] = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(data[(offset + c * 2)..]) ^ charKey);
                charKey = (charKey + 0x493D) & 0xFFFF;
            }

            lines.Add(CharsToString(chars));
        }

        return new TextBank(lines) { Gen4Seed = seed };
    }

    /// <inheritdoc />
    public byte[] Encode(TextBank bank)
    {
        int count = bank.Lines.Count;
        var encoded = bank.Lines.Select(StringToChars).ToList();
        int tableSize = 4 + count * 8;
        int total = tableSize + encoded.Sum(e => e.Length * 2);

        byte[] data = new byte[total];
        ushort seed = bank.Gen4Seed;
        BinaryPrimitives.WriteUInt16LittleEndian(data, (ushort)count);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), seed);
        int baseKey = (seed * 0x2FD) & 0xFFFF;

        int offset = tableSize;
        for (int i = 0; i < count; i++)
        {
            uint k = (uint)((baseKey * (i + 1)) & 0xFFFF);
            uint key = k | k << 16;
            ushort[] chars = encoded[i];
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4 + i * 8), (uint)offset ^ key);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8 + i * 8), (uint)chars.Length ^ key);

            int charKey = (0x91BD3 * (i + 1)) & 0xFFFF;
            for (int c = 0; c < chars.Length; c++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset + c * 2), (ushort)(chars[c] ^ charKey));
                charKey = (charKey + 0x493D) & 0xFFFF;
            }

            offset += chars.Length * 2;
        }

        return data;
    }

    internal string CharsToString(ReadOnlySpan<ushort> chars)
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
                case Scroll:
                {
                    sb.Append(@"\r");
                    break;
                }
                case Clear:
                {
                    sb.Append(@"\f");
                    break;
                }
                case CommandMarker when i + 2 < chars.Length:
                {
                    ushort id = chars[++i];
                    int argc = Math.Min(chars[++i], chars.Length - i - 1);
                    TextSyntax.AppendCommand(sb, id, chars.Slice(i + 1, argc));
                    i += argc;
                    break;
                }
                case CompressedMarker:
                {
                    AppendCompressed(sb, chars[(i + 1)..]);
                    return sb.ToString();
                }
                default:
                {
                    AppendCode(sb, c);
                    break;
                }
            }
        }

        return sb.ToString();
    }

    private void AppendCode(StringBuilder sb, ushort code)
    {
        // A code is displayed as a character only if it re-encodes identically (round trip guaranteed).
        if (_decode.TryGetValue(code, out char ch) && _encode[ch] == code)
        {
            TextSyntax.AppendChar(sb, ch);
        }
        else
        {
            TextSyntax.AppendRaw(sb, code);
        }
    }

    /// <summary>
    /// "Compressed" strings (trainer names…): 9-bit characters packed into words
    /// of which only the low 15 bits are used.
    /// </summary>
    private void AppendCompressed(StringBuilder sb, ReadOnlySpan<ushort> words)
    {
        int container = 0;
        int bits = 0;
        foreach (ushort w in words)
        {
            container |= (w & 0x7FFF) << bits;
            bits += 15;
            while (bits >= 9)
            {
                int v = container & 0x1FF;
                container >>= 9;
                bits -= 9;
                if (v == 0x1FF)
                {
                    return;
                }

                AppendCode(sb, (ushort)v);
            }
        }
    }

    internal ushort[] StringToChars(string text)
    {
        var result = new List<ushort>(text.Length + 1);
        foreach (TextSyntax.Token token in TextSyntax.Parse(text))
        {
            switch (token)
            {
                case TextSyntax.CharToken(var ch):
                {
                    if (!_encode.TryGetValue(ch, out ushort code))
                    {
                        throw new FormatException($"Caractère « {ch} » impossible à encoder en Gen 4.");
                    }

                    result.Add(code);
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
                    result.Add(Scroll);
                    break;
                }
                case TextSyntax.ClearToken:
                {
                    result.Add(Clear);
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
