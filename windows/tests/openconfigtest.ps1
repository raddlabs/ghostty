# OPEN_CONFIG (#30, #35) against a throwaway APPDATA, so the user's config is untouched.
$S = $PSScriptRoot
$tmp = Join-Path ([IO.Path]::GetTempPath()) "ghostty-cfgtest-$(Get-Random)"
New-Item -ItemType Directory $tmp | Out-Null
$oldAppData = $env:APPDATA
$before = @(Get-Process | % Id)
$id = $null
try {
  $env:APPDATA = $tmp
  $id = & "$S\launch.ps1"
  $env:APPDATA = $oldAppData
  & "$S\gt.ps1" $id "sleep 1500" "key 0xBC ctrl" "sleep 2500" | Out-Null
  $cfg = Get-ChildItem $tmp -Recurse -File | Select -First 1
  "config created : $($cfg.FullName.Replace($tmp, '<tmp>'))"
  $new = Get-Process | ? { $before -notcontains $_.Id -and $_.Id -ne $id -and $_.MainWindowTitle }
  "editor windows : $(($new | % { "$($_.ProcessName): $($_.MainWindowTitle)" }) -join '; ')"
  $new | Stop-Process -Force
} finally {
  $env:APPDATA = $oldAppData
  if ($id) { Stop-Process -Id $id -Force -EA 0 }
  Remove-Item $tmp -Recurse -Force -EA 0
}
