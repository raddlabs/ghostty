$S = Split-Path $MyInvocation.MyCommand.Path
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Top($id) { ((J $id "read").text -split "`n")[0] }
$id = & "$S\launch.ps1"
try {
  # Scrolling: 300 numbered lines, then wheel up.
  & "$S\gt.ps1" $id "sleep 1500" "text cls; 1..300 | % { 'L' + `$_ }\n" "sleep 2000" | Out-Null
  "bottom top line: $(Top $id)"
  & "$S\gt.ps1" $id "scroll 120" "sleep 300" | Out-Null; "1 notch up    : $(Top $id)"
  & "$S\gt.ps1" $id "scroll 40" "sleep 300" | Out-Null; "precise 40    : $(Top $id)"
  1..6 | % { & "$S\gt.ps1" $id "scroll 20" | Out-Null }; Start-Sleep -Milliseconds 300
  "6x precise 20 : $(Top $id)"
  & "$S\gt.ps1" $id "scroll -240" "sleep 300" | Out-Null; "2 notches down: $(Top $id)"
  # Mouse reporting: SGR mouse via a VT-input reader.
  & "$S\gt.ps1" $id "key End" "text cls; & '$S\vtecho.ps1'\n" "sleep 3000" | Out-Null
  $g = (J $id "state").windows[0].tabs[0].panes[0].grid
  $x = 4.5 * $g.cellWidth; $y = 10.5 * $g.cellHeight
  $r1 = J $id "mouse press $x $y"
  & "$S\gt.ps1" $id "mouse release $x $y" "mouse press $x $y right" "mouse release $x $y right" "scroll 120" "sleep 800" | Out-Null
  "left press consumed by app mode: $($r1.consumed)"
  ((J $id "read").text -split "`n") | ? { $_ -match '^M ' } | % { "  $_" }
  "context menu while app captures mouse: $((J $id 'state').windows[0].tabs[0].panes[0] | Out-Null; 'n/a')"
} finally { Stop-Process -Id $id -Force }
