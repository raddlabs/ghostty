# Windows configuration options

The config file is `%APPDATA%\ghostty\config.ghostty`. Every
platform-neutral option applies on Windows. Windows-only options start
with `windows-` and sit in one block in `src/config/Config.zig`, after the
`gtk-*` options, to keep upstream merges clean.

## Windows options

| Option | Values | Default | |
|---|---|---|---|
| `windows-backdrop` | `mica`, `mica-alt`, `acrylic` | `mica` | The material behind a translucent window (`background-opacity` below 1). Falls back to `acrylic`, then to an opaque window, where unavailable. |

## macOS options and their Windows equivalents

| macOS option | On Windows |
|---|---|
| `macos-titlebar-style` | The Windows title bar always holds the tabs (WinUI `TabView`). `window-decoration = none` hides the title bar and frame. |
| `macos-window-buttons` | Windows draws its own caption buttons. Use `window-decoration`. |
| `macos-option-as-alt` | Not needed. Alt is always Alt; AltGr (right Alt, or Ctrl+Alt on many layouts) produces the layout's characters. |
| `macos-hidden` | The tray icon and background mode (#54). |
| `macos-applescript` | The scripting channel and its permission (#56). |
| `macos-shortcuts` | The scripting channel and its permission (#56). |
| `macos-non-native-fullscreen` | Not applicable: fullscreen on Windows is always one mode. |
| `macos-window-shadow` | Not applicable: Windows draws the shadow. |
| `macos-secure-input` | Dropped. Windows has no secure keyboard entry mode. |
| `macos-icon` and related | Dropped. The app uses Ghostty's icon. |
| `macos-dock-drop-behavior` | "Open with Ghostty" (#68). |
| `window-decoration` | `none` hides the title bar and frame (and with them the tabs; switch tabs with the keyboard). `auto`, `client` and `server` all keep the Windows frame. |
| `background-blur` | No effect on Windows. Use `windows-backdrop = acrylic`. |

## Defaults that differ on Windows

| Option | Windows | Why |
|---|---|---|
| `copy-on-select` | `none` | Windows apps don't copy on select. `true` means `clipboard` here. |
| `middle-click-action` | `clipboard-paste` | mintty and PuTTY paste the clipboard on middle click. |
| `quit-after-last-window-closed` | `true` | Windows apps exit when their last window closes (#29). |
| Key bindings | See [KEYBINDINGS.md](KEYBINDINGS.md) | Ctrl+C copies a selection, Ctrl+V pastes. |
