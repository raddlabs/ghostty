# Close confirmations (#34): every close path asks while a process is running
# and doesn't at an idle prompt. Session end is simulated by sending
# WM_QUERYENDSESSION / WM_ENDSESSION to the window (nothing shuts down).
$S = $PSScriptRoot
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Q {
  [DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool ShutdownBlockReasonQuery(IntPtr h, System.Text.StringBuilder buf, ref uint len);
  public static bool HasReason(IntPtr h) { uint n = 0; return ShutdownBlockReasonQuery(h, null, ref n) && n > 0; }
}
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

# close_tab, close_window and quit: busy asks, idle doesn't.
function Windows($id) { (J $id "state").windows.Count }
$id = & "$S\launch.ps1"
try {
  Run-Steps $id "sleep 2500" "action new_tab" "sleep 2500"
  Run-Steps $id "action close_tab" "sleep 800"
  Check "close idle tab: no dialog" (Dialog $id) ""
  Check "idle tab closed" (Tabs $id) 1
  Run-Steps $id "action new_tab" "sleep 2500" 'text Start-Sleep 120\n' "sleep 1500" "action close_tab" "sleep 700"
  Check "close busy tab asks" (Dialog $id) "Close Tab?"
  Run-Steps $id "dialog accept" "sleep 800"
  Check "accept closes it" (Tabs $id) 1

  Run-Steps $id "action new_window" "sleep 3000"
  Check "second window" (Windows $id) 2
  Run-Steps $id "w=1 action close_window" "sleep 1000"
  Check "close idle window: no dialog" (Dialog $id) ""
  Check "idle window closed" (Windows $id) 1
  Run-Steps $id "action new_window" "sleep 3000" 'w=1 text Start-Sleep 120\n' "sleep 1500" "w=1 action close_window" "sleep 700"
  Check "close busy window asks" (Dialog $id) "Close Window?"
  Run-Steps $id "dialog cancel" "sleep 500"
  Check "cancel keeps it" (Windows $id) 2

  # Two windows, one busy: each refuses on its own, and each clears its
  # own block reason when the session end is cancelled.
  $hw = @((J $id "state").windows | % { [IntPtr][long]$_.hwnd })
  Check "two windows: both refuse while busy" ((($hw | % { QueryEnd $_ }) -join ',')) "0,0"
  Check "blocked while busy" ((J $id "session").blocked) True
  Check "each window has a block reason" ((($hw | % { [Q]::HasReason($_) }) -join ',')) "True,True"
  $hw | % { EndSession $_ 0 }
  Check "cancel clears every window's reason" ((J $id "session").blocked) False
  Check "no window keeps a block reason" ((($hw | % { [Q]::HasReason($_) }) -join ',')) "False,False"

  Run-Steps $id "action quit" "sleep 700"
  Check "quit while busy asks" (Dialog $id) "Quit Ghostty?"
  Run-Steps $id "dialog cancel" "sleep 500"
  Check "cancel keeps running" ((Get-Process -Id $id -EA 0) -ne $null) True
  Run-Steps $id "w=1 key C ctrl" "sleep 1500" "action quit" "sleep 2000"
  Check "quit while idle: closes without asking" ((Get-Process -Id $id -EA 0) -eq $null) True
} finally { Stop-Process -Id $id -Force -EA 0 }
$results
