param([string]$Layout = "", [string[]]$Keys)
$S = Split-Path $MyInvocation.MyCommand.Path
$id = & "$S\launch.ps1" -AppArgs @('--keybind=ctrl+tab=unbind', '--keybind=ctrl+shift+tab=unbind')
& "$S\gt.ps1" $id "sleep 1500" "text & '$S\keyecho.ps1'\n" "sleep 2500" | Out-Null
$cmds = @()
if ($Layout) { $cmds += "layout $Layout" }
foreach ($k in $Keys) { $cmds += "key $k"; $cmds += "sleep 150" }
$cmds += "sleep 800"
try {
  $replies = & "$S\gt.ps1" $id @cmds
  $txt = (& "$S\gt.ps1" $id "read" | Select -Last 1 | ConvertFrom-Json).text
} finally {
  # Always unload a layout loaded for the test (it lives in this process).
  if ($Layout) { & "$S\gt.ps1" $id "layout reset" | Out-Null }
  Stop-Process -Id $id -Force
}
"pipe replies (layout/key):"; $replies | ? { $_ -match 'layout|text|dead' } | % { "  $_" }
"shell received:"; ($txt -split "`n") | ? { $_ -match '^K U\+' } | % { "  $_" }
