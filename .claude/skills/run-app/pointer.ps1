param(
    [string]$Control = "",
    [string]$Id = "",
    [string]$Type = "",
    [string]$Window = "Claude Tracker",
    [ValidateSet("hover", "click")] [string]$Action = "hover",
    [double]$At = 0.5,
    [int]$HoldMilliseconds = 900,
    [string]$Picture = "",
    [string]$OutDir = $env:TEMP,
    [int]$MinIdleSeconds = 20,
    [switch]$Stay
)
# Hovers or clicks one element of the app with the real pointer, for what UI Automation cannot
# do: a chart's pointer mark, a tooltip, a menu that stays open while its ticks are changed.
#
#   -Control "Utilization" -Type Image -At 0.7            rest on the first utilization chart, 70 % across
#   -Control "Chart content" -Action click -Picture menu  open the charts' menu and picture it
#   -Control "Pace" -Type MenuItem -Action click          tick an item of the menu that is open
#   -Control "Claude Tracker" -Type Text -Action click    click the popover's title: closes a menu
#   -Id ChartContent -Action click -Picture menu          the same button by the name it has in the code,
#                                                         which is the same in every language
#
# It borrows the user's pointer, so it refuses to run while they are at the PC (-MinIdleSeconds;
# its own moves count as input, so a second call needs a lower number) and puts the pointer
# back where it was unless -Stay. Prints what the window says afterwards.
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type -ReferencedAssemblies System.Drawing @"
using System; using System.Runtime.InteropServices;
public static class AppPointer {
  [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X; public int Y; }
  [StructLayout(LayoutKind.Sequential)] public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
  [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
  [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
  public static uint IdleMs() { var i = new LASTINPUTINFO(); i.cbSize = 8; GetLastInputInfo(ref i); return (uint)Environment.TickCount - i.dwTime; }
  // A move the window is told about: placing the pointer alone does not always send one.
  public static void MoveTo(int x, int y) { SetCursorPos(x, y); mouse_event(1, 1, 0, 0, UIntPtr.Zero); mouse_event(1, -1, 0, 0, UIntPtr.Zero); }
  public static void Click(int x, int y) { MoveTo(x, y); System.Threading.Thread.Sleep(120); mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero); }
}
"@
. (Join-Path $PSScriptRoot "picture.ps1")
$idle = [AppPointer]::IdleMs()
if ($idle -lt $MinIdleSeconds * 1000) { "THE USER IS AT THE PC (last input $idle ms ago): leaving the pointer alone"; exit 3 }

$AE = [System.Windows.Automation.AutomationElement]
$Tree = [System.Windows.Automation.TreeScope]
$app = Get-Process ClaudeTracker -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $app) { "app not running"; exit 1 }
if ($Window -eq "Claude Tracker") { Start-Process $app.Path; Start-Sleep -Milliseconds 1100 }   # shows the popover
$mine = New-Object System.Windows.Automation.PropertyCondition ($AE::ProcessIdProperty), $app.Id
function Tops { @($AE::RootElement.FindAll($Tree::Children, $mine) | Where-Object { $_.Current.BoundingRectangle.Width -gt 1 }) }
function Kind($Element) { $Element.Current.ControlType.ProgrammaticName -replace 'ControlType\.', '' }

if (-not $Control -and -not $Id) { "say which element: -Control <its name> or -Id <its automation id>"; exit 1 }
$top = Tops | Where-Object { $_.Current.Name -like $Window } | Select-Object -First 1
if (-not $top) { "no window like '$Window'"; exit 1 }
$target = $null
foreach ($e in $top.FindAll($Tree::Subtree, [System.Windows.Automation.Condition]::TrueCondition)) {
    $named = if ($Id) { $e.Current.AutomationId -eq $Id } else { $e.Current.Name -eq $Control }
    if ($named -and (-not $Type -or (Kind $e) -eq $Type)) { $target = $e; break }
}
if (-not $target) { "no '$Control$Id' $Type in '$($top.Current.Name)'"; exit 1 }
$Control = $target.Current.Name

$old = New-Object AppPointer+POINT
[void][AppPointer]::GetCursorPos([ref]$old)
try {
    $r = $target.Current.BoundingRectangle
    $x = [int]($r.X + $r.Width * $At); $y = [int]($r.Y + $r.Height / 2)
    if ($Action -eq "click") { [AppPointer]::Click($x, $y) } else { [AppPointer]::MoveTo($x, $y) }
    Start-Sleep -Milliseconds $HoldMilliseconds
    "$Action on '$Control' at $x,$y"
    foreach ($t in (Tops)) {
        foreach ($e in $t.FindAll($Tree::Subtree, [System.Windows.Automation.Condition]::TrueCondition)) {
            $kind = Kind $e
            if ($kind -in 'Menu', 'ToolTip') { "  [$kind] $($e.Current.Name)" }
            elseif ($kind -eq 'MenuItem') {
                $toggle = $null; $mark = "   "
                if ($e.TryGetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern, [ref]$toggle)) { $mark = if ($toggle.Current.ToggleState -eq 'On') { "[x]" } else { "[ ]" } }
                "  [MenuItem] $mark $($e.Current.Name)"
            }
            elseif ($kind -eq 'Text' -and $e.Current.Name -and $t.Current.Name -eq $top.Current.Name) { "  [Text] $($e.Current.Name)" }
        }
    }
    if ($Picture) {
        # The window draws itself, and so does each menu or tooltip open over it: those are
        # windows of their own, which UI Automation lists inside their owner. Nothing is
        # copied from the screen. Windows hands them over from the top one down.
        $others = @(Tops | ForEach-Object { [IntPtr]$_.Current.NativeWindowHandle })
        $popups = @([OwnWindow]::Showing($app.Id) | Where-Object { $others -notcontains $_ })
        [array]::Reverse($popups)
        $file = Join-Path $OutDir "claudetracker-$Picture-pointer.png"
        $drawn = Save-WindowsPicture (@([IntPtr]$top.Current.NativeWindowHandle) + $popups) $file
        if ($drawn) { "  picture: $file ($($popups.Count) menu or tooltip in it)" } else { "  no picture: the window did not draw itself" }
    }
}
finally {
    if (-not $Stay) { [void][AppPointer]::SetCursorPos($old.X, $old.Y); "pointer back at $($old.X),$($old.Y)" }
}
