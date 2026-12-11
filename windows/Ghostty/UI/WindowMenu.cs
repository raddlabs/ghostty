using System.Runtime.InteropServices;
using System.Text;
using Ghostty.Core;
using Ghostty.Input;
using Ghostty.Native;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ghostty.UI;

/// <summary>
/// The title-bar menu button: the macOS menu bar (Ghostty, File, Edit,
/// View, Window, Help) as a flyout, with the same items and order. Each
/// item runs a Ghostty binding action and shows the configured shortcut.
/// </summary>
internal static partial class WindowMenu
{
    record Item(string Title, string? Action = null, Action<TerminalWindow>? Run = null);

    static readonly Item Sep = new("-");

    static readonly (string Menu, Item[] Items)[] Menus =
    [
        ("Ghostty",
        [
            new("About Ghostty", Run: w => AboutDialog.Show(w)),
            new("Check for Updates...", "check_for_updates"),
            Sep,
            new("Settings...", "open_config"),
            Sep,
            new("Reload Configuration", "reload_config"),
            Sep,
            new("Quit Ghostty", "quit"),
        ]),
        ("File",
        [
            new("New Window", "new_window"),
            new("New Tab", "new_tab"),
            Sep,
            new("Split Right", "new_split:right"),
            new("Split Left", "new_split:left"),
            new("Split Down", "new_split:down"),
            new("Split Up", "new_split:up"),
            Sep,
            new("Close", "close_surface"),
            new("Close Tab", "close_tab"),
            new("Close Window", "close_window"),
            new("Close All Windows", "close_all_windows"),
        ]),
        ("Edit",
        [
            new("Undo", "undo"),
            new("Redo", "redo"),
            Sep,
            new("Copy", "copy_to_clipboard"),
            new("Paste", "paste_from_clipboard"),
            new("Paste Selection", "paste_from_selection"),
            new("Select All", "select_all"),
            Sep,
            new("Find...", "start_search"),
            new("Find Next", "navigate_search:next"),
            new("Find Previous", "navigate_search:previous"),
            new("Hide Find Bar", "end_search"),
            Sep,
            new("Use Selection for Find", "search_selection"),
            new("Jump to Selection", "scroll_to_selection"),
        ]),
        ("View",
        [
            new("Reset Font Size", "reset_font_size"),
            new("Increase Font Size", "increase_font_size:1"),
            new("Decrease Font Size", "decrease_font_size:1"),
            Sep,
            new("Command Palette", "toggle_command_palette"),
            new("Change Tab Title...", "prompt_tab_title"),
            new("Change Terminal Title...", "prompt_surface_title"),
            new("Terminal Read-only", "toggle_readonly"),
            Sep,
            new("Quick Terminal", "toggle_quick_terminal"),
            Sep,
            new("Terminal Inspector", "inspector:toggle"),
        ]),
        ("Window",
        [
            new("Minimize", Run: w => w.Minimize()),
            new("Zoom", "toggle_maximize"),
            Sep,
            new("Toggle Full Screen", "toggle_fullscreen"),
            new("Show/Hide All Terminals", "toggle_visibility"),
            Sep,
            new("Zoom Split", "toggle_split_zoom"),
            new("Select Previous Split", "goto_split:previous"),
            new("Select Next Split", "goto_split:next"),
            new("Select Split Above", "goto_split:up"),
            new("Select Split Below", "goto_split:down"),
            new("Select Split Left", "goto_split:left"),
            new("Select Split Right", "goto_split:right"),
            new("Equalize Splits", "equalize_splits"),
            Sep,
            new("Move Divider Up", "resize_split:up,10"),
            new("Move Divider Down", "resize_split:down,10"),
            new("Move Divider Left", "resize_split:left,10"),
            new("Move Divider Right", "resize_split:right,10"),
            Sep,
            new("Return To Default Size", "reset_window_size"),
            Sep,
            new("Float on Top", "toggle_window_float_on_top"),
        ]),
        ("Help",
        [
            new("Ghostty Help", Run: _ => OpenHelp()),
        ]),
    ];

    public static Button CreateButton(TerminalWindow window)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 14 },
            Width = 40,
            Height = 30,
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(button, "Menu");
        var flyout = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedLeft };
        flyout.Opening += (_, _) => Populate(flyout, window);
        button.Flyout = flyout;
        return button;
    }

    static void Populate(MenuFlyout flyout, TerminalWindow window)
    {
        flyout.Items.Clear();
        foreach (var (menu, items) in Menus)
        {
            var sub = new MenuFlyoutSubItem { Text = menu };
            foreach (var item in items)
            {
                if (item == Sep)
                {
                    sub.Items.Add(new MenuFlyoutSeparator());
                    continue;
                }
                var mi = new MenuFlyoutItem { Text = item.Title };
                if (item.Action is { } unavailable && !Available(unavailable))
                {
                    // Shown, so the menu matches the Mac's, but disabled.
                    mi.IsEnabled = false;
                    ToolTipService.SetToolTip(mi, "Not available on Windows yet");
                }
                else if (item.Action is { } action)
                {
                    var shortcut = ShortcutText(action);
                    if (shortcut is not null) mi.KeyboardAcceleratorTextOverride = shortcut;
                    mi.Click += (_, _) => Run(window, action);
                }
                else if (item.Run is { } run)
                {
                    mi.Click += (_, _) => run(window);
                }
                sub.Items.Add(mi);
            }
            flyout.Items.Add(sub);
        }
    }

    /// <summary>Actions whose app side the Windows port doesn't have yet
    /// (or dropped), keyed by action name without its parameter. Their menu
    /// items are disabled and the command palette leaves them out. Keep in
    /// step with windows/ACTIONS.md.</summary>
    static readonly HashSet<string> Unavailable =
    [
        "check_for_updates",        // #71
        "toggle_quick_terminal",    // #47
        "inspector",                // #59
        "toggle_secure_input",      // dropped (#1)
        "start_search",             // #48 search overlay
        "end_search",
        "navigate_search",
        "search_selection",
        "undo",                     // #60
        "redo",
        "prompt_tab_title",         // #61
        "prompt_surface_title",
        "toggle_visibility",        // #65
    ];

    public static bool Available(string action)
    {
        int colon = action.IndexOf(':');
        return !Unavailable.Contains(colon < 0 ? action : action[..colon]);
    }

    /// <summary>The menu as data (for tests): each item's menu, title,
    /// shortcut text and whether it's enabled.</summary>
    public static object Describe() =>
        Menus.SelectMany(m => m.Items.Where(i => i != Sep).Select(i => new
        {
            menu = m.Menu,
            title = i.Title,
            shortcut = i.Action is { } a ? ShortcutText(a) : null,
            enabled = i.Action is not { } b || Available(b),
        })).ToArray();

    /// <summary>Run a binding action on the window's focused terminal.</summary>
    public static void Run(TerminalWindow window, string action)
    {
        var terminal = window.FocusedTerminal;
        if (terminal is null) return;
        if (!terminal.PerformBindingAction(action))
            GhosttyHost.Log($"binding action failed: {action}");
        // The action may have moved focus (a new split or tab); restore
        // keyboard focus to what the window now considers focused.
        (window.FocusedTerminal ?? terminal).FocusTerminal();
    }

    static void OpenHelp() =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://ghostty.org/docs") { UseShellExecute = true });

    // ---- Shortcut text --------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    struct Trigger
    {
        public int Tag;   // 0 physical, 1 unicode, 2 catch-all
        public uint Key;  // ghostty_input_key_e or codepoint
        public Mods Mods;
    }

    [LibraryImport(G.Lib, EntryPoint = "ghostty_config_trigger")]
    private static unsafe partial Trigger ConfigTrigger(nint config, byte* action, nuint len);

    public static unsafe string? ShortcutText(string action)
    {
        if (GhosttyHost.Config == 0) return null;
        var bytes = Encoding.UTF8.GetBytes(action);
        Trigger t;
        fixed (byte* p = bytes) t = ConfigTrigger(GhosttyHost.Config, p, (nuint)bytes.Length);

        string? key = t.Tag switch
        {
            0 when t.Key > 0 && t.Key < KeyNames.Physical.Length => PrettyKey(KeyNames.Physical[t.Key]),
            1 when t.Key > 0 => char.ConvertFromUtf32((int)t.Key).ToUpperInvariant(),
            _ => null,
        };
        if (key is null) return null;

        var sb = new StringBuilder();
        if ((t.Mods & Mods.Ctrl) != 0) sb.Append("Ctrl+");
        if ((t.Mods & Mods.Alt) != 0) sb.Append("Alt+");
        if ((t.Mods & Mods.Shift) != 0) sb.Append("Shift+");
        if ((t.Mods & Mods.Super) != 0) sb.Append("Win+");
        sb.Append(key);
        return sb.ToString();
    }

    static string PrettyKey(string name)
    {
        if (name.StartsWith("DIGIT_")) return name[6..];
        if (name.Length == 1) return name;
        return name switch
        {
            "ARROW_UP" => "Up",
            "ARROW_DOWN" => "Down",
            "ARROW_LEFT" => "Left",
            "ARROW_RIGHT" => "Right",
            "PAGE_UP" => "PgUp",
            "PAGE_DOWN" => "PgDn",
            "BRACKET_LEFT" => "[",
            "BRACKET_RIGHT" => "]",
            "COMMA" => ",",
            "PERIOD" => ".",
            "SLASH" => "/",
            "BACKSLASH" => "\\",
            "SEMICOLON" => ";",
            "QUOTE" => "'",
            "BACKQUOTE" => "`",
            "MINUS" => "-",
            "EQUAL" => "=",
            "ENTER" => "Enter",
            "TAB" => "Tab",
            "SPACE" => "Space",
            "ESCAPE" => "Esc",
            "BACKSPACE" => "Backspace",
            "DELETE" => "Del",
            "INSERT" => "Ins",
            "HOME" => "Home",
            "END" => "End",
            _ => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant().Replace('_', ' ')),
        };
    }
}
