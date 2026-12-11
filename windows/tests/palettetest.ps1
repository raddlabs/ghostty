# Command palette (#33): opens from its binding, searching runs an action,
# custom entries appear, and "Focus: ..." entries jump to open terminals.
param([string]$Config = "Debug")
$S = $PSScriptRoot
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-50} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Palette($id) { (J $id "palette").palette }
function Win($id, $i = 0) { (J $id "state").windows[$i] }

$id = & "$S\launch.ps1" -Config $Config -AppArgs @('"--command-palette-entry=title:Hello Custom Entry,description:A test entry,action:new_tab"')  # quoted: Start-Process doesn't
try {
  # Two tabs: the second in C:\Windows.
  Run-Steps $id "sleep 2500" "action new_tab" "sleep 2500" 'text Set-Location C:\Windows\n' "sleep 1500" "action goto_tab:1" "sleep 500"

  # Opens from its default binding (ctrl+shift+p).
  Run-Steps $id "key P ctrl shift" "sleep 800"
  $p = Palette $id
  Check "opens from ctrl+shift+p" ($null -ne $p) True
  $titles = @($p.items | % { $_.Title })
  "palette: $($titles.Count) entries"
  Check "lists the actions" ($titles.Count -gt 20) True
  Check "custom entry appears" ($titles -contains 'Hello Custom Entry') True
  Check "jump entry for each terminal" (@($titles | ? { $_ -like 'Focus: *' }).Count) 2
  Check "jump entry for the C:\Windows tab" ($titles -contains 'Focus: C:\Windows') True
  $withShortcut = @($p.items | ? { $_.Shortcut }).Count
  "entries showing a shortcut: $withShortcut"

  # Jump to the second tab.
  Run-Steps $id 'palette query Focus: C:\Windows' "sleep 300"
  Check "search ranks the jump entry first" (Palette $id).selected 'Focus: C:\Windows'
  Run-Steps $id "palette enter" "sleep 800"
  Check "palette closes" ($null -eq (Palette $id)) True
  Check "jump selects the tab" (Win $id).activeTab 1

  # Search runs an action: fuzzy "splt rght".
  $before = @((Win $id).tabs[1].panes).Count
  Run-Steps $id "key P ctrl shift" "sleep 800" "palette query splt rght" "sleep 300"
  "fuzzy 'splt rght' selects: $((Palette $id).selected)"
  Run-Steps $id "palette enter" "sleep 2500"
  Check "fuzzy search runs the split action" @((Win $id).tabs[1].panes).Count ($before + 1)

  # The custom entry runs its action.
  $tabs = @((Win $id).tabs).Count
  Run-Steps $id "key P ctrl shift" "sleep 800" "palette query Hello Custom" "sleep 300" "palette enter" "sleep 2500"
  Check "custom entry runs" @((Win $id).tabs).Count ($tabs + 1)

  # Jump across windows: the jump list covers every window.
  Run-Steps $id "action new_window" "sleep 3000" "w=1 key P ctrl shift" "sleep 800"
  $p = (J $id "w=1 palette").palette
  Check "jump list covers both windows" (@($p.items | ? { $_.Title -like 'Focus: *' }).Count) 5
  Run-Steps $id "w=1 key P ctrl shift" "sleep 500"
  Check "binding toggles it closed" ($null -eq (J $id "w=1 palette").palette) True
} finally { Stop-Process -Id $id -Force -EA 0 }
$results
