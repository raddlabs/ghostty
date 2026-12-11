# Default keybindings on Windows

Windows uses upstream's Linux set (Ctrl+Shift for terminal actions, so
plain Ctrl keys reach programs), plus a few Windows conventions. Get the
full list with:

```sh
Ghostty.exe +list-keybinds --default
```

Change or remove any of them in the config (`%APPDATA%\ghostty\config.ghostty`),
for example `keybind = ctrl+v=unbind`.

## Differences from Linux

| Keys | Action | Why |
|---|---|---|
| Ctrl+C | Copy, **only when there's a selection** | Windows Terminal and the console do this. With no selection the key goes to the program, where it interrupts. |
| Ctrl+V | Paste | Windows Terminal and the console. Unbind it to send Ctrl+V (nano's page down, vim's block select). |
| Shift+Insert | Paste the clipboard | Every Windows console. On Linux it pastes the selection; the Windows selection buffer is empty unless `copy-on-select` is on. |
| Alt+Shift+arrows | Resize the split | Windows Terminal's keys. Upstream's Win+Ctrl+Shift+arrows stay bound, but Windows reserves many Win+arrow combinations. |

Ctrl+Shift+C / Ctrl+Shift+V, Ctrl+Insert, and the Copy and Paste keys work
as on Linux.

## Related defaults

- `copy-on-select = none`: selecting doesn't copy. Set it to `clipboard`
  (or `true`) to copy on select, or `primary` to fill the selection
  buffer that `paste_from_selection` pastes.
- `middle-click-action = clipboard-paste`: middle click pastes the
  clipboard, as in mintty and PuTTY.

## Keys Windows keeps

Ghostty doesn't bind these; Windows handles them before any app sees
them, or they mean the same thing anyway:

| Keys | Windows |
|---|---|
| Alt+F4 | Close the window. Ghostty's default (`close_window`) does the same, with its confirmation. |
| Ctrl+Alt+Del, Ctrl+Shift+Esc | Security screen, Task Manager |
| Win+L, Win+D, Win+Tab, Win+arrows | Lock, desktop, task view, snapping |
| Win+Ctrl+Left/Right, Win+Ctrl+D, Win+Ctrl+F4 | Virtual desktops |
| Win+Shift+arrows | Move the window to another monitor |
| Win+Ctrl+Shift+B | Restart the graphics driver |
| Alt+Tab, Alt+Esc | Switch windows |
| Alt+Space | Window menu |

Upstream bindings that use Super (the Win key) are kept, in case Windows
lets them through: Ctrl+Win+[ / ] (previous / next split),
Win+Ctrl+Shift+arrows (resize) and Ctrl+Shift+Win+J (copy the screen to a
file).
