using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace PokeDsStudio.Nds.Graphics;

/// <summary>Decoded PNG image: RGBA pixels, and palette indices if the file was indexed.</summary>
public sealed record PngImage(RgbaImage Image, byte[]? Indices, uint[]? Palette);

/// <summary>
/// Minimal PNG encoder/decoder, with no external dependency.
/// Encoding: 8-bit RGBA or indexed (palette + transparency). Decoding: grayscale, RGB, indexed
/// (1/2/4/8 bits), gray+alpha, RGBA, at 8 bits (16 bits accepted and reduced), non-interlaced.
/// Colors are 0xAABBGGRR, as in <see cref="Nclr"/>.
/// </summary>
public static class PngCodec
{
    private static readonly byte[] s_signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>32-bit RGBA PNG.</summary>
    public static byte[] EncodeRgba(RgbaImage image)
    {
        int stride = image.Width * 4;
        byte[] raw = new byte[(stride + 1) * image.Height];
        for (int y = 0; y < image.Height; y++)
        {
            image.Pixels.AsSpan(y * stride, stride).CopyTo(raw.AsSpan(y * (stride + 1) + 1));
        }

        return Write(image.Width, image.Height, bitDepth: 8, colorType: 6, raw, null, null);
    }

    /// <summary>
    /// 8-bit indexed PNG: each pixel keeps its palette index (exact round trip with
    /// <see cref="Decode"/>). Transparency colors are taken from the palette's alpha.
    /// </summary>
    public static byte[] EncodeIndexed(int width, int height, ReadOnlySpan<byte> indices, IReadOnlyList<uint> palette)
    {
        if (palette.Count is 0 or > 256)
        {
            throw new ArgumentException("La palette doit contenir 1 à 256 couleurs.", nameof(palette));
        }

        byte[] raw = new byte[(width + 1) * height];
        for (int y = 0; y < height; y++)
        {
            indices.Slice(y * width, width).CopyTo(raw.AsSpan(y * (width + 1) + 1));
        }

        byte[] plte = new byte[palette.Count * 3];
        byte[] trns = new byte[palette.Count];
        for (int i = 0; i < palette.Count; i++)
        {
            uint c = palette[i];
            plte[i * 3] = (byte)c;
            plte[i * 3 + 1] = (byte)(c >> 8);
            plte[i * 3 + 2] = (byte)(c >> 16);
            trns[i] = (byte)(c >> 24);
        }

        return Write(width, height, bitDepth: 8, colorType: 3, raw, plte, trns);
    }

    private static byte[] Write(int width, int height, int bitDepth, int colorType, byte[] raw, byte[]? plte, byte[]? trns)
    {
        using (var ms = new MemoryStream())
        {
            ms.Write(s_signature);
            byte[] ihdr = new byte[13];
            BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
            BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
            ihdr[8] = (byte)bitDepth;
            ihdr[9] = (byte)colorType;
            WriteChunk(ms, "IHDR", ihdr);
            if (plte is not null)
            {
                WriteChunk(ms, "PLTE", plte);
            }

            if (trns is not null)
            {
                WriteChunk(ms, "tRNS", trns);
            }

            using (var z = new MemoryStream())
            {
                using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true))
                {
                    zs.Write(raw);
                }

                WriteChunk(ms, "IDAT", z.ToArray());
            }

            WriteChunk(ms, "IEND", []);
            return ms.ToArray();
        }
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        uint crc = Crc32Png.Update(Crc32Png.Update(0xFFFFFFFF, typeBytes), data) ^ 0xFFFFFFFF;
        BinaryPrimitives.WriteUInt32BigEndian(len, crc);
        s.Write(len);
    }

    /// <summary>
    /// Decodes PNG bytes into an image, and throws InvalidDataException if the data is not a supported PNG.
    /// </summary>
    public static PngImage Decode(ReadOnlySpan<byte> png)
    {
        if (png.Length < 8 || !png[..8].SequenceEqual(s_signature))
        {
            throw new InvalidDataException("Ce fichier n'est pas une image PNG.");
        }

        int width = 0;
        int height = 0;
        int bitDepth = 0;
        int colorType = 0;
        int interlace = 0;
        byte[]? plte = null;
        byte[]? trns = null;
        using (var idat = new MemoryStream())
        {
            int pos = 8;
            while (pos + 8 <= png.Length)
            {
                int len = BinaryPrimitives.ReadInt32BigEndian(png[pos..]);
                string type = Encoding.ASCII.GetString(png.Slice(pos + 4, 4));
                if (len < 0 || pos + 12 + len > png.Length)
                {
                    throw new InvalidDataException("Image PNG tronquée.");
                }

                ReadOnlySpan<byte> data = png.Slice(pos + 8, len);
                switch (type)
                {
                    case "IHDR":
                    {
                        width = BinaryPrimitives.ReadInt32BigEndian(data);
                        height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                        bitDepth = data[8];
                        colorType = data[9];
                        interlace = data[12];
                        break;
                    }
                    case "PLTE":
                    {
                        plte = data.ToArray();
                        break;
                    }
                    case "tRNS":
                    {
                        trns = data.ToArray();
                        break;
                    }
                    case "IDAT":
                    {
                        idat.Write(data);
                        break;
                    }
                }

                pos += 12 + len;
                if (type == "IEND")
                {
                    break;
                }
            }

            if (width <= 0 || height <= 0 || width > 4096 || height > 4096)
            {
                throw new InvalidDataException("Dimensions PNG invalides.");
            }

            if (interlace != 0)
            {
                throw new NotSupportedException("Les PNG entrelacés ne sont pas pris en charge : réenregistrez l'image sans entrelacement.");
            }

            int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => throw new NotSupportedException($"Type de couleur PNG {colorType} non pris en charge.") };
            int bitsPerPixel = channels * bitDepth;
            int stride = (width * bitsPerPixel + 7) / 8;
            int bpp = Math.Max(1, bitsPerPixel / 8);

            idat.Position = 0;
            using (var zs = new ZLibStream(idat, CompressionMode.Decompress))
            {
                byte[] raw = new byte[(stride + 1) * height];
                int read = 0;
                while (read < raw.Length)
                {
                    int n = zs.Read(raw, read, raw.Length - read);
                    if (n == 0)
                    {
                        throw new InvalidDataException("Données PNG incomplètes.");
                    }

                    read += n;
                }

                byte[] prev = new byte[stride];
                byte[] cur = new byte[stride];
                byte[] pixels = new byte[width * height * 4];
                byte[]? indices = colorType == 3 ? new byte[width * height] : null;
                for (int y = 0; y < height; y++)
                {
                    int filter = raw[y * (stride + 1)];
                    raw.AsSpan(y * (stride + 1) + 1, stride).CopyTo(cur);
                    Unfilter(filter, cur, prev, bpp);
                    for (int x = 0; x < width; x++)
                    {
                        uint c;
                        switch (colorType)
                        {
                            case 3:
                            {
                                int idx = ReadBits(cur, x, bitDepth);
                                indices![y * width + x] = (byte)idx;
                                c = PaletteColor(plte, trns, idx);
                                break;
                            }
                            case 0:
                            {
                                int v = Sample(cur, x, 0, 1, bitDepth);
                                uint a = trns is { Length: >= 2 } && BinaryPrimitives.ReadUInt16BigEndian(trns) == RawSample(cur, x, 0, 1, bitDepth) ? 0u : 255u;
                                c = (uint)v | (uint)v << 8 | (uint)v << 16 | a << 24;
                                break;
                            }
                            case 4:
                            {
                                int v = Sample(cur, x, 0, 2, bitDepth);
                                int a = Sample(cur, x, 1, 2, bitDepth);
                                c = (uint)v | (uint)v << 8 | (uint)v << 16 | (uint)a << 24;
                                break;
                            }
                            case 2:
                            {
                                int r = Sample(cur, x, 0, 3, bitDepth);
                                int g = Sample(cur, x, 1, 3, bitDepth);
                                int b = Sample(cur, x, 2, 3, bitDepth);
                                bool isTransparent = trns is { Length: >= 6 }
                                    && BinaryPrimitives.ReadUInt16BigEndian(trns) == RawSample(cur, x, 0, 3, bitDepth)
                                    && BinaryPrimitives.ReadUInt16BigEndian(trns.AsSpan(2)) == RawSample(cur, x, 1, 3, bitDepth)
                                    && BinaryPrimitives.ReadUInt16BigEndian(trns.AsSpan(4)) == RawSample(cur, x, 2, 3, bitDepth);
                                c = (uint)r | (uint)g << 8 | (uint)b << 16 | (isTransparent ? 0u : 0xFF000000);
                                break;
                            }
                            default:
                            {
                                int r = Sample(cur, x, 0, 4, bitDepth);
                                int g = Sample(cur, x, 1, 4, bitDepth);
                                int b = Sample(cur, x, 2, 4, bitDepth);
                                int a = Sample(cur, x, 3, 4, bitDepth);
                                c = (uint)r | (uint)g << 8 | (uint)b << 16 | (uint)a << 24;
                                break;
                            }
                        }

                        BinaryPrimitives.WriteUInt32LittleEndian(pixels.AsSpan((y * width + x) * 4), c);
                    }

                    (prev, cur) = (cur, prev);
                }

                uint[]? palette = null;
                if (colorType == 3 && plte is not null)
                {
                    palette = Enumerable.Range(0, plte.Length / 3).Select(i => PaletteColor(plte, trns, i)).ToArray();
                }

                return new PngImage(new RgbaImage(width, height, pixels), indices, palette);
            }
        }
    }

    private static uint PaletteColor(byte[]? plte, byte[]? trns, int idx)
    {
        if (plte is null || idx * 3 + 2 >= plte.Length)
        {
            return 0;
        }

        uint a = trns is not null && idx < trns.Length ? trns[idx] : 255u;
        return plte[idx * 3] | (uint)plte[idx * 3 + 1] << 8 | (uint)plte[idx * 3 + 2] << 16 | a << 24;
    }

    private static int ReadBits(byte[] row, int x, int bitDepth)
    {
        if (bitDepth == 8)
        {
            return row[x];
        }

        if (bitDepth == 16)
        {
            return row[x * 2];
        }

        int perByte = 8 / bitDepth;
        int b = row[x / perByte];
        int shift = 8 - bitDepth * (x % perByte + 1);
        return (b >> shift) & ((1 << bitDepth) - 1);
    }

    private static int RawSample(byte[] row, int x, int channel, int channels, int bitDepth)
    {
        return bitDepth switch
        {
            16 => BinaryPrimitives.ReadUInt16BigEndian(row.AsSpan((x * channels + channel) * 2)),
            8 => row[x * channels + channel],
            _ => ReadBits(row, x * channels + channel, bitDepth),
        };
    }

    /// <summary>Sample scaled to 8 bits.</summary>
    private static int Sample(byte[] row, int x, int channel, int channels, int bitDepth)
    {
        int v = RawSample(row, x, channel, channels, bitDepth);
        return bitDepth switch
        {
            16 => v >> 8,
            8 => v,
            _ => v * 255 / ((1 << bitDepth) - 1),
        };
    }

    private static void Unfilter(int filter, byte[] cur, byte[] prev, int bpp)
    {
        for (int i = 0; i < cur.Length; i++)
        {
            int a = i >= bpp ? cur[i - bpp] : 0;
            int b = prev[i];
            int c = i >= bpp ? prev[i - bpp] : 0;
            cur[i] = filter switch
            {
                0 => cur[i],
                1 => (byte)(cur[i] + a),
                2 => (byte)(cur[i] + b),
                3 => (byte)(cur[i] + (a + b) / 2),
                4 => (byte)(cur[i] + Paeth(a, b, c)),
                _ => throw new InvalidDataException($"Filtre PNG {filter} inconnu."),
            };
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static class Crc32Png
    {
        private static readonly uint[] s_table = Enumerable.Range(0, 256).Select(n =>
        {
            uint c = (uint)n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            }

            return c;
        }).ToArray();

        public static uint Update(uint crc, ReadOnlySpan<byte> data)
        {
            foreach (byte b in data)
            {
                crc = s_table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }

            return crc;
        }
    }
}
