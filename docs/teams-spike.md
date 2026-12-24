# nuTeams spike notes (Lumia 735, Windows 10 Mobile 14393, ARM32)

## What this is
Fork of nuXe (`src/nuTeams/`, namespace `NuTeams`, package `nuTeams.Mobile`,
protocol `noteams`) that loads the new Teams web client
(`https://teams.microsoft.com/` -> redirects to `https://teams.cloud.microsoft/`)
in the shared OsmosisView.Runtime WebKit view. Scope: chats, channels,
Assignments, calendar, files/attachments, search, activity, GIFs. Out of scope:
calls/meetings, camera/mic, media playback, notifications/push, passkeys.

## Hard constraints found on the Lumia 735 (1 GB RAM)
- `MemoryManager.AppMemoryUsageLimit` is 390 MB. The OS kills the app when
  `AppMemoryUsage` reaches 390 MB; this is not adjustable from the app.
- No second WebKit view (crashes the phone). `window.open`/`target=_blank`
  http(s) links reuse the main view; sign-in is a same-view redirect chain.
- Teams rejects all mobile/tablet UAs. UA is desktop Safari macOS 18.6
  (`Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML,
  like Gecko) Version/18.6 Safari/605.1.15`, `BrowserUserAgent`).
- Engine (`OsmosisView.Runtime` 0.1.0.1, prebuilt, no source in repo) exposes
  `lw_memory_report`, `lw_memory_pressure(critical)`, `lw_trace_enable`,
  `lw_command("bytecode"|"ic"|"scope"|"ritmo"|"blocco"|"sicuro")`.
  `blocco` is a fixed hostname ad/tracker blocker; no memory/cache command.

## Shell behaviour
- Engine initialized with `lw_trace_enable(1)` (needed for console forwarding),
  `bytecode` cache toggled off (already off by hand), JS bytecode cache deleted
  before init. `Osmosis.Config.MemoryLimit = AppMemoryUsageLimit * 1.15` so the
  WebKit monitor's kill threshold stays above the OS cap.
- Render scale hard-coded to 1.0; injected scripts on `LW_LOAD_COMMITTED` and
  `LW_LOAD_FINISHED`: Calm (kills animations/transitions), MobileFit (viewport
  pin, coarse/no-hover media stubs, tap styles), PlatformShim, Diag, plus Probe
  at FINISHED.
- PlatformShim: stubs `navigator.serviceWorker`, `caches`/`CacheStorage`
  (in-memory FakeCache), `navigator.locks`, `BroadcastChannel`; sets
  `localStorage['tmp.react-web-client.experience-loader-ecs-flags']` to
  `{"enableMinimalSchemaWorker":true}` (selects
  `precompiled-web-worker-1a1a45f86601f146.js` instead of c56a...); hooks the
  inline `window.loaderConfig` assignment and seeds
  `tmp.experienceLoaderOverrides` to drop the 6 non-prod `config-*` chunks
  (ag08/ag09/dod/gallatin/gcchigh/life); wraps `Worker`/`SharedWorker`/
  `WebSocket`. The telemetry worker (`precompiled-telemetry-web-worker-*.js`)
  is replaced by an in-page stub that answers the handshake
  (`initialize` -> `workerInitialized`, `batch` -> `batchDone`,
  `reinitTelemetryTransport` -> `flushedForReinit`, ...) - it is a second JSC
  VM of ~35-70 MB and never touches the UI.
- Dynamic `LoadLibrary`/`GetProcAddress` for `webkit.dll` so JSC env vars set
  in the `App` ctor take effect.
- Auth: with persisted cookies (`KeepSessionCookies=1`) the session resumes
  automatically (tenant token POSTs 200, tenantsv2 200, skypetokenauth 204,
  aadtok 204). Fresh sign-in happens in the main view through
  `login.microsoftonline.com` and returns to `/v2/authv2#code=...` -> Teams.
  Uninstalling the package wipes the saved login; in-place APPX upgrade keeps
  it (same version reinstall fails; bump version every build).
- Transient `LW_LOAD_FAILED` during auth redirects momentarily shows the error
  overlay; hidden again on next STARTED/FINISHED.

## Memory tuning (0.1.0.21-0.1.0.30)
JSC env options (`ApplyJscEnvironment`): `JSC_useJIT=0`, `small/medium/large`
heap RAM fractions 0.01/0.02, growth factors 1.06, `JSC_largeHeapSize=16 MB`,
`JSC_useSourceProviderCache=0`, `JSC_gcMaxHeapSize=4 MB`,
`JSC_numberOfGCMarkers=1`, `JSC_useParallelMarkingConstraintSolver=0`,
`JSC_concurrentGCMaxHeadroom=1.10`, `JSC_criticalGCMemoryThreshold=0.5`.
App-level `lw_memory_pressure` every 4 s (normal) / 2.5 s (critical) above
65%/82% of the limit; 5 s `lw_memory_report` (no 240 s cutoff since 0.1.0.29).

With the telemetry worker stubbed and non-prod configs dropped, the signed-in
boot reaches **UI mount** (`#app` children > 0, ~50 KB HTML) at ~150-175 s and
runs to ~180 s before the OS kills it at 390 MB. Memory anatomy at the end:

| region | size | what |
|---|---|---|
| main VM arena | ~122 MB | JSC heap ~61-66 MB (cap ~70-76), externals ~10 MB, MemoryCache scripts ~23-27 MB, WebCore native |
| CDL worker #1 arena | ~127 MB | minimal-schema CDL worker (`precompiled-web-worker-1a1a...`) heap+scripts |
| third arena | ~21-74 MB | appears when the worker finishes schema load / sync starts, grows during UI mount; GC-fluctuating; not the telemetry worker |
| small | ~12 MB | other allocations |
| GL textures | ~4 MB | |

Engine's `releaseMemory` (critical or not) does call
`WorkerGlobalScope::releaseMemoryInWorkers`, but the remaining memory is live
data (schema/resolvers/sync store + UI state), not reclaimable garbage.

Conclusion so far: new Teams web fits in ~390 MB only if another ~40-70 MB is
cut from live data; nothing reachable from page JS or engine commands does
that. A device with a larger app memory limit (2 GB phone: ~780 MB) would
likely run it as-is. Alternatives would need an engine rebuild (e.g. worker
memory control / path blocking) or heavier app changes.

## Diag lines in nuTeams.log
- `[hb]` every 1 s: `age`, `uiMB`, `limitMB`, level, splash, `clr`.
- `[mem] increased/pressure critical`, `[trace] memoria: ...` reports:
  private MB, JS heap/capacity/externals, cache MB, GL MB, and per-region
  largest allocations (KB@base/4) plus disk cache and bytecode stats.
- `[diag *ms] applen/kids/res/js/ifr/ls/msal/ready/txt`, `[diag res]` resource
  list, `[diag fetch]/[diag xhr]`, `[nu worker]` new/msg/err, `[probe 5s/15s]`.
- Trace output is Italian; script IDs: Calm=1, MobileFit=8, Shim=64, Diag=32,
  Probe=16, Ping/health=4.

## Build and install
CI: `.github/workflows/teams-arm32.yml` (`tools/build-teams-arm32.ps1` for
local Windows builds). Artifact `nuTeams-Phone-ARM32.zip` contains the signed
APPX, cert, dependency APPXs and `INSTALL.txt`. Signing cert is regenerated
each CI run; installing over an existing package with a new cert works.
Device Portal over HTTP:80 (`http://192.168.1.194/`): GET `/` for CSRF token,
then POST/DELETE with `X-CSRF-Token`; stop task, upload APPX+cer multipart to
`/api/app/packagemanager/package`, poll `/api/app/packagemanager/state`
(204 running, 200 done with `Success:true`), launch via
`/api/taskmanager/app?appid=<base64(nuTeams.Mobile_p1q65fztgn95c!App)>`, fetch
log via `/api/filesystem/apps/file?...LocalAppData&filename=nuTeams.log...`.

## Next steps if continued
- Pull the remaining ~50 MB out of the worker/sync data (not achievable from
  page JS today) or accept 390 MB is too small for new Teams web.
- On a >=2 GB device, re-verify `#app` mount, interactive UI at 360px,
  Assignments, calendar, files/GIFs, suspend/resume and `lw_network_changed`.
- Suppress the transient error overlay on aborted auth redirects.
