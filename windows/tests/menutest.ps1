# Title-bar menu (#32): the Mac menu's structure, live accelerators that
# follow a config reload, and disabled items for missing features.
# Uses a throwaway APPDATA so the user's config file is never touched.
param([string]$Config = "Debug")
$S = $PSScriptRoot
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-50} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Item($items, $title) { $items | ? { $_.title -eq $title } | Select -First 1 }

$tmp = Join-Path ([IO.Path]::GetTempPath()) "ghostty-menutest-$([guid]::NewGuid().ToString('N').Substring(0,8))"
New-Item -ItemType Directory -Force "$tmp\ghostty" | Out-Null
$cfg = "$tmp\ghostty\config.ghostty"
Set-Content $cfg "" -Encoding utf8
$savedAppData = $env:APPDATA; $savedXdg = $env:XDG_CONFIG_HOME
$env:APPDATA = $tmp; $env:XDG_CONFIG_HOME = $null
try { $id = & "$S\launch.ps1" -Config $Config } finally { $env:APPDATA = $savedAppData; $env:XDG_CONFIG_HOME = $savedXdg }
try {
  Run-Steps $id "sleep 2000"
  $items = (J $id "windowmenu").items
  $menus = @($items | % { $_.menu } | Select -Unique)
  Check "menus in Mac order" ($menus -join ',') 'Ghostty,File,Edit,View,Window,Help'
  "items: $(@($items).Count)"

  Check "New Tab shortcut (default)" (Item $items 'New Tab').shortcut 'Ctrl+Shift+T'
  # Copy has several bindings (ctrl+shift+c, ctrl+insert); the menu shows one.
  Check "Copy shortcut" ((Item $items 'Copy').shortcut -in 'Ctrl+Shift+C', 'Ctrl+Ins') True
  Check "Settings... enabled" (Item $items 'Settings...').enabled True
  Check "Check for Updates disabled" (Item $items 'Check for Updates...').enabled False
  Check "Quick Terminal disabled" (Item $items 'Quick Terminal').enabled False
  Check "Terminal Inspector disabled" (Item $items 'Terminal Inspector').enabled False
  Check "unbound item shows no key" ([string](Item $items 'Equalize Splits').shortcut) ''
  Check "Find... disabled (#48)" (Item $items 'Find...').enabled False
  Check "Undo disabled (#60)" (Item $items 'Undo').enabled False
  Check "Terminal Read-only enabled (works in core)" (Item $items 'Terminal Read-only').enabled True
  "disabled: $((@($items | ? { -not $_.enabled }) | % { $_.title }) -join ', ')"
  Check "disabled item count" (@($items | ? { -not $_.enabled }).Count) 13

  # Rebind New Tab, give an unbound action a key, then reload.
  Set-Content $cfg "keybind = ctrl+shift+t=unbind`nkeybind = ctrl+alt+n=new_tab`nkeybind = ctrl+alt+e=equalize_splits" -Encoding utf8
  Run-Steps $id "action reload_config" "sleep 1500"
  $items = (J $id "windowmenu").items
  Check "reload: New Tab shows the new binding" (Item $items 'New Tab').shortcut 'Ctrl+Alt+N'
  Check "reload: newly bound item shows its key" (Item $items 'Equalize Splits').shortcut 'Ctrl+Alt+E'

  # The rebound action still runs.
  $tabs = @((J $id "state").windows[0].tabs).Count
  Run-Steps $id "action new_tab" "sleep 2000"
  Check "new_tab still runs after reload" @((J $id "state").windows[0].tabs).Count ($tabs + 1)

  # Every enabled item that's safe to run here: none may be an action the
  # app leaves unhandled. Left out: quit/close (end the test), open_config
  # (opens an editor), copy/paste (the user's clipboard).
  $safe = @('new_split:right', 'goto_split:previous', 'goto_split:next', 'goto_split:left', 'goto_split:right',
    'goto_split:up', 'goto_split:down', 'equalize_splits', 'resize_split:left,10', 'resize_split:right,10',
    'toggle_split_zoom', 'toggle_split_zoom', 'increase_font_size:1', 'decrease_font_size:1', 'reset_font_size',
    'select_all', 'scroll_to_selection', 'paste_from_selection', 'toggle_command_palette', 'toggle_command_palette',
    'toggle_readonly', 'toggle_readonly', 'toggle_maximize', 'toggle_maximize', 'reset_window_size',
    'toggle_window_float_on_top', 'toggle_window_float_on_top', 'toggle_fullscreen', 'toggle_fullscreen',
    'reload_config', 'new_split:down', 'new_split:left', 'new_split:up', 'new_window')
  $enabled = @($items | ? { $_.enabled } | % { $_.title })
  foreach ($a in $safe) { Run-Steps $id "action $a" "sleep 300" }
  Run-Steps $id "sleep 1500"
  # Status notifications core sends along the way (the scrollbar, the
  # read-only badge, key-sequence hints) aren't menu commands; ACTIONS.md
  # tracks them (#58, #63).
  $notifications = 'Scrollbar', 'Readonly', 'KeySequence', 'KeyTable', 'ProgressReport', 'RendererHealth', 'CommandFinished', 'SearchTotal', 'SearchSelected'
  $all = @((J $id "unhandled").unhandled)
  $unhandled = @($all | ? { $_ -notin $notifications })
  "unhandled after running $($safe.Count) actions: $($all -join ', ')"
  Check "no enabled menu command is unhandled" $unhandled.Count 0
  "enabled items: $($enabled.Count)"

  # Terminal Read-only works without its badge: input is blocked.
  Run-Steps $id "w=0 action toggle_readonly" "sleep 300" 'w=0 text echo ro-marker\n' "sleep 1000"
  Check "read-only blocks input" ([bool]((J $id "w=0 read").text -match 'ro-marker')) False
  Run-Steps $id "w=0 action toggle_readonly" "sleep 300" 'w=0 text echo rw-marker\n' "sleep 1500"
  Check "toggled back: input reaches the shell" ([bool]((J $id "w=0 read").text -match 'rw-marker')) True
} finally {
  Stop-Process -Id $id -Force -EA 0
  Start-Sleep -Milliseconds 500
  Remove-Item -Recurse -Force $tmp -EA 0
}
$results
