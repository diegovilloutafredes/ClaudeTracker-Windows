---
name: run-app
description: Build, launch and check the ClaudeTracker Windows tray app from a terminal — show its popover, read and capture only the app's own windows, press its buttons through UI Automation, hover and click with the real pointer where that is not enough, read it as a screen reader is handed it, walk every surface in another language, reach the tray icon from the keyboard, run its setup and uninstaller as a person would, test launch at sign-in and updates without a release, cut it off from the network to test recovery, measure where its popover stands against the taskbar (and place it as if the taskbar were on another edge), measure its memory, and find its logs and data. Use when asked to run the app, see a UI change, or confirm something works in the real app rather than in tests.
---

# Running and checking the Windows app

The app is a tray app with no main window, so "run it and look" needs a few tricks. All of
them below were used to verify the first build (spec CT-001). Paths are relative to the
repo root.

## Build and launch

```powershell
$dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe"   # or plain `dotnet` if it is on PATH
Get-Process ClaudeTracker -ErrorAction SilentlyContinue | Stop-Process -Force   # the build fails while the exe is locked
& $dotnet build
$exe = "src\ClaudeTracker.App\bin\Debug\net10.0-windows\ClaudeTracker.exe"
Start-Process $exe
```

- **Launching shows the popover**, in the corner beside the tray. Launching again while it
  runs starts no second copy: the running one shows its popover. That is the way to bring
  the popover back from a terminal — the tray icon sits in Windows 11's overflow menu.
- The popover hides when it loses focus, and after 8 seconds if it never had it — which
  is always the case for a copy started from a terminal tool. Launch again right before
  looking at it.
- `--background` starts the app without showing anything (what the launch-at-login entry
  will pass).
- `--full-host-page` hosts the hidden browser on the full claude.ai page instead of the
  light one, for comparing the two (`shared/DIVERGENCES.md` row 4). The log says so at start.
- `--no-focus` shows the popover without asking for the keyboard focus, as when Windows
  refuses it. Expect it to leave by itself 8 seconds later unless the pointer is on it.
  It is also the considerate way to look at the popover while the user is typing elsewhere.
- `--taskbar-edge top` (or `left`, `right`, `bottom`) places the popover and the toasts as
  if the taskbar were on that edge, without moving it: the log says so at start. Expect the
  popover under the top edge in the Mac's arrangement (tab bar above the content), or in
  the bottom corner beside a side edge with the tab bar under the content.
- `--page-heap` logs, once a minute, what the hidden page holds ("page heap: js 700 of
  1024 KB, engine objects … KB, buffers … KB"). Expect the numbers to climb and, every 30
  minutes, to fall back when the app has the page collect its garbage. A floor that rises
  from one collection to the next would be memory that is really held.
- `--reset-once` treats the second poll as a reset of the 5-Hour window: about ten seconds
  after launch the log says "window reset detected: five_hour" and, with the default
  settings, a toast shows for three seconds.
- `--pace-alert-always` counts any pace as worth a warning, whatever the minutes chosen and
  however near the window's reset (without it a window that resets first never warns). With
  "Notify when approaching limit" on (its toast is on unless it was switched off) one pace
  toast appears once the usage number has moved (a pace needs two different readings), and
  only one however long it runs.
- `--challenge-once` treats the first fetch as challenged by Cloudflare, which a test cannot
  provoke for real. Expect in the log: "Cloudflare challenged a fetch from the light host
  page — switching to the full claude.ai page", then usage within seconds, and a browser
  about 190 MB heavier (`soak.ps1 -Samples 1`).

## Look at it without capturing the user's screen

`look.ps1` prints every text and button in the app's visible windows, saves a picture of
each, and tails the log. The picture is the window drawing itself (`picture.ps1`,
`PrintWindow`): nothing is copied from the screen, so it shows the window even when
something stands in front of it, and never what that something is.

```powershell
Start-Process $exe; Start-Sleep -Milliseconds 900     # show the popover
powershell -NoProfile -ExecutionPolicy Bypass -File .claude\skills\run-app\look.ps1 -Tag signed-in
```

Reading the printed text is usually enough; read the PNG when layout or colour matters
(one per window: `%TEMP%\claudetracker-<tag>-<window name>.png`). Window names: the popover is `Claude Tracker`, the sign-in
window `Sign in to Claude` (translated when Windows' display language is Spanish). An open
menu is a window of its own, which its owner does not draw: it gets a picture to itself
(`claudetracker-<tag>-popup-1.png`).

**Never picture the app by copying the screen at a window's rectangle.** With anything in
front of the window, that is a picture of whatever is in front: on the user's PC, their own
windows. In a script of your own, dot-source `picture.ps1` and call `Save-WindowPicture`:
it gives no picture rather than fall back to the screen. Two
scripts still copy the screen, because what they picture is not a window of the app:
`tray.ps1` (the icon's own square of the taskbar) and `wizard.ps1` (the setup's window, at
its rectangle). Run those only on a screen with nothing of the user's in the way, and look
at what they saved before keeping it.

Toasts are windows of the app too, named by their title ("Claude Usage Reset",
"Approaching usage limit"). They last seconds: to catch one, poll for it every half second
rather than looking once. "Test" in Settings raises one on demand.

## Press a button

```powershell
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$p = Get-Process ClaudeTracker | Select-Object -First 1
$root = [System.Windows.Automation.AutomationElement]::RootElement
$mine = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ProcessIdProperty), $p.Id
$buttons = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), ([System.Windows.Automation.ControlType]::Button)
foreach ($window in $root.FindAll([System.Windows.Automation.TreeScope]::Children, $mine)) {
    $b = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $buttons) | Where-Object { $_.Current.Name -eq "Quit" }
    if ($b) { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
}
# close a window the way the user would:
# $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
```

"Quit" this way is the clean exit (it closes the browser processes too). The popover must
be visible for its buttons to be found.

Two things about windows that ask a question (Settings' rename and remove):

- **They sit under their owner in the automation tree**, not beside it. Look for them among
  the Settings window's descendants of type Window, not among the app's top-level windows.
- **Close one before pressing anything else, and close it by its own close box**
  (`WindowPattern.Close()`), which is Cancel. Never press "Remove" on the user's own
  account: it deletes the session. Removal is tested on a second, throwaway sign-in.

## What a screen reader is handed, and every surface in another language

```powershell
$skill = ".claude\skills\run-app"
powershell -NoProfile -ExecutionPolicy Bypass -File $skill\reader.ps1 -Popover -WatchSeconds 25   # the popover (and any other window showing)
powershell -NoProfile -ExecutionPolicy Bypass -File $skill\walk.ps1 -Language es-CL -Tag es       # every surface, pictured, in Spanish
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" run --project $skill\listen -- 12            # headings, and what is announced in the next 12 s
powershell -NoProfile -ExecutionPolicy Bypass -File $skill\tray.ps1 -Activate                    # the tray icon, from the keyboard
```

- `reader.ps1` lists each window's elements in the order a screen reader meets them, with
  what each says about itself, then what is wrong: something that can be pressed and has no
  name, a symbol in a name, a slider that does not say its value in words. With
  `-WatchSeconds` it reads twice and says which elements were replaced meanwhile — it must
  say none: a screen reader on a replaced element is thrown back to the top of the window.
  A button's caption listed under the button is the button, and is left out.
- `listen` is a small program, not a script: headings and announcements are only visible
  through UI Automation's COM face. Press "Test" in Settings while it listens and it prints
  the toast's announcement.
- `tray.ps1` types into the user's session (Win+B, arrows, Enter): it runs only while they
  are away, and presses Enter on two things only, each checked by name first — the arrow for
  hidden icons, and the app's own icon. Its picture is of the icon alone.
- `walk.ps1` finds controls by the names they have in the code (their automation ids), so
  it works in any language; with `-Language` it restarts the app in that language first.
  **Look at its pictures**: a text cut off, or one run under its neighbour, shows nowhere
  else. A picture is what the window draws, whole, wherever it stands: a window grown off
  the screen or standing under the taskbar looks right in it. Where a window stands is in
  what `look.ps1` prints (`bottom=`) and in `fit.ps1`. It never opens the removal question,
  and puts back the switches it flips.
- Prefer automation ids to names in your own scripts too: `SettingsLink`, `QuitLink`,
  `AddAccountButton`, `ResetTestButton`, `popover-tab-0`, `chart-range-2`, `ChartContent`,
  and every `x:Name` in the XAML.
- None of this is Narrator having been listened to. Do not switch Narrator on: it talks
  aloud on the user's PC.

## What only the real pointer can do

UI Automation cannot hover, and its "press" does not close a menu that stays open while its
ticks are changed. `pointer.ps1` moves the real pointer onto one element of the app, hovers
or clicks, prints what the window (and any open menu or tooltip) says, and puts the pointer
back:

```powershell
$pointer = ".claude\skills\run-app\pointer.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File $pointer -Control "Utilization" -Type Image -At 0.7                # rest on the first chart, 70 % across
powershell -NoProfile -ExecutionPolicy Bypass -File $pointer -Id ChartContent -Action click -Picture menu             # open the charts' menu, picture it (by id: any language)
powershell -NoProfile -ExecutionPolicy Bypass -File $pointer -Control "Pace" -Type MenuItem -Action click -MinIdleSeconds 0   # tick an item; the menu stays
powershell -NoProfile -ExecutionPolicy Bypass -File $pointer -Control "Claude Tracker" -Type Text -Action click -MinIdleSeconds 0   # a click on the title closes it
```

- **It borrows the user's pointer, so it refuses to run while they are at the PC**: nothing
  happens unless the last key or mouse input is at least `-MinIdleSeconds` old (20 by
  default). Its own moves count as input, so the calls that follow the first pass
  `-MinIdleSeconds 0` — only after the first one has run. Tell the user afterwards.
- **Never cut its output short with `Select-Object -First`**: that ends the script before
  it has put the pointer back. Filter with `Where-Object` instead.
- **Always close a menu you opened**, with a click on the popover's title: an error in the
  middle of a script otherwise leaves it open on the user's screen.
- Hovering a chart sets every chart's figures to the reading there ("@ 8%  12:26  pk …");
  hold still for a poll or two and they must not change back.

**Read what UI Automation says, then look at the picture too.** They can disagree: the
charts' menu once read "5-Hour, 7-Day, Utilization…" to UI Automation while every label was
drawn as an empty box (it had taken the symbol font of the button it hangs from).
`pointer.ps1` pictures the window with the menu open over it, each drawing itself and put
where it stands; `look.ps1` gives the menu a picture of its own. Seen with the charts' menu;
a tooltip is a window of the same kind, and has not been pictured this way yet.

## The installed copy, the setup, the uninstaller

The user may have the app installed (`%LocalAppData%\Programs\ClaudeTracker`). That copy and
one in a build folder share one single-instance lock and one set of data, so only one runs:
`ClaudeTracker.exe --quit` (either copy's exe) closes whichever is running. **When you are
done, leave the installed copy running** (`ClaudeTracker.exe --background`), or the user's
tray icon is simply gone. Launch at sign-in and installing updates exist only in an
installed copy: test those there, not in `bin\Debug`.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1                       # artifacts\ClaudeTracker-Setup.exe
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 9.0.0 -OutputDir $env:TEMP\ct-900   # a "newer release" to upgrade to

$wizard = ".claude\skills\run-app\wizard.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File $wizard -Program artifacts\ClaudeTracker-Setup.exe -Tag setup        # as a person would: every page, every button
powershell -NoProfile -ExecutionPolicy Bypass -File $wizard -Program "$env:LOCALAPPDATA\Programs\ClaudeTracker\unins000.exe" -Tag uninstall
powershell -NoProfile -ExecutionPolicy Bypass -File .claude\skills\run-app\setup-run.ps1                                 # as an update runs it: silently, and says what happened
```

- `wizard.ps1` prints each page's text and pictures it, and presses Next, Install, Finish,
  Yes and OK — never Cancel, Back or No. Inno Setup's controls show to UI Automation as
  panes that cannot be "invoked", so it sends them the message a click sends.
- **Back the user's data up first** (`%AppData%\ClaudeTracker`, and
  `%LocalAppData%\ClaudeTracker\WebView2` with the app closed): neither the setup nor the
  uninstaller touches it, and a mistake in the script is how that would stop being true.
  Afterwards compare: the three JSON files byte for byte, and the browser profile's
  `Cookies` still there.
- After an uninstall, check that these are gone: the folder, the Start menu shortcut
  (`%AppData%\Microsoft\Windows\Start Menu\Programs\ClaudeTracker.lnk`), the apps-list key
  (`HKCU\…\Uninstall\{5E0B5C2D-…}_is1`), and both sign-in values (next section).
- `/WebView2=force` makes the setup run Microsoft's WebView2 installer even though the
  runtime is there: it shows the step is wired, not that the install works.
- **`Start-Process -Wait` on a setup never returns**: it waits for the app the setup
  starts as well. Use `-PassThru` and `.WaitForExit()`.
- `setup-run.ps1` runs the setup with the updater's own arguments and reports its exit code,
  its log, whether the app is back, and whether the folder, the apps-list entry and the
  sign-in entry are whole. Three things to see with it:
  - plain: exit code 0, "asking it to quit through its signal", the app back with
    `--background`. With a `bin\Debug` copy running instead of the installed one, the same:
    the signal reaches whichever copy runs.
  - `-HoldFile "$env:LOCALAPPDATA\Programs\ClaudeTracker\ClaudeTracker.Core.dll"`: the setup
    closes the app, cannot replace that file, and stops — exit code 5, "Rolling back
    changes", "Setup stopped after it had closed ClaudeTracker: starting it again", and
    the app running again. **If it is not running, start it yourself.**
  - `-HoldFile <the setup file itself>`: what the updater does with a setup it has checked
    (it keeps it open for reading until it has run). Exit code 0.
- `uninstall-refused.ps1` holds the app's mutex and runs the uninstaller: it must give up
  after 20 seconds with exit code 1 and leave everything where it was.

## Launch at sign-in

Two values under `HKCU\Software\Microsoft\Windows\CurrentVersion`: `Run\ClaudeTracker`
(the command) and `Explorer\StartupApproved\Run\ClaudeTracker` (Windows' note that the user
switched the entry off: first byte odd). `startup-apps.ps1` flips the switch in Windows' own
Settings > Apps > Startup, as a person would, and closes Settings again:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .claude\skills\run-app\startup-apps.ps1 -Set off   # or on, or read
```

Then open the app's Settings (it looks again each time it opens) or restart the app: its
switch must follow, and it must not write the entry back. To see what a sign-in does
without signing out, run the entry's own command line: the app must start with no window.

## Updates without a release

`feed.ps1` serves a stand-in for the repo's releases from this PC, and `watch-update.ps1`
restarts the **installed** copy against it and reports the toasts, the log, the popover's
banner, the Settings row and what was saved:

```powershell
$skill = ".claude\skills\run-app"
powershell -NoProfile -ExecutionPolicy Bypass -File $skill\feed.ps1 -Kind signed-badly -Setup $env:TEMP\ct-900\ClaudeTracker-Setup.exe
powershell -NoProfile -ExecutionPolicy Bypass -File $skill\watch-update.ps1          # ~35 s: found, counted down, downloaded, refused
# ... -Kind unsigned (a link only, nothing downloaded), missing-file ("Couldn't download the update"),
#     odd-address (the setup given as a file on this PC: a link only, nothing fetched), none
& "$env:LOCALAPPDATA\Programs\ClaudeTracker\ClaudeTracker.exe" --quit
python $skill\update-reset.py                                                      # ALWAYS, with the app closed
powershell -NoProfile -ExecutionPolicy Bypass -File $skill\feed.ps1 -Kind stop
```

- Expect, for a badly signed release: "Update available — v9.0.0 found — installing in
  ~10s" eleven seconds after start, "update: v9.0.0 is available; installing it (automatic
  attempt 1 of 3)" and then "update failed (v9.0.0, automatic attempt 1 of 3): Update
  signature is invalid" in the log, "Download" in the banner and in Settings, and the
  running version unchanged.
- **An attempt is counted when it is set off, not when it fails** (`failedInstallCount` in
  the settings, saved before the countdown). Each restart sets off the next; quit the app
  during the countdown and that one still counts. The third that fails shows one "Update
  failed" toast, and the fourth start tries nothing, with "Install" there to press.
- After a failure that was not about the signature (`missing-file`), the button says
  "Install" and pressing it tries again: "update failed (v9.0.0, asked for by hand)". A try
  by hand is not counted.
- `odd-feed.py` is a feed whose download stalls, or is larger than any setup of this app:
  its first lines say how to run it and what to expect.
- `wake.ps1` tells the app alone that the PC woke up and that the clock changed, against a
  feed nobody serves: the check on waking must be made again a minute later.
- `answer-feed.py` is a feed that answers as it is told, for the line a finished check
  leaves beside "Check for Updates" (CT-014): a list with nothing newer, a 403, a page that
  is not a list, an empty list. Its first lines say how to run it and what to expect. A
  copy from a build folder will do: nothing is installed.
- **Run `update-reset.py` when done.** A `lastNotifiedUpdateVersion` of 9.0.0 left in the
  user's settings would keep the real 9.0.0 from ever being announced or installed by
  itself. Run it with `autoUpdate` after its name if you switched that off for a test.
- The stand-in is v9.0.0 because it must be newer than the installed copy, which has taken
  real releases since 2026-10-29 (v0.2.0 onwards); a 9.0.0 left in the settings can only
  ever hold back a real 9.0.0.
- Nothing here can be signed with the release key, so the stand-in cannot show the app
  accepting an update; a real release does (0.1.0 to 0.2.0 on 2026-10-29, CT-005).
  `feed.ps1` says how to serve one signed on the Mac.
- Do not press "Download": it opens the user's browser.

## Where the popover stands, and whether it fits

`fit.ps1` measures the popover on screen against the taskbar: the edge the taskbar is on
and whether it hides itself, how far the popover is from the strip the taskbar shows in
(it must say CLEAR, by the 12 pixels of the gap), where the tab bar and the Charts tab's
range picker and content button are, how tall the list of charts is, and what stands
around the list.

```powershell
Start-Process $exe; Start-Sleep -Milliseconds 1200
powershell -NoProfile -ExecutionPolicy Bypass -File .claude\skills\run-app\fit.ps1              # -Scale 1.5 with the popup size at 150 %
```

- **The controls must not move.** Measure, select the other tab or switch a chart off
  through UI Automation (`SelectionItemPattern` on `popover-tab-1`, `TogglePattern` on an
  item of the content menu — put it back), and measure again without showing the popover
  anew: the lines for the tab bar and the two controls must be the same, while the
  popover's top (above a taskbar at the bottom) is not. A showing lasts 8 seconds from a
  terminal: do both measurements inside one.
- **The other edges without moving the taskbar:** start the app with `--taskbar-edge top`
  (or `left`, `right`) and measure the same way. Launching again shows the popover where
  the tray is; a press on the icon, which centres it on the pointer, needs a person. Read
  the rectangles then, not the line that says CLEAR: `fit.ps1` measures against the
  taskbar where it really is. With `--reset-once` as well, a reset toast appears ten
  seconds in without Settings being opened, which would take the keyboard: it must stand
  in the same corner, and move past the popover when that is shown.
- **Where it would go, with no window at all:** `Taskbar.Find` is the app's own reading of
  the taskbar, and can be asked from a throwaway console project that references the built
  `ClaudeTracker.dll` and `ClaudeTracker.Core.dll` (it is internal: call it through
  reflection, with null for "no press", after setting `Taskbar.Pretend` for another edge),
  then `PopoverPlacement.Place` on what it gives. That is how all four edges were checked
  while a game was in front. It says where the popover would be held, not that it gets there.
- **The list's limit:** set `popupScale` to 1.5 and `selectedTab` to 1 in the settings with
  the app closed, start it with a feed that offers an update (`odd-address` installs
  nothing), and measure with `-Scale 1.5` before and after the banner appears ten seconds
  in: the list must get shorter by the banner's height and the popover stay as tall as it
  was, inside the screen. Put the two settings back.
- **The screen is not always the same screen.** A game in full screen at another
  resolution changes the screen's size under the app (here it was 3840 × 2160 at one
  opening and 2560 × 1440 ten seconds later), and every number measured is in the pixels
  of the moment. `busy.ps1` gives the size as it is now.
  The app's log says what it found at each change: "popover: the taskbar is on the bottom
  edge, with room beside it from 0,0 to 2560,1396".

## Cut the app off from the network

Do not switch the PC's network off — that also cuts whatever session is running the check.
Cut only the app's browser: WebView2 reads extra browser arguments from an environment
variable, and `tunnel.py` is a loopback tunnel that passes traffic through untouched (TLS
stays end to end) until it is killed.

```powershell
$py = "$env:LOCALAPPDATA\Programs\python-embed\python.exe"   # or any Python 3
$tunnel = Start-Process $py -ArgumentList ".claude\skills\run-app\tunnel.py", "38917" -WindowStyle Hidden -PassThru
$env:WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS = "--proxy-server=http://127.0.0.1:38917"
Start-Process $exe                                    # this copy's browser now goes through the tunnel
Remove-Item Env:\WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS
Stop-Process -Id $tunnel.Id -Force                    # network off: open connections drop, new ones are refused
# ... look: the last rows under "Network error: Couldn't reach claude.ai (retry in 20s)"
$tunnel = Start-Process $py -ArgumentList ".claude\skills\run-app\tunnel.py", "38917" -WindowStyle Hidden -PassThru   # network back
# ... look again after the retry delay: the rows alone, and "poll: next in …" in the log
```

Launch with the tunnel stopped to test starting offline. `%TEMP%\claudetracker-tunnel.log`
lists the hosts that went through, which proves the browser used it. Quit the app and start
it normally afterwards: the variable applies to the whole life of that copy's browser.

What this does not exercise: Windows' own offline detection, DNS failures, and a changed
address on reconnect (`shared/TESTING.md`, known debt).

## Take the browser engine away

To see what the app does on a PC without WebView2, point one launch at an empty folder:

```powershell
$env:WEBVIEW2_BROWSER_EXECUTABLE_FOLDER = (New-Item -ItemType Directory -Force "$env:TEMP\without-webview2").FullName
Start-Process $exe
Remove-Item Env:\WEBVIEW2_BROWSER_EXECUTABLE_FOLDER
```

Expect "Microsoft Edge WebView2 is missing on this PC. Install it from Microsoft and try
again. (retry in 20s)" in the popover, and retries in the log — not an endless "Loading…".
Nothing is written to the browser profiles in this state.

## Leave a browser profile behind

Make a folder `WV2Profile_acct-<any 32 hex digits>` beside the real profiles (see the
table below) with the app stopped, then launch. The log must say "deleting orphaned
browser profile acct-…", the folder must go, and the signed-in profile must stay.

## Measure memory

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .claude\skills\run-app\soak.ps1                                # 9 minutes
powershell -NoProfile -ExecutionPolicy Bypass -File .claude\skills\run-app\soak.ps1 -Samples 13 -EverySeconds 300  # an hour
```

One line per sample: the app's private memory, and its browser's, split by process kind;
then everything the app logged meanwhile (errors, Cloudflare challenges, poll changes).
Compare like with like: the minutes after a sign-in are not the steady state. With the
sign-in window's page just drawn, the browser measured about 110 MB more than it did after
the next launch.

## The tray icon

The icon is drawn by `TrayIcon.Render` (private). To judge it by eye, call it through
reflection from a throwaway console project that references the built `ClaudeTracker.dll`,
and paint the results enlarged on taskbar-coloured tiles (dark `#202020`, light `#F3F3F3`)
at 16, 20, 24 and 32 pixels. At 16 pixels three digits ("100") are the hard case.

## Where its state lives

| What | Where |
|---|---|
| Log | `%LocalAppData%\ClaudeTracker\Logs\claudetracker.log` |
| Settings, roster, chart history | `%AppData%\ClaudeTracker\settings.json`, `accounts.json`, `history-<id>.json` |
| Browser profiles (one per account) | `%LocalAppData%\ClaudeTracker\WebView2\EBWebView\WV2Profile_acct-<id>` |

Its browser processes are the `msedgewebview2.exe` whose command line contains
`ClaudeTracker\WebView2`; signed out there are none.

## Limits

- **Never sign in for the user or type credentials.** Anything past the sign-in page needs
  the user at the keyboard; ask them to sign in, then read the log and look at the popover.
- These files are the user's real app data once they have signed in. Don't delete them to
  "start clean" without asking.
- Showing the popover takes the keyboard focus for a moment. Don't do it in a loop while
  the user is working.
- **Run `busy.ps1` before putting any window on the screen**, and again before each later
  round: it says when a game, a video or a presentation is in full screen (exit code 1).
  The popover is always on top — it showed over a game in full screen once, which nobody
  wants in the middle of a match, and that can throw the game out of full screen. While
  it says BUSY, do what needs no screen, and leave what does for later or for the user.
