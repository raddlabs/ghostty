using System.Runtime.InteropServices;
using System.Text;
using Ghostty.Native;
using Windows.System;

namespace Ghostty.Input;

/// <summary>
/// Translates XAML key events into libghostty key events.
///
/// libghostty identifies physical keys by the Windows scan code (with
/// 0xE000 for extended keys) and wants the text the key produced. XAML
/// delivers text separately (CharacterReceived, from WM_CHAR). By the time
/// KeyDown is raised, TranslateMessage has already posted that WM_CHAR, so
/// we pull it out of the queue here and send one complete key event. This
/// handles layouts, AltGr and dead keys the same way Windows does.
/// </summary>
internal static partial class KeyInput
{
    const uint WM_CHAR = 0x0102;
    const uint WM_DEADCHAR = 0x0103;
    const uint WM_SYSCHAR = 0x0106;
    const uint WM_SYSDEADCHAR = 0x0107;
    const uint PM_REMOVE = 0x0001;
    const uint PM_NOREMOVE = 0x0000;

    [StructLayout(LayoutKind.Sequential)]
    struct MSG
    {
        public nint hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public int ptX, ptY;
        public uint lPrivate;
    }

    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int vk);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PeekMessageW(out MSG msg, nint hwnd, uint min, uint max, uint remove);

    [LibraryImport("user32.dll")]
    private static unsafe partial int ToUnicodeEx(uint vk, uint scan, byte* state, char* buf, int cch, uint flags, nint hkl);

    [LibraryImport("user32.dll")]
    private static partial nint GetKeyboardLayout(uint thread);

    [LibraryImport("user32.dll", EntryPoint = "LoadKeyboardLayoutW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint LoadKeyboardLayout(string klid, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnloadKeyboardLayout(nint hkl);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetKeyboardLayoutList(int n, nint* list);

    /// <summary>
    /// Test pipe only: translate keys with this layout instead of the
    /// thread's active one (0 = active layout).
    /// </summary>
    static nint _layoutOverride;
    static bool _unloadOverride;

    /// <summary>The layout keys are translated with.</summary>
    static nint Layout => _layoutOverride != 0 ? _layoutOverride : GetKeyboardLayout(0);

    /// <summary>
    /// Test pipe only: translate with the layout named by <paramref name="klid"/>
    /// (e.g. 00000407 German, 0000040C French) without activating it, or go
    /// back to the active layout when it is null. A layout that was not
    /// already installed is unloaded again on reset, so the user's input
    /// settings are left as they were.
    /// </summary>
    public static unsafe string SetLayoutOverride(string? klid)
    {
        if (_layoutOverride != 0 && _unloadOverride) UnloadKeyboardLayout(_layoutOverride);
        _layoutOverride = 0;
        _unloadOverride = false;
        if (klid is null) return "active";

        int count = GetKeyboardLayoutList(0, null);
        var before = new nint[count];
        fixed (nint* p = before) GetKeyboardLayoutList(count, p);

        // KLF_NOTELLSHELL (0x80): don't activate or announce it.
        var hkl = LoadKeyboardLayout(klid, 0x80);
        if (hkl == 0) throw new ArgumentException($"cannot load layout {klid}");
        _layoutOverride = hkl;
        _unloadOverride = Array.IndexOf(before, hkl) < 0;
        return $"0x{hkl:x}{(_unloadOverride ? " (loaded for test)" : "")}";
    }

    [LibraryImport("user32.dll")]
    private static partial uint MapVirtualKeyExW(uint code, uint mapType, nint hkl);

    static bool Down(int vk) => (GetKeyState(vk) & 0x8000) != 0;
    static bool Toggled(int vk) => (GetKeyState(vk) & 1) != 0;

    /// <summary>Current modifier state from the keyboard.</summary>
    public static Mods CurrentMods()
    {
        Mods m = Mods.None;
        bool lshift = Down(0xA0), rshift = Down(0xA1);
        bool lctrl = Down(0xA2), rctrl = Down(0xA3);
        bool lalt = Down(0xA4), ralt = Down(0xA5);
        bool lwin = Down(0x5B), rwin = Down(0x5C);
        if (lshift || rshift) m |= Mods.Shift;
        if (rshift && !lshift) m |= Mods.ShiftRight;
        if (lctrl || rctrl) m |= Mods.Ctrl;
        if (rctrl && !lctrl) m |= Mods.CtrlRight;
        if (lalt || ralt) m |= Mods.Alt;
        if (ralt && !lalt) m |= Mods.AltRight;
        if (lwin || rwin) m |= Mods.Super;
        if (rwin && !lwin) m |= Mods.SuperRight;
        if (Toggled(0x14)) m |= Mods.Caps;
        if (Toggled(0x90)) m |= Mods.Num;
        return m;
    }

    /// <summary>True when the layout has AltGr and right Alt is held.</summary>
    static bool AltGrActive(Mods mods) =>
        (mods & Mods.AltRight) != 0 && (mods & Mods.Ctrl) != 0;

    public static uint Keycode(uint scanCode, bool extended) =>
        scanCode == 0 ? 0 : (extended ? 0xE000u : 0u) | scanCode;

    /// <summary>
    /// Remove the character messages TranslateMessage generated for the key
    /// being handled. Returns the text (may be null) and whether the key was
    /// a dead key.
    /// </summary>
    public static (string? Text, bool Dead) TakeCharacters()
    {
        var sb = new StringBuilder();
        bool dead = false;
        while (PeekMessageW(out var msg, 0, WM_CHAR, WM_SYSDEADCHAR, PM_NOREMOVE))
        {
            if (msg.message is not (WM_CHAR or WM_SYSCHAR or WM_DEADCHAR or WM_SYSDEADCHAR))
                break;
            PeekMessageW(out msg, 0, msg.message, msg.message, PM_REMOVE);
            if (msg.message is WM_DEADCHAR or WM_SYSDEADCHAR)
            {
                dead = true;
                continue;
            }
            sb.Append((char)msg.wParam);
            // A surrogate pair arrives as two WM_CHARs; anything else is one.
            if (!char.IsHighSurrogate((char)msg.wParam)) break;
        }
        return (sb.Length == 0 ? null : sb.ToString(), dead);
    }

    /// <summary>
    /// The scan code and extended flag the layout gives <paramref name="vk"/>,
    /// as a real keyboard would deliver them (arrows, Home/End, Ins/Del,
    /// PgUp/PgDn, right Ctrl/Alt are extended). Test pipe only.
    /// </summary>
    public static (uint Scan, bool Extended) ScanFor(VirtualKey vk)
    {
        // MAPVK_VK_TO_VSC_EX (4): extended keys come back as 0xE0xx.
        uint sc = MapVirtualKeyExW((uint)vk, 4, Layout);
        bool ext = (sc & 0xFF00) is 0xE000 or 0xE100 || vk is
            VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down or
            VirtualKey.Home or VirtualKey.End or VirtualKey.PageUp or VirtualKey.PageDown or
            VirtualKey.Insert or VirtualKey.Delete or VirtualKey.Divide or
            VirtualKey.RightControl or VirtualKey.RightMenu;
        return (sc & 0xFF, ext);
    }

    /// <summary>
    /// The printable character the layout gives the key with
    /// <paramref name="mods"/> minus ctrl, or null. Does not disturb a
    /// pending dead key.
    /// </summary>
    static unsafe string? PrintableWithoutCtrl(VirtualKey vk, uint scanCode, Mods mods)
    {
        byte* state = stackalloc byte[256];
        for (int i = 0; i < 256; i++) state[i] = 0;
        if ((mods & Mods.Shift) != 0) state[0x10] = state[0xA0] = 0x80;
        if ((mods & Mods.Caps) != 0) state[0x14] = 0x01;
        char* buf = stackalloc char[4];
        // Flag 0x4: don't change the keyboard (dead key) state.
        int n = ToUnicodeEx((uint)vk, scanCode, state, buf, 4, 0x4, Layout);
        if (n != 1 || buf[0] < 0x20 || buf[0] == 0x7f) return null;
        return buf[0].ToString();
    }

    /// <summary>The codepoint the key produces with no modifiers.</summary>
    public static unsafe uint UnshiftedCodepoint(VirtualKey vk, uint scanCode)
    {
        byte* state = stackalloc byte[256];
        char* buf = stackalloc char[4];
        var hkl = Layout;
        // Flag 0x4: don't change the keyboard (dead key) state.
        int n = ToUnicodeEx((uint)vk, scanCode, state, buf, 4, 0x4, hkl);
        if (n <= 0) return 0;
        if (n >= 2 && char.IsHighSurrogate(buf[0]))
            return (uint)char.ConvertToUtf32(buf[0], buf[1]);
        return buf[0];
    }

    /// <summary>
    /// The text the layout produces for <paramref name="vk"/> with
    /// <paramref name="mods"/> held, as TranslateMessage would deliver it,
    /// and whether it is a dead key. Dead-key state carries over to the
    /// next call, so a dead key followed by a letter composes. Used to
    /// inject keys without real keyboard input (test pipe).
    /// </summary>
    public static unsafe (string? Text, bool Dead) TextFor(VirtualKey vk, Mods mods)
    {
        byte* state = stackalloc byte[256];
        for (int i = 0; i < 256; i++) state[i] = 0;
        if ((mods & Mods.Shift) != 0) state[0x10] = state[0xA0] = 0x80;
        if ((mods & Mods.Ctrl) != 0) state[0x11] = state[0xA2] = 0x80;
        if ((mods & Mods.Alt) != 0)
        {
            state[0x12] = 0x80;
            state[(mods & Mods.AltRight) != 0 ? 0xA5 : 0xA4] = 0x80;
        }
        if ((mods & Mods.Caps) != 0) state[0x14] = 0x01;
        char* buf = stackalloc char[8];
        var hkl = Layout;
        uint scan = MapVirtualKeyExW((uint)vk, 0, hkl);
        int n = ToUnicodeEx((uint)vk, scan, state, buf, 8, 0, hkl);
        if (n < 0) return (null, true);
        return (n == 0 ? null : new string(buf, 0, n), false);
    }

    /// <summary>
    /// Build a key event. Control characters are dropped from the text, as
    /// the macOS app does: libghostty encodes ctrl sequences itself.
    /// </summary>
    public static InputKey Build(
        InputAction action, VirtualKey vk, uint scanCode, bool extended, Mods mods, ref string? text)
    {
        if (scanCode == 0) scanCode = MapVirtualKeyExW((uint)vk, 0 /* VK_TO_VSC */, Layout);

        // win32-input-mode wants what Windows itself produced (0x01 for
        // Ctrl+A, 0x0D for Enter), before the changes below. A surrogate
        // pair is left to libghostty, which sends one record per unit.
        ushort windowsChar = text is { Length: 1 } ? text[0] : (ushort)0;

        if (text is not null && text.Length > 0 && text[0] < 0x20) text = null;
        if (text == "\x7f") text = null;

        // Ctrl+letter: Windows delivers the C0 byte (dropped above), so
        // send the character the layout gives without ctrl instead, as the
        // macOS app does. libghostty then applies ctrl itself. Without this
        // it falls back to the physical key, and Ctrl+Z on AZERTY (the key
        // where US has W) would send ^W.
        if (text is null && (mods & Mods.Ctrl) != 0 && !AltGrActive(mods))
            text = PrintableWithoutCtrl(vk, scanCode, mods);
        bool hasText = text is not null;

        // Windows reports AltGr as left Ctrl + right Alt. When AltGr made the
        // text (@ and { on German, @ and # on AZERTY) the key is not a
        // ctrl/alt chord at all, so drop both: marking them consumed is not
        // enough, because the legacy encoder turns any text with ctrl held
        // into a C0 byte (@ -> NUL, { -> ESC), and AltGr must not trigger
        // ctrl+alt bindings. Other platforms report AltGr as its own level-3
        // modifier, so libghostty never sees ctrl there either.
        if (hasText && AltGrActive(mods))
            mods &= ~(Mods.Ctrl | Mods.CtrlRight | Mods.Alt | Mods.AltRight);

        // Shift used to produce the text is "consumed" so libghostty doesn't
        // also treat it as part of a chord.
        Mods consumed = hasText ? mods & (Mods.Shift | Mods.ShiftRight) : Mods.None;

        return new InputKey
        {
            Action = action,
            Mods = mods,
            ConsumedMods = consumed,
            Keycode = Keycode(scanCode, extended),
            Text = 0, // set by the caller while the UTF-8 buffer is pinned
            UnshiftedCodepoint = UnshiftedCodepoint(vk, scanCode),
            Composing = 0,
            // Console key events name modifiers without their side.
            WindowsVk = (ushort)(vk switch
            {
                VirtualKey.LeftShift or VirtualKey.RightShift => VirtualKey.Shift,
                VirtualKey.LeftControl or VirtualKey.RightControl => VirtualKey.Control,
                VirtualKey.LeftMenu or VirtualKey.RightMenu => VirtualKey.Menu,
                _ => vk,
            }),
            WindowsChar = windowsChar,
        };
    }

    /// <summary>Is this a modifier key on its own?</summary>
    public static bool IsModifier(VirtualKey vk) => vk is
        VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift or
        VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl or
        VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu or
        VirtualKey.LeftWindows or VirtualKey.RightWindows or VirtualKey.CapitalLock or
        VirtualKey.NumberKeyLock or VirtualKey.Scroll;
}
