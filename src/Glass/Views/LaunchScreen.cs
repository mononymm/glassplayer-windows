using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Glass.Controls;
using static Glass.Controls.Ui;

namespace Glass.Views;

/// <summary>
/// The first screen: Desktop or Theater. The red ring starts on the mode used last, so OK alone goes.
/// Arrows / OK / Esc for the remote and keyboard; hover and click for the mouse. The library loads
/// behind it meanwhile.
/// </summary>
public sealed class LaunchScreen : Grid
{
    readonly Action<bool> pick;      // true = theater
    readonly Action quit;
    readonly Card[] cards;
    int sel;
    bool done;

    static readonly Color Red = Color.FromRgb(0xFF, 0x45, 0x40);

    public LaunchScreen(bool lastTheater, Action<bool> pick, Action quit)
    {
        this.pick = pick;
        this.quit = quit;
        Background = Ui.Bg;
        // a faint red glow low in the frame
        Children.Add(new Border
        {
            Background = new RadialGradientBrush(Color.FromArgb(0x1C, 0xF0, 0x30, 0x2C), Color.FromArgb(0, 0xF0, 0x30, 0x2C))
            {
                Center = new Point(0.5, 0.62), GradientOrigin = new Point(0.5, 0.62), RadiusX = 0.5, RadiusY = 0.85,
            },
        });

        // laid out at 1920 x 1080 and scaled to the window, so it looks the same on any screen
        var design = new StackPanel { Width = 1920, Height = 1080 };
        design.Children.Add(new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/logo.png")),
            Width = 76, Height = 76, Margin = new Thickness(0, 112, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
        }.With(i => RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality)));
        design.Children.Add(T("How are you watching?", 46, FontWeights.Bold).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 34, 0, 0); }));
        design.Children.Add(T("You can switch any time with Ctrl+T.", 21, color: Muted).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 12, 0, 0); }));

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 74, 0, 0) };
        cards = new[]
        {
            new Card("Desktop", "Keyboard and mouse, in a window", DesktopArt(), !lastTheater),
            new Card("Theater", "Full screen, for the remote and the couch", TheaterArt(), lastTheater),
        };
        for (int i = 0; i < cards.Length; i++)
        {
            var idx = i;
            var c = cards[i];
            c.Margin = new Thickness(i == 0 ? 0 : 80, 0, 0, 0);
            c.MouseEnter += (_, _) => Select(idx);
            c.MouseLeftButtonUp += (_, e) => { e.Handled = true; Select(idx); Go(); };
            row.Children.Add(c);
        }
        design.Children.Add(row);

        var hints = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 150, 0, 0) };
        void Hint(string label, params string[] keys)
        {
            foreach (var k in keys) hints.Children.Add(Key(k));
            hints.Children.Add(T(label, 17, color: Muted).With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(4, 0, 34, 0); }));
        }
        Hint("choose", "◀", "▶");
        Hint("start", "OK");
        Hint("quit", "ESC");
        design.Children.Add(hints);

        Children.Add(new Viewbox { Stretch = Stretch.Uniform, Child = design });
        Select(lastTheater ? 1 : 0, animate: false);
    }

    static Border Key(string label) => new()
    {
        MinWidth = 36, Height = 34, Padding = new Thickness(9, 0, 9, 0), Margin = new Thickness(0, 0, 6, 0),
        CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)),
        BorderBrush = new SolidColorBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1.2),
        Child = T(label, 15, FontWeights.Bold).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }),
    };

    void Select(int i, bool animate = true)
    {
        sel = Math.Clamp(i, 0, cards.Length - 1);
        for (int k = 0; k < cards.Length; k++) cards[k].SetFocused(k == sel, animate);
    }

    void Go()
    {
        if (done) return;
        done = true;
        pick(sel == 1);
    }

    /// <summary>Keys while the screen is up (the window sends them all here).</summary>
    public void Key(KeyEventArgs e)
    {
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case System.Windows.Input.Key.Left or System.Windows.Input.Key.Up: Select(sel - 1); break;
            case System.Windows.Input.Key.Right or System.Windows.Input.Key.Down: Select(sel + 1); break;
            case System.Windows.Input.Key.Tab: Select(sel == 0 ? 1 : 0); break;
            case System.Windows.Input.Key.Enter or System.Windows.Input.Key.Space or System.Windows.Input.Key.Select or System.Windows.Input.Key.MediaPlayPause or System.Windows.Input.Key.Play: Go(); break;
            case System.Windows.Input.Key.Escape or System.Windows.Input.Key.BrowserBack: quit(); break;
        }
        e.Handled = true;
    }

    // ---------------------------------------------------------------- a choice card

    sealed class Card : Grid
    {
        readonly Border face, ring;
        readonly FrameworkElement art;
        readonly TextBlock title, sub;
        readonly ScaleTransform scale = new(1, 1);
        readonly SolidColorBrush fill = new(Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF));
        readonly GradientStop sheen = new(Color.FromArgb(0x08, 0xFF, 0xFF, 0xFF), 0.24);

        public Card(string name, string line, FrameworkElement picture, bool lastUsed)
        {
            Width = 560; Height = 400;
            Cursor = Cursors.Hand;
            RenderTransform = scale;
            RenderTransformOrigin = new Point(0.5, 0.5);

            // the red ring, just outside the card, with a glow
            ring = new Border
            {
                Margin = new Thickness(-7), CornerRadius = new CornerRadius(35), BorderThickness = new Thickness(3.5),
                BorderBrush = new SolidColorBrush(Red), Opacity = 0, IsHitTestVisible = false,
                Effect = new DropShadowEffect { Color = AccentColor, BlurRadius = 26, ShadowDepth = 0, Opacity = 0.9 },
            };
            Children.Add(ring);

            // glass: a faint fill, a diagonal sheen, light along the top and a brighter top edge
            face = new Border
            {
                CornerRadius = new CornerRadius(28), Background = fill, BorderThickness = new Thickness(1.4),
                BorderBrush = new LinearGradientBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF), 90),
            };
            Children.Add(face);
            var gloss = new Grid { IsHitTestVisible = false, Clip = new RectangleGeometry(new Rect(0, 0, 560, 400), 28, 28) };
            gloss.Children.Add(new Rectangle
            {
                Fill = new LinearGradientBrush(new GradientStopCollection
                {
                    new(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 0.12), sheen, new(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 0.36),
                }, new Point(0, 0), new Point(1, 1)),
            });
            gloss.Children.Add(new Rectangle
            {
                Height = 130, VerticalAlignment = VerticalAlignment.Top,
                Fill = new LinearGradientBrush(Color.FromArgb(0x10, 0xFF, 0xFF, 0xFF), Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 90),
            });
            Children.Add(gloss);

            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 46) };
            art = picture;
            art.Margin = new Thickness(0, 0, 0, 30);
            art.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(art);
            title = T(name, 40, FontWeights.Bold).With(t => t.HorizontalAlignment = HorizontalAlignment.Center);
            sub = T(line, 20, color: Muted).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 8, 0, 0); });
            stack.Children.Add(title);
            stack.Children.Add(sub);
            Children.Add(stack);

            if (lastUsed)
                Children.Add(new Border
                {
                    Background = Accent, CornerRadius = new CornerRadius(15), Padding = new Thickness(14, 5, 14, 6),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 22, 22, 0),
                    Child = T("LAST USED", 14, FontWeights.Bold, Brushes.White),
                });
        }

        public void SetFocused(bool on, bool animate)
        {
            var dur = animate ? TimeSpan.FromMilliseconds(180) : TimeSpan.Zero;
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            void To(DependencyObject o, DependencyProperty p, double v)
                => ((IAnimatable)o).BeginAnimation(p, new DoubleAnimation(v, dur) { EasingFunction = ease });
            To(scale, ScaleTransform.ScaleXProperty, on ? 1.04 : 1);
            To(scale, ScaleTransform.ScaleYProperty, on ? 1.04 : 1);
            To(ring, OpacityProperty, on ? 1 : 0);
            To(art, OpacityProperty, on ? 1 : 0.55);
            To(title, OpacityProperty, on ? 1 : 0.72);
            To(sub, OpacityProperty, on ? 1 : 0.7);
            fill.Color = Color.FromArgb((byte)(on ? 0x1A : 0x0D), 0xFF, 0xFF, 0xFF);
            sheen.Color = Color.FromArgb((byte)(on ? 0x12 : 0x08), 0xFF, 0xFF, 0xFF);
        }
    }

    // ---------------------------------------------------------------- pictures (vector, crisp at any size)

    static readonly Brush Line = Brushes.White;
    const double Stroke = 4.5;

    static Shape S(Shape s, double x = 0, double y = 0)
    {
        s.Stroke ??= Line;
        if (s.StrokeThickness == 1) s.StrokeThickness = Stroke;
        s.StrokeLineJoin = PenLineJoin.Round;
        s.StrokeStartLineCap = s.StrokeEndLineCap = PenLineCap.Round;
        Canvas.SetLeft(s, x);
        Canvas.SetTop(s, y);
        return s;
    }

    static Shape Box(double x, double y, double w, double h, double r, Brush? fill = null, Brush? stroke = null, double t = Stroke)
        => S(new Rectangle { Width = w, Height = h, RadiusX = r, RadiusY = r, Fill = fill, Stroke = stroke ?? Line, StrokeThickness = t }, x, y);

    static Shape Seg(double x1, double y1, double x2, double y2) => S(new System.Windows.Shapes.Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2 });

    static Brush Glassy(byte top, byte bottom) =>
        new LinearGradientBrush(Color.FromArgb(top, 0xFF, 0xFF, 0xFF), Color.FromArgb(bottom, 0xFF, 0xFF, 0xFF), 90);

    /// <summary>A monitor showing the library (one tile picked in red), a keyboard and a mouse.</summary>
    static FrameworkElement DesktopArt()
    {
        var c = new Canvas { Width = 430, Height = 220 };
        var dim = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF));
        // monitor
        c.Children.Add(Box(95, 6, 240, 152, 13, Glassy(0x1C, 0x06)));
        c.Children.Add(Box(117, 26, 92, 11, 5.5, dim, Brushes.Transparent, 0));
        for (int i = 0; i < 4; i++)
        {
            var picked = i == 0;
            c.Children.Add(Box(117 + i * 51, 50, 42, 84, 7,
                picked ? new SolidColorBrush(Color.FromArgb(0x38, 0xF0, 0x30, 0x2C)) : new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)),
                picked ? new SolidColorBrush(Red) : Brushes.Transparent, picked ? 2.5 : 0));
        }
        // stand
        c.Children.Add(Seg(215, 160, 215, 190));
        c.Children.Add(Seg(170, 192, 260, 192));
        // keyboard, with two rows of keys
        c.Children.Add(Box(8, 168, 132, 44, 8, Glassy(0x14, 0x04)));
        for (int r = 0; r < 2; r++)
            for (int k = 0; k < 7; k++)
                c.Children.Add(Box(20 + k * 16 + (r == 1 ? 8 : 0), 178 + r * 13, 10, 7, 2, dim, Brushes.Transparent, 0));
        // mouse
        c.Children.Add(Box(362, 140, 46, 72, 23, Glassy(0x14, 0x04)));
        c.Children.Add(Seg(385, 150, 385, 166));
        return c;
    }

    /// <summary>A TV with a red play button on it, and a remote.</summary>
    static FrameworkElement TheaterArt()
    {
        var c = new Canvas { Width = 430, Height = 220 };
        // TV
        c.Children.Add(Box(30, 4, 320, 186, 12, Glassy(0x1C, 0x06)));
        var play = new Polygon
        {
            Points = new PointCollection { new(0, 0), new(52, 30), new(0, 60) }, Fill = new SolidColorBrush(Color.FromRgb(0xF0, 0x30, 0x2C)),
            StrokeThickness = 6, Stroke = new SolidColorBrush(Color.FromRgb(0xF0, 0x30, 0x2C)), StrokeLineJoin = PenLineJoin.Round,
            Effect = new DropShadowEffect { Color = AccentColor, BlurRadius = 22, ShadowDepth = 0, Opacity = 0.8 },
        };
        Canvas.SetLeft(play, 174);   // centred on its balance point, a third in from the flat side
        Canvas.SetTop(play, 67);
        c.Children.Add(play);
        // feet
        c.Children.Add(Seg(92, 192, 76, 214));
        c.Children.Add(Seg(288, 192, 304, 214));
        // remote, tilted
        var remote = new Canvas { Width = 44, Height = 132, RenderTransform = new RotateTransform(16, 22, 66) };
        remote.Children.Add(Box(0, 0, 44, 132, 22, Glassy(0x16, 0x04)));
        remote.Children.Add(S(new Ellipse { Width = 22, Height = 22, StrokeThickness = 3.5 }, 11, 16));
        foreach (var (x, y) in new[] { (13.0, 56.0), (25.0, 56.0), (13.0, 72.0), (25.0, 72.0), (13.0, 88.0), (25.0, 88.0) })
            remote.Children.Add(S(new Ellipse { Width = 6, Height = 6, Fill = Line, Stroke = Brushes.Transparent, StrokeThickness = 0 }, x, y));
        Canvas.SetLeft(remote, 372);
        Canvas.SetTop(remote, 70);
        c.Children.Add(remote);
        return c;
    }
}
