# Commands with quoted arguments (#82): a program under a path with spaces
# runs from `command` (the config/CLI string form) and from
# `+new-window -e`, and arguments with spaces arrive intact.
param([string]$Config = "Debug")
$S = $PSScriptRoot
$exe = Join-Path $S "..\Ghostty\bin\x64\$Config\net10.0-windows10.0.26100.0\win-x64\Ghostty.exe"
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-50} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }

# A program whose path has spaces: a copy of cmd.exe.
$dir = Join-Path ([IO.Path]::GetTempPath()) "ghostty quote test $(Get-Random)"
New-Item -ItemType Directory $dir | Out-Null
$prog = Join-Path $dir "my cmd.exe"
Copy-Item "$env:SystemRoot\System32\cmd.exe" $prog
# An argument printer, to see the argv a program receives.
# (cmd mangles a /k line that starts with a quote, and the profile path may hold "(", so use a plain folder.)
$printer = "$env:PUBLIC\ghostty_print_args_$(Get-Random).cmd"
Set-Content $printer "@echo off`r`necho ARG1=[%~1] ARG2=[%~2]"

$class = "ghostty-test-$([guid]::NewGuid().ToString('N').Substring(0, 12))"
$id = $null
try {
  # The string form, as a config file or --command would give it.
  $id = & "$S\launch.ps1" -Config $Config -Class $class -AppArgs @(('"--command=\"' + $prog + '\" /d /k echo CONFIG-OK"'))
  Run-Steps $id "sleep 2500"
  Check "quoted program path runs" ([bool]((J $id "read").text -match 'CONFIG-OK')) True

  # The launch above has arguments, so it doesn't serve; start one that does.
  Stop-Process -Id $id -Force; Start-Sleep -Milliseconds 500
  $id = & "$S\launch.ps1" -Config $Config -Class $class
  Run-Steps $id "sleep 2000"

  # +new-window -e with a spaced program and spaced arguments.
  $psi = [Diagnostics.ProcessStartInfo]::new($exe)
  foreach ($a in @('+new-window', "--class=$class", '-e', $prog, '/d', '/k', $printer, 'two words', 'second')) { $psi.ArgumentList.Add($a) }
  $psi.UseShellExecute = $false
  $p = [Diagnostics.Process]::Start($psi); $p.WaitForExit(15000) | Out-Null
  Check "+new-window -e exit code" $p.ExitCode 0
  Start-Sleep -Seconds 3
  $text = (J $id "w=1 read").text
  ($text -split "`n" | ? { $_ -match 'ARG' }) | % { "  | $_" }
  Check "-e spaced program runs, args intact" ([bool]($text -match [regex]::Escape('ARG1=[two words] ARG2=[second]'))) True
} finally {
  if ($id) { Stop-Process -Id $id -Force -EA 0 }
  # The copied cmd outlives Ghostty (its console host goes, it lingers).
  for ($i = 0; $i -lt 10 -and (Test-Path $dir); $i++) {
    Get-Process | ? { $_.Path -and $_.Path.StartsWith($dir) } | Stop-Process -Force -EA 0
    Start-Sleep -Milliseconds 500
    Remove-Item $dir -Recurse -Force -EA 0
  }
  Remove-Item $printer -Force -EA 0
}
$results
