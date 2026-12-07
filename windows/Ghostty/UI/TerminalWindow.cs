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
            var tab = _tabs.FirstOrDefault(t => t.Item == _tabView.SelectedItem);
            if (tab is not null && tab != ActiveTab) Activate(tab);
        };
        _tabView.TabItemsChanged += (_, _) => SyncTabOrder();
        _tabView.SizeChanged += (_, _) => UpdateDragRegions();
        _menuButton.SizeChanged += (_, _) => UpdateDragRegions();
        _root.Loaded += (_, _) => UpdateDragRegions();

        Activated += OnActivated;
        AppWindow.Changed += OnAppWindowChanged;
        AppWindow.Closing += OnClosing;
        Closed += OnClosed;

        GhosttyHost.ConfigChanged += ApplyTheme;
        ApplyTheme();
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
        if (_tabView.SelectedItem != tab.Item) _tabView.SelectedItem = tab.Item;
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
            var t = _tabs.FirstOrDefault(x => x.Item == obj);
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
            _ => which,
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

    void UpdateTitle()
    {
        foreach (var t in _tabs)
        {
            var title = t.TitleOverride ?? t.Focused.Title;
            t.Item.Header = title;
            ToolTipService.SetToolTip(t.Item, title);
        }
        var active = ActiveTab is null ? "Ghostty" : ActiveTab.TitleOverride ?? ActiveTab.Focused.Title;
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

    void ApplyTheme()
    {
        var bg = GhosttyHost.GetColor("background") ?? new ConfigColor { R = 0x28, G = 0x2c, B = 0x34 };
        var color = global::Windows.UI.Color.FromArgb(255, bg.R, bg.G, bg.B);
        double luminance = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) / 255;
        bool dark = luminance < 0.5;
        var fg = dark ? Colors.White : Colors.Black;
        var fgDim = dark ? global::Windows.UI.Color.FromArgb(0x99, 255, 255, 255) : global::Windows.UI.Color.FromArgb(0x99, 0, 0, 0);

        _root.RequestedTheme = dark ? ElementTheme.Dark : ElementTheme.Light;
        _root.Background = new SolidColorBrush(color);
        _titleBar.Background = new SolidColorBrush(color);
        _titleText.Foreground = new SolidColorBrush(fgDim);
        _content.Background = new SolidColorBrush(color);

        // Tab strip blends into the title bar; the selected tab is slightly
        // lighter/darker, like macOS tabs in a transparent title bar.
        var tint = dark ? global::Windows.UI.Color.FromArgb(0x26, 255, 255, 255) : global::Windows.UI.Color.FromArgb(0x1a, 0, 0, 0);
        _tabView.Resources["TabViewItemHeaderBackgroundSelected"] = new SolidColorBrush(tint);
        _tabView.Resources["TabViewBackground"] = new SolidColorBrush(Colors.Transparent);

        var tb = AppWindow.TitleBar;
        tb.BackgroundColor = color;
        tb.InactiveBackgroundColor = color;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = fg;
        tb.ButtonInactiveForegroundColor = fgDim;
        tb.ButtonHoverBackgroundColor = tint;
        tb.ButtonHoverForegroundColor = fg;
        tb.ButtonPressedBackgroundColor = tint;

        UpdateTabBarVisibility();
    }

    void ApplyInitialSize()
    {
        // A sensible default similar to the Mac's (80x24 plus chrome); the
        // INITIAL_SIZE action from libghostty refines this.
        var scale = DpiScale();
        AppWindow.Resize(new SizeInt32((int)(900 * scale), (int)(560 * scale)));
    }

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
        AddFor(_tabView);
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
    }

    // ---- Window events -------------------------------------------------------

    void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        bool active = args.WindowActivationState != WindowActivationState.Deactivated;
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

    public void SurfaceClosed(TerminalControl terminal, bool processAlive)
    {
        var tab = TabOf(terminal);
        if (tab is null) return;
        if (!SplitTree.Remove(tab, terminal)) RemoveTab(tab);
        else UpdateTitle();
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
                            foreach (var t in _tabs.Where(x => x != tab).ToList()) RemoveTab(t);
                            break;
                        case CloseTabMode.Right:
                            foreach (var t in _tabs.Skip(_tabs.IndexOf(tab) + 1).ToList()) RemoveTab(t);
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
                ResizeForContent(a.U0, a.U1);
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
                {
                    var tab = TabOf(terminal);
                    if (tab is not null) Activate(tab);
                    terminal.FocusTerminal();
                    WindowManager.BringToFront(this);
                    return true;
                }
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
