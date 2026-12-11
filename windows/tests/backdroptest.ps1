# windows-backdrop (#41): the material behind a translucent window, its
# default, opaque windows, and the option's docs.
param([string]$Config = "Debug")
$S = $PSScriptRoot
$exe = Join-Path $S "..\Ghostty\bin\x64\$Config\net10.0-windows10.0.26100.0\win-x64\Ghostty.exe"
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-50} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }

function Backdrop([string[]]$appArgs) {
  $id = & "$S\launch.ps1" -Config $Config -AppArgs $appArgs
  try { (J $id "state").windows[0].backdrop } finally { Stop-Process -Id $id -Force -EA 0 }
}

Check "opaque: no backdrop" (Backdrop @('--background-opacity=1')) "none"
Check "translucent: default is mica" (Backdrop @('--background-opacity=0.8')) "mica"
Check "mica-alt" (Backdrop @('--background-opacity=0.8', '--windows-backdrop=mica-alt')) "mica-alt"
Check "acrylic" (Backdrop @('--background-opacity=0.8', '--windows-backdrop=acrylic')) "acrylic"
Check "opaque ignores the option" (Backdrop @('--background-opacity=1', '--windows-backdrop=acrylic')) "none"

$psi = [Diagnostics.ProcessStartInfo]::new($exe)
'+show-config', '--default', '--docs' | % { $psi.ArgumentList.Add($_) }
$psi.RedirectStandardOutput = $true; $psi.UseShellExecute = $false
$p = [Diagnostics.Process]::Start($psi); $docs = $p.StandardOutput.ReadToEnd(); $p.WaitForExit(20000) | Out-Null
Check "+show-config --docs lists it" ([bool]($docs -match '(?m)^windows-backdrop = mica\s*$')) True
Check "with its documentation" ([bool]($docs -match 'counterpart of `background-blur`')) True

# A bad value is reported, not ignored.
$id = & "$S\launch.ps1" -Config $Config -AppArgs @('--windows-backdrop=glass')
try { Check "bad value: config error shown" ((J $id "dialog").title) "Configuration Errors" } finally { Stop-Process -Id $id -Force -EA 0 }
$results
