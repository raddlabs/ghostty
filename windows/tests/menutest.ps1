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
  Check "every other item enabled" (@($items | ? { -not $_.enabled }).Count) 3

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
} finally {
  Stop-Process -Id $id -Force -EA 0
  Start-Sleep -Milliseconds 500
  Remove-Item -Recurse -Force $tmp -EA 0
}
$results
