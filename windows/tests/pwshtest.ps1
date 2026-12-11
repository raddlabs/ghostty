# PowerShell shell integration (#39): prompt marks, working directory,
# command-finished, jump_to_prompt and the title. Runs in the default shell
# (pwsh), or another one with -Shell powershell.exe (Windows PowerShell 5.1).
# launch.ps1 drops PSExecutionPolicyPreference, so the shell runs under the
# machine's real execution policy (5.1 defaults to Restricted).
param([string]$Shell = "")
$S = $PSScriptRoot
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-48} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Pane($id) { $w = (J $id "state").windows[0]; $w.tabs[$w.activeTab].panes | ? focused | Select -First 1 }
function Lines($id) { (J $id "read").text -split "`n" }

$launchArgs = @('--confirm-close-surface=true')
if ($Shell) { $launchArgs += "--command=$Shell" }
$id = & "$S\launch.ps1" -AppArgs $launchArgs
try {
  Run-Steps $id "sleep 3000"
  Check "no integration error printed" ([bool]((J $id "read").text -match 'cannot be loaded|integration failed')) False
  # Windows PowerShell under the default Restricted policy can't load
  # PSReadLine (in any terminal); the integration then falls back to
  # history and OSC 133;I: prompts, busy detection and the directory work,
  # but nothing sends 133;C, so no exit codes and no command title.
  $psrl = -not ((J $id "read").text -match 'Cannot load PSReadline')
  $p = Pane $id
  Check "idle prompt: no close confirmation" $p.needsConfirm False
  Check "pwd reported at start" ($p.pwd -eq $HOME) True
  Check "title is the directory" $p.title "~"

  Run-Steps $id 'text Set-Location C:\Windows\n' "sleep 1200"
  Check "pwd follows Set-Location" (Pane $id).pwd 'C:\Windows'
  Check "title follows" (Pane $id).title 'C:\Windows'

  Run-Steps $id 'text cmd /c exit 7\n' "sleep 1500"
  $p = Pane $id
  if ($psrl) { Check "command finished reported" ($p.commandsFinished -ge 2) True }
  if ($psrl) { Check "exit code reported" $p.lastExitCode 7 }
  Run-Steps $id 'text Write-Output ok\n' "sleep 1200"
  if ($psrl) { Check "success reports 0" (Pane $id).lastExitCode 0 }

  Run-Steps $id 'text Start-Sleep 60\n' "sleep 1500"
  $p = Pane $id
  Check "running command: confirmation needed" $p.needsConfirm True
  if ($psrl) { Check "title is the command" $p.title 'Start-Sleep 60' }
  Run-Steps $id "key C ctrl" "sleep 1500"
  Check "back at prompt after Ctrl+C" (Pane $id).needsConfirm False

  # jump_to_prompt: after a long listing, jump back to its prompt line.
  Run-Steps $id 'text 1..300\n' "sleep 2000"
  Check "listing scrolled the prompt away" ([bool]((Lines $id) | ? { $_ -match '> 1\.\.300$' })) False
  Run-Steps $id "action jump_to_prompt:-1" "sleep 800"
  Check "jump_to_prompt:-1 shows the listing's prompt" ([bool]((Lines $id) | ? { $_ -match '> 1\.\.300$' })) True
  Run-Steps $id "action scroll_to_bottom" "sleep 400"

  # A new tab starts in the shell's directory.
  Run-Steps $id "action new_tab" "sleep 3500"
  $p = Pane $id
  Check "new tab inherits the directory" $p.pwd 'C:\Windows'
  Check "new tab prompt is there" ([bool]((Lines $id) | ? { $_ -match '^PS C:\\Windows>' })) True
} finally { Stop-Process -Id $id -Force }
$results
