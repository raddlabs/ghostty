param([string]$Layout = "", [string[]]$Keys, [string[]]$Unbind = @(), [string]$Echo = "keyecho.ps1")
$S = Split-Path $MyInvocation.MyCommand.Path
$appArgs = @('ctrl+tab', 'ctrl+shift+tab') + $Unbind | % { "--keybind=$_=unbind" }
$id = & "$S\launch.ps1" -AppArgs $appArgs
# Forward slashes: the pipe's `text` unescapes \t, and the path has \tests.
$echo = ($S -replace '\\', '/') + '/' + $Echo
& "$S\gt.ps1" $id "sleep 1500" "text & '$echo'\n" "sleep 2500" | Out-Null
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
"shell received:"; ($txt -split "`n") | ? { $_ -match '^(K U\+|V )' } | % { "  $_" }
