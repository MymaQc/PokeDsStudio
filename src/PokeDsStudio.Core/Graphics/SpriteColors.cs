using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.Core.Graphics;

/// <summary>Conversion of a PNG to a sprite's indices and palette.</summary>
internal static class SpriteColors
{
    /// <summary>
    /// Indexed PNG (for example an export): indices and palette taken as is.
    /// Other PNG: colors taken from the current palette if they are all in it, otherwise reduced.
    /// </summary>
    public static (byte[] Indices, List<uint> Palette) Resolve(PngImage png, uint[] oldPalette, int maxColors)
    {
        if (png.Indices is { } indices && png.Palette is { } p && p.Length <= maxColors)
        {
            return ((byte[])indices.Clone(), Enumerable.Range(0, maxColors)
                .Select(i => i < p.Length ? NcgrEncoding.ToDsColor(p[i]) : oldPalette[i]).ToList());
        }

        return PokemonSpriteEditor.MapColors(png.Image, oldPalette, maxColors);
    }
}
