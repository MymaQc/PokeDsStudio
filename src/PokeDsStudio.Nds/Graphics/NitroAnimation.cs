using System.Buffers.Binary;

namespace PokeDsStudio.Nds.Graphics;

/// <summary>An image piece ("OBJ") of a cell. X and Y are those of the piece itself, with the doubled box already
/// removed.</summary>
public sealed record CellPiece(int X, int Y, int Width, int Height, int Tile, bool IsFlippedX, bool IsFlippedY, int Palette);

/// <summary>Cells (NCER): each one assembles several pieces of the same sheet.</summary>
public sealed class Ncer
{
    /// <summary>Cells of the file, each one an array of pieces.</summary>
    public List<CellPiece[]> Cells { get; } = [];

    /// <summary>True if the data starts with the NCER signature.</summary>
    public static bool IsNcer(ReadOnlySpan<byte> d)
    {
        return d.Length >= 0x30 && d[..4].SequenceEqual("RECN"u8);
    }

    /// <summary>Width and height by shape (square, wide, tall) and size.</summary>
    internal static readonly (int W, int H)[,] s_sizes =
    {
        { (8, 8), (16, 16), (32, 32), (64, 64) },
        { (16, 8), (32, 8), (32, 16), (64, 32) },
        { (8, 16), (8, 32), (16, 32), (32, 64) },
    };

    /// <summary>Parses NCER bytes into cells, and throws InvalidDataException if the data is not a NCER.</summary>
    public static Ncer Parse(ReadOnlySpan<byte> d)
    {
        if (!IsNcer(d))
        {
            throw new InvalidDataException("Ce fichier n'est pas un NCER.");
        }

        const int B = 0x18;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(d[B..]);
        int entry = (BinaryPrimitives.ReadUInt16LittleEndian(d[(B + 2)..]) & 1) != 0 ? 16 : 8;
        int cells = B + (int)BinaryPrimitives.ReadUInt32LittleEndian(d[(B + 4)..]);
        int pieces = cells + count * entry;
        var result = new Ncer();
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> c = d[(cells + i * entry)..];
            int n = BinaryPrimitives.ReadUInt16LittleEndian(c);
            int at = pieces + (int)BinaryPrimitives.ReadUInt32LittleEndian(c[4..]);
            var list = new CellPiece[n];
            for (int j = 0; j < n; j++)
            {
                int a0 = BinaryPrimitives.ReadUInt16LittleEndian(d[(at + j * 6)..]);
                int a1 = BinaryPrimitives.ReadUInt16LittleEndian(d[(at + j * 6 + 2)..]);
                int a2 = BinaryPrimitives.ReadUInt16LittleEndian(d[(at + j * 6 + 4)..]);
                (int w, int h) = s_sizes[Math.Min(a0 >> 14, 2), a1 >> 14];
                int x = (a1 & 0x1FF) >= 256 ? (a1 & 0x1FF) - 512 : a1 & 0x1FF;
                int y = (sbyte)(a0 & 0xFF);
                bool isAffine = (a0 & 0x100) != 0;
                if (isAffine && (a0 & 0x200) != 0)
                {
                    // Doubled box: the piece is in the center.
                    x += w / 2;
                    y += h / 2;
                }

                list[j] = new CellPiece(x, y, w, h, a2 & 0x3FF, !isAffine && (a1 & 0x1000) != 0, !isAffine && (a1 & 0x2000) != 0, a2 >> 12);
            }

            result.Cells.Add(list);
        }

        return result;
    }
}

/// <summary>An animation frame: cell (or multi-cell) no., transform and duration in 1/60 s.</summary>
public sealed record AnimationFrame(int Index, double Rotation, double ScaleX, double ScaleY, int X, int Y, int Duration);

/// <summary>A sequence of frames. <see cref="LoopStart"/>: frame where the loop resumes.</summary>
public sealed record AnimationSequence(AnimationFrame[] Frames, int LoopStart, int PlayMode)
{
    /// <summary>Total duration of the sequence, the sum of the durations of its frames.</summary>
    public int Length
    {
        get
        {
            return Frames.Sum(f => f.Duration);
        }
    }

    /// <summary>Frame displayed after <paramref name="time"/> sixtieths of a second, the sequence always being replayed
    /// in a loop.</summary>
    public AnimationFrame? At(int time)
    {
        int total = Length;
        if (Frames.Length == 0)
        {
            return null;
        }

        if (total <= 0)
        {
            return Frames[0];
        }

        int start = Math.Clamp(LoopStart, 0, Frames.Length - 1);
        int intro = Frames.Take(start).Sum(f => f.Duration);
        int loop = total - intro;
        if (time >= total)
        {
            if (PlayMode is 1)
            {
                return Frames[^1]; // played only once
            }

            if (PlayMode is 3 or 4)
            {
                // Round trip.
                int t = (time - intro) % Math.Max(1, loop * 2);
                time = intro + (t < loop ? t : loop * 2 - 1 - t);
            }
            else
            {
                time = loop > 0 ? intro + (time - intro) % loop : total - 1;
            }
        }

        foreach (AnimationFrame f in Frames)
        {
            if (time < f.Duration)
            {
                return f;
            }

            time -= f.Duration;
        }

        return Frames[^1];
    }
}

/// <summary>Cell animations (NANR) or multi-cell animations (NMAR): same structure.</summary>
public sealed class Nanr
{
    /// <summary>Animation sequences of the file.</summary>
    public List<AnimationSequence> Sequences { get; } = [];

    /// <summary>True if the data is a NANR or NMAR file.</summary>
    public static bool IsNanr(ReadOnlySpan<byte> d)
    {
        return d.Length >= 0x30 && (d[..4].SequenceEqual("RNAN"u8) || d[..4].SequenceEqual("RAMN"u8));
    }

    /// <summary>
    /// Parses NANR or NMAR bytes into sequences, and throws InvalidDataException if the data is neither.
    /// </summary>
    public static Nanr Parse(ReadOnlySpan<byte> d)
    {
        if (!IsNanr(d))
        {
            throw new InvalidDataException("Ce fichier n'est pas un NANR ni un NMAR.");
        }

        const int B = 0x18;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(d[B..]);
        int seqs = B + (int)BinaryPrimitives.ReadUInt32LittleEndian(d[(B + 4)..]);
        int frames = B + (int)BinaryPrimitives.ReadUInt32LittleEndian(d[(B + 8)..]);
        int data = B + (int)BinaryPrimitives.ReadUInt32LittleEndian(d[(B + 12)..]);
        var result = new Nanr();
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> s = d[(seqs + i * 16)..];
            int n = BinaryPrimitives.ReadUInt16LittleEndian(s);
            int loop = BinaryPrimitives.ReadUInt16LittleEndian(s[2..]);
            int kind = BinaryPrimitives.ReadUInt16LittleEndian(s[4..]);
            int mode = (int)BinaryPrimitives.ReadUInt32LittleEndian(s[8..]);
            int first = frames + (int)BinaryPrimitives.ReadUInt32LittleEndian(s[12..]);
            var list = new AnimationFrame[n];
            for (int j = 0; j < n; j++)
            {
                ReadOnlySpan<byte> f = d[(first + j * 8)..];
                ReadOnlySpan<byte> e = d[(data + (int)BinaryPrimitives.ReadUInt32LittleEndian(f))..];
                int duration = BinaryPrimitives.ReadUInt16LittleEndian(f[4..]);
                int index = BinaryPrimitives.ReadUInt16LittleEndian(e);
                list[j] = kind switch
                {
                    1 => new AnimationFrame(index,
                        BinaryPrimitives.ReadUInt16LittleEndian(e[2..]) * Math.PI / 32768,
                        BinaryPrimitives.ReadInt32LittleEndian(e[4..]) / 4096.0,
                        BinaryPrimitives.ReadInt32LittleEndian(e[8..]) / 4096.0,
                        BinaryPrimitives.ReadInt16LittleEndian(e[12..]), BinaryPrimitives.ReadInt16LittleEndian(e[14..]), duration),
                    2 => new AnimationFrame(index, 0, 1, 1,
                        BinaryPrimitives.ReadInt16LittleEndian(e[4..]), BinaryPrimitives.ReadInt16LittleEndian(e[6..]), duration),
                    _ => new AnimationFrame(index, 0, 1, 1, 0, 0, duration),
                };
            }

            result.Sequences.Add(new AnimationSequence(list, loop, mode));
        }

        return result;
    }
}

/// <summary>Multi-cells (NMCR): each one places several cell animations, the first element being in front.</summary>
public sealed class Nmcr
{
    /// <summary>
    /// Multi-cells of the file, each one an array of elements giving a cell animation number and its X and Y position.
    /// </summary>
    public List<(int Sequence, int X, int Y)[]> Cells { get; } = [];

    /// <summary>True if the data starts with the NMCR signature.</summary>
    public static bool IsNmcr(ReadOnlySpan<byte> d)
    {
        return d.Length >= 0x30 && d[..4].SequenceEqual("RCMN"u8);
    }

    /// <summary>
    /// Parses NMCR bytes into multi-cells, and throws InvalidDataException if the data is not a NMCR.
    /// </summary>
    public static Nmcr Parse(ReadOnlySpan<byte> d)
    {
        if (!IsNmcr(d))
        {
            throw new InvalidDataException("Ce fichier n'est pas un NMCR.");
        }

        const int B = 0x18;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(d[B..]);
        int cells = B + (int)BinaryPrimitives.ReadUInt32LittleEndian(d[(B + 4)..]);
        int nodes = B + (int)BinaryPrimitives.ReadUInt32LittleEndian(d[(B + 8)..]);
        var result = new Nmcr();
        for (int i = 0; i < count; i++)
        {
            int n = BinaryPrimitives.ReadUInt16LittleEndian(d[(cells + i * 8)..]);
            int first = nodes + (int)BinaryPrimitives.ReadUInt32LittleEndian(d[(cells + i * 8 + 4)..]);
            var list = new (int, int, int)[n];
            for (int j = 0; j < n; j++)
            {
                ReadOnlySpan<byte> e = d[(first + j * 8)..];
                list[j] = (BinaryPrimitives.ReadUInt16LittleEndian(e), BinaryPrimitives.ReadInt16LittleEndian(e[2..]),
                    BinaryPrimitives.ReadInt16LittleEndian(e[4..]));
            }

            result.Cells.Add(list);
        }

        return result;
    }
}

/// <summary>
/// Gen 5 animated sprite: a sheet cut into cells, animated separately (limbs, eyes…)
/// then assembled into multi-cells, which are themselves animated.
/// </summary>
public sealed class AnimatedSprite
{
    private readonly byte[] _sheet;
    private readonly int _sheetWidth;
    private readonly int _sheetHeight;
    private readonly uint[] _palette;
    private readonly Ncer _cells;
    private readonly Nanr _cellAnimations;
    private readonly Nanr _multiAnimations;
    private readonly Nmcr _multiCells;

    /// <summary>
    /// Creates an animated sprite from the sheet, cell, animation and multi-cell files and a palette.
    /// </summary>
    public AnimatedSprite(ReadOnlySpan<byte> ncgr, ReadOnlySpan<byte> ncer, ReadOnlySpan<byte> nanr,
        ReadOnlySpan<byte> nmcr, ReadOnlySpan<byte> nmar, uint[] palette)
    {
        var sheet = Ncgr.Parse(ncgr);
        _sheet = sheet.GetIndices();
        _sheetWidth = sheet.Width;
        _sheetHeight = sheet.Height;
        _palette = palette;
        _cells = Ncer.Parse(ncer);
        _cellAnimations = Nanr.Parse(nanr);
        _multiCells = Nmcr.Parse(nmcr);
        _multiAnimations = Nanr.Parse(nmar);
    }

    /// <summary>Number of animations of the sprite.</summary>
    public int SequenceCount
    {
        get
        {
            return _multiAnimations.Sequences.Count;
        }
    }

    /// <summary>True if the animation plays only once (a trainer's entrance).</summary>
    public bool PlaysOnce(int sequence)
    {
        return (uint)sequence < SequenceCount && _multiAnimations.Sequences[sequence].PlayMode == 1;
    }

    /// <summary>Recommended duration of one preview loop, in 1/60 s (at most 10 seconds).</summary>
    public int Duration(int sequence = 0)
    {
        if ((uint)sequence >= SequenceCount)
        {
            return 1;
        }

        AnimationSequence s = _multiAnimations.Sequences[sequence];
        int longest = s.Length;
        foreach (int cell in s.Frames.Select(f => f.Index).Distinct().Where(i => i < _multiCells.Cells.Count))
        {
            foreach ((int Sequence, int X, int Y) node in _multiCells.Cells[cell])
            {
                if (node.Sequence < _cellAnimations.Sequences.Count)
                {
                    longest = Math.Max(longest, _cellAnimations.Sequences[node.Sequence].Length);
                }
            }
        }

        return Math.Clamp(longest, 1, 600);
    }

    /// <summary>
    /// Draws the animation at the given time (in 1/60 s). The sprite's origin (between its feet, usually)
    /// is placed at (<paramref name="originX"/>, <paramref name="originY"/>).
    /// </summary>
    public RgbaImage Render(int time, int width, int height, int originX, int originY, int sequence = 0)
    {
        byte[] pixels = new byte[width * height * 4];
        if ((uint)sequence < SequenceCount && _multiAnimations.Sequences[sequence].At(time) is { } frame
            && frame.Index < _multiCells.Cells.Count)
        {
            Matrix whole = Matrix.Of(frame).Then(Matrix.Translation(originX, originY));
            DrawNodes(_multiCells.Cells[frame.Index], time, whole, pixels, width, height);
        }

        return new RgbaImage(width, height, pixels);
    }

    /// <summary>
    /// Rest pose. A trainer first makes an entrance (animation played only once, which may start off
    /// screen): the rest pose is then the last frame; a Pokémon moves in a loop: it is the first frame.
    /// </summary>
    public RgbaImage RenderAtRest(int width, int height, int originX, int originY)
    {
        return Render(SequenceCount > 0 && _multiAnimations.Sequences[0] is { PlayMode: 1 } s ? Math.Max(Duration(), s.Length) : 0, width, height, originX, originY);
    }

    private void DrawNodes((int Sequence, int X, int Y)[] nodes, int time, Matrix whole, byte[] pixels, int width, int height)
    {
        // The first element is in front: draw from last to first.
        for (int i = nodes.Length - 1; i >= 0; i--)
        {
            (int seq, int x, int y) = nodes[i];
            if (seq >= _cellAnimations.Sequences.Count || _cellAnimations.Sequences[seq].At(time) is not { } part
                || part.Index >= _cells.Cells.Count)
            {
                continue;
            }

            Matrix m = Matrix.Of(part).Then(Matrix.Translation(x, y)).Then(whole);
            DrawCell(_cells.Cells[part.Index], m, pixels, width, height);
        }
    }

    private void DrawCell(CellPiece[] cell, Matrix m, byte[] pixels, int width, int height)
    {
        if (cell.Length == 0 || !m.TryInvert(out Matrix inverse))
        {
            return;
        }
        // Area of the image touched by the cell.
        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;
        int left = cell.Min(p => p.X);
        int top = cell.Min(p => p.Y);
        int right = cell.Max(p => p.X + p.Width);
        int bottom = cell.Max(p => p.Y + p.Height);
        foreach ((int cx, int cy) in new[] { (left, top), (right, top), (left, bottom), (right, bottom) })
        {
            (double px, double py) = m.Apply(cx, cy);
            (minX, maxX) = (Math.Min(minX, px), Math.Max(maxX, px));
            (minY, maxY) = (Math.Min(minY, py), Math.Max(maxY, py));
        }

        int x0 = Math.Max(0, (int)Math.Floor(minX));
        int x1 = Math.Min(width - 1, (int)Math.Ceiling(maxX));
        int y0 = Math.Max(0, (int)Math.Floor(minY));
        int y1 = Math.Min(height - 1, (int)Math.Ceiling(maxY));
        for (int y = y0; y <= y1; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                (double sx, double sy) = inverse.Apply(x + 0.5, y + 0.5);
                int color = Sample(cell, (int)Math.Floor(sx), (int)Math.Floor(sy));
                if (color == 0 || color >= _palette.Length)
                {
                    continue;
                }

                BinaryPrimitives.WriteUInt32LittleEndian(pixels.AsSpan((y * width + x) * 4), _palette[color] | 0xFF000000);
            }
        }
    }

    /// <summary>Color index of the cell at a point (0: transparent).</summary>
    private int Sample(CellPiece[] cell, int x, int y)
    {
        foreach (CellPiece p in cell)
        {
            int dx = x - p.X;
            int dy = y - p.Y;
            if ((uint)dx >= (uint)p.Width || (uint)dy >= (uint)p.Height)
            {
                continue;
            }

            if (p.IsFlippedX)
            {
                dx = p.Width - 1 - dx;
            }

            if (p.IsFlippedY)
            {
                dy = p.Height - 1 - dy;
            }

            int tilesWide = _sheetWidth / 8;
            int sx = p.Tile % tilesWide * 8 + dx;
            int sy = p.Tile / tilesWide * 8 + dy;
            if (sx >= _sheetWidth || sy >= _sheetHeight)
            {
                continue;
            }

            int color = _sheet[sy * _sheetWidth + sx];
            if (color != 0)
            {
                return color;
            }
        }

        return 0;
    }

    /// <summary>Plane transform: (x, y) → (A·x + B·y + X, C·x + D·y + Y).</summary>
    private readonly record struct Matrix(double A, double B, double C, double D, double X, double Y)
    {
        public static Matrix Translation(double x, double y)
        {
            return new(1, 0, 0, 1, x, y);
        }

        public static Matrix Of(AnimationFrame f)
        {
            double cos = Math.Cos(f.Rotation);
            double sin = Math.Sin(f.Rotation);
            return new Matrix(cos * f.ScaleX, -sin * f.ScaleY, sin * f.ScaleX, cos * f.ScaleY, f.X, f.Y);
        }

        public (double X, double Y) Apply(double x, double y)
        {
            return (A * x + B * y + X, C * x + D * y + Y);
        }

        public Matrix Then(Matrix n)
        {
            return new(
                n.A * A + n.B * C, n.A * B + n.B * D,
                n.C * A + n.D * C, n.C * B + n.D * D,
                n.A * X + n.B * Y + n.X, n.C * X + n.D * Y + n.Y);
        }

        public bool TryInvert(out Matrix inverse)
        {
            double det = A * D - B * C;
            inverse = default;
            if (Math.Abs(det) < 1e-6)
            {
                return false;
            }

            double a = D / det;
            double b = -B / det;
            double c = -C / det;
            double d = A / det;
            inverse = new Matrix(a, b, c, d, -(a * X + b * Y), -(c * X + d * Y));
            return true;
        }
    }
}
