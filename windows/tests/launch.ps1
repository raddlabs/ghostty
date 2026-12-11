param([string]$Config = "Debug", [string[]]$AppArgs = @(), [string]$Class = "")
# Launch Ghostty with the test pipe enabled; print its PID once the window is up.
$exe = Join-Path $PSScriptRoot "..\Ghostty\bin\x64\$Config\net10.0-windows10.0.26100.0\win-x64\Ghostty.exe"

# The app inherits this process's environment. Drop variables a developer or
# CI shell may set that would hide what users see: NO_COLOR, and an
# execution-policy override that masks Windows PowerShell's default
# (Restricted). Restore them afterwards so the calling session is unchanged.
$scrub = @('NO_COLOR', 'PSExecutionPolicyPreference')
$saved = @{}
foreach ($v in $scrub) {
  $saved[$v] = [Environment]::GetEnvironmentVariable($v, 'Process')
  [Environment]::SetEnvironmentVariable($v, $null, 'Process')
}
[Environment]::SetEnvironmentVariable('GHOSTTY_TEST_PIPE', '1', 'Process')
# A unique instance class, so a test never joins the user's running Ghostty
# (or another test's): a launch with no other arguments would otherwise open
# its window there and exit.
if (-not $Class) { $Class = "ghostty-test-$([guid]::NewGuid().ToString('N').Substring(0, 12))" }
$AppArgs = @("--class=$Class") + $AppArgs
try {
  $p = Start-Process $exe -ArgumentList $AppArgs -PassThru
} finally {
  foreach ($v in $scrub) { [Environment]::SetEnvironmentVariable($v, $saved[$v], 'Process') }
  [Environment]::SetEnvironmentVariable('GHOSTTY_TEST_PIPE', $null, 'Process')
}
for ($i = 0; $i -lt 60; $i++) {
  Start-Sleep -Milliseconds 500; $p.Refresh()
  if ($p.HasExited) { "EXITED $($p.ExitCode)"; exit 1 }
  if ($p.MainWindowHandle -ne 0) { break }
}
Start-Sleep -Seconds 3
$p.Id
