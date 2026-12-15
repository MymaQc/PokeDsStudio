using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;

namespace PokeDsStudio.App.Views;

/// <summary>Legend swatch: the color of a chart slot, in the current theme.</summary>
public sealed class SeriesSwatch : Control
{
    public static readonly StyledProperty<int> SlotProperty = AvaloniaProperty.Register<SeriesSwatch, int>(nameof(Slot));

    public int Slot
    {
        get
        {
            return GetValue(SlotProperty);
        }
        set
        {
            SetValue(SlotProperty, value);
        }
    }

    static SeriesSwatch()
    {
        AffectsRender<SeriesSwatch>(SlotProperty);
    }

    public SeriesSwatch()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.DrawRectangle(StatChart.ColorOf(Slot, ActualThemeVariant == ThemeVariant.Dark), null, new Rect(Bounds.Size), 3, 3);
    }
}

/// <summary>A Pokémon in the chart: its slot (0 to 2, which determines its color), its name and its six
/// stats.</summary>
public sealed record StatSeries(int Slot, string Name, IReadOnlyList<int> Values);

/// <summary>
/// Base stats of up to three Pokémon, as grouped bars on a common scale (0 to 255).
/// The color follows the Pokémon's slot, never its rank. Hovering a row: exact values.
/// </summary>
public sealed class StatChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<StatSeries>?> SeriesProperty =
        AvaloniaProperty.Register<StatChart, IReadOnlyList<StatSeries>?>(nameof(Series));

    public IReadOnlyList<StatSeries>? Series
    {
        get
        {
            return GetValue(SeriesProperty);
        }
        set
        {
            SetValue(SeriesProperty, value);
        }
    }

    public static readonly string[] StatNames = ["PV", "Attaque", "Défense", "Att. Spé.", "Déf. Spé.", "Vitesse"];

    private static readonly string[] s_light = ["#257de0", "#f47230", "#00b894"];
    private static readonly string[] s_dark = ["#338ced", "#e76624", "#00a888"];

    public static IBrush ColorOf(int slot, bool isDark)
    {
        return Brush((isDark ? s_dark : s_light)[slot]);
    }

    private const double Left = 76;
    private const double Right = 16;
    private const double Bottom = 24;
    private const double Bar = 9;
    private const double Gap = 2;
    private const double GroupGap = 16;
    private int _hover = -1;

    static StatChart()
    {
        AffectsRender<StatChart>(SeriesProperty);
        AffectsMeasure<StatChart>(SeriesProperty);
    }

    public StatChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    private int Count
    {
        get
        {
            return Math.Max(1, Series?.Count ?? 0);
        }
    }

    private double GroupHeight
    {
        get
        {
            return Count * Bar + (Count - 1) * Gap + GroupGap;
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        return new(double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width, StatNames.Length * GroupHeight + Bottom);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int row = (int)(e.GetPosition(this).Y / GroupHeight);
        SetHover(row >= 0 && row < StatNames.Length ? row : -1);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHover(-1);
    }

    private void SetHover(int row)
    {
        if (row == _hover)
        {
            return;
        }

        _hover = row;
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Series is not { Count: > 0 } series || Bounds.Width < 160)
        {
            return;
        }

        bool isDark = ActualThemeVariant == ThemeVariant.Dark;
        SolidColorBrush surface = Brush(isDark ? "#2A2A2E" : "#F7F7F9");
        SolidColorBrush text = Brush(isDark ? "#efefef" : "#191919");
        SolidColorBrush muted = Brush(isDark ? "#a8a8a8" : "#5f5f5f");
        var grid = new Pen(Brush(isDark ? "#3C3C42" : "#E1E1E6"));
        double plot = Bounds.Width - Left - Right;
        double bottom = StatNames.Length * GroupHeight;
        double X(double v)
        {
            return Left + plot * v / 255;
        }

        if (_hover >= 0)
        {
            ctx.FillRectangle(Brush(isDark ? "#34343A" : "#ECECF1"), new Rect(0, _hover * GroupHeight, Bounds.Width, GroupHeight), 4);
        }

        for (int v = 0; v <= 250; v += 50)
        {
            double x = Math.Round(X(v)) + 0.5;
            ctx.DrawLine(grid, new Point(x, 0), new Point(x, bottom));
            FormattedText t = Text(v.ToString(CultureInfo.InvariantCulture), muted);
            ctx.DrawText(t, new Point(x - t.Width / 2, bottom + 5));
        }

        for (int s = 0; s < StatNames.Length; s++)
        {
            double top = s * GroupHeight + GroupGap / 2;
            FormattedText label = Text(StatNames[s], text);
            ctx.DrawText(label, new Point(Left - 10 - label.Width, s * GroupHeight + (GroupHeight - label.Height) / 2));
            for (int i = 0; i < series.Count; i++)
            {
                double width = Math.Max(2, X(series[i].Values[s]) - Left);
                double y = top + i * (Bar + Gap);
                ctx.DrawRectangle(ColorOf(series[i].Slot, isDark), null,
                    new RoundedRect(new Rect(Left, y, width, Bar), 0, Math.Min(4, width), Math.Min(4, width), 0));
            }
        }

        if (_hover >= 0)
        {
            Tooltip(_hover);
        }

        void Tooltip(int s)
        {
            FormattedText title = Text(StatNames[s], muted);
            var rows = series.Select(p => (Key: ColorOf(p.Slot, isDark), Value: Text(p.Values[s].ToString(CultureInfo.InvariantCulture), text, true), Name: Text(p.Name, muted))).ToList();
            double width = Math.Max(title.Width, rows.Max(r => 46 + r.Name.Width)) + 20;
            double height = 14 + (rows.Count + 1) * 18;
            // To the right of the bars if possible, otherwise pinned to the edge.
            double x = Math.Min(X(series.Max(p => p.Values[s])) + 12, Bounds.Width - width);
            double y = Math.Clamp(s * GroupHeight + (GroupHeight - height) / 2, 0, Math.Max(0, Bounds.Height - height));
            ctx.DrawRectangle(surface, grid, new Rect(x, y, width, height), 6, 6);
            ctx.DrawText(title, new Point(x + 10, y + 7));
            for (int r = 0; r < rows.Count; r++)
            {
                double line = y + 7 + (r + 1) * 18;
                ctx.DrawRectangle(rows[r].Key, null, new Rect(x + 10, line + 4, 10, 10), 2, 2);
                ctx.DrawText(rows[r].Value, new Point(x + 26, line));
                ctx.DrawText(rows[r].Name, new Point(x + 56, line));
            }
        }
    }

    private static SolidColorBrush Brush(string color)
    {
        return new(Color.Parse(color));
    }

    private static FormattedText Text(string s, IBrush brush, bool isBold = false)
    {
        return new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, isBold ? FontWeight.SemiBold : FontWeight.Normal), 12, brush);
    }
}
