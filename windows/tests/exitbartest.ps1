# Child-exited bar (#36): the Mac's messages, red for abnormal exits, and any
# key closes the pane afterwards.
$S = $PSScriptRoot
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-48} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Pane($id) { (J $id "state").windows[0].tabs[0].panes[0] }

$cases = @(
  @{ name = "fast non-zero exit"; cmd = "cmd.exe /c exit 3"; wait = 1500; error = $true; text = '^Process exited after \d+ ms\. Press any key to close the terminal\.$' },
  @{ name = "normal exit";        cmd = "pwsh -NoProfile -Command Start-Sleep 1"; wait = 4000; error = $false; text = '^Process exited\. Press any key to close the terminal\.$' },
  @{ name = "slow non-zero exit"; cmd = "pwsh -NoProfile -Command Start-Sleep 1; exit 2"; wait = 4000; error = $true; text = '^Process exited\. Press any key to close the terminal\.$' }
)
foreach ($c in $cases) {
  $id = & "$S\launch.ps1" -AppArgs @('--wait-after-command=true', ('"--command=' + $c.cmd + '"'))
  try {
    Run-Steps $id "sleep $($c.wait)"
    $p = Pane $id
    Check "$($c.name): bar text" ($p.exitMessage -match $c.text) True
    Check "$($c.name): error style" $p.exitError $c.error
    Check "$($c.name): no text printed in terminal" ([bool]((J $id "read").text -match 'Press any key')) False
    Run-Steps $id "key A" "sleep 1500"
    Check "$($c.name): a key closes it" ((Get-Process -Id $id -EA 0) -eq $null) True
  } finally { Stop-Process -Id $id -Force -EA 0 }
}
$results
