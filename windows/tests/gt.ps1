param([int]$ProcessId, [Parameter(ValueFromRemainingArguments)][string[]]$Commands)
# Send commands to a Ghostty test pipe, one per argument; print replies.
$pipe = New-Object System.IO.Pipes.NamedPipeClientStream(".", "ghostty-test-$ProcessId", [System.IO.Pipes.PipeDirection]::InOut)
$pipe.Connect(5000)
$enc = New-Object System.Text.UTF8Encoding($false)
$w = New-Object System.IO.StreamWriter($pipe, $enc); $w.AutoFlush = $true
$r = New-Object System.IO.StreamReader($pipe, $enc)
foreach ($c in $Commands) {
  if ($c -match '^sleep (\d+)$') { Start-Sleep -Milliseconds $Matches[1]; continue }
  $w.WriteLine($c); $r.ReadLine()
}
$pipe.Dispose()
