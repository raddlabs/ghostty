using System.Runtime.InteropServices;
using Ghostty.Core;
using Ghostty.Native;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace Ghostty.UI;

/// <summary>
/// The command palette: a filterable list of the commands configured with
/// `command-palette-entry` (Ghostty ships sensible defaults) and of every
/// open terminal to jump to ("Focus: <title>"), shown at the top of the
/// window like the macOS app's palette.
/// </summary>
internal sealed partial class CommandPalette : UserControl
{
    sealed record Command(string Title, string Description, string Action, string? Shortcut,
        Controls.TerminalControl? Target = null, TerminalWindow? TargetWindow = null);

    readonly TerminalWindow _window;
    readonly TextBox _query = new()
    {
        PlaceholderText = "Execute a command…",
        BorderThickness = new Thickness(0),
        FontSize = 15,
        Padding = new Thickness(12, 10, 12, 10),
    };
    readonly ListView _list = new()
    {
        SelectionMode = ListViewSelectionMode.Single,
        MaxHeight = 360,
        IsItemClickEnabled = true,
    };
    List<Command> _all = [];

    CommandPalette(TerminalWindow window)
    {
        _window = window;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(0, 12, 0, 0);
        Width = 560;

        var panel = new StackPanel();
        panel.Children.Add(_query);
        panel.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(global::Windows.UI.Color.FromArgb(0x30, 0x80, 0x80, 0x80)) });
        panel.Children.Add(_list);

        Content = new Border
        {
            Child = panel,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(global::Windows.UI.Color.FromArgb(0x40, 0x80, 0x80, 0x80)),
            Background = (Brush)Application.Current.Resources["AcrylicInAppFillColorDefaultBrush"],
            Shadow = new ThemeShadow(),
            Translation = new System.Numerics.Vector3(0, 0, 32),
        };

        _list.ItemTemplate = (DataTemplate)Microsoft.UI.Xaml.Markup.XamlReader.Load(
            """
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
              <Grid Padding="4,6" ColumnSpacing="12">
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width="*"/>
                  <ColumnDefinition Width="Auto"/>
                </Grid.ColumnDefinitions>
                <StackPanel>
                  <TextBlock Text="{Binding Title}" FontSize="14"/>
                  <TextBlock Text="{Binding Description}" FontSize="12" Opacity="0.6" TextTrimming="CharacterEllipsis"/>
                </StackPanel>
                <TextBlock Grid.Column="1" Text="{Binding Shortcut}" FontSize="12" Opacity="0.6" VerticalAlignment="Center"/>
              </Grid>
            </DataTemplate>
            """);

        _query.TextChanged += (_, _) => Filter();
        _query.PreviewKeyDown += OnQueryKeyDown;
        _list.ItemClick += (_, e) => Execute((Command)e.ClickedItem);
        LostFocus += (_, _) =>
        {
            // Close when focus leaves the palette entirely.
            DispatcherQueue.TryEnqueue(() =>
            {
                var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
                if (focused is null || !IsDescendant(focused)) Close();
            });
        };
    }

    bool IsDescendant(DependencyObject d)
    {
        for (var p = d; p is not null; p = VisualTreeHelper.GetParent(p))
            if (p == this) return true;
        return false;
    }

    static readonly Dictionary<TerminalWindow, CommandPalette> Open = [];

    public static void Toggle(TerminalWindow window)
    {
        if (Open.TryGetValue(window, out var existing))
        {
            existing.Close();
            return;
        }
        var palette = new CommandPalette(window);
        Open[window] = palette;
        palette.Load();
        window.ShowOverlay(palette);
        palette._query.Focus(FocusState.Programmatic);
    }

    // Test hooks (Core.TestPipe).

    public static object? Describe(TerminalWindow window) =>
        !Open.TryGetValue(window, out var p) ? null : new
        {
            query = p._query.Text,
            items = (p._list.ItemsSource as List<Command>)?.Select(c => new { c.Title, c.Description, c.Shortcut }).ToArray(),
            selected = (p._list.SelectedItem as Command)?.Title,
        };

    public static bool SetQuery(TerminalWindow window, string text)
    {
        if (!Open.TryGetValue(window, out var p)) return false;
        p._query.Text = text;
        return true;
    }

    public static bool Submit(TerminalWindow window)
    {
        if (!Open.TryGetValue(window, out var p) || p._list.SelectedItem is not Command c) return false;
        p.Execute(c);
        return true;
    }

    void Close()
    {
        if (!Open.Remove(_window)) return;
        _window.HideOverlay(this);
        _window.FocusedTerminal?.FocusTerminal();
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CommandC
    {
        public nint ActionKey, Action, Title, Description;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct CommandList
    {
        public nint Commands;
        public nuint Len;
    }

    unsafe void Load()
    {
        var list = new List<Command>();
        CommandList cl = default;
        var key = "command-palette-entry"u8;
        fixed (byte* k = key)
        {
            if (GhosttyHost.Config != 0 && G.ConfigGet(GhosttyHost.Config, &cl, k, (nuint)key.Length) != 0)
            {
                var items = (CommandC*)cl.Commands;
                for (nuint i = 0; i < cl.Len; i++)
                {
                    var c = items[i];
                    var action = Utf8.FromPtr(c.Action) ?? "";
                    var actionKey = Utf8.FromPtr(c.ActionKey) ?? "";
                    // Things the Windows port can't do yet aren't offered.
                    if (actionKey is "toggle_quick_terminal" or "inspector" or "toggle_secure_input" or "check_for_updates")
                        continue;
                    list.Add(new Command(
                        Utf8.FromPtr(c.Title) ?? action,
                        Utf8.FromPtr(c.Description) ?? "",
                        action,
                        WindowMenu.ShortcutText(action)));
                }
            }
        }
        list.AddRange(JumpCommands());
        // Sorted as on macOS: ":" sorts before a space, so "Focus:" entries
        // come before "Focus Split ...".
        _all = list
            .OrderBy(c => c.Title.Replace(':', '	'), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        Filter();
    }

    /// <summary>"Focus: <title>" for every terminal in every window.</summary>
    static IEnumerable<Command> JumpCommands()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var w in WindowManager.All)
        foreach (var tab in w.Tabs)
        foreach (var t in tab.Terminals)
        {
            var title = !string.IsNullOrEmpty(tab.TitleOverride) ? tab.TitleOverride
                : !string.IsNullOrEmpty(t.Title) ? t.Title
                : "Untitled";
            var pwd = t.Pwd;
            if (pwd is not null && home.Length > 0 && pwd.StartsWith(home, StringComparison.OrdinalIgnoreCase))
                pwd = "~" + pwd[home.Length..];
            var subtitle = pwd is not null && !title.Contains(pwd, StringComparison.OrdinalIgnoreCase) ? pwd : "";
            yield return new Command($"Focus: {title}", subtitle, "", null, t, w);
        }
    }

    void Filter()
    {
        var q = _query.Text.Trim();
        IEnumerable<Command> items = _all;
        if (q.Length > 0)
        {
            items = _all
                .Select(c => (c, score: Score(c.Title, q)))
                .Where(x => x.score > 0)
                .OrderByDescending(x => x.score)
                .Select(x => x.c);
        }
        var result = items.ToList();
        _list.ItemsSource = result;
        if (result.Count > 0) _list.SelectedIndex = 0;
    }

    /// <summary>Fuzzy match: all query characters in order; bonus for runs and word starts.</summary>
    static int Score(string text, string query)
    {
        int score = 0, ti = 0, run = 0;
        foreach (var qc in query.ToLowerInvariant())
        {
            bool found = false;
            while (ti < text.Length)
            {
                var tc = char.ToLowerInvariant(text[ti]);
                bool wordStart = ti == 0 || text[ti - 1] == ' ';
                ti++;
                if (tc == qc)
                {
                    run++;
                    score += 1 + run + (wordStart ? 3 : 0);
                    found = true;
                    break;
                }
                run = 0;
            }
            if (!found) return 0;
        }
        return score;
    }

    void OnQueryKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                Close();
                e.Handled = true;
                break;
            case VirtualKey.Enter:
                if (_list.SelectedItem is Command c) Execute(c);
                e.Handled = true;
                break;
            case VirtualKey.Down:
                if (_list.Items.Count > 0)
                    _list.SelectedIndex = Math.Min(_list.Items.Count - 1, _list.SelectedIndex + 1);
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
                break;
            case VirtualKey.Up:
                if (_list.Items.Count > 0)
                    _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1);
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
                break;
        }
    }

    void Execute(Command c)
    {
        Close();
        // Run after the palette is gone so the terminal has focus again.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (c.Target is not null)
            {
                // The terminal may have closed while the palette was open.
                if (c.TargetWindow is { } w && w.Tabs.Any(t => t.Terminals.Contains(c.Target)))
                    w.Present(c.Target);
                return;
            }
            WindowMenu.Run(_window, c.Action);
        });
    }
}
