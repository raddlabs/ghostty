# Test-pipe checks for the Windows app

These scripts drive a running Ghostty through its test pipe, which is turned on with `GHOSTTY_TEST_PIPE=1` (see `Ghostty/Core/TestPipe.cs`). They check results through `state`, `read` and the console on the other side of the pty.

Build the DLL and the app first. Then run a script from PowerShell 7:

```powershell
pwsh windows/tests/actiontest.ps1
```

| script | checks |
|---|---|
| `actiontest.ps1` | Tab, split, window, bell and quit actions, each from its default key and from `binding_action` (#30, #38) |
| `keytest.ps1 -Layout <KLID> -Keys ...` | Key injection with an optional layout (`00000407` German, `0000040C` French), read back by `keyecho.ps1` (#24) |
| `mousetest.ps1` | Selection, the context menu's Copy and Paste (saves and restores the clipboard) (#26) |
| `mousetest2.ps1` | Scrolling, and SGR mouse reports through `vtecho.ps1` (#26) |
| `ffmtest.ps1` | focus-follows-mouse on and off, and middle-click paste (#26) |
| `cursortest.ps1` | Pointer hiding while typing, and the pointer shape over a link (#30) |
| `openconfigtest.ps1` | Ctrl+, creates and opens the config file in a throwaway APPDATA (#30, #35) |
| `menusplittest.ps1` | Splitting and closing from the context menu; the new split gets focus (#38) |
| `hittesttest.ps1` | Title bar regions: the menu, tabs and + button pass clicks through, and the empty strip stays draggable with 1 and with 12 tabs (#28) |
| `decorationtest.ps1` | `window-decoration = none`: starts without title bar and frame, toggle, reload applies only a changed value (#28) |
| `win32inputtest.ps1` | win32-input-mode (DEC 9001): chords ConPTY used to drop, everyday keys, VT-input re-encoding, German and AZERTY, mode kept after reset, cmd.exe line editing (#79) |
| `vtkeys.ps1` | Helper: enables VT input and prints what each key sends |
| `menutest.ps1` | Title-bar menu: Mac structure, live shortcuts that follow a config reload, disabled items for missing features (#32) |
| `palettetest.ps1` | Command palette: opens from Ctrl+Shift+P, fuzzy search runs actions, custom entries, "Focus:" jumps across tabs and windows (#33) |
| `pwshtest.ps1` | PowerShell shell integration: prompt marks, directory, title, exit codes, `jump_to_prompt`, new tab directory (#39) |
| `confirmtest.ps1` | Close confirmations for splits, tab groups and session end, busy and idle (#34) |
| `configerrortest.ps1` | The configuration errors window at startup and on reload; Reload and Ignore; none for a clean config (#35) |
| `exitbartest.ps1` | The child-exited bar for fast non-zero, normal and slow non-zero exits; a key closes the pane (#36) |
| `backdroptest.ps1` | `windows-backdrop`: default, each material, opaque windows, docs, a bad value (#41) |
| `clipboardtest.ps1` | Unsafe-paste dialog, `copy-on-select = primary` with `paste_from_selection`, `copy_to_clipboard`, OSC 52 write and read (saves and restores the clipboard) (#27) |
| `instancetest.ps1` | Single instance and IPC: a plain second launch, `+new-window` and `+new-tab` reach the running instance; config arguments run a separate one; the pipe's DACL (#31) |
| `keybindtest.ps1` | Windows default keys: Ctrl+C copies only with a selection, Ctrl+V and Shift+Insert paste, Alt+Shift+arrows resize, `+list-keybinds --default` lists them (#40) |
| `linktest.ps1` | Ctrl+click on OSC 8 links: `.bat` and UNC are blocked (the `.bat` doesn't run), other schemes ask (#37) |
| `quotetest.ps1` | A program under a path with spaces runs from `command` and from `+new-window -e`, with spaced arguments intact (#82) |
| `tabmovetest.ps1` | `move_tab_to_new_window`: splits, scrollback and live shells move, and the shells survive closing the original window (#28) |

`launch.ps1` starts the Debug build and prints its PID. `gt.ps1 <pid> <command>...` sends pipe commands; a `sleep <ms>` argument waits instead of sending. Prefix a command with `w=N ` to target window N (in creation order) instead of the focused one. In `text`, write `
` literally (single quotes in PowerShell): a real newline ends the command.

The pipe injects input below XAML. That means these checks can't show whether XAML swallows keys (Tab, the arrows, F10, Alt) before the terminal gets them, so those need a real keyboard on an unlocked desktop.
