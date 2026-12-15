using System.Globalization;
using System.Text;

namespace PokeDsStudio.Core.Text;

/// <summary>
/// Editable representation of the game's text, common to Gen 4 and 5:
/// <list type="bullet">
/// <item><c>\n</c> line break, <c>\r</c> scroll (wait for a button press), <c>\f</c> new box</item>
/// <item><c>{0100:0001,0000}</c> command (variable, color…): ID and parameters in hexadecimal</item>
/// <item><c>\x1234</c> raw code with no known character; <c>\\</c>, <c>\{</c>, <c>\}</c> for literal characters</item>
/// </list>
/// </summary>
public static class TextSyntax
{
    /// <summary>Base type of the elements of an editable text.</summary>
    public abstract record Token;

    /// <summary>Token for a normal displayable character.</summary>
    public sealed record CharToken(char Value) : Token;

    /// <summary>Token for a raw character code with no known character.</summary>
    public sealed record RawToken(ushort Code) : Token;

    /// <summary>Token for a line break.</summary>
    public sealed record NewLineToken : Token;

    /// <summary>Token for a scroll, waiting for a button press.</summary>
    public sealed record ScrollToken : Token;

    /// <summary>Token for a new text box.</summary>
    public sealed record ClearToken : Token;

    /// <summary>Token for a command such as a variable or a color, with its identifier and parameters.</summary>
    public sealed record CommandToken(ushort Id, ushort[] Params) : Token;

    /// <summary>Appends a character to the text, escaping the backslash and the braces.</summary>
    public static void AppendChar(StringBuilder sb, char c)
    {
        switch (c)
        {
            case '\\':
            {
                sb.Append(@"\\");
                break;
            }
            case '{':
            {
                sb.Append(@"\{");
                break;
            }
            case '}':
            {
                sb.Append(@"\}");
                break;
            }
            default:
            {
                sb.Append(c);
                break;
            }
        }
    }

    /// <summary>Appends a raw character code as a backslash, x and four hexadecimal digits.</summary>
    public static void AppendRaw(StringBuilder sb, ushort code)
    {
        sb.Append(@"\x").Append(code.ToString("X4"));
    }

    /// <summary>Appends a command as its identifier and parameters in hexadecimal between braces.</summary>
    public static void AppendCommand(StringBuilder sb, ushort id, ReadOnlySpan<ushort> args)
    {
        sb.Append('{').Append(id.ToString("X4"));
        for (int i = 0; i < args.Length; i++)
        {
            sb.Append(i == 0 ? ':' : ',').Append(args[i].ToString("X4"));
        }

        sb.Append('}');
    }

    /// <summary>
    /// Splits an editable text into tokens: characters, line breaks, scrolls, new boxes, raw codes and commands.
    /// </summary>
    public static IEnumerable<Token> Parse(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                char n = text[++i];
                switch (n)
                {
                    case 'n':
                    {
                        yield return new NewLineToken();
                        break;
                    }
                    case 'r':
                    {
                        yield return new ScrollToken();
                        break;
                    }
                    case 'f':
                    {
                        yield return new ClearToken();
                        break;
                    }
                    case 'x' when i + 4 < text.Length &&
                        ushort.TryParse(text.AsSpan(i + 1, 4), NumberStyles.HexNumber, null, out ushort code):
                    {
                        yield return new RawToken(code);
                        i += 4;
                        break;
                    }
                    default:
                    {
                        yield return new CharToken(n);
                        break;
                    }
                }
            }
            else if (c == '{')
            {
                int end = text.IndexOf('}', i);
                if (end < 0)
                {
                    throw new FormatException($"Commande non fermée dans « {text} ».");
                }

                yield return ParseCommand(text[(i + 1)..end]);
                i = end;
            }
            else
            {
                yield return new CharToken(c);
            }
        }
    }

    private static CommandToken ParseCommand(string body)
    {
        string[] parts = body.Split(':', 2);
        ushort id = ushort.Parse(parts[0].Trim(), NumberStyles.HexNumber);
        ushort[] args = parts.Length > 1 && parts[1].Length > 0
            ? parts[1].Split(',').Select(p => ushort.Parse(p.Trim(), NumberStyles.HexNumber)).ToArray()
            : [];
        return new CommandToken(id, args);
    }
}
