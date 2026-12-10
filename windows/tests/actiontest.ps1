# #30 / #38: each action from its default key and from binding_action.
$S = Split-Path $MyInvocation.MyCommand.Path
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function St($id) { J $id "state" }
function Tabs($id) { (St $id).windows[0].tabs.Count }
function Act($id) { (St $id).windows[0].activeTab }
function Panes($id) { $t = (St $id).windows[0]; $p = $t.tabs[$t.activeTab].panes; "$($p.Count):" + (($p | % { [int]$_.focused }) -join '') }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-44} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Run-Steps($id, [string[]]$c) { & "$S\gt.ps1" $id @c "sleep 900" | Out-Null }

$id = & "$S\launch.ps1" -AppArgs @('--confirm-close-surface=false')
try {
  & "$S\gt.ps1" $id "sleep 1500" | Out-Null
  # Tabs
  Run-Steps $id "key T ctrl shift";            Check "new_tab (Ctrl+Shift+T)" (Tabs $id) 2
  Run-Steps $id "action new_tab";              Check "new_tab (binding_action)" (Tabs $id) 3
  Run-Steps $id "key Number1 alt";             Check "goto_tab:1 (Alt+1)" (Act $id) 0
  Run-Steps $id "action goto_tab:3";           Check "goto_tab:3 (binding_action)" (Act $id) 2
  Run-Steps $id "key Tab ctrl";                Check "next_tab (Ctrl+Tab) wraps" (Act $id) 0
  Run-Steps $id "key Tab ctrl shift";          Check "previous_tab (Ctrl+Shift+Tab) wraps" (Act $id) 2
  Run-Steps $id "key PageUp ctrl";             Check "previous_tab (Ctrl+PgUp)" (Act $id) 1
  Run-Steps $id "key PageDown ctrl";           Check "next_tab (Ctrl+PgDn)" (Act $id) 2
  Run-Steps $id "key Number9 alt";             Check "last_tab (Alt+9)" (Act $id) 2
  Run-Steps $id "action goto_tab:1"
  Run-Steps $id "key PageDown ctrl shift";     Check "move_tab:+1 (Ctrl+Shift+PgDn)" (Act $id) 1
  Run-Steps $id "action move_tab:-1";          Check "move_tab:-1 (binding_action)" (Act $id) 0
  Run-Steps $id "key W ctrl shift";            Check "close_tab:this (Ctrl+Shift+W)" (Tabs $id) 2
  Run-Steps $id "action new_tab" "action new_tab" "action goto_tab:2"
  Run-Steps $id "action close_tab:right";      Check "close_tab:right" "$(Tabs $id)/$(Act $id)" "2/1"
  Run-Steps $id "action new_tab"
  Run-Steps $id "action close_tab:other";      Check "close_tab:other" (Tabs $id) 1
  # Splits (#38)
  Run-Steps $id "key O ctrl shift";            Check "new_split:right (Ctrl+Shift+O)" (Panes $id) "2:01"
  Run-Steps $id "key E ctrl shift";            Check "new_split:down (Ctrl+Shift+E)" (Panes $id) "3:001"
  Run-Steps $id "action new_split:left";       Check "new_split:left (binding_action)" (Panes $id) "4:0010"
  Run-Steps $id "action new_split:up";         Check "new_split:up (binding_action)" (Panes $id) "5:00100"
  Run-Steps $id "key Left ctrl alt";           Check "goto_split:left (Ctrl+Alt+Left)" ((Panes $id) -ne "5:00100") True
  Run-Steps $id "action goto_split:right";     Check "goto_split:right (binding_action)" ((Panes $id).StartsWith("5:")) True
  Run-Steps $id "action goto_split:next";      $a = Panes $id
  Run-Steps $id "action goto_split:previous";  Check "goto_split next/previous differ" ((Panes $id) -ne $a) True
  Run-Steps $id "action close_surface";        Check "close split (close_surface)" ((Panes $id).StartsWith("4:")) True
  # Window
  Run-Steps $id "key Enter ctrl";              Check "toggle_fullscreen (Ctrl+Enter)" (St $id).windows[0].presenter FullScreen
  Run-Steps $id "action toggle_fullscreen";    Check "toggle_fullscreen (binding_action)" (St $id).windows[0].presenter Overlapped
  Run-Steps $id "action toggle_maximize";      Check "toggle_maximize (binding_action)" (St $id).windows[0].maximized True
  Run-Steps $id "action toggle_maximize";      Check "toggle_maximize again" (St $id).windows[0].maximized False
  Run-Steps $id "key N ctrl shift";            Check "new_window (Ctrl+Shift+N)" (St $id).windows.Count 2
  Run-Steps $id "action new_window";           Check "new_window (binding_action)" (St $id).windows.Count 3
  Run-Steps $id "key F4 alt";                  Check "close_window (Alt+F4 binding)" (St $id).windows.Count 2
  Run-Steps $id "action close_window";         Check "close_window (binding_action)" (St $id).windows.Count 1
  # Bell
  Run-Steps $id "text [char]7\n"
  Check "ring_bell (BEL) marks title" ((St $id).windows[0].title -match '🔔') True
  Run-Steps $id "key A" "key Back"
  Check "bell mark cleared by a key" ((St $id).windows[0].title -match '🔔') False
  # Quit
  & "$S\gt.ps1" $id "key Q ctrl shift" | Out-Null
  Start-Sleep 2
  Check "quit (Ctrl+Shift+Q)" ($null -eq (Get-Process -Id $id -EA 0)) True
} finally { Stop-Process -Id $id -Force -EA 0 }
$results
