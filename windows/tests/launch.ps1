param([string]$Config = "Debug", [string[]]$AppArgs = @())
Remove-Item env:NO_COLOR -ErrorAction SilentlyContinue
# Launch Ghostty with the test pipe enabled; print its PID once the window is up.
$exe = Join-Path $PSScriptRoot "..\Ghostty\bin\x64\$Config\net10.0-windows10.0.26100.0\win-x64\Ghostty.exe"
$env:GHOSTTY_TEST_PIPE = "1"
$p = if ($AppArgs.Count) { Start-Process $exe -ArgumentList $AppArgs -PassThru } else { Start-Process $exe -PassThru }
for ($i = 0; $i -lt 60; $i++) {
  Start-Sleep -Milliseconds 500; $p.Refresh()
  if ($p.HasExited) { "EXITED $($p.ExitCode)"; exit 1 }
  if ($p.MainWindowHandle -ne 0) { break }
}
Start-Sleep -Seconds 3
$p.Id
