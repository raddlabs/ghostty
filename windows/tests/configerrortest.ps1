# Configuration errors window (#35): shown at startup and after a reload
# when the config has errors, with Reload / Ignore; never for a clean config.
# Errors come from CLI arguments, so the user's config file is untouched.
$S = $PSScriptRoot
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-48} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Dialog($id) { "$((J $id 'dialog').title)" }

$id = & "$S\launch.ps1"
try {
  Run-Steps $id "sleep 800"
  Check "clean config: no errors window" (Dialog $id) ""
} finally { Stop-Process -Id $id -Force }

$id = & "$S\launch.ps1" -AppArgs @('--font-size=big', '--not-a-real-option=1')
try {
  Run-Steps $id "sleep 800"
  Check "errors at startup: window shown" (Dialog $id) "Configuration Errors"
  Run-Steps $id "dialog cancel" "sleep 500"
  Check "Ignore dismisses it" (Dialog $id) ""
  Run-Steps $id "action reload_config" "sleep 1200"
  Check "reload with errors: shown again" (Dialog $id) "Configuration Errors"
  Run-Steps $id "dialog accept" "sleep 1500"
  Check "Reload Configuration reloads, errors remain" (Dialog $id) "Configuration Errors"
  Run-Steps $id "dialog cancel" "sleep 500"
  Check "terminal still works" ((J $id "state").windows[0].tabs[0].panes[0].surface) True
} finally { Stop-Process -Id $id -Force }
$results
