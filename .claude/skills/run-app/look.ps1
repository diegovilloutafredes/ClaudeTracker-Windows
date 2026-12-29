param([string]$Tag = "state", [int]$LogLines = 6, [string]$OutDir = $env:TEMP)
# Prints what the app's own windows say (through UI Automation), saves a picture of each
# (the window draws itself: nothing is copied from the screen, so what stands in front of it
# stays out), and tails the app's log.
# A hidden popover is not listed: launch ClaudeTracker.exe again first, which shows it.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
. (Join-Path $PSScriptRoot "picture.ps1")
"=== $Tag @ $((Get-Date).ToUniversalTime().ToString('HH:mm:ss'))Z ==="
$p = Get-Process ClaudeTracker -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $p) { "app not running" }
else {
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $mine = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ProcessIdProperty), $p.Id
    $pictured = @()
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, $mine)) {
        $r = $w.Current.BoundingRectangle
        if ($r.Width -le 1 -or $r.Height -le 1) { continue }
        "window '$($w.Current.Name)' w=$([int]$r.Width) h=$([int]$r.Height) bottom=$([int]($r.Y + $r.Height))"
        foreach ($e in $w.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
            $kind = $e.Current.ControlType.ProgrammaticName -replace 'ControlType\.', ''
            if ($e.Current.Name -and $kind -ne 'Window') { "  [$kind] $($e.Current.Name)" }
        }
        # One picture per window: the tag, then the window's name without its punctuation.
        $picture = Join-Path $OutDir ("claudetracker-$Tag-" + (($w.Current.Name -replace '[^\p{L}\p{Nd}]+', '-').Trim('-')) + ".png")
        if (Save-WindowPicture $w $picture) { "  picture: $picture" } else { "  no picture: the window did not draw itself" }
        $pictured += [IntPtr]$w.Current.NativeWindowHandle
    }
    # An open menu or a tooltip is a window of its own: its owner's picture leaves it out, and
    # its words are listed above, inside the owner. Each gets a picture of its own.
    $popups = 0
    foreach ($handle in [OwnWindow]::Showing($p.Id)) {
        if ($pictured -contains $handle) { continue }
        $popups++
        $picture = Join-Path $OutDir "claudetracker-$Tag-popup-$popups.png"
        if (Save-WindowPicture $handle $picture) { "popup $popups (a menu, a tooltip)`n  picture: $picture" } else { $popups-- }
    }
}
"--- log ---"
Get-Content (Join-Path $env:LOCALAPPDATA "ClaudeTracker\Logs\claudetracker.log") -Tail $LogLines
