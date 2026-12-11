# MOUSE_VISIBILITY (mouse-hide-while-typing) and MOUSE_SHAPE (#30).
$S = $PSScriptRoot
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Pane($id) { (J $id "state").windows[0].tabs[0].panes[0] }
$id = & "$S\launch.ps1" -AppArgs @('--mouse-hide-while-typing=true')
try {
  & "$S\gt.ps1" $id "sleep 1500" "text cls; 'see https://example.com/x'\n" "sleep 1500" "mouse move 300 300" "sleep 300" | Out-Null
  "start            : shape=$((Pane $id).mouseShape) hidden=$((Pane $id).cursorHidden)"
  & "$S\gt.ps1" $id "key A" "sleep 300" | Out-Null
  "after typing     : hidden=$((Pane $id).cursorHidden)"
  & "$S\gt.ps1" $id "key Back" "mouse move 320 310" "sleep 300" | Out-Null
  "after mouse move : hidden=$((Pane $id).cursorHidden)"
  $g = (Pane $id).grid
  $lines = (J $id "read").text -split "`n"
  $row = [array]::IndexOf($lines, ($lines | ? { $_ -like 'see https*' } | Select -First 1))
  $x = 10.5 * $g.cellWidth; $y = ($row + 0.5) * $g.cellHeight
  & "$S\gt.ps1" $id "hover $x $y ctrl" "sleep 300" | Out-Null
  "ctrl+hover link  : shape=$((Pane $id).mouseShape)"
  & "$S\gt.ps1" $id "hover 300 300" "sleep 300" | Out-Null
  "away from link   : shape=$((Pane $id).mouseShape)"
} finally { Stop-Process -Id $id -Force }
