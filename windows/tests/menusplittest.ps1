# Splits from the context menu (#38): the new split takes focus.
$S = $PSScriptRoot
$id = & "$S\launch.ps1" -AppArgs @('--confirm-close-surface=false')
function P { ((& "$S\gt.ps1" $id "state" | Select -Last 1 | ConvertFrom-Json).windows[0].tabs[0].panes | % { [int]$_.focused }) -join '' }
try {
  & "$S\gt.ps1" $id "sleep 1500" "mouse press 100 100 right" "mouse release 100 100 right" "menuinvoke Split Right" "sleep 1200" | Out-Null
  "menu Split Right (want 01)  : $(P)"
  & "$S\gt.ps1" $id "mouse press 50 50 right" "mouse release 50 50 right" "menuinvoke Split Down" "sleep 1200" | Out-Null
  "menu Split Down  (want 001) : $(P)"
  & "$S\gt.ps1" $id "mouse press 50 50 right" "mouse release 50 50 right" "menuinvoke Close Split" "sleep 1200" | Out-Null
  "menu Close Split (want 2 panes, one focused): $(P)"
} finally { Stop-Process -Id $id -Force }
