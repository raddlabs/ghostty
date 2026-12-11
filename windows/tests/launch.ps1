param([string]$Config = "Debug", [string[]]$AppArgs = @())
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
try {
  $p = if ($AppArgs.Count) { Start-Process $exe -ArgumentList $AppArgs -PassThru } else { Start-Process $exe -PassThru }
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
