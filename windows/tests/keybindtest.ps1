# Windows default keybindings (#40): ctrl+c copies only with a selection
# (otherwise it interrupts), ctrl+v pastes, alt+shift+arrows resize splits,
# and +list-keybinds --default lists them. Saves and restores the user's
# clipboard.
param([string]$Config = "Debug")
$S = $PSScriptRoot
$exe = Join-Path $S "..\Ghostty\bin\x64\$Config\net10.0-windows10.0.26100.0\win-x64\Ghostty.exe"
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-50} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Pane($id, $i = 0) { (J $id "state").windows[0].tabs[0].panes[$i] }

# The defaults as the CLI lists them (redirected: Ghostty.exe is a GUI
# program, so an interactive shell doesn't capture it; see #81).
$psi = [Diagnostics.ProcessStartInfo]::new($exe)
'+list-keybinds', '--default', '--plain' | % { $psi.ArgumentList.Add($_) }
$psi.RedirectStandardOutput = $true; $psi.UseShellExecute = $false
$p = [Diagnostics.Process]::Start($psi); $list = $p.StandardOutput.ReadToEnd(); $p.WaitForExit(20000) | Out-Null
function Listed($bind) { [bool]($list -split "`n" | ? { $_.Trim() -eq "keybind = $bind" }) }
Check "listed: ctrl+c copies" (Listed 'ctrl+c=copy_to_clipboard:mixed') True
Check "listed: ctrl+v pastes" (Listed 'ctrl+v=paste_from_clipboard') True
Check "listed: shift+insert pastes the clipboard" (Listed 'shift+insert=paste_from_clipboard') True
Check "listed: alt+shift+arrow_left resizes" (Listed 'alt+shift+arrow_left=resize_split:left,10') True

$saved = Get-Clipboard -Raw
$id = & "$S\launch.ps1" -Config $Config
try {
  Run-Steps $id "sleep 2500" 'text Clear-Host; echo COPYME\n' "sleep 1500"
  $g = (Pane $id).grid
  $lines = (J $id "read").text -split "`n"
  $row = [array]::IndexOf($lines, ($lines | ? { $_ -match '^COPYME\s*$' } | Select -First 1))
  $y = ($row + 0.5) * $g.cellHeight
  Set-Clipboard -Value "BEFORE"
  Run-Steps $id "mouse press $(0.5 * $g.cellWidth) $y left" "mouse move $(6.2 * $g.cellWidth) $y left" "mouse release $(6.2 * $g.cellWidth) $y left" "sleep 300"
  Run-Steps $id "key C ctrl" "sleep 600"
  Check "ctrl+c with a selection copies" ((Get-Clipboard -Raw).Trim()) "COPYME"

  # No selection: ctrl+c goes to the program.
  Run-Steps $id "mouse press 5 5 left" "mouse release 5 5 left" "sleep 200" 'text Start-Sleep 60\n' "sleep 1500"
  Check "running command" (Pane $id).needsConfirm True
  Run-Steps $id "key C ctrl" "sleep 1500"
  Check "ctrl+c without a selection interrupts" (Pane $id).needsConfirm False

  Set-Clipboard -Value "PASTED-BY-CTRL-V"
  Run-Steps $id "key V ctrl" "sleep 800"
  Check "ctrl+v pastes" ([bool]((J $id "read").text -match 'PASTED-BY-CTRL-V')) True
  Run-Steps $id "key C ctrl" "sleep 500"
  Set-Clipboard -Value "PASTED-BY-SHIFT-INSERT"
  Run-Steps $id "key Insert shift" "sleep 800"
  Check "shift+insert pastes the clipboard" ([bool]((J $id "read").text -match 'PASTED-BY-SHIFT-INSERT')) True
  Run-Steps $id "key C ctrl" "sleep 500"

  # alt+shift+arrows resize splits.
  Run-Steps $id "action new_split:right" "sleep 2500"
  $before = (Pane $id 1).width
  Run-Steps $id "key Left alt shift" "sleep 800"
  $after = (Pane $id 1).width
  Check "alt+shift+left grows the right split" ($after -gt $before) True
  "right split width: $before -> $after"
} finally {
  Stop-Process -Id $id -Force -EA 0
  if ($null -ne $saved) { Set-Clipboard -Value $saved } else { Set-Clipboard -Value $null }
}
$results
