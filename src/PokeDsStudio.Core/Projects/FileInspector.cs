using System.Text;
using PokeDsStudio.Nds.Archives;
using PokeDsStudio.Nds.Compression;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Core.Projects;

/// <summary>Recognition of Nitro file formats (file explorer) and hex preview.</summary>
public static class FileInspector
{
    /// <summary>Decompressed content if the data is valid LZ10/LZ11, otherwise null.</summary>
    public static byte[]? TryDecompress(byte[] data)
    {
        if (data.Length < 4 || data[0] is not (Lz.TypeLz10 or Lz.TypeLz11))
        {
            return null;
        }

        int size = data[1] | data[2] << 8 | data[3] << 16;
        if (size == 0 || size > 16 * 1024 * 1024 || size < data.Length / 2)
        {
            return null;
        }

        try
        {
            byte[] result = Lz.Decompress(data);
            return result.Length == size ? result : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Short description of the format, in French.</summary>
    public static string Describe(byte[] data)
    {
        if (data.Length == 0)
        {
            return "Fichier vide";
        }

        if (Narc.IsNarc(data))
        {
            try
            {
                return $"Archive NARC ({Narc.Parse(data).Count} fichiers)";
            }
            catch (Exception)
            {
                return "Archive NARC (illisible)";
            }
        }

        if (Ncgr.IsNcgr(data))
        {
            try
            {
                var g = Ncgr.Parse(data);
                return $"Image NCGR {g.Width}×{g.Height}, {g.BitDepth} bits par pixel";
            }
            catch (Exception)
            {
                return "Image NCGR";
            }
        }

        if (Nclr.IsNclr(data))
        {
            try
            {
                var c = Nclr.Parse(data);
                return $"Palette NCLR ({c.Palettes.Count} × {c.Palettes.FirstOrDefault()?.Length ?? 0} couleurs)";
            }
            catch (Exception)
            {
                return "Palette NCLR";
            }
        }

        string magic = data.Length >= 4 ? Encoding.ASCII.GetString(data, 0, 4) : "";
        string? known = magic switch
        {
            "RCSN" => "Disposition d'écran NSCR",
            "RECN" => "Cellules (sprites) NCER",
            "RNAN" => "Animation de cellules NANR",
            "RAMN" => "Animation multi-cellules NMAR",
            "RCMN" => "Multi-cellules NMCR",
            "SDAT" => "Archive de sons SDAT",
            "BMD0" => "Modèle 3D NSBMD",
            "BTX0" => "Textures 3D NSBTX",
            "BCA0" => "Animation 3D NSBCA",
            "BTA0" => "Animation de textures NSBTA",
            "BTP0" => "Animation de motifs NSBTP",
            "BMA0" => "Animation de matériaux NSBMA",
            "BVA0" => "Animation de visibilité NSBVA",
            _ => null,
        };
        if (known is not null)
        {
            return known;
        }

        if (TryDecompress(data) is { } unpacked)
        {
            return $"Compressé LZ{(data[0] == Lz.TypeLz10 ? "10" : "11")} ({unpacked.Length:N0} octets) → {Describe(unpacked)}";
        }

        return "Données brutes";
    }

    /// <summary>Hex dump (16 bytes per line, with the ASCII characters), limited to
    /// <paramref name="maxBytes"/>.</summary>
    public static string HexDump(ReadOnlySpan<byte> data, int maxBytes = 4096)
    {
        int count = Math.Min(data.Length, maxBytes);
        var sb = new StringBuilder();
        for (int line = 0; line < count; line += 16)
        {
            sb.Append(line.ToString("X6")).Append("  ");
            for (int i = 0; i < 16; i++)
            {
                sb.Append(line + i < count ? data[line + i].ToString("X2") + " " : "   ");
                if (i == 7)
                {
                    sb.Append(' ');
                }
            }

            sb.Append(' ');
            for (int i = 0; i < 16 && line + i < count; i++)
            {
                byte b = data[line + i];
                sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
            }

            sb.AppendLine();
        }

        if (data.Length > count)
        {
            sb.AppendLine($"… ({data.Length - count:N0} octets de plus)");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Preview of an NCGR image (possibly compressed): with <paramref name="palette"/> if provided,
    /// otherwise in grayscale. Null if it is not a readable image.
    /// </summary>
    public static RgbaImage? RenderImage(byte[] data, uint[]? palette)
    {
        byte[]? raw = Ncgr.IsNcgr(data) ? data : TryDecompress(data);
        if (raw is null || !Ncgr.IsNcgr(raw))
        {
            return null;
        }

        try
        {
            var g = Ncgr.Parse(raw);
            if (g.Width == 0 || g.Height == 0 || g.Width > 1024 || g.Height > 1024)
            {
                return null;
            }

            int colors = g.BitDepth == 8 ? 256 : 16;
            palette ??= Enumerable.Range(0, colors).Select(i =>
            {
                uint v = (uint)(i * 255 / (colors - 1));
                return 0xFF000000 | v << 16 | v << 8 | v;
            }).ToArray();
            return g.Render(palette, isZeroTransparent: false);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>First palette of an archive (for previewing its images), or null.</summary>
    public static uint[]? FirstPalette(IEnumerable<byte[]> files)
    {
        foreach (byte[] f in files)
        {
            byte[]? raw = Nclr.IsNclr(f) ? f : TryDecompress(f);
            if (raw is null || !Nclr.IsNclr(raw))
            {
                continue;
            }

            try
            {
                var p = Nclr.Parse(raw);
                if (p.Palettes.Count > 0)
                {
                    return [.. p.Palettes.SelectMany(x => x)];
                }
            }
            catch (Exception) { }
        }

        return null;
    }
}
