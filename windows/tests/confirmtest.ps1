# Close confirmations (#34): every close path asks while a process is running
# and doesn't at an idle prompt. Session end is simulated by sending
# WM_QUERYENDSESSION / WM_ENDSESSION to the window (nothing shuts down).
$S = $PSScriptRoot
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Q { [DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr h, uint m, IntPtr w, IntPtr l); }
"@
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-48} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Dialog($id) { (J $id "dialog").title }
function Tabs($id) { (J $id "state").windows[0].tabs.Count }
function Panes($id) { $w = (J $id "state").windows[0]; $w.tabs[$w.activeTab].panes.Count }
function QueryEnd($h) { [int][Q]::SendMessageW($h, 0x11, [IntPtr]::Zero, [IntPtr]::Zero) }
function EndSession($h, $ending) { [Q]::SendMessageW($h, 0x16, [IntPtr]$ending, [IntPtr]::Zero) | Out-Null }

$id = & "$S\launch.ps1"
try {
  $h = (Get-Process -Id $id).MainWindowHandle
  Run-Steps $id "sleep 2500"
  Check "idle: session may end" (QueryEnd $h) 1

  # Tab 0 runs a long command.
  Run-Steps $id 'text Start-Sleep 120\n' "sleep 1500"
  Check "busy: session end refused" (QueryEnd $h) 0
  EndSession $h 0
  Check "cancelled session end keeps the app" (Get-Process -Id $id -EA 0).Count 1

  # close_surface on the busy pane asks; cancel keeps it.
  Run-Steps $id "action close_surface" "sleep 700"
  Check "close busy pane asks" (Dialog $id) "Close Terminal?"
  Run-Steps $id "dialog cancel" "sleep 500"
  Check "cancel keeps the tab" (Tabs $id) 1

  # A new idle split closes without asking.
  Run-Steps $id "action new_split:right" "sleep 2500" "action close_surface" "sleep 700"
  Check "close idle split: no dialog" ([string]::IsNullOrEmpty((Dialog $id))) True
  Check "idle split closed" (Panes $id) 1

  # close_tab:other from an idle tab, with the busy tab among the others.
  Run-Steps $id "action new_tab" "sleep 1500" "action new_tab" "sleep 2500" "action close_tab:other" "sleep 700"
  Check "close other tabs asks" (Dialog $id) "Close Other Tabs?"
  Run-Steps $id "dialog cancel" "sleep 500"
  Check "cancel keeps all tabs" (Tabs $id) 3
  Run-Steps $id "action close_tab:other" "sleep 700" "dialog accept" "sleep 800"
  Check "accept closes the others" (Tabs $id) 1

  # close_tab:right over idle tabs doesn't ask.
  Run-Steps $id "action new_tab" "sleep 1500" "action new_tab" "sleep 2500" "action goto_tab:1" "sleep 400" "action close_tab:right" "sleep 800"
  Check "close idle tabs to the right: no dialog" ([string]::IsNullOrEmpty((Dialog $id))) True
  Check "tabs to the right closed" (Tabs $id) 1

  # close_tab:right with a busy tab on the right asks.
  Run-Steps $id "action new_tab" "sleep 2500" 'text Start-Sleep 120\n' "sleep 1500" "action goto_tab:1" "sleep 400" "action close_tab:right" "sleep 700"
  Check "close busy tab on the right asks" (Dialog $id) "Close Tabs on the Right?"
  Run-Steps $id "dialog cancel" "sleep 400"

  # Busy again: the user chose "shut down anyway", so everything closes.
  Check "busy: session end refused again" (QueryEnd $h) 0
  EndSession $h 1
  Start-Sleep -Seconds 3
  Check "session end closes the app" ((Get-Process -Id $id -EA 0) -eq $null) True
} finally { Stop-Process -Id $id -Force -EA 0 }
$results
