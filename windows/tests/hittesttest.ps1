# Title bar regions (#28). The menu button, the tabs and the + button must
# pass clicks through to XAML; the empty strip after the tabs must stay a
# caption (drag, Aero Snap, double-click maximise), with 1 tab and with 12.
#
# WM_NCHITTEST doesn't reflect WinUI pass-through regions (they are applied
# by the InputNonClientPointerSource window), so read the registered
# rectangles through the pipe ("regions") instead. The caption buttons are
# checked with WM_NCHITTEST, which does cover them.
$S = $PSScriptRoot
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class H { [StructLayout(LayoutKind.Sequential)] public struct R { public int L,T,Ri,B; }
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r);
[DllImport("user32.dll")] public static extern IntPtr SendMessageW(IntPtr h, uint m, IntPtr w, IntPtr l);
[DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h); }
"@
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-44} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Regions($id) { & "$S\gt.ps1" $id "regions" | Select -Last 1 | ConvertFrom-Json }
function Inside($rects, $x, $y) { [bool]($rects | ? { $x -ge $_.x -and $x -lt $_.x + $_.w -and $y -ge $_.y -and $y -lt $_.y + $_.h }) }
# The right edge of the pass-through area that starts after the menu button.
function TabsRight($g) { ($g.passthrough | ? { $_.x -gt 40 } | % { $_.x + $_.w } | Measure-Object -Maximum).Maximum }

$id = & "$S\launch.ps1" -AppArgs @('--window-show-tab-bar=always')
try {
  $h = (Get-Process -Id $id).MainWindowHandle
  $r = New-Object H+R; [H]::GetWindowRect($h, [ref]$r) | Out-Null
  $sc = [H]::GetDpiForWindow($h) / 96.0
  $y = [int](19 * $sc)
  $l = [IntPtr]((($r.T + $y) -shl 16) -bor (($r.Ri - [int](20 * $sc)) -band 0xffff))
  Check "close button hit test" ([int][H]::SendMessageW($h, 0x84, [IntPtr]::Zero, $l)) 20

  $g = Regions $id
  $w = $r.Ri - $r.L
  Check "menu button passes through" (Inside $g.passthrough ([int](24 * $sc)) $y) True
  Check "first tab passes through" (Inside $g.passthrough ([int](90 * $sc)) $y) True
  $right1 = TabsRight $g
  Check "1 tab: strip ends well before captions" ($right1 -lt $w - [int](300 * $sc)) True
  Check "1 tab: empty strip is not pass-through" (Inside $g.passthrough ($right1 + 40) $y) False

  $steps = @(); 1..11 | % { $steps += "action new_tab"; $steps += "sleep 300" }
  & "$S\gt.ps1" $id @steps "sleep 1500" | Out-Null
  Check "tabs open" (& "$S\gt.ps1" $id "state" | ConvertFrom-Json).windows[0].tabs.Count 12
  $g = Regions $id
  $right12 = TabsRight $g
  Check "12 tabs: strip grew" ($right12 -gt $right1) True
  Check "12 tabs: drag space left before captions" ($right12 -lt $w - [int](150 * $sc)) True
  Check "12 tabs: empty strip is not pass-through" (Inside $g.passthrough ($right12 + 20) $y) False
} finally { Stop-Process -Id $id -Force }
$results
