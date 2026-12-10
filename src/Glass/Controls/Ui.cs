using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Glass.Data;

namespace Glass.Controls;

/// <summary>Small factory for the app's look, so pages stay readable.</summary>
public static class Ui
{
    public static readonly Color AccentColor = Color.FromRgb(0xF0, 0x30, 0x2C);
    public static readonly Brush Accent = Freeze(new SolidColorBrush(AccentColor));
    public static readonly Color BgColor = Color.FromRgb(0x00, 0x00, 0x00);   // AMOLED: true black, like the TV app
    public static readonly Brush Bg = Freeze(new SolidColorBrush(BgColor));
    public static readonly Brush Text = Freeze(new SolidColorBrush(Color.FromRgb(0xF4, 0xF5, 0xF7)));
    public static readonly Brush Muted = Freeze(new SolidColorBrush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF)));
    public static readonly Brush Faint = Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)));
    public static readonly Brush GlassFill = Freeze(new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)));
    public static readonly Brush GlassHover = Freeze(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));
    public static readonly Brush GlassEdge = Freeze(new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)));
    public static readonly Brush Placeholder = Freeze(new SolidColorBrush(Color.FromRgb(0x1A, 0x1C, 0x22)));
    /// <summary>Left edge of page content, clear of the collapsed sidebar.</summary>
    public const double Inset = 100;
    public static readonly FontFamily Font = new("Inter, Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    // Segoe Fluent / MDL2 glyphs
    public const string IcoHome = "", IcoTv = "", IcoMovie = "", IcoSearch = "", IcoSettings = "",
        IcoPlay = "", IcoBack = "", IcoCheck = "", IcoChevronR = "", IcoChevronL = "", IcoRefresh = "",
        IcoFolder = "", IcoInfo = "";

    public static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    public static TextBlock T(string text, double size = 14, FontWeight? weight = null, Brush? color = null, double opacity = 1)
        => new()
        {
            Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, Foreground = color ?? Text,
            FontFamily = Font, Opacity = opacity, TextTrimming = TextTrimming.CharacterEllipsis,
        };

    public static TextBlock Icon(string glyph, double size = 16, Brush? color = null)
        => new() { Text = glyph, FontFamily = Icons, FontSize = size, Foreground = color ?? Text, VerticalAlignment = VerticalAlignment.Center };

    public static Image Art(string? path, int decodeWidth, Stretch stretch = Stretch.UniformToFill)
    {
        var img = new Image { Stretch = stretch };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        Controls.Art.SetWidth(img, decodeWidth);
        Controls.Art.SetPath(img, path);
        return img;
    }

    /// <summary>Pill button. Accent = solid red, otherwise translucent glass.</summary>
    public static Button Pill(string label, string? glyph, Action onClick, bool accent = false, double height = 40)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (glyph != null) sp.Children.Add(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 14, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White });
        sp.Children.Add(new TextBlock { Text = label, FontFamily = Font, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
        var b = Chrome(sp, accent ? Accent : GlassFill, accent ? new SolidColorBrush(Color.FromRgb(0xFF, 0x4A, 0x45)) : GlassHover, new CornerRadius(height / 2), new Thickness(20, 0, 20, 0));
        b.Height = height;
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Button Round(string glyph, Action onClick, double size = 40, string? tip = null)
    {
        var b = Chrome(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = size * 0.36, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            GlassFill, GlassHover, new CornerRadius(size / 2), new Thickness(0));
        b.Width = b.Height = size;
        b.ToolTip = tip;
        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>A Button whose whole look is one rounded border with a hover tint.</summary>
    public static Button Chrome(UIElement content, Brush fill, Brush hover, CornerRadius radius, Thickness padding, bool stretch = false)
    {
        var tpl = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border), "bd");
        bd.SetValue(Border.BackgroundProperty, fill);
        bd.SetValue(Border.CornerRadiusProperty, radius);
        bd.SetValue(Border.BorderBrushProperty, GlassEdge);
        bd.SetValue(Border.BorderThicknessProperty, new Thickness(fill == Accent ? 0 : 1));
        bd.SetValue(Border.PaddingProperty, padding);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        tpl.VisualTree = bd;
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, hover, "bd"));
        tpl.Triggers.Add(over);
        var press = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        press.Setters.Add(new Setter(UIElement.OpacityProperty, 0.8, "bd"));
        tpl.Triggers.Add(press);
        return new Button { Template = tpl, Content = content, Cursor = Cursors.Hand, Focusable = false };
    }

    /// <summary>
    /// Hover for cards: a small lift (mostly upward, so titles below stay clear), a red glow and a thin
    /// red rim drawn inside the card's own rounded corners.
    /// </summary>
    public static void Hoverable(Border frame, Grid content, double radius)
    {
        var st = new ScaleTransform(1, 1);
        frame.RenderTransform = st;
        frame.RenderTransformOrigin = new Point(0.5, 0.85);
        frame.Cursor = Cursors.Hand;
        var glow = new DropShadowEffect { Color = Color.FromRgb(0xFF, 0x3B, 0x36), BlurRadius = 0, ShadowDepth = 0, Opacity = 0 };
        frame.Effect = glow;
        var rimBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x55)) { Opacity = 0 };
        content.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1.5), BorderBrush = rimBrush, IsHitTestVisible = false,
        });
        var dur = TimeSpan.FromMilliseconds(170);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        void To(double sc, double o, double blur, double r)
        {
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(sc, dur) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(sc, dur) { EasingFunction = ease });
            glow.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(o, dur));
            glow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(blur, dur));
            rimBrush.BeginAnimation(SolidColorBrush.OpacityProperty, new DoubleAnimation(r, dur));
        }
        frame.MouseEnter += (_, _) => { if (frame.Parent is UIElement p) Panel.SetZIndex(p, 1); To(1.025, 0.9, 30, 0.9); };
        frame.MouseLeave += (_, _) => { if (frame.Parent is UIElement p) Panel.SetZIndex(p, 0); To(1, 0, 0, 0); };
    }

    /// <summary>
    /// Red outlined play triangle with a soft glow, centred on its visual weight. Drawn in a roomy box
    /// so the glow fades out naturally instead of being cut off square at the triangle's edges.
    /// </summary>
    public static FrameworkElement PlayOutline(double size)
    {
        var box = size * 3;
        var w = size * 0.86; var h = size;
        // a triangle's weight sits a third of the way in from its flat side: put that point at the centre
        var x0 = box / 2 - w / 3; var y0 = box / 2 - h / 2;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var geo = Geometry.Parse(string.Format(inv, "M {0},{1} L {2},{3} L {0},{4} Z", x0, y0, x0 + w, box / 2, y0 + h));
        geo.Freeze();
        var canvas = new Grid { Width = box, Height = box, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        // glow: a wide, blurred copy of the outline
        canvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = geo, Stroke = Accent, StrokeThickness = 7, StrokeLineJoin = PenLineJoin.Round, Opacity = 0.55,
            Effect = new BlurEffect { Radius = 12, KernelType = KernelType.Gaussian },
        });
        // a dark halo so the outline reads on bright stills
        canvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = geo, Stroke = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)), StrokeThickness = 5, StrokeLineJoin = PenLineJoin.Round,
            Effect = new BlurEffect { Radius = 4 },
        });
        canvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = geo, Stroke = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x40)), StrokeThickness = 2.6, StrokeLineJoin = PenLineJoin.Round,
        });
        return canvas;
    }

    public static UIElement ProgressBar(double value, double width)
    {
        var g = new Grid { Height = 4, Width = width, VerticalAlignment = VerticalAlignment.Bottom };
        g.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), CornerRadius = new CornerRadius(2) });
        g.Children.Add(new Border { Background = Accent, CornerRadius = new CornerRadius(2), Width = Math.Max(4, width * value), HorizontalAlignment = HorizontalAlignment.Left });
        return g;
    }

    public static Border Badge(UIElement content, Brush? bg = null) => new()
    {
        Child = content, Background = bg ?? Accent, CornerRadius = new CornerRadius(10), Padding = new Thickness(7, 2, 7, 2),
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8),
    };

    /// <summary>Portrait poster card (shows, movies, seasons).</summary>
    // ---------------------------------------------------------------- tile sizes (fixed steps)

    public static readonly (string label, double size)[] TileSizes =
        { ("Extra small", 136), ("Small", 168), ("Medium", 204), ("Large", 248), ("Extra large", 300) };

    public static double SnapTile(double v) => TileSizes.OrderBy(t => Math.Abs(t.size - v)).First().size;

    public static double StepTile(double v, int by)
    {
        var i = Array.FindIndex(TileSizes, t => t.size == SnapTile(v));
        return TileSizes[Math.Clamp(i + by, 0, TileSizes.Length - 1)].size;
    }

    /// <summary>Glass pill with four poster icons of growing size; the current one is red.</summary>
    public static FrameworkElement TilePicker(double current, Action<double> pick)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var now = SnapTile(current);
        for (int i = 0; i < TileSizes.Length; i++)
        {
            var (label, size) = TileSizes[i];
            var on = size == now;
            var hgt = 9 + i * 3;
            var glyph = new Border
            {
                Width = hgt * 0.68, Height = hgt, CornerRadius = new CornerRadius(2.5),
                BorderThickness = new Thickness(1.6), BorderBrush = on ? Accent : Muted,
                Background = on ? new SolidColorBrush(Color.FromArgb(0x40, AccentColor.R, AccentColor.G, AccentColor.B)) : Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var b = Chrome(glyph, on ? new SolidColorBrush(Color.FromArgb(0x2E, AccentColor.R, AccentColor.G, AccentColor.B)) : Brushes.Transparent,
                GlassFill, new CornerRadius(12), new Thickness(0));
            b.Width = 34; b.Height = 30; b.BorderThickness = new Thickness(0);
            b.ToolTip = label + " tiles";
            var sz = size;
            b.Click += (_, _) => pick(sz);
            row.Children.Add(b);
        }
        return new Border
        {
            Child = row, Background = GlassFill, BorderBrush = GlassEdge, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16), Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Right,
            ToolTip = "Tile size (Ctrl + mouse wheel)",
        };
    }

    /// <summary>Set by the window: builds the right-click entries for an item.</summary>
    public static Func<Item, IEnumerable<(string, string, Action)?>>? MenuFor;

    public static FrameworkElement PosterCard(PlexLibrary lib, Item it, double w, Action onClick)
    {
        var h = w * 1.5;
        var frame = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(10), Background = Placeholder };
        var g = new Grid();
        g.Children.Add(new Border
        {
            Child = Art(lib.Poster(it), (int)Math.Round(w * 1.6 / 40) * 40),
            Clip = new RectangleGeometry(new Rect(0.75, 0.75, w - 1.5, h - 1.5), 9.25, 9.25),
        });
        if (it.Kind is Kind.Movie && it.Watched || it.Kind is Kind.Show && it.UnwatchedCount == 0)
            g.Children.Add(Badge(Icon(IcoCheck, 10, Brushes.White)));
        else if (it.Kind is Kind.Show && it.UnwatchedCount > 0 && it.Episodes.Any(e => e.Watched))
            g.Children.Add(Badge(T(it.UnwatchedCount.ToString(), 11, FontWeights.Bold, Brushes.White)));
        if (it.InProgress) g.Children.Add(new Border { Child = ProgressBar(it.Progress, w - 16), Margin = new Thickness(8), VerticalAlignment = VerticalAlignment.Bottom });
        frame.Child = g;

        var sp = new StackPanel { Width = w };
        sp.Children.Add(frame);
        sp.Children.Add(T(it.DisplayTitle, 13, FontWeights.SemiBold).With(t => t.Margin = new Thickness(2, 8, 2, 0)));
        var sub = it.Kind == Kind.Show ? $"{it.Children.Count} season{(it.Children.Count == 1 ? "" : "s")}" : it.SubLine;
        if (sub != "") sp.Children.Add(T(sub, 12, color: Muted).With(t => t.Margin = new Thickness(2, 2, 2, 0)));
        Hoverable(frame, g, 10);
        sp.Cursor = Cursors.Hand;
        sp.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        sp.ToolTip = null;
        sp.Tag = it;
        if (MenuFor != null) RightClick(sp, () => MenuFor(it), it);
        return sp;
    }

    /// <summary>Landscape card with an episode still (Continue watching).</summary>
    public static FrameworkElement StillCard(PlexLibrary lib, Item it, double w, Action onClick)
    {
        var h = w * 9 / 16;
        var frame = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(12), Background = Placeholder };
        var g = new Grid();
        var pic = new Grid { Clip = new RectangleGeometry(new Rect(0.75, 0.75, w - 1.5, h - 1.5), 11.25, 11.25) };
        g.Children.Add(pic);
        pic.Children.Add(Art(lib.Still(it), (int)Math.Round(w * 1.5 / 80) * 80));
        pic.Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush(Colors.Transparent, Color.FromArgb(0xB0, 0, 0, 0), 90),
            Height = h * 0.45, VerticalAlignment = VerticalAlignment.Bottom,
        });
        // show logo on the still when there is one, like the big apps do
        var logo = lib.Logo(it);
        if (logo != null)
            g.Children.Add(Art(logo, 360, Stretch.Uniform).With(i =>
            {
                i.MaxWidth = w * 0.42; i.MaxHeight = h * 0.28; i.HorizontalAlignment = HorizontalAlignment.Left;
                i.VerticalAlignment = VerticalAlignment.Bottom; i.Margin = new Thickness(12, 0, 0, 18);
            }));
        if (it.InProgress) g.Children.Add(new Border { Child = ProgressBar(it.Progress, w - 24), Margin = new Thickness(12, 0, 12, 9), VerticalAlignment = VerticalAlignment.Bottom });
        var play = new Grid { Opacity = 0, IsHitTestVisible = false, Children = { PlayOutline(26) } };
        g.Children.Add(play);
        frame.Child = g;

        var sp = new StackPanel { Width = w };
        sp.Children.Add(frame);
        sp.Children.Add(T(it.DisplayTitle, 14, FontWeights.SemiBold).With(t => t.Margin = new Thickness(2, 9, 2, 0)));
        var sub = it.Kind == Kind.Episode ? $"{it.Code} · {it.Title}" : it.SubLine;
        sp.Children.Add(T(sub + (it.InProgress ? "  ·  " + it.RemainingText : ""), 12, color: Muted).With(t => t.Margin = new Thickness(2, 2, 2, 0)));
        Hoverable(frame, g, 12);
        frame.MouseEnter += (_, _) => play.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
        frame.MouseLeave += (_, _) => play.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)));
        sp.Cursor = Cursors.Hand;
        sp.Tag = it;
        sp.MouseLeftButtonUp += (_, e) => { e.Handled = true; onClick(); };
        if (MenuFor != null) RightClick(sp, () => MenuFor(it), it);
        return sp;
    }

    /// <summary>A titled horizontal row with arrow buttons that appear on hover.</summary>
    public static FrameworkElement Row(string title, IEnumerable<FrameworkElement> cards, Action? seeAll = null, double gap = 18)
    {
        var outer = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        var head = new DockPanel { Margin = new Thickness(Ui.Inset, 0, 64, -6), LastChildFill = false };
        var titleText = T(title, 20, FontWeights.Bold);
        head.Children.Add(titleText);
        if (seeAll != null)
        {
            var link = Chrome(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { T("See all", 13, FontWeights.SemiBold, Muted), Icon(IcoChevronR, 10, Muted).With(i => i.Margin = new Thickness(6, 2, 0, 0)) }
            }, Brushes.Transparent, GlassFill, new CornerRadius(12), new Thickness(10, 4, 10, 4));
            link.BorderThickness = new Thickness(0);
            link.Click += (_, _) => seeAll();
            link.Margin = new Thickness(12, 0, 0, 0);
            DockPanel.SetDock(link, Dock.Left);
            head.Children.Add(link);
        }
        outer.Children.Add(head);

        var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Ui.Inset, 22, 64, 22) };
        foreach (var c in cards) { c.Margin = new Thickness(0, 0, gap, 0); panel.Children.Add(c); }
        var sv = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = panel, Focusable = false,
        };
        SmoothScroll.SetHorizontal(sv, true);

        var host = new Grid();
        host.Children.Add(sv);
        // Cards fade out at an edge where the row goes on (a mask on the row itself, so the fade follows
        // every card exactly, hovered ones included, with no shaded box laid over them). The arrows sit
        // on the faded part and appear on hover.
        void UpdateMask()
        {
            var w = sv.ActualWidth;
            if (w <= 0) return;
            var moreLeft = sv.HorizontalOffset > 1;
            var moreRight = sv.HorizontalOffset < sv.ScrollableWidth - 1;
            if (!moreLeft && !moreRight) { sv.OpacityMask = null; return; }
            Color On(double a) => Color.FromArgb((byte)(255 * a), 0, 0, 0);
            double X(double px) => Math.Clamp(px / w, 0, 1);
            var stops = new GradientStopCollection();
            if (moreLeft)
            {
                stops.Add(new GradientStop(On(0), 0));
                stops.Add(new GradientStop(On(0), X(30)));
                stops.Add(new GradientStop(On(0.35), X(75)));
                stops.Add(new GradientStop(On(0.75), X(125)));
                stops.Add(new GradientStop(On(1), X(185)));
            }
            else stops.Add(new GradientStop(On(1), 0));
            if (moreRight)
            {
                stops.Add(new GradientStop(On(1), X(w - 185)));
                stops.Add(new GradientStop(On(0.75), X(w - 125)));
                stops.Add(new GradientStop(On(0.35), X(w - 75)));
                stops.Add(new GradientStop(On(0), X(w - 30)));
                stops.Add(new GradientStop(On(0), 1));
            }
            else stops.Add(new GradientStop(On(1), 1));
            var br = new LinearGradientBrush(stops, new Point(0, 0.5), new Point(1, 0.5));
            br.Freeze();
            sv.OpacityMask = br;
        }
        sv.SizeChanged += (_, _) => UpdateMask();
        sv.Loaded += (_, _) => UpdateMask();

        Border Edge(bool left)
        {
            var glowFx = new DropShadowEffect { Color = Colors.White, BlurRadius = 16, ShadowDepth = 0, Opacity = 0 };
            var chevron = Icon(left ? IcoChevronL : IcoChevronR, 24, Brushes.White).With(i =>
            {
                // mirror images: each arrow sits the same distance in from its edge
                i.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                i.VerticalAlignment = VerticalAlignment.Center;
                i.Margin = new Thickness(left ? 26 : 0, 0, left ? 0 : 26, 0);
                i.Opacity = 0.75;
                i.Effect = glowFx;
            });
            var strip = new Border
            {
                Width = left ? Inset : 110, Child = chevron, Cursor = Cursors.Hand, Background = Brushes.Transparent,
                HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                Margin = new Thickness(0, 22, 0, 62),   // beside the cards, not over the titles under them
                Opacity = 0, IsHitTestVisible = false,
            };
            var dur = TimeSpan.FromMilliseconds(140);
            strip.MouseEnter += (_, _) =>
            {
                chevron.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, dur));
                glowFx.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0.85, dur));
            };
            strip.MouseLeave += (_, _) =>
            {
                chevron.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.75, dur));
                glowFx.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(0, dur));
            };
            strip.MouseLeftButtonUp += (_, e) => { e.Handled = true; SmoothScroll.ScrollRow(sv, (left ? -1 : 1) * sv.ViewportWidth * 0.8); };
            strip.MouseLeftButtonDown += (_, e) => e.Handled = true;
            return strip;
        }
        var leftEdge = Edge(true);
        var rightEdge = Edge(false);
        host.Children.Add(leftEdge);
        host.Children.Add(rightEdge);
        void Arrows(bool show)
        {
            var dur = TimeSpan.FromMilliseconds(160);
            leftEdge.IsHitTestVisible = show && sv.HorizontalOffset > 1;
            rightEdge.IsHitTestVisible = show && sv.HorizontalOffset < sv.ScrollableWidth - 1;
            leftEdge.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(leftEdge.IsHitTestVisible ? 1 : 0, dur));
            rightEdge.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(rightEdge.IsHitTestVisible ? 1 : 0, dur));
        }
        host.MouseEnter += (_, _) => Arrows(true);
        host.MouseLeave += (_, _) => Arrows(false);
        sv.ScrollChanged += (_, _) => { Arrows(host.IsMouseOver); UpdateMask(); };
        outer.Children.Add(host);
        return outer;
    }

    public static T With<T>(this T el, Action<T> set) { set(el); return el; }

    // ---------------------------------------------------------------- right-click menus

    /// <summary>A dark rounded glass menu. Entries: (label, glyph, action); null = separator.</summary>
    public static ContextMenu Menu()
    {
        var m = new ContextMenu
        {
            Template = MenuTemplate(), Placement = PlacementMode.MousePoint, HasDropShadow = false,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
        };
        // Windows wraps every entry in its own light-themed menu row; replace that row with a bare presenter
        var row = new ControlTemplate(typeof(MenuItem));
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        row.VisualTree = cp;
        var style = new Style(typeof(MenuItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, row));
        style.Setters.Add(new Setter(UIElement.FocusableProperty, false));
        m.ItemContainerStyle = style;
        // theater mode: the remote's arrows pick a row
        m.PreviewKeyDown += (_, e) => Remote.MenuKey(m, e);
        m.Opened += (_, _) => Remote.MenuOpened(m);
        return m;
    }

    public static void FillMenu(ContextMenu menu, IEnumerable<(string label, string glyph, Action click)?> entries, string? title = null, string? subtitle = null)
    {
        menu.Items.Clear();
        if (title != null)
        {
            var head = new StackPanel { Margin = new Thickness(12, 8, 12, 8), MaxWidth = 260 };
            head.Children.Add(T(title, 13.5, FontWeights.Bold));
            if (!string.IsNullOrEmpty(subtitle)) head.Children.Add(T(subtitle, 12, color: Muted).With(t => t.Margin = new Thickness(0, 2, 0, 0)));
            menu.Items.Add(head);
            menu.Items.Add(new Border { Height = 1, Background = GlassEdge, Margin = new Thickness(6, 2, 6, 4) });
        }
        foreach (var e in entries)
        {
            if (e is not { } en) { menu.Items.Add(new Border { Height = 1, Background = GlassEdge, Margin = new Thickness(6, 4, 6, 4) }); continue; }
            var red = en.label.StartsWith("Remove", StringComparison.Ordinal);
            var idleIcon = red ? Accent : Muted;
            var icon = Icon(en.glyph, 14, idleIcon).With(i => { i.Width = 20; i.TextAlignment = TextAlignment.Center; });
            var label = T(en.label, 13.5, FontWeights.Medium, red ? Accent : null).With(t => t.Margin = new Thickness(12, 0, 0, 0));
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(icon);
            row.Children.Add(label);
            var item = new Border
            {
                Child = row, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 6, 20, 6),
                Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(0, 1, 0, 1),
                BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent,   // red when the remote is on it
            };
            item.MouseEnter += (_, _) => { item.Background = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)); if (!red) icon.Foreground = Text; };
            item.MouseLeave += (_, _) => { item.Background = Brushes.Transparent; icon.Foreground = idleIcon; };
            var act = en.click;
            item.MouseLeftButtonUp += (_, ev) => { ev.Handled = true; menu.IsOpen = false; act(); };
            menu.Items.Add(item);
        }
    }

    static ControlTemplate? menuTpl;
    static ControlTemplate MenuTemplate()
    {
        if (menuTpl != null) return menuTpl;
        var tpl = new ControlTemplate(typeof(ContextMenu));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0xFA, 0x18, 0x18, 0x1D)));
        bd.SetValue(Border.BorderBrushProperty, GlassEdge);
        bd.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
        bd.SetValue(Border.PaddingProperty, new Thickness(6));
        bd.SetValue(FrameworkElement.MinWidthProperty, 230.0);
        bd.SetValue(FrameworkElement.MarginProperty, new Thickness(14));      // room for the shadow
        bd.SetValue(UIElement.EffectProperty, new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Opacity = 0.55, Color = Colors.Black });
        var ip = new FrameworkElementFactory(typeof(StackPanel));
        ip.SetValue(Panel.IsItemsHostProperty, true);
        bd.AppendChild(ip);
        tpl.VisualTree = bd;
        menuTpl = tpl;
        return tpl;
    }

    /// <summary>Gives an element a right-click menu whose entries are built when it opens (so they reflect current state).</summary>
    public static void RightClick(FrameworkElement el, Func<IEnumerable<(string, string, Action)?>> entries, Item? about = null)
    {
        var menu = Menu();
        el.ContextMenu = menu;
        void Fill() => FillMenu(menu, entries(), about?.DisplayTitle,
            about == null ? null : about.Kind == Kind.Episode ? $"{about.Code} · {about.Title}" : about.SubLine);
        el.ContextMenuOpening += (_, _) => Fill();
        Remote.MenuFill.AddOrUpdate(el, Fill);
    }
}
