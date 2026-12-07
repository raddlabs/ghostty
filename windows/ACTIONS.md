# libghostty actions in the Windows app

Generated from `include/ghostty.h` and the `case ActionTag.*` handlers
in `windows/Ghostty`. Regenerate it when either changes.

An action the app does not handle returns `false` to libghostty, and the
app logs it once per run ("unhandled action X (logged once)" in
`%LOCALAPPDATA%\ghostty\logs\app.log`).

| Action | Status | Where |
| --- | --- | --- |
| `QUIT` | Handled | `UI/WindowManager.cs` |
| `NEW_WINDOW` | Handled | `UI/TerminalWindow.cs`, `UI/WindowManager.cs` |
| `NEW_TAB` | Handled | `UI/TerminalWindow.cs` |
| `CLOSE_TAB` | Handled | `UI/TerminalWindow.cs` |
| `NEW_SPLIT` | Handled | `UI/TerminalWindow.cs` |
| `CLOSE_ALL_WINDOWS` | Handled | `UI/WindowManager.cs` |
| `TOGGLE_MAXIMIZE` | Handled | `UI/TerminalWindow.cs` |
| `TOGGLE_FULLSCREEN` | Handled | `UI/TerminalWindow.cs` |
| `TOGGLE_TAB_OVERVIEW` | Not applicable | GTK only |
| `TOGGLE_WINDOW_DECORATIONS` | Handled | `UI/TerminalWindow.cs` |
| `TOGGLE_QUICK_TERMINAL` | Not yet | #47 Quick Terminal |
| `TOGGLE_COMMAND_PALETTE` | Handled | `UI/WindowManager.cs` |
| `TOGGLE_VISIBILITY` | Not yet | #65 app-level window actions |
| `TOGGLE_BACKGROUND_OPACITY` | Not yet | #62 appearance parity |
| `MOVE_TAB` | Handled | `UI/TerminalWindow.cs` |
| `GOTO_TAB` | Handled | `UI/TerminalWindow.cs` |
| `GOTO_SPLIT` | Handled | `UI/TerminalWindow.cs` |
| `GOTO_WINDOW` | Handled | `UI/WindowManager.cs` |
| `RESIZE_SPLIT` | Handled | `UI/TerminalWindow.cs` |
| `EQUALIZE_SPLITS` | Handled | `UI/TerminalWindow.cs` |
| `TOGGLE_SPLIT_ZOOM` | Handled | `UI/TerminalWindow.cs` |
| `PRESENT_TERMINAL` | Handled | `UI/TerminalWindow.cs` |
| `SIZE_LIMIT` | Handled | `UI/TerminalWindow.cs` |
| `RESET_WINDOW_SIZE` | Handled | `UI/TerminalWindow.cs` |
| `INITIAL_SIZE` | Handled | `UI/TerminalWindow.cs` |
| `CELL_SIZE` | Handled | `Controls/TerminalControl.cs`, `UI/TerminalWindow.cs` |
| `SCROLLBAR` | Not yet | #63 scrollbar |
| `RENDER` | Handled | `Controls/TerminalControl.cs` |
| `INSPECTOR` | Not yet | #59 terminal inspector |
| `SHOW_GTK_INSPECTOR` | Not applicable | GTK only |
| `RENDER_INSPECTOR` | Not yet | #59 terminal inspector |
| `EXPORT_TERMINAL_IO` | Not yet | #65 app-level window actions |
| `DESKTOP_NOTIFICATION` | Handled | `UI/WindowManager.cs` |
| `SET_TITLE` | Handled | `Controls/TerminalControl.cs` |
| `SET_TAB_TITLE` | Handled | `UI/TerminalWindow.cs` |
| `SET_WINDOW_TITLE` | Handled | `UI/TerminalWindow.cs` |
| `PROMPT_TITLE` | Not yet | #61 tab management (rename) |
| `PWD` | Handled | `Controls/TerminalControl.cs` |
| `MOUSE_SHAPE` | Handled | `Controls/TerminalControl.cs` |
| `MOUSE_VISIBILITY` | Handled | `Controls/TerminalControl.cs` |
| `MOUSE_OVER_LINK` | Handled | `Controls/TerminalControl.cs` |
| `RENDERER_HEALTH` | Not yet | #36 renderer-health overlay |
| `OPEN_CONFIG` | Handled | `UI/WindowManager.cs` |
| `QUIT_TIMER` | Handled | `Core/GhosttyHost.cs`, `UI/WindowManager.cs` |
| `FLOAT_WINDOW` | Handled | `UI/TerminalWindow.cs` |
| `SECURE_INPUT` | Not applicable | dropped (Secure Keyboard Entry is macOS only; see #1) |
| `KEY_SEQUENCE` | Not yet | #58 status overlays |
| `KEY_TABLE` | Not yet | #58 status overlays |
| `COLOR_CHANGE` | Handled | `Controls/TerminalControl.cs` |
| `RELOAD_CONFIG` | Handled | `Core/GhosttyHost.cs`, `UI/WindowManager.cs` |
| `CONFIG_CHANGE` | Handled | `Core/GhosttyHost.cs`, `UI/WindowManager.cs` |
| `CLOSE_WINDOW` | Handled | `UI/TerminalWindow.cs` |
| `RING_BELL` | Handled | `UI/TerminalWindow.cs` |
| `SELECTION_CHANGED` | Handled | `UI/WindowManager.cs` |
| `UNDO` | Not yet | #60 undo/redo |
| `REDO` | Not yet | #60 undo/redo |
| `CHECK_FOR_UPDATES` | Not yet | #71 Velopack updates |
| `OPEN_URL` | Handled | `UI/WindowManager.cs` |
| `SHOW_CHILD_EXITED` | Handled | `Controls/TerminalControl.cs`, `UI/TerminalWindow.cs` |
| `PROGRESS_REPORT` | Not yet | #58 status overlays (taskbar progress) |
| `SHOW_ON_SCREEN_KEYBOARD` | Not yet | #66 accessibility |
| `COMMAND_FINISHED` | Not yet | #51 notifications |
| `START_SEARCH` | Not yet | #48 search overlay |
| `END_SEARCH` | Not yet | #48 search overlay |
| `SEARCH_TOTAL` | Not yet | #48 search overlay |
| `SEARCH_SELECTED` | Not yet | #48 search overlay |
| `READONLY` | Not yet | #58 status overlays |
| `COPY_TITLE_TO_CLIPBOARD` | Handled | `UI/WindowManager.cs` |
| `MOVE_TAB_TO_NEW_WINDOW` | Not yet | #61 tab management |
| `RESIZE_WINDOW` | Handled | `UI/TerminalWindow.cs` |
| `SET_WINDOW_THEME` | Handled | `UI/TerminalWindow.cs`, `UI/WindowManager.cs` |

Totals: 45 handled, 23 not yet (each tracked), 3 not applicable, of 71.
