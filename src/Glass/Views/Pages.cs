using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Glass.Controls;
using Glass.Data;
using static Glass.Controls.Ui;

namespace Glass.Views;

/// <summary>What pages need from the window.</summary>
public interface IShell
{
    PlexLibrary Library { get; }
    Settings Settings { get; }
    /// <summary>Libraries in the user's order, with their chosen names, hidden ones left out.</summary>
    IReadOnlyList<Section> Sections { get; }
    void SaveSettings();
    /// <summary>Rebuild the current page in place (keeps the scroll position).</summary>
    void RefreshPage();
    void Navigate(FrameworkElement page, string key);
    void Play(Item item, bool fromStart = false);
    void OpenItem(Item item);
    void OpenSection(Section s);
}

/// <summary>Vertical page with eased scrolling and a slim overlay scrollbar.</summary>
public class GlassPage : Grid
{
    public readonly StackPanel Body = new();
    public readonly ScrollViewer Scroller;

    public GlassPage()
    {
        Background = Ui.Bg;
        Scroller = new ScrollViewer
        {
            // no visible scroll bar (as on the TV): it took a strip down the right that stopped rows,
            // their edge shading and the backdrop short of the window edge. Wheel, keys and the A-Z bar scroll.
            Content = Body, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, PanningMode = PanningMode.VerticalOnly,
        };
        SmoothScroll.SetEnabled(Scroller, true);
        Children.Add(Scroller);
    }
}

/// <summary>Full-bleed backdrop with fades into the page colour. Used by home hero and detail pages.</summary>
public sealed class Backdrop : Grid
{
    readonly Image a = new() { Stretch = Stretch.UniformToFill }, b = new() { Stretch = Stretch.UniformToFill };
    bool showingA = true;

    public Backdrop(double height)
    {
        Height = height;
        ClipToBounds = true;
        foreach (var i in new[] { a, b })
        {
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
            i.VerticalAlignment = VerticalAlignment.Top;
            i.HorizontalAlignment = HorizontalAlignment.Right;
            i.Opacity = 0;
            Children.Add(i);
        }
        // left fade for text, bottom fade into the page
        Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0xF2, Ui.BgColor.R, Ui.BgColor.G, Ui.BgColor.B), 0),
                new(Color.FromArgb(0x99, Ui.BgColor.R, Ui.BgColor.G, Ui.BgColor.B), 0.38),
                new(Color.FromArgb(0x00, Ui.BgColor.R, Ui.BgColor.G, Ui.BgColor.B), 0.75),
            }, 0),
        });
        Children.Add(new Rectangle
        {
            Fill = new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0x00, Ui.BgColor.R, Ui.BgColor.G, Ui.BgColor.B), 0.45),
                new(Color.FromArgb(0xFF, Ui.BgColor.R, Ui.BgColor.G, Ui.BgColor.B), 1),
            }, 90),
        });
    }

    /// <summary>Crossfades to a new image.</summary>
    public async void Show(string? path)
    {
        var src = await Controls.Art.LoadAsync(path, 1920);
        var (into, outOf) = showingA ? (b, a) : (a, b);
        showingA = !showingA;
        into.Source = src;
        var dur = TimeSpan.FromMilliseconds(700);
        into.BeginAnimation(OpacityProperty, new DoubleAnimation(src == null ? 0 : 1, dur));
        outOf.BeginAnimation(OpacityProperty, new DoubleAnimation(0, dur));
        // slow drift for a bit of life
        var st = new ScaleTransform(1.06, 1.06);
        into.RenderTransformOrigin = new Point(0.7, 0.3);
        into.RenderTransform = st;
        var drift = new DoubleAnimation(1.06, 1.0, TimeSpan.FromSeconds(12)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseOut } };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, drift);
        st.BeginAnimation(ScaleTransform.ScaleYProperty, drift);
    }
}

/// <summary>Title logo when Plex has one, otherwise the title in large type.</summary>
static class TitleArt
{
    public static FrameworkElement For(PlexLibrary lib, Item show, double maxW, double maxH)
    {
        var logo = lib.Logo(show);
        var text = T(show.Title, 46, FontWeights.Black).With(t => { t.TextWrapping = TextWrapping.Wrap; t.MaxWidth = maxW; });
        if (logo == null) return text;
        var img = Art(logo, 900, Stretch.Uniform).With(i => { i.MaxWidth = maxW; i.MaxHeight = maxH; i.HorizontalAlignment = HorizontalAlignment.Left; });
        return img;
    }
}

public sealed class HomePage : GlassPage
{
    readonly IShell shell;
    readonly Backdrop backdrop = new(720);
    readonly StackPanel heroText = new()
    {
        Margin = new Thickness(Ui.Inset, 110, 0, 96), MaxWidth = 620,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
    };
    readonly DispatcherTimer rotate = new() { Interval = TimeSpan.FromSeconds(11) };
    List<Item> heroItems = new();
    int heroIndex;

    public HomePage(IShell shell)
    {
        this.shell = shell;
        var lib = shell.Library;

        var hero = new Grid { MinHeight = 640 };
        backdrop.Height = double.NaN;
        backdrop.VerticalAlignment = VerticalAlignment.Stretch;
        hero.Children.Add(backdrop);
        hero.Children.Add(heroText);
        Body.Children.Add(hero);

        if (lib.Error != null)
        {
            heroText.Children.Add(T("Library unavailable", 34, FontWeights.Bold));
            heroText.Children.Add(T(lib.Error, 15, color: Muted).With(t => { t.TextWrapping = TextWrapping.Wrap; t.Margin = new Thickness(0, 10, 0, 0); }));
            return;
        }

        var cw = lib.ContinueWatching();
        // Plex's own list arrives from the server a moment later; rebuild once if it differs.
        Loaded += async (_, _) => { if (await lib.RefreshServerContinueWatching()) shell.RefreshPage(); };
        heroItems = cw.Take(6).ToList();
        if (heroItems.Count == 0) heroItems = shell.Sections.SelectMany(s => lib.RecentlyAdded(s, 3)).Take(6).ToList();
        ShowHero(0);
        if (heroItems.Count > 1)
        {
            rotate.Tick += (_, _) => ShowHero(heroIndex + 1);
            rotate.Start();
            Unloaded += (_, _) => rotate.Stop();
            Loaded += (_, _) => rotate.Start();
        }

        // rows tuck into the faded bottom of the backdrop; the hero text keeps clear of them
        var rows = new StackPanel { Margin = new Thickness(0, -60, 0, 40) };
        var tile = SnapTile(shell.Settings.TileSize);
        void SetTile(double size)
        {
            if (size == tile) return;
            shell.Settings.TileSize = size;
            shell.SaveSettings();
            shell.RefreshPage();
        }
        rows.Children.Add(TilePicker(tile, SetTile).With(p => p.Margin = new Thickness(0, 0, 64, -24)));
        PreviewMouseWheel += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
            e.Handled = true;
            SetTile(StepTile(tile, e.Delta > 0 ? 1 : -1));
        };
        FrameworkElement? first = null;
        FrameworkElement Mark(FrameworkElement card) { if (first == null) { first = card; Remote.SetStart(card, true); } return card; }
        if (cw.Count > 0)
            rows.Children.Add(Row("Continue watching", cw.Select(i => Mark(StillCard(lib, i, tile * 1.93, () => shell.Play(i)))).ToList()));
        foreach (var s in shell.Sections)
        {
            var recent = lib.RecentlyAdded(s, 24);
            if (recent.Count == 0) continue;
            rows.Children.Add(Row(s.Name, recent.Select(i => Mark(PosterCard(lib, i, tile, () => shell.OpenItem(i)))).ToList(), () => shell.OpenSection(s)));
        }
        Body.Children.Add(rows);

        // theater mode: the hero shows whatever card the remote is on (after it rests there a moment)
        var follow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        Item? pending = null;
        follow.Tick += (_, _) => { follow.Stop(); if (pending != null) RenderHero(pending, withDots: false); };
        void OnMoved(FrameworkElement el)
        {
            if (el.Tag is not Item it || !IsAncestorOf(el)) return;
            rotate.Stop();
            pending = it;
            follow.Stop();
            follow.Start();
        }
        Loaded += (_, _) => Remote.Moved += OnMoved;
        Unloaded += (_, _) => { Remote.Moved -= OnMoved; follow.Stop(); };
    }

    void ShowHero(int i)
    {
        if (heroItems.Count == 0) return;
        heroIndex = (i % heroItems.Count + heroItems.Count) % heroItems.Count;
        RenderHero(heroItems[heroIndex], withDots: true);
    }

    Item? heroShown;

    void RenderHero(Item it, bool withDots)
    {
        if (ReferenceEquals(it, heroShown)) return;
        heroShown = it;
        var lib = shell.Library;
        backdrop.Show(it.Kind == Kind.Episode && lib.Backdrop(it) == null ? lib.Still(it) : lib.Backdrop(it));

        var fresh = new StackPanel();
        fresh.Children.Add(TitleArt.For(lib, it.Show, 520, 190));
        var meta = it.Kind == Kind.Episode
            ? $"{it.Code}  ·  {it.Title}"
            : string.Join("  ·  ", new[] { it.Year > 0 ? it.Year.ToString() : "", it.ContentRating, it.Runtime }.Where(x => x != ""));
        fresh.Children.Add(T(meta, 16, FontWeights.SemiBold).With(t => t.Margin = new Thickness(0, 22, 0, 0)));
        var summary = it.Kind == Kind.Episode && it.Summary == "" ? it.Show.Summary : it.Summary;
        if (summary != "")
            fresh.Children.Add(T(summary, 14, color: Muted).With(t =>
            {
                t.TextWrapping = TextWrapping.Wrap; t.MaxHeight = 64; t.TextTrimming = TextTrimming.WordEllipsis; t.Margin = new Thickness(0, 8, 0, 0); t.LineHeight = 21;
            }));
        if (it.InProgress)
            fresh.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0),
                Children = { ((FrameworkElement)ProgressBar(it.Progress, 200)).With(b => b.VerticalAlignment = VerticalAlignment.Center), T(it.RemainingText, 12, FontWeights.SemiBold, Muted).With(t => { t.Margin = new Thickness(12, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; }) }
            });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
        buttons.Children.Add(Pill(it.InProgress ? "Resume" : "Play", IcoPlay, () => shell.Play(it), accent: true, height: 44));
        buttons.Children.Add(Pill(it.Kind == Kind.Episode ? "Go to show" : "Details", IcoInfo, () => shell.OpenItem(it.Show), height: 44).With(b => b.Margin = new Thickness(12, 0, 0, 0)));
        fresh.Children.Add(buttons);

        // dots
        if (withDots && heroItems.Count > 1)
        {
            var dots = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 26, 0, 0) };
            for (int d = 0; d < heroItems.Count; d++)
            {
                var idx = d;
                var dot = new Border
                {
                    Width = d == heroIndex ? 22 : 7, Height = 7, CornerRadius = new CornerRadius(3.5), Margin = new Thickness(0, 0, 7, 0),
                    Background = d == heroIndex ? Ui.Accent : Ui.Faint, Cursor = Cursors.Hand,
                };
                Remote.SetSkip(dot, true);
                dot.MouseLeftButtonUp += (_, _) => { rotate.Stop(); ShowHero(idx); rotate.Start(); };
                dots.Children.Add(dot);
            }
            fresh.Children.Add(dots);
        }

        heroText.Children.Clear();
        heroText.Children.Add(fresh);
        fresh.Opacity = 0;
        var tt = new TranslateTransform(0, 14);
        fresh.RenderTransform = tt;
        var dur = TimeSpan.FromMilliseconds(450);
        fresh.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur));
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}

public sealed class SectionPage : GlassPage
{
    public static readonly (string key, string label)[] Sorts =
    {
        ("title", "Title"), ("added", "Recently added"), ("year", "Release date"), ("watched", "Recently watched"), ("unwatched", "Unwatched first"),
    };

    readonly IShell shell;
    readonly Section section;
    readonly WrapPanel wrap = new() { Margin = new Thickness(Ui.Inset - 6, 0, 56, 0) };
    readonly StackPanel sortBar = new() { Orientation = Orientation.Horizontal };

    public SectionPage(IShell shell, Section s)
    {
        this.shell = shell;
        section = s;
        Body.Margin = new Thickness(0, 18, 0, 40);
        // one row, like the TV: name, Sort pill, count (and the tile size on the right)
        var tools = new DockPanel { Margin = new Thickness(Ui.Inset, 0, 220, 24), LastChildFill = false };
        var name = T(s.Name, 24, FontWeights.Bold).With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 0, 20, 0); });
        DockPanel.SetDock(name, Dock.Left);
        tools.Children.Add(name);
        DockPanel.SetDock(sortBar, Dock.Left);
        tools.Children.Add(sortBar);
        var count = T($"{s.Items.Count} {(s.IsMovies ? "titles" : "shows")}", 12.5, color: Faint).With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(4, 0, 0, 0); });
        DockPanel.SetDock(count, Dock.Left);
        tools.Children.Add(count);
        var picker = TilePicker(shell.Settings.TileSize, SetTile);
        DockPanel.SetDock(picker, Dock.Right);
        tools.Children.Add(picker);
        Body.Children.Add(tools);
        Body.Children.Add(wrap);
        PreviewMouseWheel += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
            e.Handled = true;
            SetTile(StepTile(shell.Settings.TileSize, e.Delta > 0 ? 1 : -1));
        };
        BuildSortBar();
        Fill();
        Children.Add(azBar);
        Remote.SetSkip(azBar, true);
        azBar.MouseLeftButtonDown += (_, e) => { azBar.CaptureMouse(); JumpAt(e.GetPosition(azBar).Y); e.Handled = true; };
        azBar.MouseMove += (_, e) => { if (azBar.IsMouseCaptured) JumpAt(e.GetPosition(azBar).Y); };
        azBar.MouseLeftButtonUp += (_, _) => { azBar.ReleaseMouseCapture(); azActive = null; DrawAz(); };
    }

    // ---- A-Z bar down the right edge (title sort only), as on the TV ----

    static readonly string[] Letters = new[] { "#" }.Concat(Enumerable.Range('A', 26).Select(c => ((char)c).ToString())).ToArray();
    readonly StackPanel azBar = new()
    {
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 60, 18, 20),
        Background = Brushes.Transparent, Cursor = Cursors.Hand, Width = 26,
    };
    readonly List<(Item item, FrameworkElement card)> cards = new();
    string? azActive;

    static string LetterOf(Item it)
    {
        var t = string.IsNullOrEmpty(it.SortTitle) ? it.Title : it.SortTitle;
        var c = t.Normalize(System.Text.NormalizationForm.FormD).FirstOrDefault(ch => !char.IsWhiteSpace(ch));
        return c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' ? char.ToUpperInvariant(c).ToString() : "#";
    }

    void DrawAz()
    {
        azBar.Children.Clear();
        azBar.Visibility = SortKey == "title" && cards.Count > 30 ? Visibility.Visible : Visibility.Collapsed;
        if (azBar.Visibility != Visibility.Visible) return;
        var have = cards.Select(c => LetterOf(c.item)).ToHashSet();
        foreach (var l in Letters)
        {
            var on = l == azActive;
            var tb = T(l, on ? 12 : 9.5, on ? FontWeights.SemiBold : FontWeights.Medium,
                on ? new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0F)) : new SolidColorBrush(Color.FromArgb((byte)(have.Contains(l) ? 0x90 : 0x38), 0xF4, 0xF4, 0xF6)));
            tb.HorizontalAlignment = HorizontalAlignment.Center;
            azBar.Children.Add(new Border
            {
                Height = 18, Width = on ? 22 : 26, CornerRadius = new CornerRadius(9), Child = tb, HorizontalAlignment = HorizontalAlignment.Center,
                Background = on ? new SolidColorBrush(Color.FromArgb(0xF2, 0xF4, 0xF4, 0xF6)) : Brushes.Transparent,
            }.With(b => tb.VerticalAlignment = VerticalAlignment.Center));
        }
    }

    void JumpAt(double y)
    {
        var i = Math.Clamp((int)(y / 18), 0, Letters.Length - 1);
        var l = Letters[i];
        if (l == azActive) return;
        azActive = l;
        DrawAz();
        var target = cards.FirstOrDefault(c => string.CompareOrdinal(LetterOf(c.item), l) >= 0).card;
        if (target == null) return;
        var pt = target.TranslatePoint(new Point(0, 0), Body);
        Scroller.ScrollToVerticalOffset(Math.Max(0, pt.Y - 24));
    }

    void SetTile(double size)
    {
        if (size == SnapTile(shell.Settings.TileSize)) return;
        shell.Settings.TileSize = size;
        shell.SaveSettings();
        shell.RefreshPage();
    }

    string SortKey => shell.Settings.SectionSort.TryGetValue(section.Id, out var k) ? k : "title";

    /// <summary>"Sort: Title ⌄" pill that opens the sort choices (TV style).</summary>
    void BuildSortBar()
    {
        sortBar.Children.Clear();
        var label = Sorts.FirstOrDefault(x => x.key == SortKey).label ?? "Title";
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(T($"Sort: {label}", 13, FontWeights.Medium, Muted).With(t => t.VerticalAlignment = VerticalAlignment.Center));
        content.Children.Add(Icon("\uE70D", 9, Muted).With(i => { i.Margin = new Thickness(8, 2, 0, 0); i.VerticalAlignment = VerticalAlignment.Center; }));
        var b = Chrome(content, new SolidColorBrush(Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF)), Ui.GlassFill, new CornerRadius(16), new Thickness(14, 0, 14, 0));
        b.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
        b.BorderThickness = new Thickness(1);
        b.Height = 32;
        b.Margin = new Thickness(0, 0, 10, 0);
        var menu = Menu();
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.PlacementTarget = b;
        b.Click += (_, _) =>
        {
            FillMenu(menu, Sorts.Select(x =>
            {
                var k = x.key;
                return ((string, string, Action)?)(x.label, k == SortKey ? IcoCheck : "", () =>
                {
                    shell.Settings.SectionSort[section.Id] = k; shell.SaveSettings(); BuildSortBar(); Fill();
                });
            }));
            menu.IsOpen = true;
        };
        sortBar.Children.Add(b);
    }

    public static IEnumerable<Item> Sort(IEnumerable<Item> items, string key) => key switch
    {
        "added" => items.OrderByDescending(i => i.Kind == Kind.Show ? i.Episodes.Select(e => e.Added).DefaultIfEmpty(i.Added).Max() : i.Added),
        "year" => items.OrderByDescending(i => i.Aired ?? new DateTime(Math.Max(1, i.Year), 1, 1)),
        "watched" => items.OrderByDescending(i => i.Kind == Kind.Show ? i.Episodes.Select(e => e.LastViewed).DefaultIfEmpty(DateTime.MinValue).Max() : i.LastViewed),
        "unwatched" => items.OrderBy(i => i.Kind == Kind.Show ? (i.UnwatchedCount > 0 ? 0 : 1) : (i.Watched ? 1 : 0))
                            .ThenBy(i => string.IsNullOrEmpty(i.SortTitle) ? i.Title : i.SortTitle, StringComparer.OrdinalIgnoreCase),
        _ => items.OrderBy(i => string.IsNullOrEmpty(i.SortTitle) ? i.Title : i.SortTitle, StringComparer.OrdinalIgnoreCase),
    };

    void Fill()
    {
        wrap.Children.Clear();
        cards.Clear();
        var tile = SnapTile(shell.Settings.TileSize);
        var lib = shell.Library;
        foreach (var it in Sort(section.Items, SortKey))
        {
            var card = PosterCard(lib, it, tile, () => shell.OpenItem(it)).With(c => c.Margin = new Thickness(6, 6, Math.Max(12, tile * 0.1), 22));
            if (cards.Count == 0) Remote.SetStart(card, true);
            wrap.Children.Add(card);
            cards.Add((it, card));
        }
        DrawAz();
    }
}

public sealed class SearchPage : GlassPage
{
    public SearchPage(IShell shell)
    {
        var lib = shell.Library;
        Body.Margin = new Thickness(0, 60, 0, 40);
        var box = new TextBox
        {
            FontSize = 22, FontFamily = Font, Foreground = Ui.Text, Background = Ui.GlassFill, BorderBrush = Ui.GlassEdge,
            BorderThickness = new Thickness(1), Padding = new Thickness(18, 10, 18, 10), Margin = new Thickness(Ui.Inset, 0, 64, 30),
            CaretBrush = Ui.Accent, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left, Width = 760,
        };
        box.Resources.Add(typeof(Border), new Style(typeof(Border)) { Setters = { new Setter(Border.CornerRadiusProperty, new CornerRadius(24)) } });
        var results = new WrapPanel { Margin = new Thickness(Ui.Inset - 6, 0, 40, 0) };
        var hint = T("Search shows and movies", 14, color: Muted).With(t => t.Margin = new Thickness(Ui.Inset + 2, -18, 0, 20));
        Body.Children.Add(box);
        Body.Children.Add(hint);
        Body.Children.Add(results);
        var debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        debounce.Tick += (_, _) =>
        {
            debounce.Stop();
            results.Children.Clear();
            var found = lib.Search(box.Text);
            hint.Text = box.Text.Trim() == "" ? "Search shows and movies" : found.Count == 0 ? "No matches" : $"{found.Count} result{(found.Count == 1 ? "" : "s")}";
            foreach (var it in found)
                results.Children.Add(PosterCard(lib, it, SnapTile(shell.Settings.TileSize), () => shell.OpenItem(it)).With(c => c.Margin = new Thickness(6, 6, 18, 22)));
        };
        box.TextChanged += (_, _) => { debounce.Stop(); debounce.Start(); };
        Loaded += (_, _) => box.Focus();
    }
}

public sealed class DetailPage : GlassPage
{
    readonly IShell shell;
    readonly Item item;
    readonly StackPanel episodes = new() { Margin = new Thickness(Ui.Inset, 0, 64, 0) };
    readonly WrapPanel seasonTabs = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(Ui.Inset, 0, 64, 20) };
    readonly StackPanel seasonActions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(Ui.Inset, -6, 64, 22) };
    Item? season;
    public Item? CurrentSeason => season;

    public DetailPage(IShell shell, Item it, Item? focusSeason = null)
    {
        this.shell = shell;
        item = it.Show;
        var lib = shell.Library;

        var hero = new Grid { MinHeight = 600 };
        var bd = new Backdrop(760) { Height = double.NaN, VerticalAlignment = VerticalAlignment.Stretch };
        hero.Children.Add(bd);
        bd.Show(lib.Backdrop(item));

        var info = new StackPanel
        {
            Margin = new Thickness(Ui.Inset, 110, 0, 70), MaxWidth = 640,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
        };
        info.Children.Add(TitleArt.For(lib, item, 540, 200));
        var meta = new List<string>();
        if (item.Year > 0) meta.Add(item.Year.ToString());
        if (item.ContentRating != "") meta.Add(item.ContentRating);
        if (item.Kind == Kind.Show) meta.Add($"{item.Children.Count} season{(item.Children.Count == 1 ? "" : "s")}");
        else if (item.Runtime != "") meta.Add(item.Runtime);
        if (item.Rating > 0) meta.Add($"★ {item.Rating:0.0}");
        info.Children.Add(T(string.Join("  ·  ", meta), 15, FontWeights.SemiBold).With(t => t.Margin = new Thickness(0, 22, 0, 0)));
        if (item.Kind == Kind.Movie && item.MediaSummary != "")
            info.Children.Add(T(item.MediaSummary, 13, FontWeights.SemiBold, Muted).With(t => t.Margin = new Thickness(0, 6, 0, 0)));
        if (item.Summary != "")
            info.Children.Add(T(item.Summary, 14.5, color: Muted).With(t =>
            {
                t.TextWrapping = TextWrapping.Wrap; t.MaxHeight = 110; t.TextTrimming = TextTrimming.WordEllipsis; t.LineHeight = 22; t.Margin = new Thickness(0, 12, 0, 0);
            }));

        var next = item.Kind == Kind.Show ? UpNext() : item;
        if (next != null && next.InProgress)
            info.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 20, 0, 0),
                Children = { ((FrameworkElement)ProgressBar(next.Progress, 200)).With(b => b.VerticalAlignment = VerticalAlignment.Center), T(next.RemainingText, 12, FontWeights.SemiBold, Muted).With(t => { t.Margin = new Thickness(12, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; }) }
            });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, next != null && next.InProgress ? 12 : 24, 0, 0) };
        if (next != null)
        {
            var label = next.InProgress ? "Resume" : "Play";
            if (next.Kind == Kind.Episode) label += "  " + next.Code.Replace(" · ", " ");
            buttons.Children.Add(Pill(label, IcoPlay, () => shell.Play(next), accent: true, height: 44).With(b => Remote.SetStart(b, true)));
            buttons.Children.Add(Pill("Play from start", "\uE72C", () => shell.Play(next, fromStart: true), height: 44)
                .With(b => b.Margin = new Thickness(10, 0, 0, 0)));
        }
        info.Children.Add(buttons);
        // smaller row under Play: mark the whole show / movie, and its upscaling
        var all = item.Kind == Kind.Show ? item.Episodes.Where(e => e.File != null).ToList() : new List<Item> { item };
        var allWatched = all.Count > 0 && all.All(e => e.Watched);
        var extras = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        extras.Children.Add(SmallPill(allWatched ? (item.Kind == Kind.Show ? "Mark show unwatched" : "Mark unwatched") : (item.Kind == Kind.Show ? "Mark show watched" : "Mark watched"),
            allWatched ? "\uED1A" : "\uE7B3", () => Mark(all, !allWatched)));
        extras.Children.Add(UpscaleButton(item, item.Kind == Kind.Show ? "Show upscaling" : "Upscaling", 32).With(b => b.Margin = new Thickness(8, 0, 0, 0)));
        info.Children.Add(extras);
        hero.Children.Add(info);
        Body.Children.Add(hero);

        if (item.Kind == Kind.Show)
        {
            var seasons = item.Children.Where(s => s.Children.Any(e => e.File != null)).OrderBy(s => s.Index == 0 ? int.MaxValue : s.Index).ToList();
            var start = (focusSeason != null && seasons.Contains(focusSeason) ? focusSeason : null) ?? next?.Season ?? seasons.FirstOrDefault();
            Body.Children.Add(seasonTabs.With(p => p.Margin = new Thickness(Ui.Inset, -20, 64, 22)));
            foreach (var s in seasons)
            {
                var name = s.Title != "" ? s.Title : s.Index == 0 ? "Specials" : $"Season {s.Index}";
                var tab = Pill(name, null, () => ShowSeason(s), height: 36);
                tab.Tag = s;
                tab.Margin = new Thickness(0, 0, 10, 10);
                var season0 = s;
                if (Ui.MenuFor != null) RightClick(tab, () => Ui.MenuFor(season0), season0);
                seasonTabs.Children.Add(tab);
            }
            Body.Children.Add(seasonActions);
            Body.Children.Add(episodes);
            if (start != null) ShowSeason(start);
        }
        Body.Margin = new Thickness(0, 0, 0, 60);
    }

    /// <summary>Secondary action: a small outlined, squarer button (unlike the round play/season pills).</summary>
    static Button SmallPill(string label, string glyph, Action click)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new TextBlock { Text = glyph, FontFamily = Ui.Icons, FontSize = 12, Margin = new Thickness(0, 1, 7, 0), Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = label, FontFamily = Ui.Font, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.Text, VerticalAlignment = VerticalAlignment.Center });
        var b = Chrome(sp, Brushes.Transparent, Ui.GlassFill, new CornerRadius(7), new Thickness(11, 0, 12, 0));
        b.Height = 30;
        b.BorderThickness = new Thickness(1);
        b.Click += (_, _) => click();
        return b;
    }

    async void Mark(List<Item> items, bool watched)
    {
        var job = WatchState.SetAsync(shell.Settings, items, watched);
        shell.RefreshPage();   // already changed in the library; Plex catches up in the background
        try { await job; } catch { }
    }

    /// <summary>"Upscaling: Live Action ▾" button that opens a menu of modes for a show, season or movie.</summary>
    Button UpscaleButton(Item target, string what, double height)
    {
        var folders = ShaderRules.FoldersOf(target);
        var cur = folders.Count > 0 ? ShaderRules.Get(shell.Settings, folders) : "";
        Button b = null!;
        Action open = () =>
        {
            var menu = Ui.Menu();
            menu.PlacementTarget = b;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            FillMenu(menu, ShaderRules.Modes.Select(m => ((string, string, Action)?)(
                m.label, m.mode == cur ? IcoCheck : "\uE8B9", () => { ShaderRules.Set(shell.Settings, folders, m.mode); shell.RefreshPage(); })));
            menu.IsOpen = true;
        };
        b = height <= 34 ? SmallPill($"{what}: {ShaderRules.Label(cur)}", "\uE8B9", open) : Pill($"{what}: {ShaderRules.Label(cur)}", "\uE8B9", open, height: height);
        if (folders.Count == 0) { b.IsEnabled = false; b.Opacity = 0.5; }
        b.ToolTip = "Which upscaling shaders mpv uses (needs the shader files). Automatic follows the library, then folder names.";
        return b;
    }

    Item? UpNext()
    {
        var eps = item.Episodes.Where(e => e.File != null).ToList();
        var inProgress = eps.Where(e => e.InProgress).OrderByDescending(e => e.LastViewed).FirstOrDefault();
        if (inProgress != null) return inProgress;
        var last = eps.Where(e => e.Watched).OrderByDescending(e => e.LastViewed).FirstOrDefault();
        if (last != null) return eps.Skip(eps.IndexOf(last) + 1).FirstOrDefault(e => !e.Watched) ?? eps.FirstOrDefault(e => !e.Watched);
        return eps.FirstOrDefault();
    }

    void ShowSeason(Item s)
    {
        season = s;
        foreach (Button b in seasonTabs.Children)
        {
            // TV style: the chosen season is a solid white pill with dark text, the rest are outlined
            var on = b.Tag == s;
            var white = new SolidColorBrush(Color.FromArgb(0xF2, 0xF4, 0xF4, 0xF6));
            b.Template = Chrome(new TextBlock(), on ? white : new SolidColorBrush(Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF)),
                on ? white : Ui.GlassFill, new CornerRadius(18), new Thickness(18, 0, 18, 0)).Template;
            if (b.Content is Panel p)
                foreach (var tb in p.Children.OfType<TextBlock>())
                    tb.Foreground = on ? new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0F)) : Ui.Muted;
        }
        // season actions: mark the season, upscaling for just this season
        seasonActions.Children.Clear();
        var eps = s.Children.Where(e => e.File != null).ToList();
        var seasonWatched = eps.Count > 0 && eps.All(e => e.Watched);
        seasonActions.Children.Add(SmallPill(seasonWatched ? "Mark season unwatched" : "Mark season watched", seasonWatched ? "\uED1A" : "\uE7B3",
            () => Mark(eps, !seasonWatched)));
        seasonActions.Children.Add(UpscaleButton(s, "Season upscaling", 32).With(b => b.Margin = new Thickness(8, 0, 0, 0)));

        episodes.Children.Clear();
        var lib = shell.Library;
        foreach (var ep in s.Children.Where(e => e.File != null).OrderBy(e => e.Index))
            episodes.Children.Add(EpisodeRow(lib, ep));
        episodes.Opacity = 0;
        episodes.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)));
    }

    FrameworkElement EpisodeRow(PlexLibrary lib, Item ep)
    {
        const double w = 288, h = 162;
        var row = new Border
        {
            CornerRadius = new CornerRadius(16), Padding = new Thickness(12), Margin = new Thickness(-12, 0, -12, 6),
            Background = Brushes.Transparent, Cursor = Cursors.Hand,
        };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var thumb = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(12), Background = Ui.Placeholder };
        var tg = new Grid { Clip = new RectangleGeometry(new Rect(0, 0, w, h), 12, 12) };
        tg.Children.Add(Art(lib.ArtPath(ep, ep.ThumbUrl) ?? lib.Backdrop(ep), 460));
        if (ep.InProgress) tg.Children.Add(new Border { Child = ProgressBar(ep.Progress, w - 20), Margin = new Thickness(10), VerticalAlignment = VerticalAlignment.Bottom });
        if (ep.Watched) tg.Children.Add(Badge(Icon(IcoCheck, 10, Brushes.White)));
        // same red outline play icon as the Continue watching cards
        var play = new Grid { Opacity = 0, IsHitTestVisible = false, Children = { PlayOutline(26) } };
        tg.Children.Add(play);
        thumb.Child = tg;
        g.Children.Add(thumb);

        var text = new StackPanel { Margin = new Thickness(22, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(text, 1);
        text.Children.Add(T($"Episode {ep.Index}", 12, FontWeights.Bold, Ui.Accent));
        text.Children.Add(T(ep.Title, 18, FontWeights.SemiBold).With(t => t.Margin = new Thickness(0, 4, 0, 0)));
        var meta = new List<string>();
        if (ep.Runtime != "") meta.Add(ep.InProgress ? ep.RemainingText : ep.Runtime);
        if (ep.Aired is { } d) meta.Add(d.ToString("MMM d, yyyy"));
        if (meta.Count > 0) text.Children.Add(T(string.Join("  ·  ", meta), 12.5, FontWeights.SemiBold, Muted).With(t => t.Margin = new Thickness(0, 4, 0, 0)));
        if (ep.Summary != "")
            text.Children.Add(T(ep.Summary, 13.5, color: Muted).With(t =>
            {
                t.TextWrapping = TextWrapping.Wrap; t.MaxHeight = 62; t.TextTrimming = TextTrimming.WordEllipsis; t.LineHeight = 20; t.Margin = new Thickness(0, 8, 0, 0);
            }));
        g.Children.Add(text);
        row.Child = g;

        var dur = TimeSpan.FromMilliseconds(140);
        row.MouseEnter += (_, _) => { row.Background = Ui.GlassFill; play.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur)); };
        row.MouseLeave += (_, _) => { row.Background = Brushes.Transparent; play.BeginAnimation(OpacityProperty, new DoubleAnimation(0, dur)); };
        row.Tag = ep;
        row.MouseLeftButtonUp += (_, _) => shell.Play(ep);
        if (Ui.MenuFor != null) RightClick(row, () => Ui.MenuFor(ep), ep);
        return row;
    }
}

/// <summary>Rename, reorder and hide libraries (used by the sidebar and the home page).</summary>
public sealed class LibrariesPage : GlassPage
{
    readonly IShell shell;
    readonly Action changed;
    readonly StackPanel list = new();

    public LibrariesPage(IShell shell, Action changed)
    {
        this.shell = shell;
        this.changed = changed;
        Body.Margin = new Thickness(Ui.Inset, 70, 64, 40);
        Body.Children.Add(T("Libraries", 34, FontWeights.Bold));
        Body.Children.Add(T("Rename, reorder or hide libraries, and choose their upscaling (Live Action, 2D Animation or Disabled; Automatic uses words in the folder name). The order here is used in the sidebar and on the home page. Single shows and movies can be set from their right-click menu.", 14, color: Muted)
            .With(t => { t.Margin = new Thickness(0, 6, 0, 28); t.TextWrapping = TextWrapping.Wrap; }));
        Body.Children.Add(list);
        Build();
    }

    List<Section> Ordered()
    {
        var st = shell.Settings;
        return shell.Library.Sections
            .OrderBy(s => { var i = st.SectionOrder.IndexOf(s.Id); return i < 0 ? 1000 + s.Id : i; })
            .ToList();
    }

    void Build()
    {
        list.Children.Clear();
        var st = shell.Settings;
        var all = Ordered();
        for (int i = 0; i < all.Count; i++)
        {
            var s = all[i];
            var idx = i;
            var hidden = st.HiddenSections.Contains(s.Id);
            var row = new Border
            {
                Background = Ui.GlassFill, BorderBrush = Ui.GlassEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 10), MaxWidth = 940, HorizontalAlignment = HorizontalAlignment.Left,
                Opacity = hidden ? 0.55 : 1,
            };
            var g = new DockPanel { LastChildFill = true };
            var arrows = new StackPanel { Orientation = Orientation.Horizontal };
            arrows.Children.Add(Round("", () => Move(all, idx, -1), 34, "Move up").With(b => { b.IsEnabled = idx > 0; b.Opacity = idx > 0 ? 1 : 0.3; }));
            arrows.Children.Add(Round("", () => Move(all, idx, +1), 34, "Move down").With(b => { b.Margin = new Thickness(6, 0, 12, 0); b.IsEnabled = idx < all.Count - 1; b.Opacity = idx < all.Count - 1 ? 1 : 0.3; }));
            DockPanel.SetDock(arrows, Dock.Left);
            g.Children.Add(arrows);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // upscaling for everything in this library
            if (s.Roots.Count > 0)
            {
                var cur = ShaderRules.Get(st, s.Roots);
                var picker = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 0) };
                foreach (var (mode, label) in ShaderRules.Modes)
                {
                    var on = mode == cur;
                    var m = mode;
                    var pill = Chrome(T(mode == "" ? "Auto" : label, 12, FontWeights.SemiBold, Brushes.White),
                        on ? Ui.Accent : Ui.GlassFill, on ? Ui.Accent : Ui.GlassHover, new CornerRadius(14), new Thickness(11, 0, 11, 0));
                    pill.Height = 30;
                    pill.Margin = new Thickness(0, 0, 5, 0);
                    pill.ToolTip = "Upscaling for this library";
                    pill.Click += (_, _) => { ShaderRules.Set(st, s.Roots, m); Build(); };
                    picker.Children.Add(pill);
                }
                right.Children.Add(Icon("\uE8B9", 14, Muted).With(i => { i.Margin = new Thickness(0, 0, 8, 0); i.ToolTip = "Upscaling"; }));
                right.Children.Add(picker);
            }
            right.Children.Add(Pill(hidden ? "Show" : "Hide", hidden ? "" : "", () =>
            {
                if (hidden) st.HiddenSections.Remove(s.Id); else st.HiddenSections.Add(s.Id);
                Save();
            }, height: 34));
            if (st.SectionNames.ContainsKey(s.Id))
                right.Children.Add(Pill("Reset name", null, () => { st.SectionNames.Remove(s.Id); Save(); }, height: 34).With(b => b.Margin = new Thickness(8, 0, 0, 0)));
            DockPanel.SetDock(right, Dock.Right);
            g.Children.Add(right);

            var icon = Icon(s.IsMovies ? IcoMovie : IcoTv, 16, Muted).With(t => t.Margin = new Thickness(0, 0, 12, 0));
            DockPanel.SetDock(icon, Dock.Left);
            g.Children.Add(icon);

            var box = new TextBox
            {
                Text = st.SectionNames.TryGetValue(s.Id, out var n) ? n : s.PlexName, FontSize = 15, FontFamily = Font, FontWeight = FontWeights.SemiBold,
                Foreground = Ui.Text, Background = Brushes.Transparent, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = Ui.GlassEdge,
                CaretBrush = Ui.Accent, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0), Padding = new Thickness(2, 4, 2, 4),
                ToolTip = $"Plex name: {s.PlexName}",
            };
            box.LostFocus += (_, _) =>
            {
                var v = box.Text.Trim();
                if (v == "" || v == s.PlexName) st.SectionNames.Remove(s.Id); else st.SectionNames[s.Id] = v;
                shell.SaveSettings();
                changed();
            };
            box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Keyboard.ClearFocus(); };
            g.Children.Add(box);
            row.Child = g;
            list.Children.Add(row);
        }
    }

    void Move(List<Section> all, int i, int by)
    {
        var j = i + by;
        if (j < 0 || j >= all.Count) return;
        (all[i], all[j]) = (all[j], all[i]);
        shell.Settings.SectionOrder = all.Select(s => s.Id).ToList();
        Save();
    }

    void Save()
    {
        shell.SaveSettings();
        changed();
        Build();
    }
}
