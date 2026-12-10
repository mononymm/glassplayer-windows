using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Glass.Data;

namespace Glass.Controls;

/// <summary>
/// Theater mode's remote control. The arrow keys move a red ring between whatever can be clicked on
/// screen (anything with the hand pointer), and OK clicks it. Pages don't register their buttons:
/// the ring finds them, so everything new works with the remote too.
/// </summary>
public sealed class Remote
{
    /// <summary>The window's remote (menus look it up to take the arrow keys while they're open).</summary>
    public static Remote? Current { get; private set; }

    /// <summary>Raised when the ring moves to an element (pages can follow it, as Home's hero does).</summary>
    public static event Action<FrameworkElement>? Moved;

    /// <summary>Leave this element out (it can't be clicked as a whole, like the A-Z bar).</summary>
    public static readonly DependencyProperty SkipProperty =
        DependencyProperty.RegisterAttached("Skip", typeof(bool), typeof(Remote), new PropertyMetadata(false));
    public static void SetSkip(UIElement e, bool v) => e.SetValue(SkipProperty, v);

    /// <summary>Where the ring starts when a page opens.</summary>
    public static readonly DependencyProperty StartProperty =
        DependencyProperty.RegisterAttached("Start", typeof(bool), typeof(Remote), new PropertyMetadata(false));
    public static void SetStart(UIElement e, bool v) => e.SetValue(StartProperty, v);

    /// <summary>Fills an element's right-click menu (set by Ui.RightClick), so MENU can open it too.</summary>
    public static readonly ConditionalWeakTable<FrameworkElement, Action> MenuFill = new();

    readonly Grid root;
    readonly FrameworkElement pageScope, sideScope;
    readonly Canvas layer = new() { IsHitTestVisible = false };
    readonly Border ring;
    FrameworkElement? focused;
    object? focusTag;                 // to find the same thing again when a page is rebuilt
    FrameworkElement? lastInPage;     // where Right goes back to from the side bar
    DateTime trackUntil;
    bool tracking;

    public bool On { get; private set; }
    public FrameworkElement? Focused => focused;
    public bool InSide => focused != null && IsUnder(focused, sideScope);

    /// <param name="root">The window's top grid (the ring is drawn in it).</param>
    /// <param name="insertAt">Index in root to put the ring's layer at (under the player).</param>
    public Remote(Grid root, FrameworkElement pageScope, FrameworkElement sideScope, int insertAt)
    {
        this.root = root;
        this.pageScope = pageScope;
        this.sideScope = sideScope;
        ring = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x40)), BorderThickness = new Thickness(3),
            Effect = new DropShadowEffect { Color = Ui.AccentColor, BlurRadius = 18, ShadowDepth = 0, Opacity = 0.85 },
            Visibility = Visibility.Collapsed,
        };
        layer.Children.Add(ring);
        root.Children.Insert(insertAt, layer);
        root.LayoutUpdated += (_, _) => { if (On) Place(); };
        Current = this;
    }

    public void SetOn(bool on)
    {
        if (On == on) return;
        On = on;
        if (!on) { Blur(); ring.Visibility = Visibility.Collapsed; }
    }

    // ---------------------------------------------------------------- finding things to focus

    static bool IsUnder(DependencyObject d, DependencyObject ancestor)
    {
        for (var p = d; p != null; p = VisualTreeHelper.GetParent(p))
            if (ReferenceEquals(p, ancestor)) return true;
        return false;
    }

    bool Attached(FrameworkElement el) => el.IsVisible && IsUnder(el, root);

    static bool Clickable(FrameworkElement fe) =>
        (fe.Cursor == Cursors.Hand || fe is TextBox) && fe.IsEnabled && fe.Opacity > 0.05 && !(bool)fe.GetValue(SkipProperty);

    /// <summary>Everything clickable under scope: the outermost hand-pointer elements that are showing.</summary>
    static List<FrameworkElement> Targets(DependencyObject scope)
    {
        var list = new List<FrameworkElement>();
        void Walk(DependencyObject d)
        {
            if (d is UIElement u && (!u.IsVisible || !u.IsHitTestVisible)) return;
            if (d is FrameworkElement fe && Clickable(fe)) { list.Add(fe); return; }
            var n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) Walk(VisualTreeHelper.GetChild(d, i));
        }
        Walk(scope);
        return list;
    }

    Rect Bounds(FrameworkElement el)
    {
        try { return el.TransformToAncestor(root).TransformBounds(new Rect(el.RenderSize)); }
        catch { return Rect.Empty; }
    }

    /// <summary>What the ring goes around: a card's picture rather than the picture and its caption.</summary>
    static FrameworkElement RingOf(FrameworkElement el)
    {
        if (el is Panel p)
            foreach (var c in p.Children)
                if (c is Border { Cursor: var cur } b && cur == Cursors.Hand) return b;
        return el;
    }

    static double RadiusOf(FrameworkElement el)
    {
        if (el is Border b) return b.CornerRadius.TopLeft;
        if (el is Control c && c.Template != null && VisualTreeHelper.GetChildrenCount(c) > 0 && VisualTreeHelper.GetChild(c, 0) is Border tb)
            return tb.CornerRadius.TopLeft;
        if (el is TextBox) return 24;
        return 10;
    }

    // ---------------------------------------------------------------- moving the ring

    public void Focus(FrameworkElement? el, bool scroll = true)
    {
        if (ReferenceEquals(el, focused)) { Place(); return; }
        Blur();
        focused = el;
        if (el == null) { ring.Visibility = Visibility.Collapsed; return; }
        focusTag = el.Tag switch { Item it => it.Id, string s => s, _ => null };
        if (!IsUnder(el, sideScope)) lastInPage = el;
        if (el is TextBox tb) tb.Focus();
        else if (Keyboard.FocusedElement is TextBox) Keyboard.ClearFocus();
        Hover(el, true);
        if (scroll)
        {
            var r = RingOf(el);
            // leave room around it, so it doesn't stop under the faded edge of a row
            r.BringIntoView(new Rect(-140, -110, r.ActualWidth + 280, r.ActualHeight + 220));
        }
        Track();
        Moved?.Invoke(el);
    }

    void Blur()
    {
        if (focused != null && focused.IsVisible) Hover(focused, false);
        focused = null;
    }

    /// <summary>Plays the element's own hover effects (lift, glow, white pill) as if the pointer were on it.</summary>
    static void Hover(FrameworkElement el, bool on)
    {
        void Raise(UIElement u) => u.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = on ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });
        Raise(el);
        var r = RingOf(el);
        if (!ReferenceEquals(r, el)) Raise(r);
    }

    /// <summary>Follows the element for a moment while it animates or its row scrolls.</summary>
    void Track()
    {
        trackUntil = DateTime.UtcNow.AddMilliseconds(700);
        if (tracking) return;
        tracking = true;
        CompositionTarget.Rendering += OnFrame;
    }

    void OnFrame(object? s, EventArgs e)
    {
        Place();
        if (DateTime.UtcNow < trackUntil) return;
        CompositionTarget.Rendering -= OnFrame;
        tracking = false;
    }

    void Place()
    {
        if (!On || focused == null) { ring.Visibility = Visibility.Collapsed; return; }
        if (!Attached(focused)) { Refind(); if (focused == null) return; }
        var target = RingOf(focused);
        var b = Bounds(target);
        if (b.IsEmpty) { ring.Visibility = Visibility.Collapsed; return; }
        const double gap = 5;
        var scale = b.Width / Math.Max(1, target.ActualWidth);
        Canvas.SetLeft(ring, b.X - gap);
        Canvas.SetTop(ring, b.Y - gap);
        ring.Width = b.Width + 2 * gap;
        ring.Height = b.Height + 2 * gap;
        ring.CornerRadius = new CornerRadius(RadiusOf(target) * scale + gap);
        ring.Visibility = Visibility.Visible;
    }

    /// <summary>The page was rebuilt (a mark, a refresh, back from playing): find the same thing again.</summary>
    void Refind()
    {
        var tag = focusTag;
        focused = null;
        FrameworkElement? match = null;
        if (tag != null)
            foreach (var t in Targets(root))
                if (t.Tag is Item it && tag is int id && it.Id == id || t.Tag is string s && tag is string ts && s == ts) { match = t; break; }
        if (match != null) Focus(match, scroll: false);
        else StartPage();
    }

    /// <summary>The page's start: the element marked as such, else the top-left one.</summary>
    public void StartPage(FrameworkElement? page = null)
    {
        if (!On) return;
        page ??= pageScope;
        var all = Targets(page);
        var start = all.FirstOrDefault(t => (bool)t.GetValue(StartProperty))
            ?? all.Select(t => (t, b: Bounds(t))).Where(x => !x.b.IsEmpty)
                  .OrderBy(x => Math.Round(x.b.Top / 40)).ThenBy(x => x.b.Left).Select(x => x.t).FirstOrDefault();
        Focus(start);
    }

    /// <summary>
    /// A page has opened. The ring goes where it was on that page before (going back), else onto the
    /// same title if the page has it (a page rebuilt after marking or playing), else the page's start.
    /// </summary>
    public void Arrive(FrameworkElement page, FrameworkElement? remembered)
    {
        if (!On) return;
        if (remembered != null && Attached(remembered)) { Focus(remembered); return; }
        var tag = focusTag;
        if (tag != null)
            foreach (var t in Targets(page))
                if (t.Tag is Item it && tag is int id && it.Id == id) { Focus(t); return; }
        StartPage(page);
    }

    // ---------------------------------------------------------------- arrows

    public enum Dir { Left, Right, Up, Down }

    /// <summary>Moves the ring. Returns false when there's nothing that way (the caller may go elsewhere).</summary>
    public bool Move(Dir d)
    {
        if (focused == null || !Attached(focused)) { StartPage(); return true; }
        var inSide = InSide;
        var scope = inSide ? sideScope : pageScope;
        var from = Bounds(RingOf(focused));
        FrameworkElement? best = null;
        var bestScore = double.MaxValue;
        foreach (var t in Targets(scope))
        {
            if (ReferenceEquals(t, focused)) continue;
            var r = Bounds(RingOf(t));
            if (r.IsEmpty) continue;
            double primary, cross, offset;
            switch (d)
            {
                case Dir.Right:
                    if (r.Left < from.Left + 4 || r.X + r.Width / 2 <= from.X + from.Width / 2) continue;
                    primary = Math.Max(0, r.Left - from.Right);
                    cross = Gap(from.Top, from.Bottom, r.Top, r.Bottom);
                    offset = Math.Abs((r.Top + r.Bottom) / 2 - (from.Top + from.Bottom) / 2);
                    break;
                case Dir.Left:
                    if (r.Right > from.Right - 4 || r.X + r.Width / 2 >= from.X + from.Width / 2) continue;
                    primary = Math.Max(0, from.Left - r.Right);
                    cross = Gap(from.Top, from.Bottom, r.Top, r.Bottom);
                    offset = Math.Abs((r.Top + r.Bottom) / 2 - (from.Top + from.Bottom) / 2);
                    break;
                case Dir.Down:
                    if (r.Top < from.Top + 4 || r.Y + r.Height / 2 <= from.Y + from.Height / 2) continue;
                    primary = Math.Max(0, r.Top - from.Bottom);
                    cross = Gap(from.Left, from.Right, r.Left, r.Right);
                    offset = Math.Abs(r.Left - from.Left);
                    break;
                default:
                    if (r.Bottom > from.Bottom - 4 || r.Y + r.Height / 2 >= from.Y + from.Height / 2) continue;
                    primary = Math.Max(0, from.Top - r.Bottom);
                    cross = Gap(from.Left, from.Right, r.Left, r.Right);
                    offset = Math.Abs(r.Left - from.Left);
                    break;
            }
            // straight ahead first; then the nearest row or column; then lined up with where we are
            var score = primary + cross * 6 + offset * 0.05;
            if (d is Dir.Up or Dir.Down) score = Math.Round(primary / 24) * 1000 + cross * 6 + offset * 0.05;
            if (score < bestScore) { bestScore = score; best = t; }
        }
        if (best == null) return false;
        Focus(best);
        return true;
    }

    static double Gap(double a1, double a2, double b1, double b2) => b2 < a1 ? a1 - b2 : b1 > a2 ? b1 - a2 : 0;

    /// <summary>Into the side bar (to its entry for the page that's showing) or back out to the page.</summary>
    public void ToSide(FrameworkElement? entry) { if (entry != null) Focus(entry, scroll: false); }
    public void ToPage()
    {
        if (lastInPage != null && Attached(lastInPage)) Focus(lastInPage);
        else StartPage();
    }

    // ---------------------------------------------------------------- OK and MENU

    public void Click()
    {
        if (focused == null || !Attached(focused)) return;
        Click(focused);
    }

    static void Click(FrameworkElement el)
    {
        if (el is TextBox tb) { tb.Focus(); return; }
        if (el is ButtonBase b) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b)); return; }
        el.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent, Source = el,
        });
    }

    /// <summary>Opens the focused element's right-click menu under it.</summary>
    public bool OpenMenu()
    {
        if (focused == null || focused.ContextMenu is not { } menu) return false;
        if (MenuFill.TryGetValue(focused, out var fill)) fill();
        menu.PlacementTarget = RingOf(focused);
        menu.Placement = PlacementMode.Bottom;
        menu.HorizontalOffset = -14;
        menu.VerticalOffset = -4;
        menu.IsOpen = true;
        return true;
    }

    /// <summary>Arrow keys inside an open menu: Up/Down pick a row (red outline), OK runs it, Back closes.</summary>
    public static void MenuKey(ContextMenu menu, KeyEventArgs e)
    {
        if (Current?.On != true) return;
        var rows = menu.Items.OfType<Border>().Where(b => b.Cursor == Cursors.Hand).ToList();
        if (rows.Count == 0) return;
        var i = menu.Tag is int n ? Math.Clamp(n, 0, rows.Count - 1) : -1;
        void Select(int j)
        {
            if (i >= 0 && i < rows.Count) { Hover(rows[i], false); rows[i].BorderBrush = Brushes.Transparent; }
            i = Math.Clamp(j, 0, rows.Count - 1);
            menu.Tag = i;
            Hover(rows[i], true);
            rows[i].BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x40));
            rows[i].BringIntoView();
        }
        switch (e.Key)
        {
            case Key.Down: Select(i + 1); e.Handled = true; break;
            case Key.Up: Select(i < 0 ? 0 : i - 1); e.Handled = true; break;
            case Key.Left or Key.Right: e.Handled = true; break;
            case Key.Enter or Key.Space or Key.Select:
                if (i >= 0) Click(rows[i]);
                e.Handled = true;
                break;
            case Key.Escape or Key.Back or Key.BrowserBack or Key.Apps:
                menu.IsOpen = false;
                e.Handled = true;
                break;
        }
    }

    /// <summary>A menu opened by the remote starts on its first row.</summary>
    public static void MenuOpened(ContextMenu menu)
    {
        menu.Tag = null;
        if (Current?.On != true) return;
        var first = menu.Items.OfType<Border>().FirstOrDefault(b => b.Cursor == Cursors.Hand);
        if (first == null) return;
        menu.Tag = 0;
        Hover(first, true);
        first.BorderBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x40));
    }
}
