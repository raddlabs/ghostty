$S = Split-Path $MyInvocation.MyCommand.Path
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Foc($id) { $p = (J $id "state").windows[0].tabs[0].panes; ($p | % { [int]$_.focused }) -join '' }
foreach ($ffm in 'true', 'false') {
  $id = & "$S\launch.ps1" -AppArgs @("--focus-follows-mouse=$ffm")
  try {
    & "$S\gt.ps1" $id "sleep 1500" "action new_split:right" "sleep 1200" "action goto_split:left" "sleep 400" | Out-Null
    $before = Foc $id
    & "$S\gt.ps1" $id "mouse move 40 40 pane=1" "mouse move 60 60 pane=1" "sleep 400" | Out-Null
    "ffm=$ffm focused before=$before after move over pane 1=$(Foc $id)"
  } finally { Stop-Process -Id $id -Force }
}
# Middle click with middle-click-action = primary-paste pastes the selection.
# (The Windows default pastes the clipboard; clipboardtest covers that, with
# the clipboard saved and restored. Here the user's clipboard stays out of it.)
$id = & "$S\launch.ps1" -AppArgs @('--middle-click-action=primary-paste', '--copy-on-select=primary')
try {
  & "$S\gt.ps1" $id "sleep 1500" "text cls; 'alpha beta gamma'\n" "sleep 1500" | Out-Null
  $g = (J $id "state").windows[0].tabs[0].panes[0].grid
  $b = "{0} {1}" -f (7.5 * $g.cellWidth), (0.5 * $g.cellHeight)
  & "$S\gt.ps1" $id "mouse press $b" "mouse release $b" "mouse press $b" "mouse release $b" "sleep 300" "mouse press 5 300 middle" "mouse release 5 300 middle" "sleep 800" | Out-Null
  "middle-click: prompt line '$(((J $id 'read').text -split "`n" | ? { $_ -match '\S' } | Select -Last 1))'"
} finally { Stop-Process -Id $id -Force }
