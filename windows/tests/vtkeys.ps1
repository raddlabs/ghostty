# Enable VT input (as vim, ssh and WSL do) and print what each key sends,
# escaped, one burst per line. Ends on "q".
Add-Type -Name C -Namespace VK -MemberDefinition @'
[DllImport("kernel32.dll")] public static extern IntPtr GetStdHandle(int h);
[DllImport("kernel32.dll")] public static extern bool GetConsoleMode(IntPtr h, out uint m);
[DllImport("kernel32.dll")] public static extern bool SetConsoleMode(IntPtr h, uint m);
'@
$h = [VK.C]::GetStdHandle(-10); $m = 0; [void][VK.C]::GetConsoleMode($h, [ref]$m)
# ENABLE_VIRTUAL_TERMINAL_INPUT 0x200; drop line/echo/processed input.
[void][VK.C]::SetConsoleMode($h, ($m -bor 0x200) -band (-bnot 0x7))
Write-Host "READY"
while ($true) {
  $k = [Console]::ReadKey($true)
  $s = ""
  while ($true) {
    $c = [int]$k.KeyChar
    $s += if ($c -eq 0x1b) { '^[' } elseif ($c -lt 0x20) { '^' + [char]($c + 64) } elseif ($c -eq 0x7f) { '^?' } else { [string]$k.KeyChar }
    if (-not [Console]::KeyAvailable) { Start-Sleep -Milliseconds 30; if (-not [Console]::KeyAvailable) { break } }
    $k = [Console]::ReadKey($true)
  }
  Write-Host "V $s"
  if ($s -eq 'q') { break }
}
