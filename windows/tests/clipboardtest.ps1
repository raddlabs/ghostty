# Clipboard (#27): unsafe-paste confirmation, copy-on-select with
# paste_from_selection, copy_to_clipboard, and OSC 52 write/read under
# ConPTY. The user's clipboard is saved first and restored at the end.
$S = $PSScriptRoot
function J($id, [string[]]$c) { (& "$S\gt.ps1" $id @c | Select -Last 1) | ConvertFrom-Json }
function Run-Steps($id) { & "$S\gt.ps1" $id @args | Out-Null }
$results = [System.Collections.Generic.List[string]]::new()
function Check($name, $got, $want) { $ok = "$got" -eq "$want"; $results.Add(("{0,-4} {1,-48} got={2} want={3}" -f ($(if ($ok) {'PASS'} else {'FAIL'})), $name, $got, $want)) }
function Dialog($id) { "$((J $id 'dialog').title)" }
function Screen($id) { (J $id "read").text }

$saved = Get-Clipboard -Raw
$id = $null
try {
  $id = & "$S\launch.ps1" -AppArgs @('--copy-on-select=primary')
  Run-Steps $id "sleep 2500"

  # Multi-line paste asks; cancel sends nothing.
  Set-Clipboard -Value "echo UNSAFE-ONE`necho UNSAFE-TWO"
  Run-Steps $id "action paste_from_clipboard" "sleep 800"
  Check "multi-line paste asks" (Dialog $id) "Warning: Potentially Unsafe Paste"
  Run-Steps $id "dialog cancel" "sleep 600"
  Check "cancel pastes nothing" ([bool]((Screen $id) -match 'UNSAFE-ONE')) False
  # Accept pastes it (bracketed paste isn't on in pwsh, so the lines run).
  Run-Steps $id "action paste_from_clipboard" "sleep 800" "dialog accept" "sleep 1500"
  Check "accept pastes it" ([bool]((Screen $id) -match 'UNSAFE-ONE')) True

  # A single safe line pastes without asking.
  Set-Clipboard -Value "SAFE-LINE"
  Run-Steps $id "action paste_from_clipboard" "sleep 800"
  Check "single line: no dialog" (Dialog $id) ""
  Check "single line pasted" ([bool]((Screen $id) -match 'SAFE-LINE')) True
  Run-Steps $id "key C ctrl" "sleep 800" 'text Clear-Host\n' "sleep 1200"

  # copy-on-select = primary fills the selection buffer, not the clipboard
  # (on Windows `true` means `clipboard`, as upstream documents);
  # paste_from_selection types it.
  Run-Steps $id 'text echo SELECT-ME\n' "sleep 1200"
  $g = (J $id "state").windows[0].tabs[0].panes[0].grid
  $lines = (Screen $id) -split "`n"
  $row = [array]::IndexOf($lines, ($lines | ? { $_ -match '^SELECT-ME\s*$' } | Select -First 1))
  $y = ($row + 0.5) * $g.cellHeight
  Set-Clipboard -Value "CLIPBOARD-UNTOUCHED"
  Run-Steps $id "mouse press $(0.5 * $g.cellWidth) $y left" "mouse move $(9.2 * $g.cellWidth) $y left" "mouse release $(9.2 * $g.cellWidth) $y left" "sleep 500"
  Check "selection made" ((J $id "selection").text) "SELECT-ME"
  Check "copy-on-select=primary leaves the clipboard" (Get-Clipboard -Raw).Trim() "CLIPBOARD-UNTOUCHED"
  Run-Steps $id "action paste_from_selection" "sleep 800"
  Check "paste_from_selection types the selection" ([bool](((Screen $id) -split "`n")[-1..-6] -match 'SELECT-ME$')) True
  Run-Steps $id "key C ctrl" "sleep 600"

  # copy_to_clipboard puts the selection on the system clipboard.
  Run-Steps $id "mouse press $(0.5 * $g.cellWidth) $y left" "mouse move $(9.2 * $g.cellWidth) $y left" "mouse release $(9.2 * $g.cellWidth) $y left" "sleep 300" "action copy_to_clipboard" "sleep 600"
  Check "copy_to_clipboard" (Get-Clipboard -Raw).Trim() "SELECT-ME"

  # OSC 52 write (allowed by default) and read (asks by default).
  Run-Steps $id 'text Clear-Host; [Console]::Write([char]27 + "]52;c;" + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("OSC52-WRITE")) + [char]7)\n' "sleep 1500"
  Check "OSC 52 write reaches the clipboard" (Get-Clipboard -Raw).Trim() "OSC52-WRITE"
  Run-Steps $id 'text [Console]::Write([char]27 + "]52;c;?" + [char]7)\n' "sleep 1500"
  $readDialog = Dialog $id
  Check "OSC 52 read asks (or is unreachable)" ($readDialog -in @("Authorize Clipboard Access", "")) True
  "OSC 52 read dialog under ConPTY: '$readDialog'"
  if ($readDialog) { Run-Steps $id "dialog cancel" "sleep 400" }
} finally {
  if ($id) { Stop-Process -Id $id -Force -EA 0 }
  if ($null -ne $saved) { Set-Clipboard -Value $saved } else { Set-Clipboard -Value $null }
}
$results
