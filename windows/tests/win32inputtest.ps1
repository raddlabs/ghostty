# win32-input-mode (#79): ConPTY asks for DEC mode 9001, and keys then
# reach console apps as full key events. Checks what [Console]::ReadKey and
# a VT-input reader receive, on US, German and French AZERTY layouts.
param([string]$Config = "Debug")
$S = $PSScriptRoot
$k = "$S\keytest.ps1"
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-46} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Received([string[]]$out) { @($out | ? { $_ -match '^  (K U\+|V )' } | % { $_.Trim() }) }

# Chords conhost's VT parser used to drop (unbound so Ghostty doesn't take them).
$r = Received (& $k -Unbind 'ctrl+shift+a', 'ctrl+enter' -Keys @('Tab ctrl', '0xDB ctrl', 'A ctrl shift', 'Enter ctrl', 'Back ctrl'))
Check "unbound Ctrl+Tab" $r[0] 'K U+0000 [.] Tab Control'
Check "Ctrl+[" $r[1] 'K U+001B [.] Oem4 Control'
Check "unbound Ctrl+Shift+A" $r[2] 'K U+0001 [.] A Shift+Control'
Check "unbound Ctrl+Enter" $r[3] 'K U+000A [.] Enter Control'
Check "Ctrl+Backspace" $r[4] 'K U+007F [] Backspace Control'

# Everyday keys are unchanged.
$r = Received (& $k -Keys @('A', 'A shift', 'A ctrl', 'A alt', 'Enter', 'Escape', 'Back', 'Tab shift', 'Space ctrl', 'Up', 'F5'))
Check "everyday keys" ($r -join ' | ') ('K U+0061 [a] A None | K U+0041 [A] A Shift | K U+0001 [.] A Control | K U+0061 [a] A Alt | ' +
  'K U+000D [.] Enter None | K U+001B [.] Escape None | K U+0008 [.] Backspace None | K U+0009 [.] Tab Shift | ' +
  'K U+0020 [ ] Spacebar Control | K U+0000 [.] UpArrow None | K U+0000 [.] F5 None')

# Apps that read VT input (vim, ssh, WSL) get conhost's re-encoding.
$r = Received (& $k -Echo vtkeys.ps1 -Keys @('Up', 'A alt', 'F5', 'Tab shift', 'Space ctrl', 'A ctrl', 'Back', 'Enter', 'Delete', 'Up ctrl', 'F5 shift'))
Check "VT input" ($r -join ' ') 'V ^[[A V ^[a V ^[[15~ V ^[[Z V ^@ V ^A V ^? V ^M V ^[[3~ V ^[[1;5A V ^[[15;2~'

# Layouts: AltGr, dead keys and Ctrl+letter by the layout's letter.
$r = Received (& $k -Layout 00000407 -Keys @('Q altgr', 'E altgr', 'Number7 altgr', '0xDD', 'E', '0xDC', 'A', 'Z ctrl'))
Check "German" ($r -join ' | ') 'K U+0040 [@] Q None | K U+20AC [€] E None | K U+007B [{] D7 None | K U+00E9 [é] E None | K U+00E2 [â] A None | K U+001A [.] Z Control'
$r = Received (& $k -Layout 0000040C -Keys @('Number1', 'Number2', 'Number0 altgr', 'Number3 altgr', '0xDD', 'E', 'Z ctrl', 'W ctrl'))
Check "French AZERTY" ($r -join ' | ') 'K U+0026 [&] D1 None | K U+00E9 [é] D2 None | K U+0040 [@] D0 None | K U+0023 [#] D3 None | K U+00EA [ê] E None | K U+001A [.] Z Control | K U+0017 [.] W Control'

# A reset inside Ghostty keeps the mode (ConPTY asks only once).
$echo = ($S -replace '\\', '/') + '/keyecho.ps1'
$id = & "$S\launch.ps1" -Config $Config -AppArgs @('--keybind=ctrl+shift+a=unbind')
try {
  & "$S\gt.ps1" $id "sleep 1500" "text & '$echo'\n" "sleep 2500" "action reset" "sleep 800" "key A ctrl shift" "sleep 1000" | Out-Null
  $txt = (& "$S\gt.ps1" $id "read" | Select -Last 1 | ConvertFrom-Json).text
  Check "after reset: Ctrl+Shift+A still arrives" ([bool]($txt -match 'K U\+0001 \[\.\] A Shift\+Control')) True
} finally { Stop-Process -Id $id -Force -EA 0 }

# cmd.exe line editing: typing, history, Backspace, Esc.
$id = & "$S\launch.ps1" -Config $Config -AppArgs @('--command=cmd.exe')
try {
  & "$S\gt.ps1" $id "sleep 2000" "key E" "key C" "key H" "key O" "key Space" "key X" "key Y" "key Enter" "sleep 800" "key Up" "key Enter" "sleep 800" "key E" "key C" "key Back" "key Back" "key Escape" "key V" "key E" "key R" "key Enter" "sleep 1200" | Out-Null
  $txt = (& "$S\gt.ps1" $id "read" | Select -Last 1 | ConvertFrom-Json).text
  Check "cmd: typed command and history" ([regex]::Matches($txt, '(?m)^xy\s*$').Count) 2
  Check "cmd: Backspace/Esc then ver" ([bool]($txt -match 'Microsoft Windows \[Version')) True
} finally { Stop-Process -Id $id -Force -EA 0 }

# Releases and lone modifiers are sent now, but they aren't keypresses: an
# exited terminal stays open for them, and they don't clear a selection.
$id = & "$S\launch.ps1" -Config $Config -AppArgs @('--wait-after-command=true', '"--command=cmd.exe /c exit 0"')
try {
  & "$S\gt.ps1" $id "sleep 2000" "key Shift" "key A up" "key Enter up" "sleep 1000" | Out-Null
  Check "exited: lone Shift and releases keep it open" ($null -ne (Get-Process -Id $id -EA 0)) True
  & "$S\gt.ps1" $id "key A" "sleep 1500" | Out-Null
  Check "exited: a keypress closes it" ($null -eq (Get-Process -Id $id -EA 0)) True
} finally { Stop-Process -Id $id -Force -EA 0 }

$id = & "$S\launch.ps1" -Config $Config
try {
  & "$S\gt.ps1" $id "sleep 2000" "action select_all" "sleep 300" "key A up" "key Shift" "sleep 500" | Out-Null
  $sel = (& "$S\gt.ps1" $id "selection" | Select -Last 1 | ConvertFrom-Json)
  Check "release and Shift keep the selection" ([bool]$sel.text) True
} finally { Stop-Process -Id $id -Force -EA 0 }

# Ctrl chords Windows gives no character must not type one.
$r = Received (& $k -Unbind 'ctrl+alt+a' -Keys @('A ctrl alt', 'Number1 ctrl', 'Number2 ctrl shift'))
Check "Ctrl+Alt+A, Ctrl+1, Ctrl+Shift+2: no text" ($r -join ' | ') 'K U+0000 [.] A Alt+Control | K U+0000 [.] D1 Control | K U+0000 [.] D2 Shift+Control'
$results
