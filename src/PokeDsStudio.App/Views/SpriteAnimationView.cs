using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PokeDsStudio.Nds.Graphics;

namespace PokeDsStudio.App.Views;

/// <summary>Animated preview of a 5th-generation sprite, as the game shows it in battle. Stopped when not
/// visible.</summary>
public sealed class SpriteAnimationView : Control
{
    /// <summary>Drawn area, in DS pixels, and position of the sprite's feet.</summary>
    private const int Area = 112;
    private const int OriginX = 56;
    private const int OriginY = 104;

    public static readonly StyledProperty<AnimatedSprite?> SpriteProperty =
        AvaloniaProperty.Register<SpriteAnimationView, AnimatedSprite?>(nameof(Sprite));
    public static readonly StyledProperty<int> SequenceProperty =
        AvaloniaProperty.Register<SpriteAnimationView, int>(nameof(Sequence));

    public AnimatedSprite? Sprite
    {
        get
        {
            return GetValue(SpriteProperty);
        }
        set
        {
            SetValue(SpriteProperty, value);
        }
    }

    public int Sequence
    {
        get
        {
            return GetValue(SequenceProperty);
        }
        set
        {
            SetValue(SequenceProperty, value);
        }
    }

    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private WriteableBitmap? _bitmap;

    public SpriteAnimationView()
    {
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, (_, _) => Tick());
        _timer.Stop();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        return new(Area * 2, Area * 2);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Restart();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SpriteProperty || change.Property == SequenceProperty)
        {
            Restart();
        }
    }

    private void Restart()
    {
        _clock.Restart();
        if (Sprite is null || TopLevel.GetTopLevel(this) is null)
        {
            _timer.Stop();
            return;
        }

        Draw();
        _timer.Start();
    }

    private void Tick()
    {
        if (IsEffectivelyVisible)
        {
            Draw();
        }
    }

    private void Draw()
    {
        if (Sprite is not { } sprite)
        {
            return;
        }

        int sequence = Math.Min(Sequence, sprite.SequenceCount - 1);
        int time = (int)(_clock.ElapsedMilliseconds * 60 / 1000);
        if (sprite.PlaysOnce(sequence))
        {
            time %= sprite.Duration(sequence) + 90; // a pause on the final pose, then start over
        }

        RgbaImage image = sprite.Render(time, Area, Area, OriginX, OriginY, Math.Max(0, sequence));
        _bitmap ??= new WriteableBitmap(new PixelSize(Area, Area), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Unpremul);
        using (ILockedFramebuffer fb = _bitmap.Lock())
        {
            for (int y = 0; y < Area; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(image.Pixels, y * Area * 4, fb.Address + y * fb.RowBytes, Area * 4);
            }
        }

        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_bitmap is not null && Sprite is not null)
        {
            context.DrawImage(_bitmap, new Rect(0, 0, Area, Area), new Rect(0, 0, Area * 2, Area * 2));
        }
    }
}
