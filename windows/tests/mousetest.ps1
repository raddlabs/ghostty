# Selection, context menu (Copy/Paste) and scrolling through the test pipe.
$S = Split-Path $MyInvocation.MyCommand.Path
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
$saved = Get-Clipboard -Raw
$id = & "$S\launch.ps1"
try {
  & "$S\gt.ps1" $id "sleep 1500" "text cls; 'alpha beta gamma'\n" "sleep 1500" | Out-Null
  $pane = (J $id "state").windows[0].tabs[0].panes[0]
  $g = $pane.grid
  "grid: $($g.columns)x$($g.rows) cell $($g.cellWidth)x$($g.cellHeight) DIP"
  $lines = (J $id "read").text -split "`n"
  $row = [array]::IndexOf($lines, ($lines | ? { $_ -eq 'alpha beta gamma' } | Select -First 1))
  "row of text: $row"
  function P($col) { "{0} {1}" -f (($col + 0.5) * $g.cellWidth), (($row + 0.5) * $g.cellHeight) }
  $beta = P 7; $gamma = P 12; $a0 = P 0; $a4 = P 4
  & "$S\gt.ps1" $id "mouse press $beta" "mouse release $beta" "mouse press $beta" "mouse release $beta" "sleep 200" | Out-Null
  "double-click : '$((J $id 'selection').text)'"
  & "$S\gt.ps1" $id "sleep 700" "mouse press $beta" "mouse release $beta" "mouse press $beta" "mouse release $beta" "mouse press $beta" "mouse release $beta" "sleep 200" | Out-Null
  "triple-click : '$((J $id 'selection').text)'"
  & "$S\gt.ps1" $id "sleep 700" "mouse press $a0" "mouse move $a4" "mouse release $a4" "sleep 200" | Out-Null
  "drag 0..4    : '$((J $id 'selection').text)'"
  Set-Clipboard -Value "before"
  $r = J $id "mouse press $gamma right"
  & "$S\gt.ps1" $id "mouse release $gamma right" | Out-Null
  "right-click  : consumed=$($r.consumed) menu=$($r.menu) selection='$((J $id 'selection').text)'"
  "menu items   : $($r.items -join ' | ')"
  & "$S\gt.ps1" $id "menuinvoke Copy" "sleep 400" | Out-Null
  "after Copy   : clipboard='$(Get-Clipboard -Raw)'"
  & "$S\gt.ps1" $id "click 1 1" "key End" "sleep 200" | Out-Null
  $r = J $id "mouse press $a0 right"
  & "$S\gt.ps1" $id "mouse release $a0 right" "menuinvoke Paste" "sleep 800" | Out-Null
  $last = ((J $id "read").text -split "`n" | ? { $_ -match '\S' } | Select -Last 1)
  "after Paste  : prompt line '$last'"
} finally {
  Stop-Process -Id $id -Force
  if ($null -ne $saved) { Set-Clipboard -Value $saved } else { Set-Clipboard -Value $null }
}
