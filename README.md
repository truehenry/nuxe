# nuXe

nuXe is a lightweight X client for Windows that wraps the official [x.com](https://x.com) website in the installed Microsoft Edge **WebView2 Evergreen Runtime**. It is a native WinUI 3 / .NET 8 app with persistent login sessions, native window controls and Snap Layouts, theme-matched chrome, a signed-in launch overlay, native notifications where supported, and a minimal title bar.

- **Windows client source:** [`windows/`](windows/)
- **Build, install and feature documentation:** [`windows/README.md`](windows/README.md)
- **CI workflow:** [`.github/workflows/windows-client.yml`](.github/workflows/windows-client.yml)

The workflow builds a self-contained `win-x64` app, runs the Core unit tests, builds the Inno Setup installer and portable archive, and smoke-tests silent install, app launch with the installed WebView2 Runtime, startup logging and silent uninstall. Built artifacts are attached to the [Windows release](https://github.com/truehenry/nuxe/releases) and uploaded as the `nuXe-Windows-<version>` Actions artifact.

Quick local build from PowerShell on Windows:

```powershell
./windows/scripts/build.ps1 -Configuration Release -Version 1.0.0
```

The Windows Phone client documentation follows below.

---

# nuXe for Windows Phone 10 (ARM32)

nuXe for Windows Phone is a lightweight native UWP client for the Lumia 735 (Windows 10 Mobile build 14393 and later). It wraps the mobile `https://x.com` site in the shared **OsmosisView.Runtime** WebKit framework rather than EdgeHTML:

`nuXe host (UWP ARM32) → OsmosisView.Runtime framework (webkit.dll) → WebKit → x.com`

The host is edge-to-edge, has no address bar or toolbars, follows the Windows light/dark theme and display scaling, and uses the nuXe logo for its app icon and static Start tile. It bridges the hardware Back key, pointer/touch pan, fling, double-tap, long-press, pinch zoom, native keyboard and text fields, file/photo pickers, dialogs, select/date/colour pickers, HTTP auth, permissions, geolocation, notifications, sharing, clipboard and downloads. Sign-in popups (`window.open`) run in stacked in-app surfaces so OAuth/sign-in redirects and `window.close()` work. Cookies, localStorage, IndexedDB and service-worker data persist in the app's local folder with session cookies retained across restarts.

For authenticated starts, a theme-matched solid background and centered X logo cover engine initialisation. Once a usable timeline frame is probed, the X logo grows as a geometry mask over the live timeline and then fades out; if X already provides its own startup logo animation, the host uncovers that instead. Signed-out starts go directly to X's normal login interface. Load failures show a Retry button.

## Build and package

The **nuXe ARM32 APPX** GitHub Actions workflow uses a Windows Server 2022 runner. Locally, on Windows with Visual Studio's managed UWP workload and Windows SDK 10.0.19041.0, run `./tools/build-arm32.ps1` from Windows PowerShell.

The build script downloads the pinned public Osmosis runtime release (`truehenry/osmosis` tag `runtime-0.1.0.1`) with SHA-256 verification:

- `OsmosisView.Runtime.appx` — shared framework 0.1.0.1, ARM, `CN=OsmosisView Development`
- `OsmosisView.cer` — original framework signer (included so the phone trusts it)
- `Microsoft.VCLibs.ARM.14.00.appx` — VC++ 14.00 runtime dependency (14.0.24123.0)
- `Microsoft.NET.Native.Framework.1.7.appx` and `Microsoft.NET.Native.Runtime.1.7.appx`

It then builds the ARM32 nuXe APPX, validates its manifest (ARM, build 14393 floor, VC++/NET Native/OsmosisView.Runtime dependencies, no duplicate engine binaries), checks the framework manifest and ARM PE images, signs nuXe with a generated `CN=nuXe Development` certificate, verifies both APPX signatures, and publishes a single install-only ZIP:

`nuXe-Phone-ARM32.zip`

The ZIP contains `nuXe-ARM32.appx`, both public certificates, `INSTALL.txt`, and `Dependencies\` with the four dependency APPX files. Development sources and assets are not included. The ARM32 CI artifact is `nuXe-ARM32`.

## Sideload on the Lumia

1. Download and extract `nuXe-Phone-ARM32.zip` from the Actions artifact or release.
2. On the phone, check **Settings → System → About** for the OS build (14393 or later) and enable **Developer mode** plus **Device Portal** under **Settings → Update & security → For developers**.
3. Trust `OsmosisView.cer` and `nuXe-Development.cer` on the phone (tap the certificates in File Explorer, or use Device Portal's certificate page).
4. Use Windows Device Portal (`https://<phone-ip>:50443` → Apps) to install the four files in `Dependencies\` first, then `nuXe-ARM32.appx`. `WinAppDeployCmd.exe` from the Windows SDK can also deploy them.
5. Launch nuXe from the app list or pinned Start tile.

The signing certificate is generated per build, so future updates may require trusting the new `nuXe-Development.cer` and allowing an upgrade/reinstall. The shared `OsmosisView.Runtime` framework must stay installed and must not be replaced by engine copies inside nuXe.

## Verification status

CI verifies compilation, ARM32 packaging, manifest/dependency constraints, PE architecture, certificate trust and both APPX signatures. Physical-device verification on a Lumia 735 (signed-in X flows, scrolling/input feel, keyboard, uploads, media, share, notifications, downloads and memory use) must be performed on the phone after installing the ZIP; this repository does not claim device results that were not run.

See [platform feasibility](docs/feasibility.md) and [X startup observations](docs/x-probe.md) for earlier EdgeHTML prototype notes.

---

# nuTeams spike (Teams for Windows Phone 10)

`src/nuTeams/` is a fork of the nuXe Windows Phone shell pointed at the school/work
Teams web app (`https://teams.microsoft.com/`) with a desktop-Safari user agent. It is
a feasibility spike for chat, channels, Assignments, calendar and files (no calls,
media playback, push or passkeys), built on the same `OsmosisView.Runtime` framework.
See [Teams spike notes](docs/teams-spike.md) for what changed and what to capture on
the Lumia 735. Build with `./tools/build-teams-arm32.ps1` or the
`nuTeams ARM32 APPX` workflow (`.github/workflows/teams-arm32.yml`).
