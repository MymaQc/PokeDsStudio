using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.App;

internal static class Imaging
{
    public static Bitmap? ToBitmap(RgbaImage? image)
    {
        if (image is null)
        {
            return null;
        }

        var bitmap = new WriteableBitmap(new PixelSize(image.Width, image.Height), new Vector(96, 96),
            PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using (ILockedFramebuffer fb = bitmap.Lock())
        {
            for (int y = 0; y < image.Height; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(image.Pixels, y * image.Width * 4,
                    fb.Address + y * fb.RowBytes, image.Width * 4);
            }

            return bitmap;
        }
    }

    // Colors of the 17 types in internal order (Normal … Dark), excluding the "???" type.
    private static readonly string[] s_typeColors =
    [
        "#9FA19F", "#FF8000", "#81B9EF", "#9141CB", "#915121", "#AFA981", "#91A119", "#704170", "#60A1B8",
        "#E62829", "#2980EF", "#3FA129", "#FAC000", "#EF4179", "#3DCEF3", "#5060E1", "#624D4E",
    ];

    /// <summary>Color of a type from its index in the data (Gen 4 has a "???" type at 9).</summary>
    public static IBrush TypeBrush(int generation, int typeIndex)
    {
        int canonical = typeIndex;
        if (generation == 4)
        {
            if (typeIndex == 9)
            {
                return new SolidColorBrush(Color.Parse("#68A090"));
            }

            if (typeIndex > 9)
            {
                canonical--;
            }
        }

        return canonical >= 0 && canonical < s_typeColors.Length
            ? new SolidColorBrush(Color.Parse(s_typeColors[canonical]))
            : Brushes.Gray;
    }
}
