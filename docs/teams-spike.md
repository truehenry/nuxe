# nuTeams spike (Teams web on Windows Phone 10)

`src/nuTeams/` is a fork of the nuXe Windows Phone host pointed at the **school/work
Teams web app** (`https://teams.microsoft.com/`). The goal is a device test of
whether the Osmosis WebKit runtime (`OsmosisView.Runtime` 0.1.0.1, WebKitGTK 2.54.1)
can load and run new Teams on a Lumia 735 (build 14393, 1 GB RAM).

## Scope of this spike

In scope: sign-in, chats, channels, Assignments, calendar, files/attachments, GIFs.
Out of scope: calls/meetings (no WebRTC/camera/mic pipeline in Osmosis), media
playback, notifications/push, passkeys, managed-device/compliance policies.

## What differs from nuXe

- `HomeUrl` is `https://teams.microsoft.com/`; **desktop Safari (macOS, 18.6)** UA
  because Teams redirects all mobile/tablet UAs to `/v2/unsupported-browser`
  is the engine default for every view/host (Teams and `login.microsoftonline.com`).
- **No second WebKit view.** nuXe established that creating a second view kills the
  process on this phone, so `window.open` popups are refused (`lw_window_reply` with a
  NULL panel) and, when they carry an http(s) URL, that URL is loaded in the main
  view. `target=_blank` links load in the main view too; non-web schemes go to the
  system launcher. Sign-in therefore happens as a same-view redirect chain
  (`teams.microsoft.com` → `login.microsoftonline.com` → back); Back returns.
- An injected **reduced-motion** script (`.Calm`) shortens CSS animations/transitions
  and reports `prefers-reduced-motion: reduce`, to keep the single Web thread free on
  this CPU. No theme/style rewrite, no probe/splash animation, no viewport override:
  Teams' own mobile meta viewport and settings are left alone.
- The **JS-thread watchdog** from nuXe is kept (health ping `Scripts.Ping`, 12 s
  silence × 5 misses → reload current URL, memory pressure at 3 misses).
- **No startup bytecode-cache deletion** and no `lw_command("bytecode")` disable, so
  Teams' JS bytecode cache can persist across launches.
- **Auto-recovery**: load failure shows "Can't load Teams" with Retry; the watchdog
  reloads a hung view; all engine callbacks are exception-guarded.
- Branding/assets: nuTeams package (`CN=nuTeams Development`, identity
  `nuTeams.Mobile`, protocol `noteams`), purple splash with "Teams" wordmark,
  generated placeholder PNG logos. Log file: `LocalState\logs\nuTeams.log`.
- Capabilities: `internetClient`, `privateNetworkClientServer`, `location`.
  (No webcam/microphone.)

## Build and install

CI: `.github/workflows/teams-arm32.yml` (or run `./tools/build-teams-arm32.ps1` on
Windows). The artifact is `nuTeams-Phone-ARM32.zip` (`nuTeams-ARM32.appx` +
`nuTeams-Development.cer` + `OsmosisView.cer` + `Dependencies\` + `INSTALL.txt`).
Install the four dependency APPXs first, then `nuTeams-ARM32.appx`. The existing
Osmosis certificate may already be trusted from nuXe.

## What to capture on the Lumia 735

1. Does `teams.microsoft.com` load under the desktop-Safari UA, or is there an
   unsupported-browser wall? Note console lines (`[con]`) and last `[nav]` lines.
2. Sign in with the school account (`login.microsoftonline.com` redirect): does the
   chain complete in the main view, and does it return to Teams signed in? Does a
   second launch still show the session?
3. Load time and memory: `[hb]` lines (`uiMB`, `limitMB`, `level`) and `[trace]` /
   memory report after 5 minutes on a busy chat, plus Assignments and Calendar.
4. After suspend/resume and Wi-Fi↔cellular switch: does the page resume and do
   WebSocket updates continue (`lw_network_changed` path)?
5. Do Assignments (list/detail, attachment upload via file chooser), Calendar and
   file pop-outs work? Do GIFs render/animate?
6. Watchdog/reloads: grep `[health]` and `[crash]` lines. If Teams is repeatedly
   reloaded or the process dies, note the last `[hb]` memory line before death.
