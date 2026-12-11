# move_tab_to_new_window (#28): the tab's split tree and live shells move to a
# new window; output, input and rendering keep working there.
$S = $PSScriptRoot
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-44} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Frames($id, $w) { ((J $id "w=$w state").windows[$w].tabs[0].panes | Measure-Object frames -Sum).Sum }
$id = & "$S\launch.ps1" -AppArgs @('--confirm-close-surface=false')
try {
  & "$S\gt.ps1" $id "sleep 1500" "action move_tab_to_new_window" "sleep 800" | Out-Null
  Check "only tab: no-op" (J $id "state").windows.Count 1
  & "$S\gt.ps1" $id "action new_tab" "sleep 1500" "action new_split:right" "sleep 2500" 'text echo MOVED-MARK\n' "sleep 1200" | Out-Null
  Check "marker typed before move" ((J $id "w=0 read").text -match 'MOVED-MARK') True
  & "$S\gt.ps1" $id "action move_tab_to_new_window" "sleep 1500" | Out-Null
  $st = J $id "state"
  Check "windows after move" $st.windows.Count 2
  Check "tabs per window" (($st.windows | % { $_.tabs.Count }) -join ',') "1,1"
  # The moved tab is in window 1 (created second).
  Check "split tree moved" $st.windows[1].tabs[0].panes.Count 2
  Check "scrollback kept" ((J $id "w=1 read").text -match 'MOVED-MARK') True
  Check "old window lacks it" ((J $id "w=0 read").text -match 'MOVED-MARK') False
  $f0 = Frames $id 1
  & "$S\gt.ps1" $id 'w=1 text echo AFTER-MOVE\n' "sleep 1200" | Out-Null
  Check "shell alive, input works" ((((J $id "w=1 read").text -split "`n") | ? { $_ -match '^AFTER-MOVE\s*$' }).Count) 1
  $f1 = Frames $id 1
  Check "renders in new window ($f0 -> $f1)" ($f1 -gt $f0) True
  Check "one focused pane in new window" (($st.windows[1].tabs[0].panes | ? focused).Count) 1
  # Closing the original window must leave the moved shells running.
  & "$S\gt.ps1" $id "w=0 close-window" "sleep 1500" | Out-Null
  Check "windows after closing original" (J $id "state").windows.Count 1
  & "$S\gt.ps1" $id 'w=0 text echo STILL-HERE\n' "sleep 1200" | Out-Null
  Check "moved shell survives" ((((J $id "w=0 read").text -split "`n") | ? { $_ -match '^STILL-HERE\s*$' }).Count) 1
} finally { Stop-Process -Id $id -Force }
$results
