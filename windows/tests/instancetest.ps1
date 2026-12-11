# Single instance and IPC (#31): a plain second launch, +new-window and
# +new-tab reach the running instance (same --class); other arguments run
# a separate instance; a missing instance is an error; the pipe's DACL
# allows only the current user.
param([string]$Config = "Debug")
$S = $PSScriptRoot
$exe = Join-Path $S "..\Ghostty\bin\x64\$Config\net10.0-windows10.0.26100.0\win-x64\Ghostty.exe"
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-50} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class FG { [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid); }
"@

# Run Ghostty.exe and wait for it; returns exit code, stdout, stderr and
# how long it took.
function Invoke-Ghostty([string[]]$argv, [int]$timeoutMs = 15000) {
  $psi = [Diagnostics.ProcessStartInfo]::new($exe)
  foreach ($a in $argv) { $psi.ArgumentList.Add($a) }
  $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.UseShellExecute = $false
  $psi.Environment.Remove('PSExecutionPolicyPreference') | Out-Null
  $sw = [Diagnostics.Stopwatch]::StartNew()
  $p = [Diagnostics.Process]::Start($psi)
  $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
  $exited = $p.WaitForExit($timeoutMs)
  if (-not $exited) { $p.Kill() }
  [pscustomobject]@{ Exited = $exited; Code = $(if ($exited) { $p.ExitCode } else { $null }); Out = $out.Result; Err = $err.Result; Ms = $sw.ElapsedMilliseconds; Pid = $p.Id }
}
function Windows($id) { @((J $id "state").windows) }

$class = "ghostty-test-$([guid]::NewGuid().ToString('N').Substring(0, 12))"
$id = & "$S\launch.ps1" -Config $Config -Class $class
$others = @()
try {
  Run-Steps $id "sleep 2000"
  $inst = J $id "instance"
  Check "serving a pipe" ([bool]$inst.name) True
  $sid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
  Check "pipe name carries user and class" ($inst.name -like "ghostty-$sid-*-$class") True
  "pipe DACL: $($inst.sddl)"
  # O:<owner>D:(D;;FA;;;NU)(A;;FA;;;<sid>) - no other allow entries.
  $aces = [regex]::Matches($inst.sddl, '\(([^)]*)\)') | % { $_.Groups[1].Value }
  Check "owner is the user" ($inst.sddl -match "O:$sid") True
  Check "network logons denied" ([bool]($aces | ? { $_ -match '^D;.*;NU$' })) True
  Check "only the user is allowed" ((($aces | ? { $_ -like 'A;*' }) | % { ($_ -split ';')[-1] }) -join ',') $sid

  $fgPid = [uint32]0; [FG]::GetWindowThreadProcessId(([FG]::GetForegroundWindow()), [ref]$fgPid) | Out-Null
  $runnerHasForeground = $fgPid -eq $PID -or $fgPid -eq $id
  # A plain second launch opens a window in the running instance and exits.
  $r = Invoke-Ghostty @("--class=$class")
  Check "second launch exits" $r.Exited True
  Check "second launch exit code" $r.Code 0
  "second launch took $($r.Ms) ms"
  Start-Sleep -Milliseconds 2500
  $ws = Windows $id
  Check "new window in the running instance" $ws.Count 2
  # Windows lets the instance take the foreground only if the launcher had
  # it (Ghostty passes it on with AllowSetForegroundWindow). When the user
  # is working in another app, the test runner doesn't, so skip.
  if ($runnerHasForeground) { Check "new window is in front" ([long][FG]::GetForegroundWindow()) ([long]$ws[1].hwnd) }
  else { "SKIP new window is in front (the test runner isn't the foreground app)" }

  # +new-window with overrides.
  $r = Invoke-Ghostty @('+new-window', "--class=$class", '--working-directory=C:\Windows', '--title=IPC-TITLE')
  Check "+new-window exit code" $r.Code 0
  Check "+new-window prints nothing" ("$($r.Out)$($r.Err)".Trim()) ""
  Start-Sleep -Seconds 3
  $ws = Windows $id
  Check "+new-window adds a window" $ws.Count 3
  Check "working directory applied" $ws[2].tabs[0].panes[0].pwd 'C:\Windows'
  Check "title applied" $ws[2].tabs[0].title 'IPC-TITLE'

  # +new-tab goes to the focused window.
  $before = (Windows $id)[2].tabs.Count
  $r = Invoke-Ghostty @('+new-tab', "--class=$class", '-e', 'cmd.exe', '/k', 'echo', 'IPC-TAB')
  Check "+new-tab exit code" $r.Code 0
  Start-Sleep -Seconds 3
  $ws = Windows $id
  Check "+new-tab adds a tab to the focused window" $ws[2].tabs.Count ($before + 1)
  Check "-e command runs" ([bool]((J $id "w=2 read").text -match 'IPC-TAB')) True

  # No instance with that class: an error, not a silent new instance.
  $r = Invoke-Ghostty @('+new-window', '--class=ghostty-test-nobody')
  Check "+new-window, no instance: exit code" $r.Code 1
  Check "+new-window, no instance: says so" ([bool]($r.Err -match 'no running instance')) True

  # Other arguments mean custom configuration: a separate instance.
  $r = Invoke-Ghostty @("--class=$class", '--font-size=20') -timeoutMs 4000
  $others += $r.Pid
  Check "launch with config arguments runs on its own" $r.Exited False
  Check "running instance unchanged" (Windows $id).Count 3

  # ...and doesn't serve: +new-window can't reach it.
  $custom = Invoke-Ghostty @("--class=$class-custom", '--font-size=20') -timeoutMs 4000
  $others += $custom.Pid
  $r = Invoke-Ghostty @('+new-window', "--class=$class-custom")
  Check "a launch with config arguments doesn't serve" $r.Code 1

  # The action needn't come first.
  $before = (Windows $id).Count
  $r = Invoke-Ghostty @("--class=$class", '+new-window')
  Check "action after --class: exit code" $r.Code 0
  Start-Sleep -Seconds 3
  Check "action after --class: window opened" (Windows $id).Count ($before + 1)

  # A CLI action that isn't IPC still works and prints.
  $r = Invoke-Ghostty @('+version')
  Check "+version exit code" $r.Code 0
  Check "+version prints the version" ([bool]($r.Out -match 'Ghostty')) True

  # Typed at an interactive console (no redirection): output reaches the
  # console through AttachConsole. cmd.exe doesn't wait for a GUI program,
  # so the output may follow the next prompt; the test only checks it
  # arrives.
  $fwd = [IO.Path]::GetFullPath($exe).Replace('\', '/')  # the pipe's `text` reads \t as a tab
  Run-Steps $id "w=0 action new_tab" "sleep 2500" 'w=0 text cmd.exe /d\n' "sleep 1500"
  Run-Steps $id ('w=0 text "' + $fwd + '" +version\n') "sleep 3000" ('w=0 text "' + $fwd + '" +new-window --class=ghostty-test-nobody\n') "sleep 3000"
  $screen = (J $id "w=0 read").text
  "console screen:"; ($screen -split "`n" | ? { $_.Trim() } | Select -Last 10) | % { "  | $_" }
  Check "interactive +version prints" ([bool]($screen -match 'build mode')) True
  Check "interactive +new-window error prints" ([bool]($screen -match 'no running instance')) True

  # When the instance is gone (even killed), the next launch takes over.
  Stop-Process -Id $id -Force; Start-Sleep -Milliseconds 800
  $r = Invoke-Ghostty @("--class=$class") -timeoutMs 5000
  $others += $r.Pid
  Check "after the instance dies, a launch runs on its own" $r.Exited False
} finally {
  Stop-Process -Id $id -Force -EA 0
  foreach ($o in $others) { Stop-Process -Id $o -Force -EA 0 }
}
$results
