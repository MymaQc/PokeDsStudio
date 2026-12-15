using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using PokeDsStudio.Core.Trainers;

namespace PokeDsStudio.App.Views;

/// <summary>
/// Difficulty curve chart: average trainer level and Gym Leader level at each badge tier.
/// Solid line = current levels, dotted = preview of the adjustment. Hover: values of the pointed tier.
/// </summary>
public sealed class DifficultyChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<CurveSegment>?> CurrentProperty =
        AvaloniaProperty.Register<DifficultyChart, IReadOnlyList<CurveSegment>?>(nameof(Current));
    public static readonly StyledProperty<IReadOnlyList<CurveSegment>?> PreviewProperty =
        AvaloniaProperty.Register<DifficultyChart, IReadOnlyList<CurveSegment>?>(nameof(Preview));

    public IReadOnlyList<CurveSegment>? Current
    {
        get
        {
            return GetValue(CurrentProperty);
        }
        set
        {
            SetValue(CurrentProperty, value);
        }
    }

    /// <summary>Levels after adjustment (null = no preview).</summary>
    public IReadOnlyList<CurveSegment>? Preview
    {
        get
        {
            return GetValue(PreviewProperty);
        }
        set
        {
            SetValue(PreviewProperty, value);
        }
    }

    private const double Left = 34;
    private const double Right = 14;
    private const double Top = 10;
    private const double Bottom = 24;
    private int _hover = -1;

    static DifficultyChart()
    {
        AffectsRender<DifficultyChart>(CurrentProperty, PreviewProperty);
    }

    public DifficultyChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    private double X(int i, int count)
    {
        return Left + (Bounds.Width - Left - Right) * (count <= 1 ? 0.5 : i / (double)(count - 1));
    }

    private double Y(double level)
    {
        return Top + (Bounds.Height - Top - Bottom) * (1 - level / 100);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int count = Current?.Count ?? 0;
        if (count == 0)
        {
            return;
        }

        double x = e.GetPosition(this).X;
        SetHover(Enumerable.Range(0, count).MinBy(i => Math.Abs(X(i, count) - x)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHover(-1);
    }

    private void SetHover(int i)
    {
        if (i == _hover)
        {
            return;
        }

        _hover = i;
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        // Transparent background: the whole surface reacts to hover.
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Current is not { Count: > 0 } data || Bounds.Width < 120)
        {
            return;
        }

        bool isDark = ActualThemeVariant == ThemeVariant.Dark;
        SolidColorBrush surface = Brush(isDark ? "#2A2A2E" : "#F7F7F9");
        SolidColorBrush text = Brush(isDark ? "#efefef" : "#191919");
        SolidColorBrush muted = Brush(isDark ? "#a8a8a8" : "#5f5f5f");
        var grid = new Pen(Brush(isDark ? "#3C3C42" : "#E1E1E6"));
        SolidColorBrush regular = Brush(isDark ? "#338ced" : "#257de0");
        SolidColorBrush boss = Brush(isDark ? "#e76624" : "#f47230");
        int n = data.Count;

        for (int level = 0; level <= 100; level += 20)
        {
            double y = Math.Round(Y(level)) + 0.5;
            ctx.DrawLine(grid, new Point(Left, y), new Point(Bounds.Width - Right, y));
            FormattedText t = Text(level.ToString(CultureInfo.InvariantCulture), muted);
            ctx.DrawText(t, new Point(Left - 8 - t.Width, y - t.Height / 2));
        }

        for (int i = 0; i < n; i++)
        {
            FormattedText t = Text(i == n - 1 ? "Ligue +" : i.ToString(CultureInfo.InvariantCulture), muted);
            ctx.DrawText(t, new Point(Math.Min(X(i, n) - t.Width / 2, Bounds.Width - t.Width), Bounds.Height - Bottom + 6));
        }

        if (_hover >= 0 && _hover < n)
        {
            ctx.DrawLine(new Pen(muted), new Point(X(_hover, n), Top), new Point(X(_hover, n), Bounds.Height - Bottom));
        }

        IReadOnlyList<CurveSegment>? preview = Preview is { } p && p.Count == n ? p : null;
        Line(data, s => s.AverageLevel, regular, false);
        Line(data, s => s.BossLevel, boss, false);
        if (preview is not null)
        {
            Line(preview, s => s.AverageLevel, regular, true);
            Line(preview, s => s.BossLevel, boss, true);
        }

        if (_hover >= 0 && _hover < n)
        {
            Tooltip(_hover);
        }

        void Line(IReadOnlyList<CurveSegment> segments, Func<CurveSegment, double> value, IBrush brush, bool isDashed)
        {
            var pen = new Pen(brush, 2, isDashed ? new DashStyle([3, 2], 0) : null, PenLineCap.Round, PenLineJoin.Round);
            Point? last = null;
            var points = new List<Point>();
            for (int i = 0; i < n; i++)
            {
                if (value(segments[i]) <= 0)
                {
                    continue; // tier with no trainer: no invented point, the line joins its neighbors
                }

                var pt = new Point(X(i, n), Y(value(segments[i])));
                if (last is { } l)
                {
                    ctx.DrawLine(pen, l, pt);
                }

                last = pt;
                points.Add(pt);
            }

            if (!isDashed)
            {
                foreach (Point pt in points)
                {
                    ctx.DrawEllipse(brush, new Pen(surface, 2), pt, 5, 5);
                }
            }
        }

        void Tooltip(int i)
        {
            var rows = new List<(string Value, string Label, IBrush Key)>
            {
                (Level(data[i].AverageLevel, preview?[i].AverageLevel, "0.#"), "moyenne des dresseurs", regular),
                (Level(data[i].BossLevel, preview?[i].BossLevel, "0"), i == n - 1 ? "Ligue (le plus fort)" : "champion", boss),
            };
            FormattedText title = Text($"{data[i].Label(n)} · {data[i].TrainerCount} dresseurs", muted);
            var texts = rows.Select(r => (Value: Text(r.Value, text, true), Label: Text(r.Label, muted), r.Key)).ToList();
            double width = Math.Max(title.Width, texts.Max(t => 20 + t.Value.Width + 6 + t.Label.Width)) + 20;
            double height = 16 + (texts.Count + 1) * 18;
            double x = X(i, n) + 12;
            if (x + width > Bounds.Width)
            {
                x = X(i, n) - 12 - width;
            }

            var box = new Rect(Math.Max(0, x), Top, width, height);
            ctx.DrawRectangle(surface, grid, box, 6, 6);
            ctx.DrawText(title, new Point(box.X + 10, box.Y + 8));
            for (int r = 0; r < texts.Count; r++)
            {
                double y = box.Y + 8 + (r + 1) * 18;
                ctx.DrawLine(new Pen(texts[r].Key, 2), new Point(box.X + 10, y + 8), new Point(box.X + 24, y + 8));
                ctx.DrawText(texts[r].Value, new Point(box.X + 30, y));
                ctx.DrawText(texts[r].Label, new Point(box.X + 36 + texts[r].Value.Width, y));
            }
        }

        static string Level(double now, double? after, string format)
        {
            return now <= 0 ? "—" : after is { } a && Math.Abs(a - now) > 0.04 ? $"{now.ToString(format)} → {a.ToString(format)}" : now.ToString(format);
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
