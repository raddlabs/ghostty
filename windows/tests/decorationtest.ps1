# window-decoration (#28): `none` starts without title bar and frame, the
# toggle still works, and a reload applies the option only when it changed.
# Uses a throwaway APPDATA so the user's config file is never touched.
param([string]$Config = "Debug")
$S = $PSScriptRoot
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-50} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Decorated($id) { (J $id "state").windows[0].decorated }

$id = & "$S\launch.ps1" -Config $Config
try { Run-Steps $id "sleep 1500"; Check "default: decorated" (Decorated $id) True } finally { Stop-Process -Id $id -Force -EA 0 }

$tmp = Join-Path ([IO.Path]::GetTempPath()) "ghostty-dectest-$([guid]::NewGuid().ToString('N').Substring(0,8))"
New-Item -ItemType Directory -Force "$tmp\ghostty" | Out-Null
$cfg = "$tmp\ghostty\config.ghostty"
Set-Content $cfg "window-decoration = none" -Encoding utf8
$savedAppData = $env:APPDATA; $savedXdg = $env:XDG_CONFIG_HOME
$env:APPDATA = $tmp; $env:XDG_CONFIG_HOME = $null
try { $id = & "$S\launch.ps1" -Config $Config } finally { $env:APPDATA = $savedAppData; $env:XDG_CONFIG_HOME = $savedXdg }
try {
  Run-Steps $id "sleep 2000"
  Check "none: no title bar or frame" (Decorated $id) False
  Run-Steps $id 'text echo dec-ok\n' "sleep 1500"
  Check "none: terminal still works" ([bool]((J $id "read").text -match 'dec-ok')) True

  Run-Steps $id "action toggle_window_decorations" "sleep 500"
  Check "toggle shows them" (Decorated $id) True
  Run-Steps $id "action reload_config" "sleep 1500"
  Check "reload, same value: toggle kept" (Decorated $id) True

  Set-Content $cfg "window-decoration = auto" -Encoding utf8
  Run-Steps $id "action toggle_window_decorations" "sleep 500" "action reload_config" "sleep 1500"
  Check "reload, value changed to auto: shown" (Decorated $id) True
  Set-Content $cfg "window-decoration = none" -Encoding utf8
  Run-Steps $id "action reload_config" "sleep 1500"
  Check "reload, value changed to none: hidden" (Decorated $id) False

  Run-Steps $id "action new_window" "sleep 2500"
  Check "new window follows the config" ((J $id "state").windows[1].decorated) False
} finally {
  Stop-Process -Id $id -Force -EA 0
  Start-Sleep -Milliseconds 500
  Remove-Item -Recurse -Force $tmp -EA 0
}
$results
