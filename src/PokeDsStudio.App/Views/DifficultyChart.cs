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

    public IReadOnlyList<CurveSegment>? Current { get => GetValue(CurrentProperty); set => SetValue(CurrentProperty, value); }
    /// <summary>Levels after adjustment (null = no preview).</summary>
    public IReadOnlyList<CurveSegment>? Preview { get => GetValue(PreviewProperty); set => SetValue(PreviewProperty, value); }

    private const double Left = 34, Right = 14, Top = 10, Bottom = 24;
    private int _hover = -1;

    static DifficultyChart() => AffectsRender<DifficultyChart>(CurrentProperty, PreviewProperty);

    public DifficultyChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    private double X(int i, int count) => Left + (Bounds.Width - Left - Right) * (count <= 1 ? 0.5 : i / (double)(count - 1));
    private double Y(double level) => Top + (Bounds.Height - Top - Bottom) * (1 - level / 100);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        int count = Current?.Count ?? 0;
        if (count == 0)
            return;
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
            return;
        _hover = i;
        InvalidateVisual();
    }

    public override void Render(DrawingContext ctx)
    {
        // Transparent background: the whole surface reacts to hover.
        ctx.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Current is not { Count: > 0 } data || Bounds.Width < 120)
            return;
        bool dark = ActualThemeVariant == ThemeVariant.Dark;
        var surface = Brush(dark ? "#2A2A2E" : "#F7F7F9");
        var text = Brush(dark ? "#efefef" : "#191919");
        var muted = Brush(dark ? "#a8a8a8" : "#5f5f5f");
        var grid = new Pen(Brush(dark ? "#3C3C42" : "#E1E1E6"));
        var regular = Brush(dark ? "#338ced" : "#257de0");
        var boss = Brush(dark ? "#e76624" : "#f47230");
        int n = data.Count;

        for (int level = 0; level <= 100; level += 20)
        {
            double y = Math.Round(Y(level)) + 0.5;
            ctx.DrawLine(grid, new Point(Left, y), new Point(Bounds.Width - Right, y));
            var t = Text(level.ToString(CultureInfo.InvariantCulture), muted);
            ctx.DrawText(t, new Point(Left - 8 - t.Width, y - t.Height / 2));
        }
        for (int i = 0; i < n; i++)
        {
            var t = Text(i == n - 1 ? "Ligue +" : i.ToString(CultureInfo.InvariantCulture), muted);
            ctx.DrawText(t, new Point(Math.Min(X(i, n) - t.Width / 2, Bounds.Width - t.Width), Bounds.Height - Bottom + 6));
        }
        if (_hover >= 0 && _hover < n)
            ctx.DrawLine(new Pen(muted), new Point(X(_hover, n), Top), new Point(X(_hover, n), Bounds.Height - Bottom));

        var preview = Preview is { } p && p.Count == n ? p : null;
        Line(data, s => s.AverageLevel, regular, false);
        Line(data, s => s.BossLevel, boss, false);
        if (preview is not null)
        {
            Line(preview, s => s.AverageLevel, regular, true);
            Line(preview, s => s.BossLevel, boss, true);
        }
        if (_hover >= 0 && _hover < n)
            Tooltip(_hover);

        void Line(IReadOnlyList<CurveSegment> segments, Func<CurveSegment, double> value, IBrush brush, bool dashed)
        {
            var pen = new Pen(brush, 2, dashed ? new DashStyle([3, 2], 0) : null, PenLineCap.Round, PenLineJoin.Round);
            Point? last = null;
            var points = new List<Point>();
            for (int i = 0; i < n; i++)
            {
                if (value(segments[i]) <= 0)
                    continue; // tier with no trainer: no invented point, the line joins its neighbors
                var pt = new Point(X(i, n), Y(value(segments[i])));
                if (last is { } l)
                    ctx.DrawLine(pen, l, pt);
                last = pt;
                points.Add(pt);
            }
            if (!dashed)
                foreach (var pt in points)
                    ctx.DrawEllipse(brush, new Pen(surface, 2), pt, 5, 5);
        }

        void Tooltip(int i)
        {
            var rows = new List<(string Value, string Label, IBrush Key)>
            {
                (Level(data[i].AverageLevel, preview?[i].AverageLevel, "0.#"), "moyenne des dresseurs", regular),
                (Level(data[i].BossLevel, preview?[i].BossLevel, "0"), i == n - 1 ? "Ligue (le plus fort)" : "champion", boss),
            };
            var title = Text($"{data[i].Label(n)} · {data[i].TrainerCount} dresseurs", muted);
            var texts = rows.Select(r => (Value: Text(r.Value, text, true), Label: Text(r.Label, muted), r.Key)).ToList();
            double width = Math.Max(title.Width, texts.Max(t => 20 + t.Value.Width + 6 + t.Label.Width)) + 20;
            double height = 16 + (texts.Count + 1) * 18;
            double x = X(i, n) + 12;
            if (x + width > Bounds.Width)
                x = X(i, n) - 12 - width;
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

        static string Level(double now, double? after, string format) =>
            now <= 0 ? "—" : after is { } a && Math.Abs(a - now) > 0.04 ? $"{now.ToString(format)} → {a.ToString(format)}" : now.ToString(format);
    }

    private static SolidColorBrush Brush(string color) => new(Color.Parse(color));

    private static FormattedText Text(string s, IBrush brush, bool bold = false) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily.Default, FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal), 12, brush);
}
