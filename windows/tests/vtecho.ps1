# Enable VT input and SGR mouse tracking; print what arrives, escaped.
Add-Type -Name C -Namespace V -MemberDefinition @'
[DllImport("kernel32.dll")] public static extern IntPtr GetStdHandle(int h);
[DllImport("kernel32.dll")] public static extern bool GetConsoleMode(IntPtr h, out uint m);
[DllImport("kernel32.dll")] public static extern bool SetConsoleMode(IntPtr h, uint m);
'@
$h = [V.C]::GetStdHandle(-10); $m = 0; [void][V.C]::GetConsoleMode($h, [ref]$m)
# ENABLE_VIRTUAL_TERMINAL_INPUT 0x200; drop line/echo/processed input.
[void][V.C]::SetConsoleMode($h, ($m -bor 0x200) -band (-bnot 0x7))
[Console]::Write("`e[?1000h`e[?1002h`e[?1006h")
Write-Host "READY"
$buf = ""
while ($true) {
  $k = [Console]::ReadKey($true)
  $c = [int]$k.KeyChar
  if ($c -eq 0x1b -and $buf) { Write-Host ("M " + $buf); $buf = "" }
  $buf += if ($c -eq 0x1b) { '^[' } elseif ($c -lt 0x20) { '^' + [char]($c + 64) } else { [string]$k.KeyChar }
  if ($buf -match '[mM]$' -or $buf -match '~$') { Write-Host ("M " + $buf); $buf = "" }
  if ($buf -eq 'q') { break }
}
[Console]::Write("`e[?1006l`e[?1002l`e[?1000l")
