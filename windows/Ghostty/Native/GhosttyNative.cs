// P/Invoke bindings for libghostty's embedded C API (include/ghostty.h).
//
// Rules for keeping these correct:
// - C `bool` is one byte, so structs and callbacks use `byte`.
// - Struct layouts are asserted against the C compiler's layout at startup
//   (see LayoutCheck), so a header change that isn't mirrored here fails
//   fast instead of corrupting memory.
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ghostty.Native;

internal enum PlatformTag : int { Invalid = 0, MacOS = 1, IOS = 2, Windows = 3 }

internal enum ClipboardKind : int { Standard = 0, Selection = 1, Primary = 2 }

internal enum ClipboardRequest : int
{
    Paste = 0, Osc52Read = 1, Osc52Write = 2, KittyRead = 3, KittyWrite = 4, List = 5,
}

internal enum ClipboardReadResult : int { Started = 0, Unavailable = 1, Unsupported = 2 }

internal enum MouseState : int { Release = 0, Press = 1 }

internal enum MouseButton : int { Unknown = 0, Left = 1, Right = 2, Middle = 3, Four = 4, Five = 5 }

internal enum ColorScheme : int { Light = 0, Dark = 1 }

[Flags]
internal enum Mods : int
{
    None = 0,
    Shift = 1 << 0,
    Ctrl = 1 << 1,
    Alt = 1 << 2,
    Super = 1 << 3,
    Caps = 1 << 4,
    Num = 1 << 5,
    ShiftRight = 1 << 6,
    CtrlRight = 1 << 7,
    AltRight = 1 << 8,
    SuperRight = 1 << 9,
}

[Flags]
internal enum BindingFlags : int { Consumed = 1, All = 2, Global = 4, Performable = 8 }

internal enum InputAction : int { Release = 0, Press = 1, Repeat = 2 }

internal enum SurfaceContext : int { Window = 0, Tab = 1, Split = 2 }

internal enum TargetTag : int { App = 0, Surface = 1 }

internal enum SplitDirection : int { Right = 0, Down = 1, Left = 2, Up = 3 }

internal enum GotoSplit : int { Previous = 0, Next = 1, Up = 2, Left = 3, Down = 4, Right = 5 }

internal enum ResizeSplitDirection : int { Up = 0, Down = 1, Left = 2, Right = 3 }

internal enum FrameType : int { None = 0, Memory = 1, D3D11Shared = 2 }

internal enum FrameFormat : int { Rgba8 = 0, Bgra8 = 1 }

internal enum ActionTag : int
{
    Quit,
    NewWindow,
    NewTab,
    CloseTab,
    NewSplit,
    CloseAllWindows,
    ToggleMaximize,
    ToggleFullscreen,
    ToggleTabOverview,
    ToggleWindowDecorations,
    ToggleQuickTerminal,
    ToggleCommandPalette,
    ToggleVisibility,
    ToggleBackgroundOpacity,
    MoveTab,
    GotoTab,
    GotoSplit,
    GotoWindow,
    ResizeSplit,
    EqualizeSplits,
    ToggleSplitZoom,
    PresentTerminal,
    SizeLimit,
    ResetWindowSize,
    InitialSize,
    CellSize,
    Scrollbar,
    Render,
    Inspector,
    ShowGtkInspector,
    RenderInspector,
    ExportTerminalIo,
    DesktopNotification,
    SetTitle,
    SetTabTitle,
    SetWindowTitle,
    PromptTitle,
    Pwd,
    MouseShape,
    MouseVisibility,
    MouseOverLink,
    RendererHealth,
    OpenConfig,
    QuitTimer,
    FloatWindow,
    SecureInput,
    KeySequence,
    KeyTable,
    ColorChange,
    ReloadConfig,
    ConfigChange,
    CloseWindow,
    RingBell,
    SelectionChanged,
    Undo,
    Redo,
    CheckForUpdates,
    OpenUrl,
    ShowChildExited,
    ProgressReport,
    ShowOnScreenKeyboard,
    CommandFinished,
    StartSearch,
    EndSearch,
    SearchTotal,
    SearchSelected,
    Readonly,
    CopyTitleToClipboard,
    MoveTabToNewWindow,
    ResizeWindow,
    SetWindowTheme,
}

internal enum MouseShape : int
{
    Default, ContextMenu, Help, Pointer, Progress, Wait, Cell, Crosshair, Text,
    VerticalText, Alias, Copy, Move, NoDrop, NotAllowed, Grab, Grabbing, AllScroll,
    ColResize, RowResize, NResize, EResize, SResize, WResize, NeResize, NwResize,
    SeResize, SwResize, EwResize, NsResize, NeswResize, NwseResize, ZoomIn, ZoomOut,
}

internal enum GotoTabSpecial : int { Previous = -1, Next = -2, Last = -3 }

internal enum CloseTabMode : int { This = 0, Other = 1, Right = 2 }

internal enum ProgressState : int { Remove = 0, Set = 1, Error = 2, Indeterminate = 3, Pause = 4 }

internal enum WindowTheme : int { Config = 0, System = 1, Light = 2, Dark = 3 }

internal enum OpenConfigMode : int { OsOpen = 0, NewWindow = 1 }

internal enum QuitTimer : int { Start = 0, Stop = 1 }

internal enum FullscreenMode : int { Native = 0 }

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct RuntimeConfig
{
    public nint Userdata;
    public byte SupportsSelectionClipboard;
    public delegate* unmanaged<nint, void> WakeupCb;
    public delegate* unmanaged<nint, Target, GhosttyActionValue, byte> ActionCb;
    public delegate* unmanaged<nint, ClipboardKind, nint, byte**, nuint, byte, ClipboardReadResult> ReadClipboardCb;
    public delegate* unmanaged<nint, ClipboardConfirm*, nint, ClipboardRequest, void> ConfirmReadClipboardCb;
    public delegate* unmanaged<nint, ClipboardKind, ClipboardContent*, nuint, byte, void> WriteClipboardCb;
    public delegate* unmanaged<nint, byte, void> CloseSurfaceCb;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PlatformWindows
{
    public nint Hwnd;
    public ulong AdapterLuid;
    public nint D3D11Device;
}

[StructLayout(LayoutKind.Sequential)]
internal struct EnvVar
{
    public nint Key;
    public nint Value;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SurfaceConfig
{
    public PlatformTag PlatformTag;
    public PlatformWindows Platform; // union; Windows is the largest member
    public nint Userdata;
    public double ScaleFactor;
    public float FontSize;
    public nint WorkingDirectory;
    public nint Command;
    public nint EnvVars;
    public nuint EnvVarCount;
    public nint InitialInput;
    public byte WaitAfterCommand;
    public SurfaceContext Context;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Frame
{
    public FrameType Type;
    public FrameFormat Format;
    public uint Width;
    public uint Height;
    public uint Stride;
    public byte TopDown;
    public byte Premultiplied;
    public byte Srgb;
    public nint Pixels;
    public nint Internal;
}

[StructLayout(LayoutKind.Sequential)]
internal struct SurfaceSize
{
    public ushort Columns;
    public ushort Rows;
    public uint WidthPx;
    public uint HeightPx;
    public uint CellWidthPx;
    public uint CellHeightPx;
}

[StructLayout(LayoutKind.Sequential)]
internal struct InputKey
{
    public InputAction Action;
    public Mods Mods;
    public Mods ConsumedMods;
    public uint Keycode;
    public nint Text;
    public uint UnshiftedCodepoint;
    public byte Composing;
}

[StructLayout(LayoutKind.Sequential)]
internal struct Target
{
    public TargetTag Tag;
    public nint Surface;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ClipboardContent
{
    public byte* Mime;
    public byte* Data;
    public nuint Len;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ClipboardComplete
{
    public ClipboardContent* Contents;
    public nuint ContentsLen;
    public byte** Available;
    public nuint AvailableLen;
    public byte Confirmed;
    public byte Remember;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ClipboardConfirm
{
    public ClipboardContent* Contents;
    public nuint ContentsLen;
    public byte** Available;
    public nuint AvailableLen;
    public byte* Name;
    public byte CanRemember;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GhosttyText
{
    public double TlPxX;
    public double TlPxY;
    public uint OffsetStart;
    public uint OffsetLen;
    public nint Text;
    public nuint TextLen;
}

internal enum PointTag { Active, Viewport, Screen, Surface }
internal enum PointCoord { Exact, TopLeft, BottomRight }

[StructLayout(LayoutKind.Sequential)]
internal struct GhosttyPoint
{
    public PointTag Tag;
    public PointCoord Coord;
    public uint X;
    public uint Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GhosttySelection
{
    public GhosttyPoint TopLeft;
    public GhosttyPoint BottomRight;
    public byte Rectangle;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ConfigColor
{
    public byte R, G, B;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GhosttyString
{
    public nint Ptr;
    public nuint Len;
    public byte Sentinel;
}

/// <summary>ghostty_action_s: a tag and a 24-byte union.</summary>
[StructLayout(LayoutKind.Explicit, Size = 32)]
internal struct GhosttyActionValue
{
    [FieldOffset(0)] public ActionTag Tag;
    [FieldOffset(8)] public int I0;            // enums (new_split, goto_tab, ...)
    [FieldOffset(8)] public nint P0;           // first pointer (title, url, ...)
    [FieldOffset(16)] public nint P1;          // second pointer/len
    [FieldOffset(24)] public nint P2;
    [FieldOffset(8)] public uint U0;
    [FieldOffset(12)] public uint U1;
    [FieldOffset(16)] public uint U2;
    [FieldOffset(20)] public uint U3;
    [FieldOffset(8)] public ulong Q0;
    [FieldOffset(16)] public ulong Q1;
    [FieldOffset(24)] public ulong Q2;
    [FieldOffset(8)] public byte B0;
    [FieldOffset(9)] public byte B1;
    [FieldOffset(10)] public byte B2;
    [FieldOffset(11)] public byte B3;
}

internal static unsafe partial class G
{
    public const string Lib = "ghostty-internal";

    [LibraryImport(Lib, EntryPoint = "ghostty_init")]
    public static partial int Init(nuint argc, byte** argv);

    [LibraryImport(Lib, EntryPoint = "ghostty_config_new")]
    public static partial nint ConfigNew();

    [LibraryImport(Lib, EntryPoint = "ghostty_config_free")]
    public static partial void ConfigFree(nint config);

    [LibraryImport(Lib, EntryPoint = "ghostty_config_clone")]
    public static partial nint ConfigClone(nint config);

    [LibraryImport(Lib, EntryPoint = "ghostty_config_load_cli_args")]
    public static partial void ConfigLoadCliArgs(nint config);

    [LibraryImport(Lib, EntryPoint = "ghostty_config_load_default_files")]
    public static partial void ConfigLoadDefaultFiles(nint config);

    [LibraryImport(Lib, EntryPoint = "ghostty_config_load_recursive_files")]
    public static partial void ConfigLoadRecursiveFiles(nint config);

    [LibraryImport(Lib, EntryPoint = "ghostty_config_finalize")]
    public static partial void ConfigFinalize(nint config);

    [LibraryImport(Lib, EntryPoint = "ghostty_config_get")]
    public static partial byte ConfigGet(nint config, void* result, byte* key, nuint keyLen);

    [LibraryImport(Lib, EntryPoint = "ghostty_config_diagnostics_count")]
    public static partial uint ConfigDiagnosticsCount(nint config);

    [LibraryImport(Lib, EntryPoint = "ghostty_config_get_diagnostic")]
    public static partial nint ConfigGetDiagnostic(nint config, uint index);

    [LibraryImport(Lib, EntryPoint = "ghostty_config_open_path")]
    public static partial GhosttyString ConfigOpenPath();

    [LibraryImport(Lib, EntryPoint = "ghostty_string_free")]
    public static partial void StringFree(GhosttyString s);

    [LibraryImport(Lib, EntryPoint = "ghostty_last_error")]
    public static partial nuint LastError(byte* buf, nuint len);

    /// <summary>Why the last ghostty_app_new/ghostty_surface_new failed, or null.</summary>
    public static string? LastErrorMessage()
    {
        var buf = stackalloc byte[1024];
        var n = LastError(buf, 1024);
        if (n == 0) return null;
        return System.Text.Encoding.UTF8.GetString(buf, (int)Math.Min(n, 1023));
    }

    [LibraryImport(Lib, EntryPoint = "ghostty_app_new")]
    public static partial nint AppNew(RuntimeConfig* rt, nint config);

    [LibraryImport(Lib, EntryPoint = "ghostty_app_free")]
    public static partial void AppFree(nint app);

    [LibraryImport(Lib, EntryPoint = "ghostty_app_tick")]
    public static partial void AppTick(nint app);

    [LibraryImport(Lib, EntryPoint = "ghostty_app_set_focus")]
    public static partial void AppSetFocus(nint app, [MarshalAs(UnmanagedType.U1)] bool focused);

    [LibraryImport(Lib, EntryPoint = "ghostty_app_update_config")]
    public static partial void AppUpdateConfig(nint app, nint config);

    [LibraryImport(Lib, EntryPoint = "ghostty_app_needs_confirm_quit")]
    public static partial byte AppNeedsConfirmQuit(nint app);

    [LibraryImport(Lib, EntryPoint = "ghostty_app_set_color_scheme")]
    public static partial void AppSetColorScheme(nint app, ColorScheme scheme);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_config_new")]
    public static partial SurfaceConfig SurfaceConfigNew();

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_new")]
    public static partial nint SurfaceNew(nint app, SurfaceConfig* config);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_free")]
    public static partial void SurfaceFree(nint surface);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_inherited_config")]
    public static partial SurfaceConfig SurfaceInheritedConfig(nint surface, SurfaceContext context);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_update_config")]
    public static partial void SurfaceUpdateConfig(nint surface, nint config);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_needs_confirm_quit")]
    public static partial byte SurfaceNeedsConfirmQuit(nint surface);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_process_exited")]
    public static partial byte SurfaceProcessExited(nint surface);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_refresh")]
    public static partial void SurfaceRefresh(nint surface);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_draw")]
    public static partial void SurfaceDraw(nint surface);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_take_frame")]
    public static partial byte SurfaceTakeFrame(nint surface, Frame* frame);

    [LibraryImport(Lib, EntryPoint = "ghostty_frame_free")]
    public static partial void FrameFree(Frame* frame);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_set_content_scale")]
    public static partial void SurfaceSetContentScale(nint surface, double x, double y);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_set_focus")]
    public static partial void SurfaceSetFocus(nint surface, [MarshalAs(UnmanagedType.U1)] bool focused);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_set_occlusion")]
    public static partial void SurfaceSetOcclusion(nint surface, [MarshalAs(UnmanagedType.U1)] bool visible);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_set_size")]
    public static partial void SurfaceSetSize(nint surface, uint width, uint height);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_size")]
    public static partial SurfaceSize SurfaceGetSize(nint surface);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_set_color_scheme")]
    public static partial void SurfaceSetColorScheme(nint surface, ColorScheme scheme);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_key")]
    public static partial byte SurfaceKey(nint surface, InputKey key);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_key_is_binding")]
    public static partial byte SurfaceKeyIsBinding(nint surface, InputKey key, BindingFlags* flags);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_text")]
    public static partial void SurfaceText(nint surface, byte* text, nuint len);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_paste_text")]
    public static partial void SurfacePasteText(nint surface, byte* text, nuint len);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_preedit")]
    public static partial void SurfacePreedit(nint surface, byte* text, nuint len);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_mouse_captured")]
    public static partial byte SurfaceMouseCaptured(nint surface);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_mouse_button")]
    public static partial byte SurfaceMouseButton(nint surface, MouseState state, MouseButton button, Mods mods);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_mouse_pos")]
    public static partial void SurfaceMousePos(nint surface, double x, double y, Mods mods);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_mouse_scroll")]
    public static partial void SurfaceMouseScroll(nint surface, double x, double y, int scrollMods);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_ime_point")]
    public static partial void SurfaceImePoint(nint surface, double* x, double* y, double* w, double* h);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_request_close")]
    public static partial void SurfaceRequestClose(nint surface);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_split")]
    public static partial void SurfaceSplit(nint surface, SplitDirection direction);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_binding_action")]
    public static partial byte SurfaceBindingAction(nint surface, byte* action, nuint len);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_complete_clipboard_request")]
    public static partial void SurfaceCompleteClipboardRequest(nint surface, ClipboardComplete* complete, nint state);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_deny_clipboard_request")]
    public static partial void SurfaceDenyClipboardRequest(nint surface, nint state);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_has_selection")]
    public static partial byte SurfaceHasSelection(nint surface);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_read_selection")]
    public static partial byte SurfaceReadSelection(nint surface, GhosttyText* text);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_read_text")]
    public static partial byte SurfaceReadText(nint surface, GhosttySelection selection, GhosttyText* text);

    [LibraryImport(Lib, EntryPoint = "ghostty_surface_free_text")]
    public static partial void SurfaceFreeText(nint surface, GhosttyText* text);

    /// <summary>Asserts the managed struct layouts match ghostty.h (x64).</summary>
    public static void CheckLayout()
    {
        static void Check(string name, int actual, int expected)
        {
            if (actual != expected)
                throw new InvalidOperationException(
                    $"ghostty.h layout mismatch: sizeof({name}) is {actual}, expected {expected}");
        }

        Check(nameof(RuntimeConfig), sizeof(RuntimeConfig), 64);
        Check(nameof(SurfaceConfig), sizeof(SurfaceConfig), 104);
        Check(nameof(Frame), sizeof(Frame), 40);
        Check(nameof(GhosttyActionValue), sizeof(GhosttyActionValue), 32);
        Check(nameof(Target), sizeof(Target), 16);
        Check(nameof(InputKey), sizeof(InputKey), 32);
        Check(nameof(SurfaceSize), sizeof(SurfaceSize), 20);
        Check(nameof(GhosttyText), sizeof(GhosttyText), 40);
        Check(nameof(GhosttySelection), sizeof(GhosttySelection), 36);
        Check(nameof(GhosttyString), sizeof(GhosttyString), 24);
        Check(nameof(ClipboardContent), sizeof(ClipboardContent), 24);
        Check(nameof(ClipboardComplete), sizeof(ClipboardComplete), 40);
        Check(nameof(ClipboardConfirm), sizeof(ClipboardConfirm), 48);
        Check("SurfaceConfig.Userdata", (int)Marshal.OffsetOf<SurfaceConfig>(nameof(SurfaceConfig.Userdata)), 32);
        Check("SurfaceConfig.Context", (int)Marshal.OffsetOf<SurfaceConfig>(nameof(SurfaceConfig.Context)), 100);
        Check("InputKey.Text", (int)Marshal.OffsetOf<InputKey>(nameof(InputKey.Text)), 16);
        Check("Frame.Pixels", (int)Marshal.OffsetOf<Frame>(nameof(Frame.Pixels)), 24);
        Check("ClipboardComplete.Confirmed", (int)Marshal.OffsetOf<ClipboardComplete>(nameof(ClipboardComplete.Confirmed)), 32);
        Check("ClipboardConfirm.Name", (int)Marshal.OffsetOf<ClipboardConfirm>(nameof(ClipboardConfirm.Name)), 32);
    }
}

/// <summary>Helpers for UTF-8 strings crossing the C boundary.</summary>
internal static unsafe class Utf8
{
    public static string? FromPtr(nint p) => p == 0 ? null : Marshal.PtrToStringUTF8(p);

    public static string? FromPtr(nint p, nuint len) =>
        p == 0 ? null : System.Text.Encoding.UTF8.GetString((byte*)p, checked((int)len));

    /// <summary>Allocates a null-terminated UTF-8 copy; free with Free.</summary>
    public static nint Alloc(string? s) => s is null ? 0 : Marshal.StringToCoTaskMemUTF8(s);

    public static void Free(nint p)
    {
        if (p != 0) Marshal.FreeCoTaskMem(p);
    }
}
