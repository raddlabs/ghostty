# Link safety in the app (#37): Ctrl+click on OSC 8 links printed by a
# program. A .bat link and a UNC link must be blocked (the .bat must not
# run); a non-web scheme asks. https is checked by its decision only, so no
# browser opens during the test.
$S = $PSScriptRoot
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-48} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Dialog($id) { "$((J $id 'dialog').title)" }

$tmp = Join-Path ([IO.Path]::GetTempPath()) "ghostty-links-$(Get-Random)"
New-Item -ItemType Directory $tmp | Out-Null
$marker = Join-Path $tmp "RAN.txt"
$bat = Join-Path $tmp "evil.bat"
Set-Content $bat "@echo pwned > `"$marker`""
$batUrl = "file:///" + ($bat -replace '\\', '/')
$printer = Join-Path $tmp "links.ps1"
@"
`$e = [char]27
function L(`$url, `$text) { [Console]::Write("`$e]8;;`$url`$e\`$text`$e]8;;`$e\``n") }
Clear-Host
L '$batUrl' 'LINK-BAT'
L 'file://192.0.2.1/share/notes.txt' 'LINK-UNC'
L 'ms-settings:privacy' 'LINK-SCHEME'
"@ | Set-Content $printer

$id = & "$S\launch.ps1"
try {
  Run-Steps $id "sleep 2500" "text & '$printer'\n" "sleep 1500"
  $g = (J $id "state").windows[0].tabs[0].panes[0].grid
  $lines = (J $id "read").text -split "`n"
  function Click($label) {
    $row = [array]::IndexOf($lines, ($lines | ? { $_ -match "^$label\s*$" } | Select -First 1))
    $x = 3.5 * $g.cellWidth; $y = ($row + 0.5) * $g.cellHeight
    Run-Steps $id "mouse move $x $y ctrl" "sleep 200" "mouse press $x $y left ctrl" "mouse release $x $y left ctrl" "sleep 1200"
  }

  Click "LINK-BAT"
  Check ".bat link: blocked" (Dialog $id) "Link Blocked"
  Run-Steps $id "dialog cancel" "sleep 1500"
  Check ".bat did not run" (Test-Path $marker) False

  Click "LINK-UNC"
  Check "UNC link: blocked" (Dialog $id) "Link Blocked"
  Run-Steps $id "dialog cancel" "sleep 400"

  Click "LINK-SCHEME"
  Check "other scheme: asks first" (Dialog $id) "Open Link?"
  Run-Steps $id "dialog cancel" "sleep 400"
} finally {
  Stop-Process -Id $id -Force -EA 0
  Remove-Item $tmp -Recurse -Force -EA 0
}
$results
