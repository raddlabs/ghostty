# Ghostty shell integration for PowerShell 7+ (pwsh) and Windows PowerShell 5.1.
#
# Ghostty loads this automatically after your profile, by starting the shell
# with `-NoExit -Command` and running this file's text as a script block (so
# execution policy, which applies to files, can't block it). To load it
# yourself (for example with `shell-integration = none`), add this to
# $PROFILE:
#
#   if ($env:GHOSTTY_RESOURCES_DIR) {
#       . "$env:GHOSTTY_RESOURCES_DIR/shell-integration/powershell/ghostty.ps1"
#   }
#
# It emits:
#   OSC 133 A/B/C/D  prompt and command marks (jump_to_prompt, no close
#                    confirmation at an idle prompt, command-finished
#                    notifications)
#   OSC 7            the working directory, as file:///C:/path
#   OSC 2            the title: the directory at the prompt, the command
#                    while it runs (feature "title")
#   DECSCUSR         a bar cursor at the prompt (feature "cursor")
# and adds $GHOSTTY_BIN_DIR to PATH (feature "path").
#
# Your own prompt function, including one set by a prompt theme, is kept: it
# is wrapped, not replaced. Keep this file compatible with Windows
# PowerShell 5.1 (no ternaries, no null-conditional operators, no "`e").

if ($global:__GhosttyState) { return }

$global:__GhosttyState = @{
    Features         = @("$env:GHOSTTY_SHELL_FEATURES" -split ',' | Where-Object { $_ })
    OriginalPrompt   = $function:prompt
    OriginalReadLine = $null
    CommandRunning   = $false
    LastHistoryId    = 0
}
$__ghosttyLast = Get-History -Count 1
if ($__ghosttyLast) { $global:__GhosttyState.LastHistoryId = $__ghosttyLast.Id }
Remove-Variable __ghosttyLast

if ($global:__GhosttyState.Features -contains 'path' -and $env:GHOSTTY_BIN_DIR) {
    $sep = [IO.Path]::PathSeparator
    if (("$env:PATH" -split [regex]::Escape($sep)) -notcontains $env:GHOSTTY_BIN_DIR) {
        $env:PATH = "$env:PATH$sep$env:GHOSTTY_BIN_DIR"
    }
}

function global:__GhosttyFileUrl([string]$Path) {
    # C:\Users\me -> file:///C:/Users/me, each segment percent-encoded.
    $p = $Path -replace '\\', '/'
    if (-not $p.StartsWith('/')) { $p = '/' + $p }
    $segments = foreach ($s in $p.Split('/')) {
        [Uri]::EscapeDataString($s).Replace('%3A', ':')
    }
    'file://' + ($segments -join '/')
}

function global:__GhosttyTitle([string]$Text) {
    # Control characters would end the OSC sequence early.
    $clean = $Text -replace '[\x00-\x1f\x7f]', ' '
    [char]27 + ']2;' + $clean + [char]7
}

function global:__GhosttyCursor([bool]$AtPrompt) {
    $features = $global:__GhosttyState.Features
    $cursor = @($features | Where-Object { $_ -like 'cursor*' })
    if ($cursor.Count -eq 0) { return '' }
    if (-not $AtPrompt) { return [char]27 + '[0 q' }
    # 5 = blinking bar, 6 = steady bar.
    $shape = 5
    if ($features -contains 'cursor:steady') { $shape = 6 }
    [char]27 + '[' + $shape + ' q'
}

function global:prompt {
    # Read the last command's status before anything here changes it.
    $ok = $?
    $code = $global:LASTEXITCODE

    $state = $global:__GhosttyState
    $esc = [char]27
    $bel = [char]7
    $out = ''

    # Without PSReadLine (Windows PowerShell under the default Restricted
    # policy can't load it) nothing sees the command start, so learn that a
    # command ran from the history instead.
    if (-not $state.OriginalReadLine) {
        $last = Get-History -Count 1
        if ($last -and $last.Id -ne $state.LastHistoryId) {
            $state.LastHistoryId = $last.Id
            $state.CommandRunning = $true
        }
    }

    if ($state.CommandRunning) {
        $exit = 0
        if (-not $ok) {
            $exit = 1
            if ($code) { $exit = $code }
        }
        $out += "$esc]133;D;$exit$bel"
        $state.CommandRunning = $false
    }

    $out += "$esc]133;A$bel"

    $location = $executionContext.SessionState.Path.CurrentLocation
    if ($location.Provider.Name -eq 'FileSystem') {
        $dir = $location.ProviderPath
        $out += "$esc]7;$(__GhosttyFileUrl $dir)$bel"
        if ($state.Features -contains 'title') {
            $shown = $dir
            if ($HOME -and $dir.StartsWith($HOME, [StringComparison]::OrdinalIgnoreCase)) {
                $shown = '~' + $dir.Substring($HOME.Length)
            }
            $out += __GhosttyTitle $shown
        }
    }

    $out += __GhosttyCursor $true
    __GhosttyWrapReadLine

    $global:LASTEXITCODE = $code
    $original = & $state.OriginalPrompt
    $global:LASTEXITCODE = $code

    # PSReadLine prints its own "> " continuation prompts; only the main
    # prompt carries the marks. Without PSReadLine there is no hook to send
    # 133;C when a command starts, so end the prompt with 133;I instead:
    # input ends at the end of the line, and what follows (the command's
    # output) counts as output.
    $end = 'B'
    if (-not $state.OriginalReadLine) { $end = 'I' }
    "$out$original$esc]133;$end$bel"
}

# PSReadLine reads the command line through PSConsoleHostReadLine: wrap it
# to mark where the command's output starts. PSReadLine may load after this
# script runs (it is imported when the interactive loop starts), so the
# prompt also tries again before every command line is read.
function global:__GhosttyWrapReadLine {
    $state = $global:__GhosttyState
    if ($state.OriginalReadLine) { return }
    if (-not (Test-Path Function:\PSConsoleHostReadLine)) { return }
    $state.OriginalReadLine = $function:PSConsoleHostReadLine

    function global:PSConsoleHostReadLine {
        $state = $global:__GhosttyState
        $line = & $state.OriginalReadLine

        $out = [char]27 + ']133;C' + [char]7
        $out += __GhosttyCursor $false
        if ($state.Features -contains 'title' -and $line.Trim()) {
            $out += __GhosttyTitle $line.Trim()
        }
        [Console]::Write($out)
        $state.CommandRunning = $true
        $line
    }
}

__GhosttyWrapReadLine
