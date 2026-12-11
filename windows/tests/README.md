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

`launch.ps1` starts the Debug build and prints its PID. `gt.ps1 <pid> <command>...` sends pipe commands; a `sleep <ms>` argument waits instead of sending.

The pipe injects input below XAML. That means these checks can't show whether XAML swallows keys (Tab, the arrows, F10, Alt) before the terminal gets them, so those need a real keyboard on an unlocked desktop.
