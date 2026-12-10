using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Glass.Controls;
using Glass.Data;
using Glass.Player;
using Glass.Views;
using Microsoft.Win32;
using static Glass.Controls.Ui;

namespace Glass;

public sealed class MainWindow : Window, IShell
{
    readonly Settings settings = Settings.Load();
    public PlexLibrary Library { get; private set; }
    public Settings Settings => settings;
    public void SaveSettings() => settings.Save();
    public void RefreshPage() => RefreshCurrent(currentKey);

    public IReadOnlyList<Section> Sections
    {
        get
        {
            foreach (var s in Library.Sections)
                s.Name = settings.SectionNames.TryGetValue(s.Id, out var n) && !string.IsNullOrWhiteSpace(n) ? n : s.PlexName;
            return Library.Sections
                .Where(s => !settings.HiddenSections.Contains(s.Id))
                .OrderBy(s => { var i = settings.SectionOrder.IndexOf(s.Id); return i < 0 ? 1000 + s.Id : i; })
                .ToList();
        }
    }

    readonly Grid root = new();
    readonly Grid pageHost = new();
    readonly Border sidebar;
    readonly StackPanel nav = new();
    readonly Grid playerLayer = new() { Background = Brushes.Black, Visibility = Visibility.Collapsed };
    readonly Border loading;
    MpvPlayer? mpv;

    readonly Stack<(FrameworkElement page, string key, double scroll)> back = new();
    FrameworkElement? current;
    string currentKey = "";

    WindowState stateBeforeFs;
    WindowStyle styleBeforeFs;
    bool fullscreen;

    Remote remote = null!;
    bool Theater => settings.Theater;

    public MainWindow()
    {
        Title = "Glass";
        Width = 1500; Height = 920; MinWidth = 900; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Ui.Bg;
        FontFamily = Ui.Font;
        try { Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/glass.ico")); } catch { }
        Library = new PlexLibrary(settings);
        Ui.MenuFor = MenuFor;

        root.Children.Add(pageHost);

        sidebar = BuildSidebar();
        root.Children.Add(sidebar);

        root.Children.Add(BuildClock());

        playerLayer.Children.Add(T("Starting mpv…", 14, color: Ui.Muted).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center; }));
        remote = new Remote(root, pageHost, sidebar, root.Children.Count);
        Remote.Moved += el => { if (Theater) SetNavOpen(remote.InSide); };
        root.Children.Add(playerLayer);
        // mpv's window follows the app window
        LocationChanged += (_, _) => SyncPlayer();
        SizeChanged += (_, _) => SyncPlayer();
        playerLayer.MouseLeftButtonDown += (_, _) => mpv?.Focus();

        loading = new Border
        {
            Background = Ui.Bg,
            Child = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Children = { T("Glass", 40, FontWeights.Black).With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
                             T("Reading your library…", 14, color: Muted).With(t => { t.HorizontalAlignment = HorizontalAlignment.Center; t.Margin = new Thickness(0, 10, 0, 0); }) }
            }
        };
        root.Children.Add(loading);
        // first: Desktop or Theater (the library loads behind it)
        launch = new LaunchScreen(settings.Theater, Launch, Close);
        root.Children.Add(launch);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            DarkTitleBar();
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(TopEdgeHitTest);
        };
        Loaded += async (_, _) => await Reload(goHome: true);
        PreviewKeyDown += OnKey;
        PreviewMouseMove += OnMouseMoved;
        cursorTimer.Tick += (_, _) => { cursorTimer.Stop(); if (Theater && playerLayer.Visibility != Visibility.Visible) Mouse.OverrideCursor = Cursors.None; };
        // last time was theater: the choice screen opens full screen, readable from the couch
        if (settings.Theater) Loaded += (_, _) => SetFullscreen(true);
        MouseUp += (_, e) => { if (e.ChangedButton == MouseButton.XButton1) GoBack(); };
        Closing += (_, _) => mpv?.Stop();
    }

    // ---------------------------------------------------------------- library

    async Task Reload(bool goHome)
    {
        var lib = new PlexLibrary(settings);
        await Task.Run(lib.Load);
        Library = lib;
        if (loading.Visibility == Visibility.Visible)
        {
            loading.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)));
            await Task.Delay(300);
            loading.Visibility = Visibility.Collapsed;
        }
        RebuildNav();
        if (goHome) { back.Clear(); Show(new HomePage(this), "home", animate: true); }
    }

    // ---------------------------------------------------------------- navigation

    public void Navigate(FrameworkElement page, string key)
    {
        if (current != null)
        {
            back.Push((current, currentKey, (current as GlassPage)?.Scroller.VerticalOffset ?? 0));
            if (remote.Focused != null && !remote.InSide) ringOn.AddOrUpdate(current, remote.Focused);
        }
        Show(page, key, animate: true);
    }

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<FrameworkElement, FrameworkElement> ringOn = new();

    void Show(FrameworkElement page, string key, bool animate, double scroll = 0)
    {
        pageHost.Children.Clear();
        pageHost.Children.Add(page);
        var same = ReferenceEquals(current, page);
        current = page;
        currentKey = key;
        HighlightNav();
        // theater mode: the ring starts on the new page (or goes back where it was on a page we return to)
        if (Theater && !same)
            Dispatcher.BeginInvoke(() => remote.Arrive(page, ringOn.TryGetValue(page, out var el) ? el : null), System.Windows.Threading.DispatcherPriority.Loaded);
        if (page is GlassPage p && scroll > 0) p.Loaded += (_, _) => p.Scroller.ScrollToVerticalOffset(scroll);
        if (animate)
        {
            page.Opacity = 0;
            var tt = new TranslateTransform(0, 18);
            page.RenderTransform = tt;
            var dur = TimeSpan.FromMilliseconds(320);
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(1, dur));
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    void GoBack()
    {
        if (playerLayer.Visibility == Visibility.Visible) return;
        if (back.Count == 0) return;
        var (page, key, scroll) = back.Pop();
        Show(page, key, animate: true, scroll);
        if (page is GlassPage p) p.Scroller.ScrollToVerticalOffset(scroll);
    }

    void GoTo(string key, Func<FrameworkElement> make)
    {
        if (currentKey == key && back.Count == 0) return;
        back.Clear();
        Show(make(), key, animate: true);
    }

    // ---------------------------------------------------------------- right-click menu

    IEnumerable<(string, string, Action)?> MenuFor(Item it)
    {
        const string IcoRestart = "\uE72C", IcoEye = "\uE7B3", IcoEyeOff = "\uED1A", IcoList = "\uE8FD", IcoShow = "\uE7F4";
        var list = new List<(string, string, Action)?>();
        if (it.IsPlayable)
        {
            list.Add((it.InProgress ? $"Resume  ·  {it.RemainingText}" : "Play", IcoPlay, () => Play(it)));
            if (it.InProgress || it.Watched) list.Add(("Play from beginning", IcoRestart, () => Play(it, fromStart: true)));
            list.Add(null);
            list.Add(it.Watched ? ("Mark as unwatched", IcoEyeOff, () => Mark(new[] { it }, false))
                                : ("Mark as watched", IcoEye, () => Mark(new[] { it }, true)));
            if (it.Kind == Kind.Episode && it.Season is { } season)
            {
                var rest = season.Children.Where(e => e.File != null && e.Index <= it.Index).ToList();
                if (rest.Count > 1) list.Add(("Mark watched up to here", IcoCheck, () => Mark(rest, true)));
                var seasonEps = season.Children.Where(e => e.File != null).ToList();
                var seasonName = season.Index == 0 ? "Specials" : $"season {season.Index}";
                if (seasonEps.Any(e => !e.Watched)) list.Add(($"Mark {seasonName} as watched", IcoEye, () => Mark(seasonEps, true)));
                var showEps = it.Show.Episodes.Where(e => e.File != null).ToList();
                if (showEps.Any(e => !e.Watched)) list.Add(("Mark show as watched", IcoEye, () => Mark(showEps, true)));
                list.Add(null);
                list.Add(($"Go to {(season.Title != "" ? season.Title : $"Season {season.Index}")}", IcoList,
                    () => Navigate(new DetailPage(this, it.Show, season), "item:" + it.Show.Id)));
                list.Add(($"Go to {it.Show.Title}", IcoShow, () => OpenItem(it.Show)));
            }
            else if (it.Kind == Kind.Movie)
            {
                list.Add(null);
                list.Add(("Details", IcoInfo, () => OpenItem(it)));
            }
            if (Library.ContinueWatching().Any(c => c.Id == it.Id))
            {
                list.Add(null);
                list.Add(("Remove from Continue watching", "\uE711", async () => { await Library.RemoveFromContinueWatching(it); RefreshCurrent(currentKey); }));
            }
        }
        else if (it.Kind == Kind.Show)
        {
            list.Add(("Open", IcoShow, () => OpenItem(it)));
            if (it.UpNext() is { } next)
                list.Add(($"{(next.InProgress ? "Resume" : "Play")} {next.Code.Replace(" · ", " ")}", IcoPlay, () => Play(next)));
            list.Add(null);
            var eps = it.Episodes.Where(e => e.File != null).ToList();
            if (eps.Any(e => !e.Watched)) list.Add(("Mark show as watched", IcoEye, () => Mark(eps, true)));
            if (eps.Any(e => e.Watched || e.InProgress)) list.Add(("Mark show as unwatched", IcoEyeOff, () => Mark(eps, false)));
            if (it.UpNext() is { Season: { } upSeason })
            {
                list.Add(null);
                list.Add(($"Go to {(upSeason.Title != "" ? upSeason.Title : $"Season {upSeason.Index}")}", IcoList,
                    () => Navigate(new DetailPage(this, it, upSeason), "item:" + it.Id)));
            }
        }
        else if (it.Kind == Kind.Season)
        {
            var eps = it.Children.Where(e => e.File != null).ToList();
            if (eps.Any(e => !e.Watched)) list.Add(("Mark season as watched", IcoEye, () => Mark(eps, true)));
            if (eps.Any(e => e.Watched || e.InProgress)) list.Add(("Mark season as unwatched", IcoEyeOff, () => Mark(eps, false)));
            list.Add(null);
            list.Add(($"Go to {it.Show.Title}", IcoShow, () => OpenItem(it.Show)));
        }
        // upscaling for this show / movie (the mpv script reads it when a file starts)
        var target = it.Kind == Kind.Episode ? it.Show : it;
        if (target.Kind is Kind.Show or Kind.Movie)
        {
            var folders = ShaderRules.FoldersOf(target);
            if (folders.Count > 0)
            {
                var cur = ShaderRules.Get(settings, folders);
                list.Add(null);
                foreach (var (mode, label) in ShaderRules.Modes)
                {
                    var m = mode;
                    list.Add(($"Upscaling: {label}", m == cur ? IcoCheck : "\uE8B9", () => ShaderRules.Set(settings, folders, m)));
                }
            }
        }
        return list;
    }

    /// <summary>Marks at once on screen; Plex and the files catch up in the background.</summary>
    async void Mark(IEnumerable<Item> items, bool watched)
    {
        var job = WatchState.SetAsync(settings, items, watched);
        RefreshCurrent(currentKey);   // the library already shows the change
        try { await job; } catch { }
    }

    public void OpenItem(Item item) => Navigate(new DetailPage(this, item), "item:" + item.Show.Id);
    public void OpenSection(Section s) => Navigate(new SectionPage(this, s), "section:" + s.Id);

    // ---------------------------------------------------------------- clock (top right, as on the TV)

    readonly StackPanel clock = new()
    {
        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, 22, 30, 0), IsHitTestVisible = false,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1.5, Direction = 270, Opacity = 0.8, Color = Colors.Black },
    };

    UIElement BuildClock()
    {
        var date = T("", 13, color: Muted).With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(0, 1, 12, 0); });
        var time = T("", 17, FontWeights.SemiBold).With(t => t.VerticalAlignment = VerticalAlignment.Center);
        clock.Children.Add(date);
        clock.Children.Add(time);
        void Tick()
        {
            var now = DateTime.Now;
            date.Text = now.ToString("ddd, MMM d");
            time.Text = now.ToString("h:mm tt");
        }
        Tick();
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        t.Tick += (_, _) => Tick();
        t.Start();
        return clock;
    }

    // ---------------------------------------------------------------- sidebar

    // Like the TV's side bar: a narrow column of icons on true black that opens over the page
    // (with labels, Settings and a Search pill) while the pointer is on it.
    const double NavCollapsed = 64, NavExpanded = 260;
    readonly StackPanel navFooter = new();
    readonly StackPanel navHeader = new();
    readonly Border navDim = new() { Background = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)), Opacity = 0, IsHitTestVisible = false };
    bool navOpen;
    System.Windows.Threading.DispatcherTimer? navCloseTimer;

    Border BuildSidebar()
    {
        var stack = new DockPanel { LastChildFill = false, Margin = new Thickness(10, 16, 10, 12) };
        DockPanel.SetDock(navHeader, Dock.Top);
        stack.Children.Add(navHeader);
        DockPanel.SetDock(navFooter, Dock.Bottom);
        stack.Children.Add(navFooter);
        DockPanel.SetDock(nav, Dock.Top);
        nav.Margin = new Thickness(0, 6, 0, 0);
        stack.Children.Add(nav);
        var bar = new Border
        {
            Width = NavCollapsed, Background = Brushes.Black, ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch, Child = stack,
        };
        pageHost.Margin = new Thickness(NavCollapsed, 0, 0, 0);
        root.Children.Add(navDim);
        bar.MouseEnter += (_, _) => { navCloseTimer?.Stop(); SetNavOpen(true); };
        bar.MouseLeave += (_, _) =>
        {
            // a short grace period, so brushing past the edge doesn't snap it shut
            navCloseTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
            navCloseTimer.Tick -= CloseNavTick;
            navCloseTimer.Tick += CloseNavTick;
            navCloseTimer.Start();
        };
        return bar;
    }

    void CloseNavTick(object? s, EventArgs e)
    {
        navCloseTimer?.Stop();
        if (sidebar.ContextMenu?.IsOpen == true || nav.Children.OfType<FrameworkElement>().Any(c => c.ContextMenu?.IsOpen == true)) return;
        SetNavOpen(false);
    }

    void SetNavOpen(bool open)
    {
        if (navOpen == open) return;
        navOpen = open;
        var dur = TimeSpan.FromMilliseconds(220);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        sidebar.BeginAnimation(WidthProperty, new DoubleAnimation(open ? NavExpanded : NavCollapsed, dur) { EasingFunction = ease });
        sidebar.Background = open ? new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x13)) : Brushes.Black;
        navDim.BeginAnimation(OpacityProperty, new DoubleAnimation(open ? 1 : 0, dur));
        RebuildNav();
    }

    void RebuildNav()
    {
        var open = navOpen;
        navHeader.Children.Clear();
        // logo (+ name and version when open)
        var logoRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 22), Height = 30 };
        logoRow.Children.Add(new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/logo.png")),
            Width = 28, Height = 28, VerticalAlignment = VerticalAlignment.Center,
        }.With(i => RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality)));
        if (open)
        {
            logoRow.Children.Add(T("Glass", 17, FontWeights.SemiBold).With(t => { t.Margin = new Thickness(12, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; }));
            var v = typeof(MainWindow).Assembly.GetName().Version;
            logoRow.Children.Add(T(v == null ? "" : $"v{v.Major}.{v.Minor}.{v.Build}", 11, color: Faint)
                .With(t => { t.Margin = new Thickness(8, 2, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; }));
        }
        navHeader.Children.Add(logoRow);
        // Settings | Search: two small icons when closed, a round button and a long pill when open
        if (open)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var gear = RoundNav(IcoSettings, "Settings", ShowSettings);
            gear.Tag = "nav:settings";
            DockPanel.SetDock(gear, Dock.Left);
            row.Children.Add(gear);
            row.Children.Add(SearchPill().With(p => p.Tag = "nav:search"));
            navHeader.Children.Add(row);
        }
        else
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 40, Margin = new Thickness(0, 0, 0, 4) };
            row.Children.Add(SmallNavIcon(IcoSettings, "Settings", ShowSettings).With(b => b.Tag = "nav:settings"));
            row.Children.Add(SmallNavIcon(IcoSearch, "Search", () => GoTo("search", () => new SearchPage(this))).With(b => b.Tag = "nav:search"));
            navHeader.Children.Add(row);
        }
        navHeader.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)), Margin = new Thickness(12, 12, 12, 6) });

        nav.Children.Clear();
        nav.Children.Add(NavButton("home", IcoHome, "Home", () => GoTo("home", () => new HomePage(this))));
        var secs = Sections;
        foreach (var s in secs)
        {
            var sec = s;
            var b = NavButton("section:" + s.Id, s.IsMovies ? IcoMovie : IcoTv, s.Name, () => GoTo("section:" + sec.Id, () => new SectionPage(this, sec)));
            RightClick(b, () => LibraryMenu(sec));
            nav.Children.Add(b);
        }
        navFooter.Children.Clear();
        navFooter.Children.Add(NavButton("libraries", "\uE70F", "Edit libraries", () => GoTo("libraries", () => new LibrariesPage(this, RebuildNav))));
        navFooter.Children.Add(NavButton("refresh", IcoRefresh, "Refresh", async () => await Reload(goHome: currentKey == "home")));
        if (open)
            navFooter.Children.Add(T("Right-click a library to move or hide it", 11, color: Faint)
                .With(t => { t.Margin = new Thickness(12, 10, 0, 0); t.TextWrapping = TextWrapping.Wrap; }));
        HighlightNav();
    }

    IEnumerable<(string, string, Action)?> LibraryMenu(Section sec)
    {
        var order = Sections.Select(x => x.Id).ToList();
        var i = order.IndexOf(sec.Id);
        void Move(int d)
        {
            var j = i + d;
            if (i < 0 || j < 0 || j >= order.Count) return;
            (order[i], order[j]) = (order[j], order[i]);
            // keep hidden libraries' places at the end of the saved order
            settings.SectionOrder = order.Concat(settings.SectionOrder.Where(id => !order.Contains(id))).ToList();
            settings.Save();
            RebuildNav();
        }
        var list = new List<(string, string, Action)?>();
        if (i > 0) list.Add(("Move up", "\uE74A", () => Move(-1)));
        if (i < order.Count - 1) list.Add(("Move down", "\uE74B", () => Move(1)));
        list.Add(null);
        list.Add(("Hide library", "\uED1A", () =>
        {
            if (!settings.HiddenSections.Contains(sec.Id)) settings.HiddenSections.Add(sec.Id);
            settings.Save();
            RebuildNav();
            if (currentKey == "section:" + sec.Id) GoTo("home", () => new HomePage(this));
        }));
        return list;
    }

    static readonly Brush NavOn = Freeze(new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)));
    static readonly Brush NavHover = Freeze(new SolidColorBrush(Color.FromArgb(0xF2, 0xF4, 0xF4, 0xF6)));
    static readonly Brush NavHoverText = Freeze(new SolidColorBrush(Color.FromRgb(0x0B, 0x0B, 0x0F)));
    static readonly Brush NavIdle = Freeze(new SolidColorBrush(Color.FromArgb(0x7A, 0xF4, 0xF4, 0xF6)));

    /// <summary>A side bar row: icon, and the label when open. Selected = soft white pill, hover = solid white (like TV focus).</summary>
    Border NavButton(string key, string glyph, string label, Action click)
    {
        var g = new Grid { Height = 42 };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = Icon(glyph, 17, NavIdle).With(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.TextAlignment = TextAlignment.Center; });
        g.Children.Add(icon);
        var text = T(label, 14, FontWeights.Medium, NavIdle).With(t => { t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(4, 0, 12, 0); t.TextTrimming = TextTrimming.CharacterEllipsis; });
        Grid.SetColumn(text, 1);
        text.Visibility = navOpen ? Visibility.Visible : Visibility.Collapsed;
        g.Children.Add(text);
        var row = new Border
        {
            Child = g, CornerRadius = new CornerRadius(21), Margin = new Thickness(0, 1, 0, 1), Tag = key,
            Background = Brushes.Transparent, Cursor = Cursors.Hand,
        };
        row.MouseEnter += (_, _) => { row.Background = NavHover; icon.Foreground = NavHoverText; text.Foreground = NavHoverText; };
        row.MouseLeave += (_, _) => HighlightNav();
        row.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return row;
    }

    Border RoundNav(string glyph, string tip, Action click)
    {
        var icon = Icon(glyph, 16, Muted).With(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.VerticalAlignment = VerticalAlignment.Center; });
        var b = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Child = icon, Cursor = Cursors.Hand,
            Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)), ToolTip = tip, Margin = new Thickness(0, 0, 8, 0),
        };
        b.MouseEnter += (_, _) => { b.Background = NavHover; icon.Foreground = NavHoverText; };
        b.MouseLeave += (_, _) => { b.Background = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)); icon.Foreground = Muted; };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    Border SearchPill()
    {
        var icon = Icon(IcoSearch, 14, Muted).With(i => i.VerticalAlignment = VerticalAlignment.Center);
        var label = T("Search", 14, FontWeights.Medium, Muted).With(t => { t.Margin = new Thickness(10, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; });
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 0, 0, 0), Children = { icon, label } };
        var idle = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        var b = new Border
        {
            Height = 40, CornerRadius = new CornerRadius(20), Child = sp, Cursor = Cursors.Hand, Background = idle,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1),
        };
        b.MouseEnter += (_, _) => { b.Background = NavHover; icon.Foreground = NavHoverText; label.Foreground = NavHoverText; };
        b.MouseLeave += (_, _) => { b.Background = idle; icon.Foreground = Muted; label.Foreground = Muted; };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; GoTo("search", () => new SearchPage(this)); };
        return b;
    }

    Border SmallNavIcon(string glyph, string tip, Action click)
    {
        var icon = Icon(glyph, 15, NavIdle).With(i => { i.HorizontalAlignment = HorizontalAlignment.Center; i.VerticalAlignment = VerticalAlignment.Center; });
        var b = new Border { Width = 22, Height = 30, Child = icon, Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = tip };
        b.MouseEnter += (_, _) => icon.Foreground = Ui.Text;
        b.MouseLeave += (_, _) => icon.Foreground = NavIdle;
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; click(); };
        return b;
    }

    bool IsActive(Border row)
    {
        var key = currentKey.StartsWith("item:") ? "" : currentKey;
        return (string?)row.Tag == key;
    }

    void HighlightNav()
    {
        foreach (var panel in new[] { nav, navFooter })
            foreach (var c in panel.Children)
                if (c is Border { Child: Grid g } row && row.Tag is string)
                {
                    var on = IsActive(row);
                    row.Background = on ? NavOn : Brushes.Transparent;
                    foreach (var t in g.Children.OfType<TextBlock>())
                        t.Foreground = on ? Brushes.White : NavIdle;
                }
    }

    // ---------------------------------------------------------------- playback

    public void Play(Item item, bool fromStart = false)
    {
        if (settings.MpvPath == null || !File.Exists(settings.MpvPath))
        {
            if (!AskForMpv()) return;
        }
        List<Item> list;
        // One playlist entry per file: Plex lists a "S01E01-E02" file as two episodes, which
        // made the same file play twice in a row.
        if (item.Kind == Kind.Episode)
            list = item.Show.Episodes.Where(e => e.File != null)
                .GroupBy(e => PlexLibrary.NormPath(e.File!)).Select(g => g.First()).ToList();
        else if (item.Kind == Kind.Show) { OpenItem(item); return; }
        else list = new() { item };
        var start = Math.Max(0, item.File == null ? 0 : list.FindIndex(e => PlexLibrary.NormPath(e.File!) == PlexLibrary.NormPath(item.File)));

        mpv ??= CreatePlayer();
        SetNavOpen(false);
        sidebar.Visibility = Visibility.Collapsed;
        clock.Visibility = Visibility.Collapsed;
        playerLayer.Visibility = Visibility.Visible;
        mpv.Theater = Theater;
        playerLayer.Opacity = 0;
        playerLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200)));
        Dispatcher.BeginInvoke(() => mpv.Play(new WindowInteropHelper(this).Handle, PlayerRect(), list.Select(i => i.File!).ToList(), start, fromStart),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>The player area in screen pixels.</summary>
    (int x, int y, int w, int h) PlayerRect()
    {
        var src = PresentationSource.FromVisual(root);
        if (src?.CompositionTarget == null) return (0, 0, 1280, 720);
        var m = src.CompositionTarget.TransformToDevice;
        var tl = root.PointToScreen(new Point(0, 0));
        return ((int)Math.Round(tl.X), (int)Math.Round(tl.Y), (int)Math.Round(root.ActualWidth * m.M11), (int)Math.Round(root.ActualHeight * m.M22));
    }

    void SyncPlayer()
    {
        if (mpv?.Running == true && playerLayer.Visibility == Visibility.Visible && WindowState != WindowState.Minimized)
            mpv.SetBounds(PlayerRect());
    }

    MpvPlayer CreatePlayer()
    {
        var p = new MpvPlayer(settings.MpvPath!) { PlexDb = settings.PlexDbPath };
        p.Exited += () => Dispatcher.BeginInvoke(async () =>
        {
            SetFullscreen(Theater);
            playerLayer.Visibility = Visibility.Collapsed;
            sidebar.Visibility = Visibility.Visible;
            clock.Visibility = Visibility.Visible;
            Activate();
            // pick up the new watch progress
            var keep = currentKey;
            await Reload(goHome: false);
            RefreshCurrent(keep);
        });
        // mpv handles its own fullscreen now; when it comes back, put it over the player area again
        p.FullscreenChanged += fs => Dispatcher.BeginInvoke(() => { if (!fs) SyncPlayer(); });
        return p;
    }

    void RefreshCurrent(string key)
    {
        double scroll = (current as GlassPage)?.Scroller.VerticalOffset ?? 0;
        FrameworkElement? page = null;
        if (key == "home") page = new HomePage(this);
        else if (key.StartsWith("item:") && int.TryParse(key[5..], out var id) && Library.ById.TryGetValue(id, out var it))
        {
            // same season as before (looked up again, since the library may have been reloaded)
            var seasonId = (current as DetailPage)?.CurrentSeason?.Id;
            Item? season = seasonId is int sid2 && Library.ById.TryGetValue(sid2, out var se) ? se : null;
            page = new DetailPage(this, it, season);
        }
        else if (key.StartsWith("section:") && int.TryParse(key[8..], out var sid) && Sections.FirstOrDefault(s => s.Id == sid) is { } sec) page = new SectionPage(this, sec);
        if (page == null) return;
        // older pages in the back stack keep old progress; that's fine for v1
        Show(page, key, animate: false, scroll);
    }

    void SetFullscreen(bool on)
    {
        if (on == fullscreen) return;
        fullscreen = on;
        if (on)
        {
            stateBeforeFs = WindowState; styleBeforeFs = WindowStyle;
            WindowStyle = WindowStyle.None;
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = styleBeforeFs;
            WindowState = stateBeforeFs;
        }
    }

    bool AskForMpv()
    {
        var dlg = new OpenFileDialog { Title = "Where is mpv.exe?", Filter = "mpv|mpv.exe|Programs|*.exe" };
        if (dlg.ShowDialog(this) != true) return false;
        settings.MpvPath = dlg.FileName;
        settings.Save();
        mpv = null;
        return true;
    }

    // ---------------------------------------------------------------- settings

    void ShowSettings()
    {
        var page = new GlassPage();
        page.Body.Margin = new Thickness(64, 70, 64, 40);
        page.Body.Children.Add(T("Settings", 34, FontWeights.Bold));
        page.Body.Children.Add(T("Glass finds these on its own; change them if it guessed wrong.", 14, color: Muted).With(t => t.Margin = new Thickness(0, 6, 0, 30)));

        FrameworkElement PathRow(string label, string? value, string button, Action pick)
        {
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 22) };
            sp.Children.Add(T(label, 13, FontWeights.SemiBold, Muted));
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            row.Children.Add(new Border
            {
                Background = Ui.GlassFill, BorderBrush = Ui.GlassEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 9, 14, 9), Width = 640, Child = T(value ?? "Not found", 14, color: value == null ? Ui.Accent : Ui.Text),
            });
            row.Children.Add(Pill(button, IcoFolder, pick, height: 40).With(b => b.Margin = new Thickness(12, 0, 0, 0)));
            sp.Children.Add(row);
            return sp;
        }

        page.Body.Children.Add(PathRow("mpv", settings.MpvPath, "Choose", () => { if (AskForMpv()) ShowSettings(); }));
        page.Body.Children.Add(PathRow("Plex data folder", settings.PlexDataPath, "Choose", async () =>
        {
            var dlg = new OpenFolderDialog { Title = "Choose the \"Plex Media Server\" folder" };
            if (dlg.ShowDialog(this) != true) return;
            settings.PlexDataPath = dlg.FolderName;
            settings.Save();
            await Reload(goHome: false);
            ShowSettings();
        }));
        page.Body.Children.Add(T($"Library: {Library.Sections.Count} libraries, {Library.ById.Count} items" + (Library.Error != null ? " — " + Library.Error : ""),
            13, color: Muted).With(t => t.Margin = new Thickness(0, 10, 0, 0)));
        GoTo("settings", () => page);
        if (currentKey == "settings" && current != page) Show(page, "settings", animate: false);
    }

    // ---------------------------------------------------------------- keys

    void OnKey(object sender, KeyEventArgs e)
    {
        if (launch != null) { LogKey(e); launch.Key(e); return; }
        if (playerLayer.Visibility == Visibility.Visible) return;   // mpv has its own keys
        if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control) { ApplyTheater(!Theater); e.Handled = true; return; }
        if (Theater)
        {
            LogKey(e);
            if (TheaterKey(e)) { e.Handled = true; return; }
        }
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { GoTo("search", () => new SearchPage(this)); e.Handled = true; }
        else if (e.Key == Key.Escape || e.Key == Key.Back && e.OriginalSource is not TextBox) { GoBack(); e.Handled = true; }
        else if (e.Key == Key.F5) { _ = Reload(goHome: currentKey == "home"); e.Handled = true; }
    }

    // ---------------------------------------------------------------- theater mode

    LaunchScreen? launch;

    /// <summary>Picked on the first screen: go into that mode and fade the screen out.</summary>
    void Launch(bool theater)
    {
        var screen = launch;
        launch = null;
        ApplyTheater(theater);
        if (screen == null) return;
        screen.IsHitTestVisible = false;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(260));
        fade.Completed += (_, _) => root.Children.Remove(screen);
        screen.BeginAnimation(OpacityProperty, fade);
    }

    const double TheaterScale = 1.25;   // type and cards sized for across the room
    readonly System.Windows.Threading.DispatcherTimer cursorTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    Point lastMouse;

    /// <summary>Theater mode: full screen, bigger, pointer hidden, and the remote moves a red ring.</summary>
    void ApplyTheater(bool on)
    {
        if (settings.Theater != on) { settings.Theater = on; settings.Save(); }
        var sc = on ? new ScaleTransform(TheaterScale, TheaterScale) : null;
        sc?.Freeze();
        pageHost.LayoutTransform = sc ?? Transform.Identity;
        sidebar.LayoutTransform = sc ?? Transform.Identity;
        clock.LayoutTransform = sc ?? Transform.Identity;
        pageHost.Margin = new Thickness(NavCollapsed * (on ? TheaterScale : 1), 0, 0, 0);
        SetFullscreen(on);
        remote.SetOn(on);
        SetNavOpen(false);
        RebuildNav();
        if (on)
        {
            HideCursorSoon();
            Dispatcher.BeginInvoke(() => remote.StartPage(), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        else
        {
            cursorTimer.Stop();
            Mouse.OverrideCursor = null;
        }
    }

    void HideCursorSoon()
    {
        cursorTimer.Stop();
        cursorTimer.Start();
    }

    void OnMouseMoved(object sender, MouseEventArgs e)
    {
        if (!Theater) return;
        var p = e.GetPosition(this);
        if ((p - lastMouse).Length < 4) return;   // a nudge or a synthetic move isn't someone reaching for the mouse
        lastMouse = p;
        Mouse.OverrideCursor = null;
        HideCursorSoon();
    }

    /// <summary>The side bar's row for the page that's showing (where Left from the page goes).</summary>
    FrameworkElement? SideEntry() =>
        nav.Children.OfType<Border>().FirstOrDefault(IsActive) ?? nav.Children.OfType<Border>().FirstOrDefault();

    /// <summary>The remote in the library. Returns true when it used the key.</summary>
    bool TheaterKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (e.OriginalSource is TextBox)
        {
            // typing in Search: the box keeps its keys, except Down / OK, which go to the results
            if (key is Key.Down or Key.Enter) { Keyboard.ClearFocus(); remote.Move(Remote.Dir.Down); return true; }
            return key == Key.Up;
        }
        switch (key)
        {
            case Key.Left:
                if (!remote.Move(Remote.Dir.Left) && !remote.InSide) remote.ToSide(SideEntry());
                return true;
            case Key.Right:
                if (!remote.Move(Remote.Dir.Right) && remote.InSide) remote.ToPage();
                return true;
            case Key.Up: remote.Move(Remote.Dir.Up); return true;
            case Key.Down: remote.Move(Remote.Dir.Down); return true;
            case Key.Enter or Key.Space or Key.Select: remote.Click(); return true;
            case Key.Apps: remote.OpenMenu(); return true;
            case Key.F10 when Keyboard.Modifiers == ModifierKeys.Shift: remote.OpenMenu(); return true;
            case Key.MediaPlayPause or Key.Play:
                if (remote.Focused?.Tag is Item it)
                {
                    if (it.IsPlayable) Play(it);
                    else if (it.Kind == Kind.Show && it.UpNext() is { } next) Play(next);
                }
                return true;
            case Key.BrowserHome: GoTo("home", () => new HomePage(this)); return true;
            case Key.Escape or Key.BrowserBack or Key.Back:
                if (remote.InSide) remote.ToPage();
                else if (back.Count > 0) GoBack();
                else if (currentKey != "home") GoTo("home", () => new HomePage(this));
                return true;
        }
        return false;
    }

    /// <summary>
    /// Theater mode notes every key that reaches the library in cache\keys.log, to see what a remote's
    /// buttons send. Kept small: it starts over past 64 KB.
    /// </summary>
    static void LogKey(KeyEventArgs e)
    {
        try
        {
            var dir = Glass.Data.Settings.CacheDir;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "keys.log");
            if (File.Exists(path) && new FileInfo(path).Length > 64 * 1024) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss}  {e.Key}{(e.Key == Key.System ? " " + e.SystemKey : "")}  {Keyboard.Modifiers}{(e.IsRepeat ? "  repeat" : "")}\n");
        }
        catch { }
    }

    // ---------------------------------------------------------------- top edge when maximized

    [DllImport("user32.dll")]
    static extern IntPtr DefWindowProc(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    int topRowPressed;   // title-bar button pressed on the top row (HTMINBUTTON/HTMAXBUTTON/HTCLOSE)

    [DllImport("user32.dll")] static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);

    /// <summary>
    /// Maximized, clicks on the very top row of the screen were dropped (the close button lit up, but
    /// nothing happened). Windows reports that row as the button, but the press never completes: the
    /// button-up for a title-bar press isn't reliably delivered. So Glass handles that row itself: on
    /// press it captures the mouse, and on release (an ordinary button-up, which capture guarantees)
    /// it runs the button if the pointer is still on it. Presses on the bar itself drag as usual.
    /// </summary>
    IntPtr TopEdgeHitTest(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_NCHITTEST = 0x84, WM_NCLBUTTONDOWN = 0xA1, WM_NCLBUTTONUP = 0xA2, WM_NCLBUTTONDBLCLK = 0xA3,
            WM_LBUTTONUP = 0x202, WM_CAPTURECHANGED = 0x215;

        // finishing a press that started on the top row
        if (topRowPressed != 0 && msg is WM_LBUTTONUP or WM_NCLBUTTONUP)
        {
            var pressed = topRowPressed;
            topRowPressed = 0;
            ReleaseCapture();
            GetCursorPos(out var pt);
            var (now, _) = TopRowHit(hwnd, (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF)));
            if (now == 0) now = (int)DefWindowProc(hwnd, WM_NCHITTEST, IntPtr.Zero, (IntPtr)(((pt.Y & 0xFFFF) << 16) | (pt.X & 0xFFFF)));
            if (now == pressed)
            {
                if (pressed == 20) Close();
                else if (pressed == 8) WindowState = WindowState.Minimized;
                else if (pressed == 9) WindowState = WindowState.Normal;
            }
            handled = true;
            return IntPtr.Zero;
        }
        if (msg == WM_CAPTURECHANGED && topRowPressed != 0 && lParam != hwnd) { topRowPressed = 0; return IntPtr.Zero; }

        if (msg is not (WM_NCHITTEST or WM_NCLBUTTONDOWN or WM_NCLBUTTONDBLCLK)) return IntPtr.Zero;
        if (WindowState != WindowState.Maximized || fullscreen) return IntPtr.Zero;
        var (hit, below) = TopRowHit(hwnd, lParam);
        if (hit == 0) return IntPtr.Zero;
        handled = true;
        switch (msg)
        {
            case WM_NCHITTEST:
                return (IntPtr)hit;
            case WM_NCLBUTTONDOWN:
                if (hit is 2 or 3)
                    // Drag (or restore by dragging) as if the bar was grabbed just below the edge.
                    DefWindowProc(hwnd, WM_NCLBUTTONDOWN, (IntPtr)2, below);
                else
                {
                    topRowPressed = hit;
                    SetCapture(hwnd);
                }
                return IntPtr.Zero;
            default: // double-click on the bar restores, as it does below the edge
                if (hit is 2 or 3) WindowState = WindowState.Normal;
                return IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);

    /// <summary>
    /// For a point in the top two rows of the screen on a maximized window: the title-bar part a few
    /// pixels below it (HTCAPTION, HTSYSMENU, HTMINBUTTON, HTMAXBUTTON or HTCLOSE) and that lower
    /// point. (0, _) anywhere else.
    /// </summary>
    static (int hit, IntPtr below) TopRowHit(IntPtr hwnd, IntPtr lParam)
    {
        const int WM_NCHITTEST = 0x84;
        long lp = lParam.ToInt64();
        int x = (short)(lp & 0xFFFF), y = (short)((lp >> 16) & 0xFFFF);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromWindow(hwnd, 2 /* nearest */), ref mi)) return (0, IntPtr.Zero);
        if (y > mi.rcWork.Top + 1) return (0, IntPtr.Zero);
        for (int dy = 3; dy <= 11; dy += 2)
        {
            var below = (IntPtr)((((y + dy) & 0xFFFF) << 16) | (x & 0xFFFF));
            var h = (int)DefWindowProc(hwnd, WM_NCHITTEST, IntPtr.Zero, below);
            if (h is 2 or 3 or 8 or 9 or 20) return (h, below);
            if (h == 1) break; // reached the page itself
        }
        return (0, IntPtr.Zero);
    }

    // ---------------------------------------------------------------- dark title bar

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    void DarkTitleBar()
    {
        var h = new WindowInteropHelper(this).Handle;
        int on = 1;
        DwmSetWindowAttribute(h, 20, ref on, sizeof(int));                 // immersive dark mode
        int caption = 0x00130F0E;                                          // COLORREF (BGR) of #0E0F13
        DwmSetWindowAttribute(h, 35, ref caption, sizeof(int));            // caption colour (Windows 11)
    }
}
