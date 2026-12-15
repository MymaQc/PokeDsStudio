using System.Buffers.Binary;
using System.Text;
using PokeDsStudio.Core.Games;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Graphics;
using PokeDsStudio.Nds.Rom;

namespace PokeDsStudio.Core.Text;

/// <summary>Dialogue line wider than the message box.</summary>
/// <param name="Line">Index of the entry in the bank.</param>
/// <param name="VisualLine">Index of the displayed line within the entry (after splitting on \n, \r and \f).</param>
/// <param name="Width">Measured width in pixels.</param>
/// <param name="Text">Text of the displayed line (editable syntax).</param>
public sealed record TextOverflow(int Line, int VisualLine, int Width, string Text);

/// <summary>
/// Dialogue font read from the ROM, to preview a text as the game displays it and to measure
/// line widths (a line that is too wide overflows the message box).
/// <list type="bullet">
/// <item>Gen 4: custom format (DP <c>graphic/font.narc</c>, Platinum <c>graphic/pl_font.narc</c>,
/// HGSS <c>a/0/1/6</c>), font no. 1 ("message"): header [u32 header size][u32 offset of the width
/// table][u32 number of glyphs][u8 max width][u8 max height][u8 tiles wide][u8 tiles tall],
/// 16×16 glyphs in 8×8 tiles at 2 bits per pixel (each tile row is a little-endian u16, leftmost pixel
/// in the high bits), then one width (advance) byte per glyph. Glyph = character code − 1.</item>
/// <item>Gen 5: NFTR ("RTFN") <c>a/0/2/3</c> no. 0: FINF, CGLP, CWDH and CMAP. Peculiarity of BW and B2W2:
/// each CGLP glyph starts with its 3 width bytes (offset, drawn width, advance) followed by
/// the image (2 bits per pixel, high bits first); the CWDH does not contain these widths.</item>
/// </list>
/// Pixel values: 1 = letter, 2 = shadow, 0 and 3 = background (transparent).
/// The Platinum path could not be verified (no test ROM): if a known path is missing, the font is
/// searched for in all the ROM's NARCs.
/// </summary>
public sealed class GameFont
{
    /// <summary>Lines visible at once in the standard dialogue box.</summary>
    public const int LinesPerBox = 2;

    /// <summary>
    /// Assumed length of a name inserted by a variable (player, rival, Pokémon, item…): 7 characters,
    /// the maximum length of a player name. A Pokémon name (10 characters) or an item name may be longer.
    /// </summary>
    public const int PlaceholderNameLength = 7;

    // Gen 4 dialogue colors (DP graphic/font.narc palette no. 7: 1 = text, 2 = shadow, 15 = background).
    // With no palette identified in Gen 5, the same colors are used there (approximation).
    private static readonly byte[] s_textColor = [0x50, 0x50, 0x58, 0xFF];
    private static readonly byte[] s_shadowColor = [0xA0, 0xA0, 0xA8, 0xFF];
    private static readonly byte[] s_boxColor = [0xF8, 0xF8, 0xF8, 0xFF];
    private static readonly byte[] s_frameColor = [0x48, 0x58, 0x70, 0xFF];
    private static readonly byte[] s_variableColor = [0xB8, 0xD8, 0xF8, 0xFF];
    private static readonly byte[] s_overflowTextColor = [0xD0, 0x20, 0x20, 0xFF];
    private static readonly byte[] s_overflowShadowColor = [0xF0, 0xA0, 0xA0, 0xFF];
    private static readonly byte[] s_limitColor = [0xE0, 0x40, 0x40, 0xFF];
    private const int Padding = 8;
    private const int PageGap = 4;

    private sealed record Glyph(int Left, int Advance, int Width, int Height, byte[] Pixels);

    private readonly int _generation;
    private readonly byte[] _data;
    private readonly int _glyphCount;
    private readonly Func<int, Glyph> _decode;
    private readonly Dictionary<ushort, int>? _cmap;               // Gen 5: UTF-16 code → glyph
    private readonly Dictionary<int, Glyph> _glyphs = [];
    private readonly Dictionary<char, int> _charGlyphs = [];
    private readonly int _fallbackGlyph;

    /// <summary>Game generation (4 or 5).</summary>
    public int Generation
    {
        get
        {
            return _generation;
        }
    }

    /// <summary>File the font comes from, e.g. "graphic/font.narc[1]".</summary>
    public string Source { get; }

    /// <summary>Height of a dialogue line in pixels.</summary>
    public int Height { get; }

    /// <summary>Maximum usable width of a line in the standard dialogue box (pixels).</summary>
    public int MaxLineWidth { get; }

    /// <summary>Assumed width of a name variable (<see cref="PlaceholderNameLength"/> times the advance of
    /// "M").</summary>
    public int PlaceholderWidth { get; }

    private GameFont(int generation, string source, byte[] data, int glyphCount, int height, int maxLineWidth,
        Func<GameFont, int, Glyph> decode, Dictionary<ushort, int>? cmap)
    {
        _generation = generation;
        Source = source;
        _data = data;
        _glyphCount = glyphCount;
        Height = height;
        MaxLineWidth = maxLineWidth;
        _cmap = cmap;
        _decode = i => decode(this, i);
        _fallbackGlyph = Math.Max(0, GlyphOf('?'));
        PlaceholderWidth = PlaceholderNameLength * AdvanceOf('M');
    }

    // ------------------------------------------------------------------ Loading

    /// <summary>Loads the game's dialogue font; <c>null</c> if it cannot be found or read.</summary>
    public static GameFont? Load(RomProject p)
    {
        int maxWidth = DialogueLineWidth(p.Game);
        try
        {
            if (p.Game.Generation == 4)
            {
                // Fonts: 0 = system, 1 = message, 2 = touch screen, 3 = Unown (game indices).
                string[] paths = p.Game.Family switch
                {
                    GameFamily.DiamondPearl => ["graphic/font.narc"],
                    GameFamily.Platinum => ["graphic/pl_font.narc", "graphic/font.narc"],
                    _ => ["a/0/1/6"],
                };
                foreach (string path in paths.Where(p.Rom.FileExists))
                {
                    var narc = Narc.Parse(p.Rom.GetFile(path));
                    foreach (int index in new[] { 1, 0 })
                    {
                        if (index < narc.Count && TryGen4(narc[index], $"{path}[{index}]", maxWidth) is { } font)
                        {
                            return font;
                        }
                    }
                }

                return Scan(p, data => TryGen4(data.Data, data.Name, maxWidth));
            }

            const string Gen5Path = "a/0/2/3";
            if (p.Rom.FileExists(Gen5Path))
            {
                var narc = Narc.Parse(p.Rom.GetFile(Gen5Path));
                if (narc.Count > 0 && TryNftr(narc[0], $"{Gen5Path}[0]", maxWidth) is { } font)
                {
                    return font;
                }
            }

            return Scan(p, data => TryNftr(data.Data, data.Name, maxWidth));
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Fallback search in all the ROM's NARCs (unexpected version).</summary>
    private static GameFont? Scan(RomProject p, Func<(byte[] Data, string Name), GameFont?> tryLoad)
    {
        foreach (NitroFile file in p.Rom.FileSystem.AllFiles)
        {
            byte[] data = p.Rom.GetFile(file.Id);
            if (!Narc.IsNarc(data))
            {
                continue;
            }

            Narc narc;
            try
            {
                narc = Narc.Parse(data);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                continue;
            }
            // The dialogue font is the largest in its archive (many glyphs).
            for (int i = 0; i < narc.Count; i++)
            {
                try
                {
                    if (tryLoad((narc[i], $"{file.Path}[{i}]")) is { } font && font._glyphCount >= 400)
                    {
                        return font;
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IndexOutOfRangeException) { }
            }
        }

        return null;
    }

    private static GameFont? TryGen4(byte[] d, string source, int maxWidth)
    {
        if (d.Length < 16)
        {
            return null;
        }

        int headerSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(d);
        int widthOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(4));
        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(8));
        int tilesW = d[14];
        int tilesH = d[15];
        if (headerSize != 0x10 || count is <= 0 or > 0x10000 || tilesW == 0 || tilesH == 0 ||
            widthOffset != headerSize + count * tilesW * tilesH * 16 || d.Length < widthOffset + count)
        {
            return null;
        }

        return new GameFont(4, source, d, count, tilesH * 8, maxWidth, (font, i) =>
        {
            int w = tilesW * 8;
            int h = tilesH * 8;
            byte[] px = new byte[w * h];
            int baseOffset = headerSize + i * tilesW * tilesH * 16;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int tile = (y / 8) * tilesW + x / 8;
                    int row = BinaryPrimitives.ReadUInt16LittleEndian(font._data.AsSpan(baseOffset + tile * 16 + (y % 8) * 2));
                    px[y * w + x] = (byte)((row >> (14 - (x % 8) * 2)) & 3);
                }
            }

            return new Glyph(0, font._data[widthOffset + i], w, h, px);
        }, null);
    }

    private static GameFont? TryNftr(byte[] d, string source, int maxWidth)
    {
        if (d.Length < 0x30 || !d.AsSpan(0, 4).SequenceEqual("RTFN"u8))
        {
            return null;
        }

        int finf = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(0x0C));
        if (!d.AsSpan(finf, 4).SequenceEqual("FNIF"u8))
        {
            return null;
        }

        int cglp = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(finf + 0x10));
        int cwdh = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(finf + 0x14));
        int cmapOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(finf + 0x18));
        if (cglp < 8 || cglp + 8 > d.Length || !d.AsSpan(cglp - 8, 4).SequenceEqual("PLGC"u8))
        {
            return null;
        }

        int cellW = d[cglp];
        int cellH = d[cglp + 1];
        int cellSize = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(cglp + 2));
        int bpp = d[cglp + 6];
        int sectionSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(cglp - 4));
        int count = (sectionSize - 16) / Math.Max(1, cellSize);
        int bitmapBytes = (cellW * cellH * bpp + 7) / 8;
        if (bpp is not (1 or 2 or 4) || cellSize == 0 || count <= 0)
        {
            return null;
        }

        // BW, B2W2: 3 width bytes at the start of each glyph. Otherwise (standard NFTR): CWDH table.
        bool hasInlineWidths = cellSize == bitmapBytes + 3;
        Dictionary<int, (int Left, int Width, int Advance)> widths = [];
        if (!hasInlineWidths && cwdh >= 8 && cwdh + 8 <= d.Length && d.AsSpan(cwdh - 8, 4).SequenceEqual("HDWC"u8))
        {
            for (int block = cwdh; block >= 8 && block + 8 <= d.Length;)
            {
                int first = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(block));
                int last = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(block + 2));
                for (int g = first, e = block + 8; g <= last && e + 3 <= d.Length; g++, e += 3)
                {
                    widths[g] = ((sbyte)d[e], d[e + 1], d[e + 2]);
                }

                int next = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(block + 4));
                if (next <= block)
                {
                    break;
                }

                block = next;
            }
        }

        var cmap = new Dictionary<ushort, int>();
        for (int c = cmapOffset, guard = 0; c >= 8 && c + 12 <= d.Length && guard < 256; guard++)
        {
            int begin = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(c));
            int end = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(c + 2));
            int method = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(c + 4));
            int next = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(c + 8));
            int map = c + 12;
            switch (method)
            {
                case 0:
                {
                    int offset = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(map));
                    for (int code = begin; code <= end; code++)
                    {
                        cmap.TryAdd((ushort)code, offset + code - begin);
                    }

                    break;
                }
                case 1:
                {
                    for (int code = begin; code <= end && map + (code - begin) * 2 + 2 <= d.Length; code++)
                    {
                        int g = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(map + (code - begin) * 2));
                        if (g != 0xFFFF)
                        {
                            cmap.TryAdd((ushort)code, g);
                        }
                    }

                    break;
                }
                case 2:
                {
                    int n = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(map));
                    for (int k = 0; k < n && map + 2 + k * 4 + 4 <= d.Length; k++)
                    {
                        cmap.TryAdd(BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(map + 2 + k * 4)),
                            BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(map + 4 + k * 4)));
                    }

                    break;
                }
            }

            if (next <= c || next >= d.Length)
            {
                break;
            }

            c = next;
        }

        if (cmap.Count == 0)
        {
            return null;
        }

        // Line height: 16 pixels as in Gen 4 (two lines in a box 4 tiles tall).
        int height = Math.Max(16, (int)d[finf + 9]);
        return new GameFont(5, source, d, count, height, maxWidth, (font, i) =>
        {
            int start = cglp + 8 + i * cellSize;
            int left = 0;
            int width = cellW;
            int advance = cellW;
            if (hasInlineWidths)
            {
                left = (sbyte)font._data[start];
                width = font._data[start + 1];
                advance = font._data[start + 2];
                start += 3;
            }
            else if (widths.TryGetValue(i, out (int Left, int Width, int Advance) w))
            {
                (left, width, advance) = w;
            }

            byte[] px = new byte[cellW * cellH];
            int mask = (1 << bpp) - 1;
            for (int p = 0; p < px.Length; p++)
            {
                int bit = p * bpp;
                px[p] = (byte)((font._data[start + bit / 8] >> (8 - bpp - bit % 8)) & mask);
            }

            return new Glyph(left, advance, cellW, cellH, px);
        }, cmap);
    }

    /// <summary>
    /// Usable width of a line of the standard dialogue box, in pixels: the largest width measured on
    /// the original dialogues of the US/EU ROMs (none exceeds it, several reach it exactly, see the tests).
    /// Gen 4: 216 pixels, i.e. the 27 tiles of the message window. Gen 5: 240 pixels (30 tiles).
    /// Some other windows (HGSS radio and Pokégear, Pokédex, descriptions) are wider or narrower.
    /// </summary>
    public static int DialogueLineWidth(GameInfo game)
    {
        return game.Generation == 4 ? 216 : 240;
    }

    // ------------------------------------------------------------------ Glyphs

    private Glyph GetGlyph(int index)
    {
        if (index < 0 || index >= _glyphCount)
        {
            index = _fallbackGlyph;
        }

        if (!_glyphs.TryGetValue(index, out Glyph? glyph))
        {
            _glyphs[index] = glyph = _decode(index);
        }

        return glyph;
    }

    /// <summary>Glyph of a character, -1 if it does not exist in the font.</summary>
    private int GlyphOf(char c)
    {
        if (_charGlyphs.TryGetValue(c, out int g))
        {
            return g;
        }

        g = -1;
        if (_cmap is not null)
        {
            // ♂ and ♀ are stored under game-specific codes (see Gen5TextCodec).
            ushort code = c switch { '♂' => 0x246D, '♀' => 0x246E, _ => c };
            if (_cmap.TryGetValue(code, out int i) || _cmap.TryGetValue(c, out i))
            {
                g = i;
            }
        }
        else
        {
            var sb = new StringBuilder();
            TextSyntax.AppendChar(sb, c);
            try
            {
                ushort[] codes = Gen4TextCodec.Instance.StringToChars(sb.ToString());
                if (codes.Length >= 1 && codes[0] >= 1 && codes[0] <= _glyphCount)
                {
                    g = codes[0] - 1;
                }
            }
            catch (FormatException) { }
        }

        _charGlyphs[c] = g;
        return g;
    }

    private int GlyphOfRaw(ushort code)
    {
        if (_cmap is not null)
        {
            return _cmap.TryGetValue(code, out int g) ? g : -1;
        }

        return code >= 1 && code <= _glyphCount ? code - 1 : -1;
    }

    private int AdvanceOf(char c)
    {
        return GetGlyph(GlyphOf(c) is >= 0 and var g ? g : _fallbackGlyph).Advance;
    }

    /// <summary>Does the character exist in the font?</summary>
    public bool HasGlyph(char c)
    {
        return GlyphOf(c) >= 0;
    }

    // ------------------------------------------------------------------ Layout

    private enum ItemKind
    {
        Glyph,
        Variable,
    }

    private readonly record struct Item(ItemKind Kind, int X, int Width, Glyph? Glyph);

    private sealed record LaidLine(List<Item> Items, int Width);

    /// <summary>Displayed width of a variable, 0 for a command with no display (color, wait…).</summary>
    private int CommandWidth(TextSyntax.CommandToken cmd)
    {
        int id = cmd.Id;
        int digit = AdvanceOf('0');
        if (_generation == 4)
        {
            if (id is >= 0x0132 and <= 0x0139)
            {
                return (id - 0x0131) * digit;            // number: 0x0132 = 1 digit … 0x0139 = 8 digits
            }

            return id is >= 0x0100 and <= 0x01FF ? PlaceholderWidth : 0;
        }

        if (id is >= 0x0200 and <= 0x02FF)
        {
            return Math.Min(id - 0x01FF, 10) * digit;    // number: 0x0200 = 1 digit … 0x0206 = 7 digits
        }

        return id is >= 0x0100 and <= 0x01FF ? PlaceholderWidth : 0;
    }

    /// <summary>Horizontal positioning command (tab): new x position, or null.</summary>
    private int? CommandX(TextSyntax.CommandToken cmd)
    {
        return cmd.Params.Length > 0 && ((_generation == 4 && cmd.Id == 0x0203) || (_generation == 5 && cmd.Id == 0xBD05))
            ? cmd.Params[0] : null;
    }

    /// <summary>Lays out a displayed line (without \n, \r or \f).</summary>
    private LaidLine LayoutLine(string line)
    {
        var items = new List<Item>();
        int x = 0;
        int right = 0;
        IEnumerable<TextSyntax.Token> tokens;
        try
        {
            tokens = TextSyntax.Parse(line).ToList();
        }
        catch (FormatException)
        {
            tokens = line.Select(c => (TextSyntax.Token)new TextSyntax.CharToken(c));
        }

        foreach (TextSyntax.Token token in tokens)
        {
            switch (token)
            {
                case TextSyntax.CharToken(var c):
                {
                    int g = GlyphOf(c);
                    Glyph glyph = GetGlyph(g >= 0 ? g : _fallbackGlyph);
                    items.Add(new Item(ItemKind.Glyph, x, glyph.Advance, glyph));
                    x += glyph.Advance;
                    break;
                }
                case TextSyntax.RawToken(var code):
                {
                    int g = GlyphOfRaw(code);
                    if (g < 0)
                    {
                        break;   // unknown control code: nothing displayed
                    }

                    Glyph glyph = GetGlyph(g);
                    items.Add(new Item(ItemKind.Glyph, x, glyph.Advance, glyph));
                    x += glyph.Advance;
                    break;
                }
                case TextSyntax.CommandToken cmd:
                {
                    if (CommandX(cmd) is { } newX)
                    {
                        x = newX;
                        break;
                    }

                    int w = CommandWidth(cmd);
                    if (w > 0)
                    {
                        items.Add(new Item(ItemKind.Variable, x, w, null));
                        x += w;
                    }

                    break;
                }
            }

            right = Math.Max(right, x);
        }

        return new LaidLine(items, right);
    }

    /// <summary>
    /// Width in pixels of a displayed line. Variables count as <see cref="PlaceholderWidth"/>
    /// (names) or one digit per position (numbers); color, wait… commands do not count.
    /// If the text contains line breaks, returns the width of the widest line.
    /// </summary>
    public int MeasureWidth(string line)
    {
        return SplitLines(line).Select(l => LayoutLine(l).Width).DefaultIfEmpty(0).Max();
    }

    /// <summary>
    /// Splits a text into displayed lines on \n, \r (scroll) and \f (new box).
    /// In Gen 5, \r and \f are followed by a \n in the original texts: this pair counts as a single break.
    /// </summary>
    public static List<string> SplitLines(string text)
    {
        return SplitPages(text).SelectMany(p => p).ToList();
    }

    /// <summary>
    /// Splits a text into successive boxes: \n moves to the next line, \r (scroll after a button press) and \f
    /// (cleared box) start a new box. Simplification for \r: in game, the last line moves up
    /// one notch instead of disappearing; the preview simply shows the rest in a new box.
    /// </summary>
    public static List<List<string>> SplitPages(string text)
    {
        var pages = new List<List<string>>();
        var page = new List<string>();
        var current = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '{')
            {
                int end = text.IndexOf('}', i);
                end = end < 0 ? text.Length - 1 : end;
                current.Append(text, i, end - i + 1);
                i = end;
                continue;
            }

            if (c != '\\' || i + 1 >= text.Length)
            {
                current.Append(c);
                continue;
            }

            char n = text[i + 1];
            if (n is not ('n' or 'r' or 'f'))
            {
                current.Append(c).Append(n);
                i++;
                continue;
            }

            i++;
            page.Add(current.ToString());
            current.Clear();
            if (n == 'n')
            {
                continue;
            }
            // \r or \f: new box; in Gen 5, the \n that follows is part of the same break.
            if (i + 2 < text.Length && text[i + 1] == '\\' && text[i + 2] == 'n')
            {
                i += 2;
            }

            pages.Add(page);
            page = [];
        }
        // Text ended by \r or \f: the next box displays nothing more.
        if (current.Length > 0 || page.Count > 0)
        {
            page.Add(current.ToString());
            pages.Add(page);
        }

        if (pages.Count == 0)
        {
            pages.Add([""]);
        }

        return pages;
    }

    /// <summary>Displayed lines wider than the dialogue box, for all the entries of a bank.</summary>
    public IEnumerable<TextOverflow> FindOverflows(TextBank bank)
    {
        return FindOverflows(bank, MaxLineWidth);
    }

    /// <summary>
    /// Displayed lines wider than <paramref name="maxWidth"/> pixels. Trailing spaces are ignored:
    /// being invisible, they do not overflow (some unused entries contain only spaces).
    /// </summary>
    public IEnumerable<TextOverflow> FindOverflows(TextBank bank, int maxWidth)
    {
        for (int i = 0; i < bank.Count; i++)
        {
            List<string> lines = SplitLines(bank[i]);
            for (int l = 0; l < lines.Count; l++)
            {
                int w = LayoutLine(lines[l].TrimEnd(' ', '　')).Width;
                if (w > maxWidth)
                {
                    yield return new TextOverflow(i, l, w, lines[l]);
                }
            }
        }
    }

    // ------------------------------------------------------------------ Rendering

    /// <summary>
    /// Draws a text in dialogue boxes (one per box displayed by the game, stacked vertically).
    /// Variables are light blue rectangles; whatever exceeds <see cref="MaxLineWidth"/> is in red,
    /// the limit being marked by a red line.
    /// </summary>
    public RgbaImage Render(string text, int maxPages = int.MaxValue)
    {
        var pages = SplitPages(text).Take(Math.Max(1, maxPages))
            .Select(p => p.Select(LayoutLine).ToList()).ToList();
        int widest = pages.SelectMany(p => p).Select(l => l.Width).DefaultIfEmpty(0).Max();
        int innerW = Math.Max(MaxLineWidth, widest);
        int boxW = innerW + Padding * 2;
        var boxHeights = pages.Select(p => Math.Max(LinesPerBox, p.Count) * Height + Padding * 2).ToList();
        int imgH = boxHeights.Sum() + PageGap * (pages.Count - 1);
        byte[] px = new byte[boxW * imgH * 4];

        void Set(int x, int y, byte[] color)
        {
            if (x < 0 || y < 0 || x >= boxW || y >= imgH)
            {
                return;
            }

            color.CopyTo(px, (y * boxW + x) * 4);
        }

        int top = 0;
        for (int pi = 0; pi < pages.Count; pi++)
        {
            int h = boxHeights[pi];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < boxW; x++)
                {
                    bool isFrame = x < 2 || y < 2 || x >= boxW - 2 || y >= h - 2;
                    Set(x, top + y, isFrame ? s_frameColor : s_boxColor);
                }
            }

            if (widest > MaxLineWidth)
            {
                for (int y = 2; y < h - 2; y++)
                {
                    Set(Padding + MaxLineWidth, top + y, s_limitColor);
                }
            }

            for (int li = 0; li < pages[pi].Count; li++)
            {
                int ox = Padding;
                int oy = top + Padding + li * Height;
                foreach (Item item in pages[pi][li].Items)
                {
                    if (item.Kind == ItemKind.Variable)
                    {
                        for (int y = 3; y < Height - 3; y++)
                        {
                            for (int x = 0; x < item.Width - 1; x++)
                            {
                                Set(ox + item.X + x, oy + y, s_variableColor);
                            }
                        }

                        continue;
                    }

                    Glyph g = item.Glyph!;
                    for (int y = 0; y < g.Height; y++)
                    {
                        for (int x = 0; x < g.Width; x++)
                        {
                            int v = g.Pixels[y * g.Width + x];
                            if (v is not (1 or 2))
                            {
                                continue;
                            }

                            int dx = item.X + g.Left + x;
                            bool isOverflowing = dx >= MaxLineWidth;
                            Set(ox + dx, oy + y, v == 1 ? (isOverflowing ? s_overflowTextColor : s_textColor)
                                                        : (isOverflowing ? s_overflowShadowColor : s_shadowColor));
                        }
                    }
                }
            }

            top += h + PageGap;
        }

        return new RgbaImage(boxW, imgH, px);
    }
}
