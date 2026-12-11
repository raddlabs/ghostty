using System.Runtime.InteropServices;
using Ghostty.Controls;
using Ghostty.Core;
using Ghostty.Native;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace Ghostty.UI;

/// <summary>One tab: a host grid holding the tab's terminal (split tree).</summary>
internal sealed class TerminalTab
{
    public required TabViewItem Item { get; init; }
    public required Grid Host { get; init; }
    public TerminalControl Focused { get; set; } = null!;
    public string? TitleOverride { get; set; }
    public bool Zoomed { get; set; }
    public IEnumerable<TerminalControl> Terminals => SplitTree.Leaves(SplitTree.RootOf(Host));
}

/// <summary>
/// A terminal window. Like the macOS app's default
/// (macos-titlebar-style = transparent), the title bar is painted in the
/// terminal background colour. Tabs live in the title bar and are shown
/// when there are two or more (window-show-tab-bar = auto).
/// </summary>
internal sealed partial class TerminalWindow : Window, ITerminalOwner
{
    const double TitleBarHeight = 38;

    readonly Grid _root = new();
    readonly Grid _titleBar = new() { Height = TitleBarHeight };
    readonly TextBlock _titleText = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        FontSize = 13,
        IsHitTestVisible = false,
    };
    readonly TabView _tabView = new()
    {
        IsAddTabButtonVisible = true,
        TabWidthMode = TabViewWidthMode.Equal,
        CanReorderTabs = true,
        CanDragTabs = true,
        CanTearOutTabs = true,
        VerticalAlignment = VerticalAlignment.Bottom,
    };
    readonly Grid _content = new();
    readonly Grid _dragFill = new() { Background = new SolidColorBrush(Colors.Transparent) };
    readonly Button _menuButton;
    readonly List<TerminalTab> _tabs = [];

    public nint Hwnd { get; }
    public TerminalTab? ActiveTab { get; private set; }
    public TerminalControl? FocusedTerminal => ActiveTab?.Focused;
    public IReadOnlyList<TerminalTab> Tabs => _tabs;

    public TerminalWindow()
    {
        Hwnd = WindowNative.GetWindowHandle(this);
        Title = "Ghostty";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Ghostty.ico"));

        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        _menuButton = WindowMenu.CreateButton(this);

        // Title bar: [menu] [tabs | title] [caption buttons]
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        Grid.SetColumn(_menuButton, 0);
        Grid.SetColumn(_dragFill, 0);
        Grid.SetColumnSpan(_dragFill, 3);
        Grid.SetColumn(_titleText, 0);
        Grid.SetColumnSpan(_titleText, 3);
        Grid.SetColumn(_tabView, 1);
        _titleBar.Children.Add(_dragFill);
        _titleBar.Children.Add(_titleText);
        _titleBar.Children.Add(_tabView);
        _titleBar.Children.Add(_menuButton);

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_content, 1);
        _root.Children.Add(_titleBar);
        _root.Children.Add(_content);
        Content = _root;

        SetTitleBar(_dragFill);

        _tabView.AddTabButtonClick += (_, _) => NewTab();
        _tabView.TabCloseRequested += (s, e) =>
        {
            var tab = _tabs.FirstOrDefault(t => t.Item == e.Tab);
            if (tab is not null) _ = CloseTabAsync(tab);
        };
        _tabView.SelectionChanged += (_, _) =>
        {
            var tab = _tabs.FirstOrDefault(t => ReferenceEquals(t.Item, _tabView.SelectedItem));
            if (tab is not null && tab != ActiveTab) Activate(tab);
        };
        _tabView.TabItemsChanged += (_, _) =>
        {
            SyncTabOrder();
            // The tab strip's width changes with the tab count while the
            // TabView's does not: refresh the pass-through regions once
            // layout has settled.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, UpdateDragRegions);
        };
        _tabView.TabTearOutWindowRequested += OnTabTearOutWindowRequested;
        _tabView.TabTearOutRequested += OnTabTearOutRequested;
        _tabView.ExternalTornOutTabsDropping += (_, e) => e.AllowDrop = true;
        _tabView.ExternalTornOutTabsDropped += OnExternalTornOutTabsDropped;
        _tabView.SizeChanged += (_, _) => UpdateDragRegions();
        _menuButton.SizeChanged += (_, _) => UpdateDragRegions();
        _root.Loaded += (_, _) => UpdateDragRegions();

        Activated += OnActivated;
        AppWindow.Changed += OnAppWindowChanged;
        AppWindow.Closing += OnClosing;
        Closed += OnClosed;

        GhosttyHost.ConfigChanged += ApplyTheme;
        GhosttyHost.ConfigChanged += ApplyDecorationConfig;
        _uiSettings.ColorValuesChanged += OnColorValuesChanged;
        SessionEnd.Attach(this);
        ApplyTheme();
        ApplyDecorationConfig();
        ApplyInitialSize();
    }

    // ---- Tabs --------------------------------------------------------------------

    public TerminalControl NewTab(nint inheritFrom = 0, string? command = null, string? workingDirectory = null)
    {
        if (inheritFrom == 0 && FocusedTerminal is { Surface: not 0 } current) inheritFrom = current.Surface;
        var terminal = new TerminalControl(this, inheritFrom, _tabs.Count == 0 ? SurfaceContext.Window : SurfaceContext.Tab)
        {
            InitialCommand = command,
            InitialWorkingDirectory = workingDirectory,
        };
        var host = new Grid();
        host.Children.Add(terminal);
        var item = new TabViewItem { Header = "Ghostty", IconSource = null };
        var tab = new TerminalTab { Item = item, Host = host, Focused = terminal };

        _tabs.Insert(ActiveTab is null ? _tabs.Count : _tabs.IndexOf(ActiveTab) + 1, tab);
        _content.Children.Add(host);
        var insertAt = ActiveTab is null ? _tabView.TabItems.Count : _tabView.TabItems.IndexOf(ActiveTab.Item) + 1;
        _tabView.TabItems.Insert(insertAt, item);
        Activate(tab);
        UpdateTabBarVisibility();
        return terminal;
    }

    // ---- Moving tabs between windows ---------------------------------------------
    //
    // A tab's split tree (and the live surfaces in it) is re-parented, not
    // recreated, so the shells keep running. libghostty only uses the window
    // handle at surface creation, so a surface may change windows freely.

    /// <summary>Take a tab out of this window without destroying its
    /// terminals. Closes the window if it was the last tab.</summary>
    TerminalTab? DetachTab(object item)
    {
        var tab = _tabs.FirstOrDefault(t => ReferenceEquals(t.Item, item));
        if (tab is null) return null;
        int index = _tabs.IndexOf(tab);
        _tabs.RemoveAt(index);
        _tabView.TabItems.Remove(tab.Item);
        _content.Children.Remove(tab.Host);
        foreach (var t in tab.Terminals) t.SetOcclusion(false);

        if (_tabs.Count == 0)
        {
            // Nothing left: close without destroying the moved terminals.
            ActiveTab = null;
            DispatcherQueue.TryEnqueue(Close);
        }
        else if (ActiveTab == tab)
        {
            ActiveTab = null;
            Activate(_tabs[Math.Min(index, _tabs.Count - 1)]);
        }
        UpdateTabBarVisibility();
        return tab;
    }

    /// <summary>Add a tab detached from another window at the given index
    /// (or after the active tab).</summary>
    void AdoptTab(TerminalTab from, int index = -1)
    {
        var root = SplitTree.RootOf(from.Host);
        from.Host.Children.Clear();
        var host = new Grid();
        host.Children.Add(root);
        foreach (var t in SplitTree.Leaves(root)) t.Owner = this;

        var item = new TabViewItem { Header = from.Item.Header, IconSource = null };
        var tab = new TerminalTab { Item = item, Host = host, Focused = from.Focused, TitleOverride = from.TitleOverride, Zoomed = from.Zoomed };
        if (index < 0 || index > _tabs.Count)
            index = ActiveTab is null ? _tabs.Count : _tabs.IndexOf(ActiveTab) + 1;
        _tabs.Insert(index, tab);
        _content.Children.Add(host);
        _tabView.TabItems.Insert(index, item);
        Activate(tab);
        UpdateTabBarVisibility();
    }

    /// <summary>move_tab_to_new_window: the active tab gets its own window.
    /// Does nothing for the only tab (as on macOS).</summary>
    void MoveActiveTabToNewWindow()
    {
        if (ActiveTab is null || _tabs.Count < 2) return;
        var tab = DetachTab(ActiveTab.Item);
        if (tab is null) return;
        var w = WindowManager.NewEmptyWindow();
        w.AdoptTab(tab);
        w.Activate();
    }

    void OnTabTearOutWindowRequested(TabView sender, TabViewTabTearOutWindowRequestedEventArgs e)
    {
        var w = WindowManager.NewEmptyWindow();
        e.NewWindowId = w.AppWindow.Id;
    }

    void OnTabTearOutRequested(TabView sender, TabViewTabTearOutRequestedEventArgs e)
    {
        var target = WindowManager.All.FirstOrDefault(w => w.AppWindow.Id.Value == e.NewWindowId.Value);
        if (target is null) return;
        foreach (var item in e.Items.ToList())
            if (DetachTab(item) is { } tab) target.AdoptTab(tab);
    }

    void OnExternalTornOutTabsDropped(TabView sender, TabViewExternalTornOutTabsDroppedEventArgs e)
    {
        int index = e.DropIndex;
        foreach (var item in e.Items.ToList())
        {
            var source = WindowManager.All.FirstOrDefault(w => w != this && w.OwnsTabItem(item));
            if (source?.DetachTab(item) is { } tab) AdoptTab(tab, index++);
        }
    }

    bool OwnsTabItem(object item) => _tabs.Any(t => ReferenceEquals(t.Item, item));

    void Activate(TerminalTab tab)
    {
        if (ActiveTab is not null && ActiveTab != tab)
        {
            ActiveTab.Host.Visibility = Visibility.Collapsed;
            foreach (var t in ActiveTab.Terminals) t.SetOcclusion(false);
        }
        ActiveTab = tab;
        tab.Host.Visibility = Visibility.Visible;
        foreach (var t in tab.Terminals) t.SetOcclusion(true);
        if (!ReferenceEquals(_tabView.SelectedItem, tab.Item)) _tabView.SelectedItem = tab.Item;
        UpdateTitle();
        tab.Focused.FocusTerminal();
        DispatcherQueue.TryEnqueue(() => tab.Focused.FocusTerminal());
    }

    void SyncTabOrder()
    {
        // Keep our list in the TabView's order after drag-reordering.
        var ordered = new List<TerminalTab>();
        foreach (var obj in _tabView.TabItems)
        {
            var t = _tabs.FirstOrDefault(x => ReferenceEquals(x.Item, obj));
            if (t is not null) ordered.Add(t);
        }
        if (ordered.Count == _tabs.Count)
        {
            _tabs.Clear();
            _tabs.AddRange(ordered);
        }
    }

    async Task CloseTabAsync(TerminalTab tab)
    {
        if (tab.Terminals.Any(t => t.NeedsConfirmQuit) &&
            !await Dialogs.ConfirmAsync(Content.XamlRoot, "Close Tab?",
                "The terminal still has a running process. If you close the tab the process will be killed.",
                "Close"))
            return;
        RemoveTab(tab);
    }

    void RemoveTab(TerminalTab tab)
    {
        int index = _tabs.IndexOf(tab);
        if (index < 0) return;
        _tabs.RemoveAt(index);
        _tabView.TabItems.Remove(tab.Item);
        _content.Children.Remove(tab.Host);
        foreach (var t in tab.Terminals.ToList()) t.Destroy();

        if (_tabs.Count == 0)
        {
            Close();
            return;
        }
        if (ActiveTab == tab)
        {
            ActiveTab = null;
            Activate(_tabs[Math.Min(index, _tabs.Count - 1)]);
        }
        UpdateTabBarVisibility();
    }

    void GotoTab(int which)
    {
        if (_tabs.Count == 0 || ActiveTab is null) return;
        int current = _tabs.IndexOf(ActiveTab);
        int target = which switch
        {
            (int)GotoTabSpecial.Previous => (current - 1 + _tabs.Count) % _tabs.Count,
            (int)GotoTabSpecial.Next => (current + 1) % _tabs.Count,
            (int)GotoTabSpecial.Last => _tabs.Count - 1,
            // goto_tab:N is 1-based; past the end means the last tab (as on macOS).
            >= 1 => Math.Min(which - 1, _tabs.Count - 1),
            _ => -1,
        };
        if (target < 0 || target >= _tabs.Count) return;
        Activate(_tabs[target]);
    }

    void MoveTab(long amount)
    {
        if (ActiveTab is null || _tabs.Count < 2) return;
        int from = _tabs.IndexOf(ActiveTab);
        int to = (int)(((from + amount) % _tabs.Count + _tabs.Count) % _tabs.Count);
        var tab = ActiveTab;
        _tabs.RemoveAt(from);
        _tabs.Insert(to, tab);
        _tabView.TabItems.Remove(tab.Item);
        _tabView.TabItems.Insert(to, tab.Item);
        _tabView.SelectedItem = tab.Item;
    }

    void UpdateTabBarVisibility()
    {
        var mode = GhosttyHost.GetString("window-show-tab-bar") ?? "auto";
        bool show = mode switch
        {
            "always" => true,
            "never" => false,
            _ => _tabs.Count > 1,
        };
        _tabView.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _titleText.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        UpdateDragRegions();
    }

    // ---- Title -------------------------------------------------------------------

    /// <summary>Show a terminal of this window: select its tab, bring the
    /// window to the front and focus it.</summary>
    public void Present(TerminalControl terminal)
    {
        var tab = TabOf(terminal);
        if (tab is not null) Activate(tab);
        terminal.FocusTerminal();
        WindowManager.BringToFront(this);
    }

    internal void UpdateTitle()
    {
        foreach (var t in _tabs)
        {
            var title = t.TitleOverride ?? t.Focused.Title;
            // A bell anywhere in the tab marks the tab.
            if (t.Terminals.Any(x => x.Bell)) title = "🔔 " + title;
            t.Item.Header = title;
            ToolTipService.SetToolTip(t.Item, title);
        }
        var active = _windowTitle
            ?? (ActiveTab is null ? "Ghostty" : ActiveTab.TitleOverride ?? ActiveTab.Focused.Title);
        if (_windowTitle is null && ActiveTab?.Focused.Bell == true) active = "🔔 " + active;
        Title = active;
        _titleText.Text = active;
    }

    public void SurfaceTitleChanged(TerminalControl terminal) => UpdateTitle();

    public void SurfaceFocused(TerminalControl terminal)
    {
        var tab = TabOf(terminal);
        if (tab is null) return;
        tab.Focused = terminal;
        if (tab == ActiveTab) UpdateTitle();
    }

    TerminalTab? TabOf(TerminalControl terminal) =>
        _tabs.FirstOrDefault(t => SplitTree.Contains(t.Host, terminal));

    // ---- Theme and chrome ----------------------------------------------------

    // ---- Window-level actions (SET_WINDOW_TITLE, SIZE_LIMIT, ...) ----------

    /// <summary>Title set by set_window_title; overrides tab titles.</summary>
    string? _windowTitle;

    /// <summary>Window theme from set_window_theme (null: from config).</summary>
    ElementTheme? _themeOverride;

    /// <summary>Content size from INITIAL_SIZE, for reset_window_size.</summary>
    (uint W, uint H)? _initialSize;

    public void SetWindowTitle(string? title)
    {
        _windowTitle = string.IsNullOrEmpty(title) ? null : title;
        UpdateTitle();
    }

    /// <summary>SIZE_LIMIT: surface pixel limits (0 = none) to window limits.</summary>
    public void SetSizeLimit(uint minW, uint minH, uint maxW, uint maxH)
    {
        if (AppWindow.Presenter is not OverlappedPresenter op) return;
        var (chromeW, chromeH) = ChromeSize();
        op.PreferredMinimumWidth = minW > 0 ? (int)minW + chromeW : null;
        op.PreferredMinimumHeight = minH > 0 ? (int)minH + chromeH : null;
        op.PreferredMaximumWidth = maxW > 0 ? (int)maxW + chromeW : null;
        op.PreferredMaximumHeight = maxH > 0 ? (int)maxH + chromeH : null;
    }

    public void ResetWindowSize()
    {
        // Leave maximized or full screen first, as macOS does.
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized } op) op.Restore();
        if (_initialSize is { } s) ResizeForContent(s.W, s.H);
        else if (_defaultSize.Width > 0) AppWindow.Resize(_defaultSize);
    }

    /// <summary>FLOAT_WINDOW: 0 on, 1 off, 2 toggle.</summary>
    public bool SetFloat(int mode)
    {
        if (AppWindow.Presenter is not OverlappedPresenter op) return false;
        op.IsAlwaysOnTop = mode switch { 0 => true, 1 => false, _ => !op.IsAlwaysOnTop };
        return true;
    }

    public bool IsFloating => AppWindow.Presenter is OverlappedPresenter { IsAlwaysOnTop: true };

    /// <summary>TOGGLE_WINDOW_DECORATIONS: hide or show the title bar and frame.</summary>
    public void ToggleDecorations()
    {
        if (AppWindow.Presenter is not OverlappedPresenter op) return;
        bool show = !op.HasTitleBar;
        op.SetBorderAndTitleBar(show, show);
        _titleBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    public bool HasDecorations => AppWindow.Presenter is OverlappedPresenter { HasTitleBar: true };

    string? _decorationConfig;

    /// <summary>window-decoration: `none` hides the title bar and frame;
    /// `auto`, `client` and `server` keep them (Windows always draws its own
    /// frame). Applied at startup and when a reload changes the value, so a
    /// reload doesn't undo toggle_window_decorations otherwise.</summary>
    void ApplyDecorationConfig()
    {
        var value = GhosttyHost.GetString("window-decoration") ?? "auto";
        if (value == _decorationConfig) return;
        _decorationConfig = value;
        if (HasDecorations != (value != "none")) ToggleDecorations();
    }

    /// <summary>SET_WINDOW_THEME: 0 config, 1 system, 2 light, 3 dark.</summary>
    public void SetWindowTheme(int theme)
    {
        _themeOverride = theme switch
        {
            1 => ElementTheme.Default,
            2 => ElementTheme.Light,
            3 => ElementTheme.Dark,
            _ => null,
        };
        ApplyTheme();
    }

    public string ThemeName => _root.ActualTheme.ToString();

    (int W, int H) ChromeSize()
    {
        var scale = DpiScale();
        int chromeH = _titleBar.Visibility == Visibility.Visible ? (int)Math.Round(TitleBarHeight * scale) : 0;
        var outer = AppWindow.Size;
        var client = AppWindow.ClientSize;
        return (outer.Width - client.Width, chromeH + outer.Height - client.Height);
    }

    // AccessibilitySettings can't be activated in an unpackaged desktop app
    // (CLASS_E_CLASSNOTAVAILABLE), so read high contrast from
    // SystemParametersInfo and learn of changes from UISettings, which
    // raises ColorValuesChanged when high contrast is turned on or off.
    readonly global::Windows.UI.ViewManagement.UISettings _uiSettings = new();

    void OnColorValuesChanged(global::Windows.UI.ViewManagement.UISettings sender, object args) =>
        DispatcherQueue.TryEnqueue(ApplyTheme);

    [StructLayout(LayoutKind.Sequential)]
    struct HIGHCONTRASTW
    {
        public uint cbSize;
        public uint dwFlags;
        public nint lpszDefaultScheme;
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, ref HIGHCONTRASTW value, uint winIni);

    static bool SystemHighContrast()
    {
        const uint SPI_GETHIGHCONTRAST = 0x42, HCF_HIGHCONTRASTON = 0x1;
        var hc = new HIGHCONTRASTW { cbSize = (uint)Marshal.SizeOf<HIGHCONTRASTW>() };
        return SystemParametersInfo(SPI_GETHIGHCONTRAST, hc.cbSize, ref hc, 0) && (hc.dwFlags & HCF_HIGHCONTRASTON) != 0;
    }

    /// <summary>The backdrop in use: "none", "mica" or "acrylic".</summary>
    public string Backdrop { get; private set; } = "none";

    public bool HighContrast => SystemHighContrast();

    /// <summary>
    /// background-opacity below 1 shows the desktop through the terminal:
    /// Mica where supported (Windows 11), otherwise desktop acrylic
    /// (Windows 10), otherwise no backdrop (the window stays opaque, as XAML
    /// cannot show what is behind it). Frames are premultiplied BGRA, so the
    /// terminal's own translucent background composes over the backdrop.
    /// </summary>
    void ApplyBackdrop(bool translucent)
    {
        // windows-backdrop picks the material; fall back to acrylic, then
        // to an opaque window, where it isn't available.
        bool mica = Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported();
        bool acrylic = Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported();
        string asked = GhosttyHost.GetString("windows-backdrop") ?? "mica";
        string want = !translucent ? "none"
            : asked is "mica" or "mica-alt" && mica ? asked
            : acrylic ? "acrylic"
            : "none";
        if (want == Backdrop) return;
        SystemBackdrop = want switch
        {
            "mica" => new MicaBackdrop(),
            "mica-alt" => new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt },
            "acrylic" => new DesktopAcrylicBackdrop(),
            _ => null,
        };
        Backdrop = want;
    }

    void ApplyTheme()
    {
        var bg = GhosttyHost.GetColor("background") ?? new ConfigColor { R = 0x28, G = 0x2c, B = 0x34 };
        var color = global::Windows.UI.Color.FromArgb(255, bg.R, bg.G, bg.B);
        // High contrast never gets a translucent window.
        double opacity = HighContrast ? 1.0 : GhosttyHost.BackgroundOpacity;
        ApplyBackdrop(opacity < 1.0);
        bool translucent = Backdrop != "none";
        var surface = translucent
            ? global::Windows.UI.Color.FromArgb((byte)Math.Round(255 * opacity), bg.R, bg.G, bg.B)
            : color;
        double luminance = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255;
        bool dark = _themeOverride switch
        {
            ElementTheme.Light => false,
            ElementTheme.Dark => true,
            ElementTheme.Default => Application.Current.RequestedTheme == ApplicationTheme.Dark,
            _ => luminance < 0.5,
        };
        // The title bar matches the terminal background, unless an explicit
        // theme (set_window_theme) contradicts it: then use a neutral chrome
        // colour so title and tab text stay readable.
        bool bgDark = luminance < 0.5;
        var chrome = dark == bgDark
            ? color
            : dark ? global::Windows.UI.Color.FromArgb(255, 0x20, 0x20, 0x20)
                   : global::Windows.UI.Color.FromArgb(255, 0xf3, 0xf3, 0xf3);
        var fg = dark ? Colors.White : Colors.Black;
        var fgDim = dark ? global::Windows.UI.Color.FromArgb(0x99, 255, 255, 255) : global::Windows.UI.Color.FromArgb(0x99, 0, 0, 0);

        if (translucent && dark == bgDark)
            chrome = global::Windows.UI.Color.FromArgb(surface.A, chrome.R, chrome.G, chrome.B);

        if (HighContrast)
        {
            // Follow the system's high-contrast colours; XAML controls pick up
            // the HighContrast theme dictionaries on their own.
            var ui = new global::Windows.UI.ViewManagement.UISettings();
            chrome = ui.UIElementColor(global::Windows.UI.ViewManagement.UIElementType.Window);
            fg = ui.UIElementColor(global::Windows.UI.ViewManagement.UIElementType.WindowText);
            fgDim = fg;
            color = chrome;
            surface = chrome;
            _root.RequestedTheme = ElementTheme.Default;
        }
        else
        {
            _root.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        }
        _root.Background = translucent ? new SolidColorBrush(Colors.Transparent) : new SolidColorBrush(color);
        _titleBar.Background = new SolidColorBrush(chrome);
        _titleText.Foreground = new SolidColorBrush(fgDim);
        _content.Background = new SolidColorBrush(translucent ? Colors.Transparent : surface);

        // Tab strip blends into the title bar; the selected tab is slightly
        // lighter/darker, like macOS tabs in a transparent title bar.
        var tint = dark ? global::Windows.UI.Color.FromArgb(0x26, 255, 255, 255) : global::Windows.UI.Color.FromArgb(0x1a, 0, 0, 0);
        _tabView.Resources["TabViewItemHeaderBackgroundSelected"] = new SolidColorBrush(tint);
        _tabView.Resources["TabViewBackground"] = new SolidColorBrush(Colors.Transparent);

        var tb = AppWindow.TitleBar;
        tb.BackgroundColor = chrome;
        tb.InactiveBackgroundColor = chrome;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = fg;
        tb.ButtonInactiveForegroundColor = fgDim;
        if (HighContrast)
        {
            var ui = new global::Windows.UI.ViewManagement.UISettings();
            var hl = ui.UIElementColor(global::Windows.UI.ViewManagement.UIElementType.Highlight);
            var hlText = ui.UIElementColor(global::Windows.UI.ViewManagement.UIElementType.HighlightText);
            tint = hl;
            tb.ButtonHoverForegroundColor = hlText;
            tb.ButtonPressedForegroundColor = hlText;
        }
        tb.ButtonHoverBackgroundColor = tint;
        if (!HighContrast) tb.ButtonHoverForegroundColor = fg;
        tb.ButtonPressedBackgroundColor = tint;

        UpdateTabBarVisibility();
    }

    void ApplyInitialSize()
    {
        // A sensible default similar to the Mac's (80x24 plus chrome); the
        // INITIAL_SIZE action from libghostty refines this.
        var scale = DpiScale();
        _defaultSize = new SizeInt32((int)(900 * scale), (int)(560 * scale));
        AppWindow.Resize(_defaultSize);
    }

    /// <summary>The window's starting size when INITIAL_SIZE never arrives
    /// (no window-width/height configured).</summary>
    SizeInt32 _defaultSize;

    double DpiScale() => GetDpiForWindow(Hwnd) / 96.0;

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    void UpdateDragRegions()
    {
        if (_root.XamlRoot is null) return;
        double scale = _root.XamlRoot.RasterizationScale;
        var rects = new List<RectInt32>();

        void AddFor(FrameworkElement el)
        {
            if (el.Visibility != Visibility.Visible || el.ActualWidth <= 0) return;
            var t = el.TransformToVisual(_root);
            var p = t.TransformPoint(new global::Windows.Foundation.Point(0, 0));
            rects.Add(new RectInt32(
                (int)(p.X * scale), (int)(p.Y * scale),
                (int)(el.ActualWidth * scale), (int)(el.ActualHeight * scale)));
        }

        AddFor(_menuButton);
        // Only the tabs and the + button pass clicks through: the empty
        // strip after them must stay a caption, so it drags, snaps and
        // double-click maximises like the rest of the title bar.
        var tabs = FindPart(_tabView, "TabContainer");
        var add = FindPart(_tabView, "AddButton");
        if (tabs is null && add is null) AddFor(_tabView);
        else
        {
            if (tabs is not null) AddFor(tabs);
            if (add is not null) AddFor(add);
            if (!_tabPartsHooked && tabs is not null)
            {
                // Tab widths also change on resize and as titles change.
                tabs.SizeChanged += (_, _) => UpdateDragRegions();
                _tabPartsHooked = true;
            }
        }
        try
        {
            var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
            source.SetRegionRects(NonClientRegionKind.Passthrough, rects.ToArray());
        }
        catch (Exception ex)
        {
            GhosttyHost.Log($"drag regions: {ex.Message}");
        }

        // Keep space for the caption buttons.
        var right = AppWindow.TitleBar.RightInset / scale;
        if (right > 0) _titleBar.ColumnDefinitions[2].Width = new GridLength(right);

        // The title is centred on the whole bar (as on macOS) but must not run
        // under the menu button or the caption buttons: inset it by the wider
        // of the two on both sides so it stays centred and trims instead.
        double side = Math.Max(_menuButton.ActualWidth + 8, Math.Max(right, 140));
        _titleText.Margin = new Thickness(side, 0, side, 0);
    }

    bool _tabPartsHooked;

    static FrameworkElement? FindPart(DependencyObject root, string name)
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && fe.Name == name) return fe;
            if (FindPart(child, name) is { } found) return found;
        }
        return null;
    }

    /// <summary>Title bar regions as registered with the system, for the
    /// test pipe: pass-through and caption rectangles in client pixels.</summary>
    public object TitleBarRegions()
    {
        var source = InputNonClientPointerSource.GetForWindowId(AppWindow.Id);
        static object R(RectInt32 r) => new { x = r.X, y = r.Y, w = r.Width, h = r.Height };
        return new
        {
            passthrough = source.GetRegionRects(NonClientRegionKind.Passthrough).Select(R).ToArray(),
            caption = source.GetRegionRects(NonClientRegionKind.Caption).Select(R).ToArray(),
        };
    }

    // ---- Window events -------------------------------------------------------

    /// <summary>Is this the active (foreground) window?</summary>
    public bool IsActive { get; private set; }

    void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        bool active = args.WindowActivationState != WindowActivationState.Deactivated;
        IsActive = active;
        // Never leave the pointer hidden over other apps.
        if (!active) Ghostty.Controls.Cursors.SetHidden(false);
        if (active)
        {
            WindowManager.SetFocused(this);
            FocusedTerminal?.FocusTerminal();
        }
        if (GhosttyHost.App != 0) G.AppSetFocus(GhosttyHost.App, active);
    }

    void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPresenterChange || args.DidSizeChange)
        {
            bool minimized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };
            if (ActiveTab is not null) foreach (var t in ActiveTab.Terminals) t.SetOcclusion(!minimized);
            UpdateDragRegions();
        }
    }

    bool _closeConfirmed;

    void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // User-initiated close (X button, Alt+F4, taskbar).
        if (_closeConfirmed) return;
        args.Cancel = true;
        RequestClose();
    }

    /// <summary>
    /// Close the window, asking first if a process is still running.
    /// Window.Close() itself never raises AppWindow.Closing, so every
    /// programmatic close must come through here.
    /// </summary>
    public async void RequestClose()
    {
        if (_closeConfirmed) return;
        if (_tabs.Any(t => t.Terminals.Any(x => x.NeedsConfirmQuit)) &&
            !await Dialogs.ConfirmAsync(Content.XamlRoot, "Close Window?",
                "All terminal sessions in this window will be terminated.", "Close Window"))
            return;
        CloseWithoutConfirm();
    }

    void OnClosed(object sender, WindowEventArgs args)
    {
        GhosttyHost.ConfigChanged -= ApplyTheme;
        GhosttyHost.ConfigChanged -= ApplyDecorationConfig;
        _uiSettings.ColorValuesChanged -= OnColorValuesChanged;
        foreach (var t in _tabs) foreach (var x in t.Terminals.ToList()) x.Destroy();
        _tabs.Clear();
        WindowManager.Closed(this);
    }

    public void ShowOverlay(FrameworkElement overlay)
    {
        Grid.SetRow(overlay, 1);
        Canvas.SetZIndex(overlay, 100);
        _root.Children.Add(overlay);
    }

    public void HideOverlay(UIElement overlay) => _root.Children.Remove(overlay);

    public void Minimize()
    {
        if (AppWindow.Presenter is OverlappedPresenter op) op.Minimize();
    }

    public void CloseWithoutConfirm()
    {
        _closeConfirmed = true;
        Close();
    }

    // ---- Surface actions ---------------------------------------------------------

    public async void SurfaceClosed(TerminalControl terminal, bool processAlive)
    {
        // close_surface (a split, or the tab's only pane): libghostty says
        // whether a process is still running (honouring
        // confirm-close-surface), so ask first as the Mac does.
        if (processAlive &&
            !await Dialogs.ConfirmAsync(Content.XamlRoot, "Close Terminal?",
                "The terminal still has a running process. If you close the terminal the process will be killed.",
                "Close"))
            return;
        var tab = TabOf(terminal);
        if (tab is null) return;
        if (!SplitTree.Remove(tab, terminal)) RemoveTab(tab);
        else UpdateTitle();
    }

    /// <summary>close_tab:other and close_tab:right, with one confirmation
    /// (the Mac's wording) when any of those tabs has a running process.</summary>
    async void CloseTabs(List<TerminalTab> tabs, string title, string message)
    {
        if (tabs.Count == 0) return;
        if (tabs.Any(t => t.Terminals.Any(x => x.NeedsConfirmQuit)) &&
            !await Dialogs.ConfirmAsync(Content.XamlRoot, title, message, "Close"))
            return;
        foreach (var t in tabs) RemoveTab(t);
    }

    public bool HandleSurfaceAction(TerminalControl terminal, GhosttyActionValue a)
    {
        switch (a.Tag)
        {
            case ActionTag.NewTab:
                NewTab(terminal.Surface);
                return true;
            case ActionTag.NewWindow:
                WindowManager.NewWindow(terminal.Surface);
                return true;
            case ActionTag.CloseTab:
                {
                    var tab = TabOf(terminal);
                    if (tab is null) return false;
                    switch ((CloseTabMode)a.I0)
                    {
                        case CloseTabMode.Other:
                            CloseTabs(_tabs.Where(x => x != tab).ToList(), "Close Other Tabs?",
                                "At least one other tab still has a running process. If you close the tab the process will be killed.");
                            break;
                        case CloseTabMode.Right:
                            CloseTabs(_tabs.Skip(_tabs.IndexOf(tab) + 1).ToList(), "Close Tabs on the Right?",
                                "At least one tab to the right still has a running process. If you close the tab the process will be killed.");
                            break;
                        default:
                            _ = CloseTabAsync(tab);
                            break;
                    }
                    return true;
                }
            case ActionTag.CloseWindow:
                RequestClose();
                return true;
            case ActionTag.GotoTab:
                GotoTab(a.I0);
                return true;
            case ActionTag.MoveTab:
                MoveTab(a.P0);
                return true;
            case ActionTag.MoveTabToNewWindow:
                MoveActiveTabToNewWindow();
                return true;
            case ActionTag.NewSplit:
                {
                    var tab = TabOf(terminal);
                    if (tab is null) return false;
                    SplitTree.Split(this, tab, terminal, (SplitDirection)a.I0);
                    return true;
                }
            case ActionTag.GotoSplit:
                {
                    var tab = TabOf(terminal);
                    return tab is not null && SplitTree.Goto(tab, terminal, (GotoSplit)a.I0);
                }
            case ActionTag.ResizeSplit:
                {
                    var tab = TabOf(terminal);
                    return tab is not null && SplitTree.Resize(tab, terminal, (ResizeSplitDirection)a.U1, (ushort)a.U0);
                }
            case ActionTag.EqualizeSplits:
                {
                    var tab = TabOf(terminal);
                    if (tab is not null) SplitTree.Equalize(tab);
                    return tab is not null;
                }
            case ActionTag.ToggleSplitZoom:
                {
                    var tab = TabOf(terminal);
                    return tab is not null && SplitTree.ToggleZoom(tab, terminal);
                }
            case ActionTag.ToggleFullscreen:
                ToggleFullscreen();
                return true;
            case ActionTag.ToggleMaximize:
                if (AppWindow.Presenter is OverlappedPresenter op)
                {
                    if (op.State == OverlappedPresenterState.Maximized) op.Restore(); else op.Maximize();
                }
                return true;
            case ActionTag.InitialSize:
                _initialSize = (a.U0, a.U1);
                ResizeForContent(a.U0, a.U1);
                return true;
            case ActionTag.ResetWindowSize:
                ResetWindowSize();
                return true;
            case ActionTag.SetWindowTitle:
                SetWindowTitle(Utf8.FromPtr(a.P0));
                return true;
            case ActionTag.SizeLimit:
                SetSizeLimit(a.U0, a.U1, a.U2, a.U3);
                return true;
            case ActionTag.FloatWindow:
                return SetFloat(a.I0);
            case ActionTag.ToggleWindowDecorations:
                ToggleDecorations();
                return true;
            case ActionTag.SetWindowTheme:
                SetWindowTheme(a.I0);
                return true;
            case ActionTag.ResizeWindow:
                ResizeForContent(a.U0, a.U1);
                return true;
            case ActionTag.SetTabTitle:
                {
                    var tab = TabOf(terminal);
                    if (tab is null) return false;
                    var title = Utf8.FromPtr(a.P0);
                    tab.TitleOverride = string.IsNullOrEmpty(title) ? null : title;
                    UpdateTitle();
                    return true;
                }
            case ActionTag.PresentTerminal:
                Present(terminal);
                return true;
            case ActionTag.RingBell:
                Bell.Ring(this, terminal);
                return true;
            case ActionTag.ShowChildExited:
                // Let libghostty print its "process exited" message.
                return false;
            case ActionTag.CellSize:
                return true;
            default:
                return WindowManager.HandleCommonAction(this, terminal, a);
        }
    }

    void ResizeForContent(uint width, uint height)
    {
        if (width == 0 || height == 0) return;
        if (AppWindow.Presenter is OverlappedPresenter { State: not OverlappedPresenterState.Restored }) return;
        var scale = DpiScale();
        // Content area plus our title bar and the window frame.
        int chromeH = (int)Math.Round(TitleBarHeight * scale);
        var outer = AppWindow.Size;
        var client = AppWindow.ClientSize;
        int frameW = outer.Width - client.Width, frameH = outer.Height - client.Height;
        AppWindow.Resize(new SizeInt32((int)width + frameW, (int)height + chromeH + frameH));
    }

    void ToggleFullscreen()
    {
        if (AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen)
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            _titleBar.Visibility = Visibility.Visible;
        }
        else
        {
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            _titleBar.Visibility = Visibility.Collapsed;
        }
    }
}
