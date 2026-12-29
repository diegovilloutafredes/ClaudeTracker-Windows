# Pictures one window by asking it to draw itself (PrintWindow), never by copying the screen:
# a copy of the screen at the window's rectangle is a picture of whatever stands in front of
# it, which on the user's PC is the user's own windows. Dot-source it:
#
#   . (Join-Path $PSScriptRoot "picture.ps1")
#   if (Save-WindowPicture $window $file) { "  picture: $file" } else { "  no picture" }
#   Save-WindowsPicture $handles $file      # a window and the menu open over it, as one picture
#
# There is no falling back to the screen. A window that has no handle, will not draw itself or
# draws one flat colour gives no picture, and the caller says so.
Add-Type -AssemblyName System.Drawing
if (-not ("OwnWindow" -as [type])) {
    Add-Type -ReferencedAssemblies System.Drawing @"
using System; using System.Drawing; using System.Runtime.InteropServices;
public static class OwnWindow {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out RECT r);
  [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
  // Flag 2 (PW_RENDERFULLCONTENT): without it a WPF window, drawn by the graphics card, comes out black.
  public static Bitmap Draw(IntPtr window) {
    RECT r;
    if (window == IntPtr.Zero || !GetWindowRect(window, out r)) return null;
    int w = r.Right - r.Left, h = r.Bottom - r.Top;
    if (w < 2 || h < 2) return null;
    var bitmap = new Bitmap(w, h);
    bool drawn;
    using (var g = Graphics.FromImage(bitmap)) {
      var dc = g.GetHdc();
      try { drawn = PrintWindow(window, dc, 2); } finally { g.ReleaseHdc(dc); }
    }
    if (drawn && !Flat(bitmap)) return bitmap;
    bitmap.Dispose();
    return null;
  }
  // Several windows as one picture, each where it stands on the screen, the first one
  // underneath: a window with the menu or the tooltip that is open over it.
  public static Bitmap DrawTogether(IntPtr[] windows) {
    int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
    var drawn = new System.Collections.Generic.List<Bitmap>();
    var places = new System.Collections.Generic.List<RECT>();
    foreach (var window in windows) {
      var one = Draw(window);
      RECT r;
      if (one == null || !GetWindowRect(window, out r)) continue;
      drawn.Add(one); places.Add(r);
      left = Math.Min(left, r.Left); top = Math.Min(top, r.Top); right = Math.Max(right, r.Right); bottom = Math.Max(bottom, r.Bottom);
    }
    if (drawn.Count == 0) return null;
    var all = new Bitmap(right - left, bottom - top);
    using (var g = Graphics.FromImage(all))
      for (int i = 0; i < drawn.Count; i++) { g.DrawImageUnscaled(drawn[i], places[i].Left - left, places[i].Top - top); drawn[i].Dispose(); }
    return all;
  }
  delegate bool Each(IntPtr window, IntPtr unused);
  [DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr unused);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
  // Every window of a process that is showing, open menus and tooltips among them: each of
  // those is a window of its own, which its owner does not draw and which UI Automation
  // lists inside the owner, not beside it.
  public static IntPtr[] Showing(int process) {
    var found = new System.Collections.Generic.List<IntPtr>();
    EnumWindows(delegate(IntPtr window, IntPtr unused) {
      uint owner; RECT r;
      GetWindowThreadProcessId(window, out owner);
      if (owner == (uint)process && IsWindowVisible(window) && GetWindowRect(window, out r) && r.Right - r.Left > 1 && r.Bottom - r.Top > 1) found.Add(window);
      return true;
    }, IntPtr.Zero);
    return found.ToArray();
  }
  // One colour all over is a window that drew nothing, whatever PrintWindow answered.
  static bool Flat(Bitmap b) {
    int first = b.GetPixel(0, 0).ToArgb();
    int dx = Math.Max(1, b.Width / 32), dy = Math.Max(1, b.Height / 32);
    for (int y = 0; y < b.Height; y += dy)
      for (int x = 0; x < b.Width; x += dx)
        if (b.GetPixel(x, y).ToArgb() != first) return false;
    return true;
  }
}
"@
}
function Save-WindowsPicture([IntPtr[]]$Handles, [string]$File) {
    # Several windows in one picture, the first underneath.
    $bitmap = [OwnWindow]::DrawTogether($Handles)
    if (-not $bitmap) { return $false }
    $bitmap.Save($File, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    return $true
}
function Save-WindowPicture($Window, [string]$File) {
    # $Window: a UI Automation element that is a window, or a window's handle.
    $handle = if ($Window -is [IntPtr]) { $Window } else { [IntPtr]$Window.Current.NativeWindowHandle }
    $bitmap = [OwnWindow]::Draw($handle)
    if (-not $bitmap) { return $false }
    $bitmap.Save($File, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    return $true
}
