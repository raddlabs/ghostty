using System.Runtime.InteropServices;
using System.Text;
using Ghostty.Core;
using Ghostty.Input;
using Ghostty.Native;
using Ghostty.Rendering;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Frame = Ghostty.Native.Frame;

namespace Ghostty.Controls;

/// <summary>Receives the actions a terminal can't handle by itself.</summary>
internal interface ITerminalOwner
{
    nint Hwnd { get; }
    bool HandleSurfaceAction(TerminalControl terminal, GhosttyActionValue action);
    void SurfaceClosed(TerminalControl terminal, bool processAlive);
    void SurfaceTitleChanged(TerminalControl terminal);
    void SurfaceFocused(TerminalControl terminal);
}

/// <summary>
/// One libghostty surface: a SwapChainPanel showing its frames, plus
/// keyboard, mouse, focus, size and scale plumbing. The macOS equivalent is
/// SurfaceView_AppKit.swift.
/// </summary>
internal sealed partial class TerminalControl : UserControl, ITerminalSurfaceHost
{
    readonly SwapChainPanel _panel = new();
    readonly FramePresenter _presenter;
    readonly nint _inheritFrom;
    readonly SurfaceContext _context;
    GCHandle _self;
    bool _focused;
    uint _lastW, _lastH;
    double _scale = 1;

    public nint Surface { get; private set; }
    public bool IsCreating { get; private set; }
    public ITerminalOwner Owner { get; set; }
    public string Title { get; private set; } = "Ghostty";
    public string? Pwd { get; private set; }
    public string? HoverUrl { get; private set; }
    public bool ProcessExited { get; private set; }
    public (uint W, uint H) CellSize { get; private set; }
    public string? InitialCommand { get; init; }
    public string? InitialWorkingDirectory { get; init; }

    public event Action<TerminalControl>? HoverUrlChanged;

    public TerminalControl(ITerminalOwner owner, nint inheritFrom = 0, SurfaceContext context = SurfaceContext.Window)
    {
        Owner = owner;
        _inheritFrom = inheritFrom;
        _context = context;
        _presenter = new FramePresenter(_panel);

        IsTabStop = true;
        UseSystemFocusVisuals = false;
        AllowFocusOnInteraction = true;
        IsDoubleTapEnabled = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        // The swapchain panel, with the child-exited bar and the renderer
        // overlay layered over it.
        _layers.Children.Add(_panel);
        Content = _layers;
        ApplyBackground();

        Loaded += OnLoaded;
        _panel.SizeChanged += (_, _) => UpdateSize();
        _panel.CompositionScaleChanged += (_, _) => UpdateScale();
        GotFocus += (_, _) => SetFocused(true);
        LostFocus += (_, _) => SetFocused(false);

        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += OnPreviewKeyUp;
        CharacterReceived += OnCharacterReceived;

        PointerPressed += OnPointerPressed;
        PointerMoved += OnPointerMoved;
        PointerReleased += OnPointerReleased;
        PointerWheelChanged += OnPointerWheelChanged;
        PointerExited += OnPointerExited;
        PointerCaptureLost += (_, _) => { };

        GhosttyHost.ConfigChanged += ApplyBackground;
    }

    // ---- Lifecycle ----------------------------------------------------------

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Surface == 0 && GhosttyHost.App != 0) CreateSurface();
        UpdateScale();
        UpdateSize();
    }

    unsafe void CreateSurface()
    {
        _self = GCHandle.Alloc(this);
        var config = _inheritFrom != 0
            ? G.SurfaceInheritedConfig(_inheritFrom, _context)
            : G.SurfaceConfigNew();
        config.PlatformTag = PlatformTag.Windows;
        config.Platform = new PlatformWindows { Hwnd = Owner.Hwnd };
        config.Userdata = GCHandle.ToIntPtr(_self);
        config.ScaleFactor = XamlRoot?.RasterizationScale ?? 1.0;
        config.Context = _context;

        nint cmd = Utf8.Alloc(InitialCommand);
        nint wd = Utf8.Alloc(InitialWorkingDirectory);
        try
        {
            if (cmd != 0) config.Command = cmd;
            if (wd != 0) config.WorkingDirectory = wd;
            IsCreating = true;
            try { Surface = G.SurfaceNew(GhosttyHost.App, &config); }
            finally { IsCreating = false; }
        }
        finally
        {
            Utf8.Free(cmd);
            Utf8.Free(wd);
        }

        if (Surface == 0)
        {
            var reason = G.LastErrorMessage() ?? "The terminal could not start.";
            GhosttyHost.Log($"ghostty_surface_new failed: {reason}");
            ShowStartError(reason);
            return;
        }
        GhosttyHost.Register(Surface, this);
        if (_focused) G.SurfaceSetFocus(Surface, true);
    }

    /// <summary>Free the surface. Safe to call more than once.</summary>
    public void Destroy()
    {
        GhosttyHost.ConfigChanged -= ApplyBackground;
        if (Surface != 0)
        {
            var s = Surface;
            GhosttyHost.Unregister(s);
            Surface = 0;
            G.SurfaceFree(s);
        }
        _presenter.Dispose();
        if (_self.IsAllocated) _self.Free();
    }

    public void CloseRequested(bool processAlive) => Owner.SurfaceClosed(this, processAlive);

    // ---- Size, scale, focus, occlusion ----------------------------------------

    void UpdateScale()
    {
        float sx = _panel.CompositionScaleX, sy = _panel.CompositionScaleY;
        if (sx <= 0) sx = (float)(XamlRoot?.RasterizationScale ?? 1);
        if (sy <= 0) sy = sx;
        _scale = sx;
        _presenter.SetCompositionScale(sx, sy);
        if (Surface != 0) G.SurfaceSetContentScale(Surface, sx, sy);
        UpdateSize();
    }

    void UpdateSize()
    {
        if (Surface == 0) return;
        uint w = (uint)Math.Max(1, Math.Round(_panel.ActualWidth * _panel.CompositionScaleX));
        uint h = (uint)Math.Max(1, Math.Round(_panel.ActualHeight * _panel.CompositionScaleY));
        if (_panel.ActualWidth <= 0 || _panel.ActualHeight <= 0) return;
        if (w == _lastW && h == _lastH) return;
        _lastW = w;
        _lastH = h;
        G.SurfaceSetSize(Surface, w, h);
    }

    /// <summary>Commands the shell reported finished (OSC 133;D), and the
    /// last one's exit code (-1 if none was reported).</summary>
    public int CommandsFinished { get; private set; }
    public int LastExitCode { get; private set; } = -1;

    // ---- Child-exited bar and renderer overlay (#36) ---------------------------

    readonly Grid _layers = new();
    Border? _exitBar;
    FrameworkElement? _unhealthy;

    /// <summary>The child-exited bar's text, if shown (for tests).</summary>
    public string? ExitMessage { get; private set; }
    public bool ExitError { get; private set; }
    public bool RendererHealthy { get; private set; } = true;

    /// <summary>
    /// The bottom bar macOS shows when the process exits
    /// (ChildExitedMessageBar): red when the exit was abnormal (non-zero or
    /// within abnormal-command-exit-runtime). It hides while the pointer is
    /// over it so the last line stays readable. Any key closes the pane.
    /// </summary>
    void ShowChildExited(uint code, ulong runtimeMs)
    {
        uint threshold = GhosttyHost.GetUInt("abnormal-command-exit-runtime", 250);
        bool error = code != 0 || runtimeMs <= threshold;
        string text = runtimeMs <= threshold
            ? $"Process exited after {FormatRuntime(runtimeMs)}. Press any key to close the terminal."
            : "Process exited. Press any key to close the terminal.";
        ExitMessage = text;
        ExitError = error;

        if (_exitBar is not null) _layers.Children.Remove(_exitBar);
        var bg = GhosttyHost.GetColor("background") ?? new ConfigColor { R = 0x28, G = 0x2c, B = 0x34 };
        var fg = GhosttyHost.GetColor("foreground") ?? new ConfigColor { R = 0xff, G = 0xff, B = 0xff };
        var bar = new Border
        {
            VerticalAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(8, 4, 8, 4),
            Background = new SolidColorBrush(error
                ? Windows.UI.Color.FromArgb(0x80, 0xff, 0x3b, 0x30)
                : Windows.UI.Color.FromArgb(0xf0, bg.R, bg.G, bg.B)),
            Child = new TextBlock
            {
                Text = text,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, fg.R, fg.G, fg.B)),
            },
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(bar, text);
        bar.PointerEntered += (_, _) => bar.Opacity = 0;
        bar.PointerExited += (_, _) => bar.Opacity = 1;
        _exitBar = bar;
        _layers.Children.Add(bar);
    }

    static string FormatRuntime(ulong ms) => ms switch
    {
        < 1000 => $"{ms} ms",
        < 60_000 => $"{ms / 1000.0:0.#} sec",
        _ => $"{ms / 60_000.0:0.#} min",
    };

    /// <summary>RENDERER_HEALTH: cover the pane with the Mac's message while
    /// the renderer is failing; remove it when it recovers.</summary>
    public void SetRendererHealthy(bool healthy)
    {
        RendererHealthy = healthy;
        if (healthy)
        {
            if (_unhealthy is not null) _layers.Children.Remove(_unhealthy);
            _unhealthy = null;
            return;
        }
        if (_unhealthy is not null) return;
        var panel = new StackPanel
        {
            MaxWidth = 380,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        panel.Children.Add(new TextBlock { Text = "Oh, no. 😭", FontSize = 24 });
        panel.Children.Add(new TextBlock
        {
            Text = "The renderer has failed. This is usually due to exhausting available GPU memory. Please free up available resources.",
            TextWrapping = TextWrapping.Wrap,
        });
        var cover = new Grid
        {
            Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0xe6, 0x1e, 0x1e, 0x1e)),
            RequestedTheme = ElementTheme.Dark,
        };
        cover.Children.Add(panel);
        _unhealthy = cover;
        _layers.Children.Add(cover);
    }

    /// <summary>The last pointer shape libghostty asked for.</summary>
    public MouseShape MouseShape { get; private set; } = MouseShape.Text;

    /// <summary>The bell rang and the surface has not been focused or typed
    /// into since (bell-features = title shows a bell).</summary>
    public bool Bell { get; private set; }

    public void SetBell(bool on)
    {
        if (Bell == on) return;
        Bell = on;
        Owner.SurfaceTitleChanged(this);
    }

    void SetFocused(bool focused)
    {
        if (focused) SetBell(false);
        if (_focused == focused) return;
        _focused = focused;
        if (Surface != 0) G.SurfaceSetFocus(Surface, focused);
        if (focused) Owner.SurfaceFocused(this);
    }

    public void SetOcclusion(bool visible)
    {
        if (Surface != 0) G.SurfaceSetOcclusion(Surface, visible);
    }

    public void FocusTerminal() => Focus(FocusState.Programmatic);

    /// <summary>The surface failed to start: say why in the pane instead
    /// of leaving it blank (e.g. no OpenGL 4.3 driver).</summary>
    public string? StartError { get; private set; }

    void ShowStartError(string reason)
    {
        StartError = reason;
        var gl = reason.Contains("OpenGL", StringComparison.Ordinal);
        var panel = new StackPanel
        {
            MaxWidth = 640,
            Margin = new Thickness(24),
            Spacing = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        panel.Children.Add(new TextBlock
        {
            Text = gl ? "Ghostty needs OpenGL 4.3" : "The terminal could not start",
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(new TextBlock { Text = reason, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true });
        if (gl)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "Update your graphics driver from your GPU vendor. Under Remote Desktop or in a virtual machine, " +
                       "enable GPU acceleration for the session. See \"Graphics requirements\" in windows/README.md " +
                       "for other options.",
                TextWrapping = TextWrapping.Wrap,
                Opacity = 0.8,
            });
        }
        panel.Children.Add(new TextBlock
        {
            Text = $"Log: {System.IO.Path.Combine(AppLog.Directory, "ghostty.log")}",
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Opacity = 0.6,
        });
        // No surface means nothing to present: replace the swapchain panel.
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    void ApplyBackground()
    {
        var c = GhosttyHost.GetColor("background");
        if (c is { } bg)
        {
            // Shown until the first frame arrives; with background-opacity
            // it must be as translucent as the frames are.
            byte a = (byte)Math.Round(255 * GhosttyHost.BackgroundOpacity);
            var color = Windows.UI.Color.FromArgb(a, bg.R, bg.G, bg.B);
            Background = new SolidColorBrush(color);
        }
    }

    // ---- Actions ----------------------------------------------------------------

    public unsafe bool HandleAction(GhosttyActionValue a)
    {
        switch (a.Tag)
        {
            case ActionTag.Render:
                PresentLatestFrame();
                return true;

            case ActionTag.SetTitle:
                Title = Utf8.FromPtr(a.P0) ?? "";
                Owner.SurfaceTitleChanged(this);
                return true;

            case ActionTag.Pwd:
                Pwd = Utf8.FromPtr(a.P0);
                return true;

            case ActionTag.MouseShape:
                MouseShape = (MouseShape)a.I0;
                ProtectedCursor = Cursors.For(MouseShape);
                return true;

            case ActionTag.MouseVisibility:
                // GHOSTTY_MOUSE_HIDDEN = 1
                Cursors.SetHidden(a.I0 == 1);
                return true;

            case ActionTag.MouseOverLink:
                // libghostty applies link-previews before sending this.
                HoverUrl = a.P0 == 0 || a.P1 == 0 ? null : Utf8.FromPtr(a.P0, (nuint)a.P1);
                UpdateLinkBanner();
                HoverUrlChanged?.Invoke(this);
                return true;

            case ActionTag.CellSize:
                CellSize = (a.U0, a.U1);
                return Owner.HandleSurfaceAction(this, a);

            case ActionTag.ColorChange:
                ApplyBackground();
                return true;

            case ActionTag.ShowChildExited:
                {
                    ProcessExited = true;
                    // ghostty_surface_message_childexited_s: uint32
                    // exit_code, then uint64 timetime_ms (runtime).
                    uint code = a.U0;
                    ulong runtimeMs = a.Q1;
                    // As on macOS: a zero runtime means the process never
                    // ran (an exit on launch); let libghostty print its own
                    // message then.
                    if (runtimeMs == 0) return false;
                    ShowChildExited(code, runtimeMs);
                    Owner.HandleSurfaceAction(this, a);
                    return true;
                }

            case ActionTag.RendererHealth:
                SetRendererHealthy(a.I0 == 0);
                return true;

            case ActionTag.CommandFinished:
                // ghostty_action_command_finished_s: int16 exit_code (-1 if
                // none was reported), then uint64 duration in nanoseconds.
                CommandsFinished++;
                LastExitCode = (short)(a.U0 & 0xffff);
                return Owner.HandleSurfaceAction(this, a);

            default:
                return Owner.HandleSurfaceAction(this, a);
        }
    }

    unsafe void PresentLatestFrame()
    {
        if (Surface == 0) return;
        Frame latest = default;
        bool have = false;
        Frame f;
        while (G.SurfaceTakeFrame(Surface, &f) != 0)
        {
            if (have) G.FrameFree(&latest);
            latest = f;
            have = true;
        }
        if (!have) return;
        try
        {
            _presenter.Present(latest);
            Stats.Record();
            if (_dumpPath is { } path)
            {
                _dumpPath = null;
                WriteBmp(path, latest);
            }
        }
        catch (Exception ex)
        {
            GhosttyHost.Log($"present failed: {ex.Message}");
        }
        finally
        {
            G.FrameFree(&latest);
        }
    }

    string? _dumpPath;

    /// <summary>Presented-frame statistics (test pipe and diagnostics).</summary>
    public FrameStats Stats { get; } = new();

    /// <summary>Save the next rendered frame as a BMP (test pipe).</summary>
    public void DumpNextFrame(string path)
    {
        _dumpPath = path;
        if (Surface != 0) G.SurfaceRefresh(Surface);
    }

    static unsafe void WriteBmp(string path, Frame frame)
    {
        int w = (int)frame.Width, h = (int)frame.Height, row = w * 4;
        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        bw.Write((ushort)0x4D42);
        bw.Write(14 + 40 + row * h);
        bw.Write(0);
        bw.Write(14 + 40);
        bw.Write(40);
        bw.Write(w);
        bw.Write(-h); // top-down
        bw.Write((ushort)1);
        bw.Write((ushort)32);
        bw.Write(0); // BI_RGB
        bw.Write(row * h);
        bw.Write(2835);
        bw.Write(2835);
        bw.Write(0);
        bw.Write(0);
        for (int y = 0; y < h; y++)
            bw.Write(new ReadOnlySpan<byte>((byte*)frame.Pixels + (long)y * frame.Stride, row));
    }

    // ---- Keyboard -----------------------------------------------------------------

    void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e) => HandleKey(e, release: false);

    void OnPreviewKeyUp(object sender, KeyRoutedEventArgs e) => HandleKey(e, release: true);

    unsafe void HandleKey(KeyRoutedEventArgs e, bool release)
    {
        if (Surface == 0) return;
        var vk = e.OriginalKey;

        // IME is composing; text arrives through the IME, not key events.
        if (vk == (VirtualKey)229) return;

        var mods = KeyInput.CurrentMods();
        bool alt = (mods & Mods.Alt) != 0, ctrl = (mods & Mods.Ctrl) != 0;

        // Leave the Windows system shortcuts to Windows.
        if (alt && !ctrl && (vk == VirtualKey.Space || vk == VirtualKey.F4)) return;

        var status = e.KeyStatus;
        var action = release ? InputAction.Release
            : status.WasKeyDown ? InputAction.Repeat : InputAction.Press;

        string? text = null;
        if (!release)
        {
            var (t, dead) = KeyInput.TakeCharacters();
            if (dead)
            {
                // A dead key: the next key produces the composed character.
                e.Handled = true;
                return;
            }
            text = t;
        }

        SendKey(action, vk, status.ScanCode, status.IsExtendedKey, mods, text);
        e.Handled = true;
    }

    /// <summary>
    /// Send one key event to libghostty. The keyboard handlers call this with
    /// what Windows delivered; the test pipe calls it with injected values.
    /// </summary>
    public unsafe void SendKey(InputAction action, VirtualKey vk, uint scanCode, bool extended, Mods mods, string? text)
    {
        if (Surface == 0) return;
        // Any key press clears the bell indicator (as macOS keyDown).
        if (action == InputAction.Press) SetBell(false);
        // Build may replace the text (C0 bytes dropped, Ctrl+letter given
        // its printable character), so send what it returns.
        var key = KeyInput.Build(action, vk, scanCode, extended, mods, ref text);
        if (text is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(text! + "\0");
            fixed (byte* p = bytes)
            {
                key.Text = (nint)p;
                G.SurfaceKey(Surface, key);
            }
        }
        else
        {
            G.SurfaceKey(Surface, key);
        }
    }

    unsafe void OnCharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        // Characters that didn't come with a key event we handled (e.g. from
        // an input method or on-screen keyboard).
        if (Surface == 0) return;
        var ch = e.Character;
        if (ch < 0x20 || ch == 0x7f) return;
        var bytes = Encoding.UTF8.GetBytes(ch.ToString());
        fixed (byte* p = bytes) G.SurfaceText(Surface, p, (nuint)bytes.Length);
        e.Handled = true;
    }

    // ---- Mouse ------------------------------------------------------------------------

    static MouseButton ButtonFor(PointerUpdateKind kind, out bool pressed)
    {
        pressed = true;
        switch (kind)
        {
            case PointerUpdateKind.LeftButtonPressed: return MouseButton.Left;
            case PointerUpdateKind.RightButtonPressed: return MouseButton.Right;
            case PointerUpdateKind.MiddleButtonPressed: return MouseButton.Middle;
            case PointerUpdateKind.XButton1Pressed: return MouseButton.Four;
            case PointerUpdateKind.XButton2Pressed: return MouseButton.Five;
        }
        pressed = false;
        switch (kind)
        {
            case PointerUpdateKind.LeftButtonReleased: return MouseButton.Left;
            case PointerUpdateKind.RightButtonReleased: return MouseButton.Right;
            case PointerUpdateKind.MiddleButtonReleased: return MouseButton.Middle;
            case PointerUpdateKind.XButton1Released: return MouseButton.Four;
            case PointerUpdateKind.XButton2Released: return MouseButton.Five;
        }
        return MouseButton.Unknown;
    }

    bool SendButton(PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(_panel);
        var button = ButtonFor(point.Properties.PointerUpdateKind, out bool pressed);
        if (button == MouseButton.Unknown) return false;
        return SendMouseButton(point.Position, button, pressed, KeyInput.CurrentMods());
    }

    /// <summary>The pointer moved to <paramref name="p"/> (DIPs from the
    /// terminal's top-left). Used by the pointer handlers and the test pipe.</summary>
    public void SendMousePos(Windows.Foundation.Point p, Mods mods)
    {
        if (Surface == 0) return;
        bool moved = Math.Abs(p.X - _pointer.X) >= 1 || Math.Abs(p.Y - _pointer.Y) >= 1;
        _pointer = p;
        PlaceLinkBanner();
        if (moved) FocusFollowsMouse();
        G.SurfaceMousePos(Surface, p.X, p.Y, mods);
    }

    /// <summary>
    /// focus-follows-mouse: take focus when the pointer moves over this
    /// terminal in the active window, but only from another terminal, so
    /// the command palette, dialogs and title boxes keep focus (as
    /// SurfaceView_AppKit.mouseMoved). Only real movement counts: a resize
    /// under a still pointer must not move focus.
    /// </summary>
    void FocusFollowsMouse()
    {
        if (FocusState != FocusState.Unfocused || XamlRoot is null) return;
        if (!GhosttyHost.GetBool("focus-follows-mouse")) return;
        if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) is not TerminalControl) return;
        if (UI.WindowManager.All.FirstOrDefault(w => w.Hwnd == Owner.Hwnd) is not { IsActive: true }) return;
        FocusTerminal();
    }

    /// <summary>A button changed at <paramref name="p"/>. Returns whether
    /// libghostty consumed it.</summary>
    public bool SendMouseButton(Windows.Foundation.Point p, MouseButton button, bool pressed, Mods mods)
    {
        if (Surface == 0) return false;
        SendMousePos(p, mods);
        return G.SurfaceMouseButton(Surface, pressed ? MouseState.Press : MouseState.Release, button, mods) != 0;
    }

    void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (Surface == 0) return;
        Focus(FocusState.Pointer);
        var point = e.GetCurrentPoint(_panel);
        bool right = point.Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed;
        if (right)
        {
            // With right-click-action = context-menu libghostty selects the
            // word under the pointer and leaves the press unconsumed; the
            // menu is ours to show (as SurfaceView_AppKit.rightMouseDown).
            // Don't capture: the flyout takes the pointer.
            if (!SendButton(e)) ShowContextMenu(point.Position);
            e.Handled = true;
            return;
        }
        CapturePointer(e.Pointer);
        SendButton(e);
        e.Handled = true;
    }

    // ---- Context menu (port of SurfaceView_AppKit.menu(for:)) -----------------

    /// <summary>Titles of the last context menu shown, with "(disabled)"
    /// for disabled items (for tests).</summary>
    public string[]? LastContextMenu { get; private set; }

    MenuFlyout? _contextMenu;

    /// <summary>Show the terminal context menu at <paramref name="at"/> (DIPs).</summary>
    public void ShowContextMenu(Windows.Foundation.Point at)
    {
        if (Surface == 0) return;
        var menu = new MenuFlyout();
        void Item(string title, string? action)
        {
            var mi = new MenuFlyoutItem { Text = title, IsEnabled = action is not null };
            if (action is not null)
            {
                if (UI.WindowMenu.ShortcutText(action) is { } shortcut)
                    mi.KeyboardAcceleratorTextOverride = shortcut;
                mi.Click += (_, _) =>
                {
                    if (!PerformBindingAction(action)) GhosttyHost.Log($"binding action failed: {action}");
                    // Return focus to whatever the window now considers
                    // focused: a new split, not this pane.
                    var window = UI.WindowManager.All.FirstOrDefault(w => w.Hwnd == Owner.Hwnd);
                    (window?.FocusedTerminal ?? this).FocusTerminal();
                };
            }
            menu.Items.Add(mi);
        }
        void Sep() => menu.Items.Add(new MenuFlyoutSeparator());

        if (G.SurfaceHasSelection(Surface) != 0) Item("Copy", "copy_to_clipboard");
        Item("Paste", "paste_from_clipboard");
        Sep();
        Item("Split Right", "new_split:right");
        Item("Split Left", "new_split:left");
        Item("Split Down", "new_split:down");
        Item("Split Up", "new_split:up");
        Sep();
        Item("Close Split", "close_surface");
        Sep();
        Item("Reset Terminal", "reset");
        // Not yet on Windows: disabled until they land.
        Item("Toggle Terminal Inspector", null);   // #59
        Item("Terminal Read-only", null);          // #58 (indicator)
        Sep();
        Item("Change Tab Title...", null);         // #61
        Item("Change Terminal Title...", null);    // #61

        LastContextMenu = menu.Items.OfType<MenuFlyoutItem>()
            .Select(i => i.IsEnabled ? i.Text : i.Text + " (disabled)").ToArray();
        _contextMenu?.Hide();
        _contextMenu = menu;
        menu.ShowAt(_panel, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = at });
    }

    /// <summary>Close the context menu if it is open (for tests).</summary>
    public void HideContextMenu() => _contextMenu?.Hide();

    /// <summary>
    /// Invoke a context menu item by title through its automation peer, as
    /// a click would (for tests). False if there is no such enabled item.
    /// </summary>
    public bool InvokeContextMenuItem(string title)
    {
        var item = _contextMenu?.Items.OfType<MenuFlyoutItem>().FirstOrDefault(i => i.Text == title);
        if (item is null || !item.IsEnabled) return false;
        var peer = new Microsoft.UI.Xaml.Automation.Peers.MenuFlyoutItemAutomationPeer(item);
        peer.Invoke();
        _contextMenu?.Hide();
        return true;
    }

    /// <summary>Columns, rows and cell size in DIPs (for tests).</summary>
    public object? Grid()
    {
        if (Surface == 0) return null;
        var s = G.SurfaceGetSize(Surface);
        double scale = XamlRoot?.RasterizationScale ?? 1.0;
        return new { columns = s.Columns, rows = s.Rows, cellWidth = s.CellWidthPx / scale, cellHeight = s.CellHeightPx / scale };
    }

    /// <summary>The selected text, or null without a selection.</summary>
    public unsafe string? SelectionText()
    {
        if (Surface == 0 || G.SurfaceHasSelection(Surface) == 0) return null;
        GhosttyText text = default;
        if (G.SurfaceReadSelection(Surface, &text) == 0) return null;
        try
        {
            return text.Text == 0 ? "" : Utf8.FromPtr(text.Text, text.TextLen) ?? "";
        }
        finally
        {
            G.SurfaceFreeText(Surface, &text);
        }
    }

    // ---- Link hover banner (port of macOS URLHoverBanner) -----------------

    Border? _linkBanner;
    TextBlock? _linkText;
    Windows.Foundation.Point _pointer;

    /// <summary>The banner text shown, if any (for tests).</summary>
    public string? LinkBannerText => _linkBanner?.Visibility == Visibility.Visible ? _linkText?.Text : null;

    void UpdateLinkBanner()
    {
        if (HoverUrl is null)
        {
            if (_linkBanner is not null) _linkBanner.Visibility = Visibility.Collapsed;
            return;
        }
        if (_linkBanner is null)
        {
            _linkText = new TextBlock
            {
                TextWrapping = TextWrapping.NoWrap,
                FontSize = 12,
            };
            _linkBanner = new Border
            {
                Child = _linkText,
                Padding = new Thickness(6, 3, 6, 3),
                VerticalAlignment = VerticalAlignment.Bottom,
                IsHitTestVisible = false,
            };
            _panel.Children.Add(_linkBanner);
        }
        var bg = GhosttyHost.GetColor("background") ?? new ConfigColor { R = 0x28, G = 0x2c, B = 0x34 };
        var fg = GhosttyHost.GetColor("foreground") ?? new ConfigColor { R = 0xff, G = 0xff, B = 0xff };
        // A slightly lifted panel in the terminal's own colours.
        bool dark = (0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B) < 128;
        byte Lift(byte v) => (byte)Math.Clamp(v + (dark ? 24 : -16), 0, 255);
        _linkBanner.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(240, Lift(bg.R), Lift(bg.G), Lift(bg.B)));
        _linkText!.Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, fg.R, fg.G, fg.B));
        _linkText.Text = MiddleTruncate(UntrustedUrl.Display(HoverUrl), 160);
        _linkBanner.MaxWidth = Math.Max(120, ActualWidth * 0.8);
        _linkBanner.Visibility = Visibility.Visible;
        PlaceLinkBanner();
    }

    /// <summary>Bottom-left, or bottom-right while the pointer is over it.</summary>
    void PlaceLinkBanner()
    {
        if (_linkBanner is null || _linkBanner.Visibility != Visibility.Visible) return;
        _linkBanner.Measure(new Windows.Foundation.Size(_linkBanner.MaxWidth, double.PositiveInfinity));
        var size = _linkBanner.DesiredSize;
        bool overLeft = _pointer.X <= size.Width && _pointer.Y >= ActualHeight - size.Height;
        _linkBanner.HorizontalAlignment = overLeft ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        _linkBanner.CornerRadius = overLeft ? new CornerRadius(6, 0, 0, 0) : new CornerRadius(0, 6, 0, 0);
    }

    static string MiddleTruncate(string s, int max) =>
        s.Length <= max ? s : string.Concat(s.AsSpan(0, max / 2 - 1), "…", s.AsSpan(s.Length - (max / 2 - 1)));

    void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (Surface == 0) return;
        var point = e.GetCurrentPoint(_panel);
        if (point.Properties.PointerUpdateKind != PointerUpdateKind.Other)
            SendButton(e); // a second button changed during a drag
        else
            SendMousePos(point.Position, KeyInput.CurrentMods());
        e.Handled = true;
    }

    void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (Surface == 0) return;
        SendButton(e);
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }

    void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (Surface == 0) return;
        if (PointerCaptures?.Count > 0) return;
        G.SurfaceMousePos(Surface, -1, -1, KeyInput.CurrentMods());
    }

    void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (Surface == 0) return;
        var props = e.GetCurrentPoint(_panel).Properties;
        SendScroll(props.MouseWheelDelta, props.IsHorizontalMouseWheel);
        e.Handled = true;
    }

    /// <summary>
    /// Scroll by a wheel delta (120 per notch). Precision touchpads report
    /// fractions of a notch; libghostty takes precision scrolls in pixels
    /// and notched ones in notches (times mouse-scroll-multiplier).
    /// Used by the wheel handler and the test pipe.
    /// </summary>
    public void SendScroll(int wheelDelta, bool horizontal)
    {
        if (Surface == 0 || wheelDelta == 0) return;
        bool precise = wheelDelta % 120 != 0;
        double delta;
        if (precise)
        {
            // One notch is three lines, as for a notched wheel at the default
            // multiplier, so a touchpad moves at the same speed.
            double cell = Math.Max(1, G.SurfaceGetSize(Surface).CellHeightPx);
            delta = wheelDelta / 120.0 * 3 * cell;
        }
        else
        {
            delta = wheelDelta / 120.0;
        }
        int scrollMods = precise ? 1 : 0;
        if (horizontal)
            G.SurfaceMouseScroll(Surface, delta, 0, scrollMods);
        else
            G.SurfaceMouseScroll(Surface, 0, delta, scrollMods);
    }

    // ---- Helpers for the window -----------------------------------------------

    public unsafe bool PerformBindingAction(string action)
    {
        if (Surface == 0) return false;
        var bytes = Encoding.UTF8.GetBytes(action);
        fixed (byte* p = bytes) return G.SurfaceBindingAction(Surface, p, (nuint)bytes.Length) != 0;
    }

    public bool NeedsConfirmQuit => Surface != 0 && G.SurfaceNeedsConfirmQuit(Surface) != 0;

    /// <summary>Send text as if typed (used by the test pipe and drag-drop).</summary>
    public unsafe void SendText(string text)
    {
        if (Surface == 0 || text.Length == 0) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        fixed (byte* p = bytes) G.SurfaceText(Surface, p, (nuint)bytes.Length);
    }

    /// <summary>The visible screen contents as text.</summary>
    public unsafe string ReadViewport()
    {
        if (Surface == 0) return "";
        var sel = new GhosttySelection
        {
            TopLeft = new GhosttyPoint { Tag = PointTag.Viewport, Coord = PointCoord.TopLeft },
            BottomRight = new GhosttyPoint { Tag = PointTag.Viewport, Coord = PointCoord.BottomRight },
        };
        GhosttyText text = default;
        if (G.SurfaceReadText(Surface, sel, &text) == 0) return "";
        try
        {
            return text.Text == 0 ? "" : Utf8.FromPtr(text.Text, text.TextLen) ?? "";
        }
        finally
        {
            G.SurfaceFreeText(Surface, &text);
        }
    }
}
