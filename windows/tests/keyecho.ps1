# Print each key the console receives: codepoint, char, key, modifiers.
[Console]::TreatControlCAsInput = $true
Write-Host "READY"
while ($true) {
  $k = [Console]::ReadKey($true)
  $c = [int]$k.KeyChar
  $shown = if ($c -ge 0x20) { [string]$k.KeyChar } else { '.' }
  Write-Host ("K U+{0:X4} [{1}] {2} {3}" -f $c, $shown, $k.Key, ($k.Modifiers -replace ', ', '+'))
  if ($k.Key -eq 'Q' -and $k.Modifiers -band [ConsoleModifiers]::Control) { break }
}
