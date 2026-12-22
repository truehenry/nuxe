# nuXe for Windows

nuXe is a lightweight native Windows client that wraps the official [x.com](https://x.com) website in the installed Microsoft Edge **WebView2 Evergreen Runtime**. It is a WinUI 3 / Windows App SDK desktop app with no bundled Chromium or Electron runtime, no address bar, no toolbars and no unofficial APIs.

The application display name and window title are **𝕏**. The supplied nuXe logo is used for the app icon, window icon, shortcuts, installer and uninstall entry.

## Features

- Full-window official X website with responsive resizing and a minimal 32 px title-bar strip that blends into the site.
- Native Windows caption buttons with Windows 11 Snap Layouts, drag-to-snap and double-click-to-maximize through the WinUI 3 title bar.
- Persistent WebView2 profile at `%LOCALAPPDATA%\nuXe\WebView2`, keeping X login cookies, local storage and cache between launches.
- Official X sign-in is used unchanged. On launch the app checks whether a non-expired `auth_token` cookie exists to decide whether to show the signed-in launch experience.
- Signed-out launch opens the normal x.com landing/login page with no custom overlay.
- Signed-in launch shows a theme-colored solid overlay with the official X logo while the site loads underneath. Once the timeline is ready, the logo scales smoothly beyond the window and the overlay fades away with easing over hardware-accelerated WinUI 3 composition. If X serves its own built-in startup loader, the custom overlay is dismissed immediately so the launch animation is never duplicated. Navigation failures, redirects to login and readiness timeouts always remove the overlay.
- X's own responsive theme (Light, Dim, Lights out / system) is read from the page's computed background. The title bar, WebView background and launch overlay follow it live, including system theme changes.
- `Alt+Left` back, `Ctrl+R` / `F5` reload, `F11` fullscreen and `Esc` to leave fullscreen. Browser accelerator keys are disabled so only these app shortcuts act.
- External links (`http`/`https` to non-X hosts and safe protocols such as `mailto:`, `tel:`, `sms:`, `magnet:` and `webcal:`) open in the Windows default browser or registered handler. Scripts, local files and unknown schemes are blocked.
- X and Twitter hosts stay in the app; Google and Apple identity-provider popups used by X sign-in open in a dedicated WebView2 popup that shares the same profile.
- Native file pickers, uploads, media playback, clipboard read/write, right-click context menus and WebView2's download UI work through the standard WebView2 controls. Downloads are saved with the native dialog; duplicate file names are made unique instead of overwriting.
- X notification permission requests are handled through WebView2; received notifications are shown as native Windows toasts through `AppNotificationManager`. Clicking a toast brings nuXe to the foreground and reports the click back to the page. If native toast setup fails, WebView2's own fallback remains available.
- Single-instance behavior: launching nuXe again focuses and restores the existing window.
- If the WebView2 Evergreen Runtime is missing, the app shows a clear message with a button to download the runtime instead of crashing.
- Diagnostics are written to `%LOCALAPPDATA%\nuXe\logs\nuXe.log` (startup, runtime version, navigation errors and WebView2 process failures). Credentials, typed input, page content and cookie values are never logged.

## Security and privacy

- nuXe navigates only the official `x.com` / `twitter.com` site and known X sign-in identity providers inside the app. Everything else is either sent to the default browser or blocked.
- The app does not use proxies, unofficial APIs, credential interception, custom authentication workarounds or injected page scripts that read input fields, passwords, cookies or storage.
- A small read-only DOM probe is injected into top-level X pages to detect X's built-in loader, timeline readiness, login state and computed background color. It posts only `{source, type, nativeSplash, ready, signedOut, dark, background, path}` back to the host.
- Developer tools and host objects are disabled, browser accelerator keys are disabled and the WebView2 profile stays in its standard local data folder.

## Build

Requirements:

- Windows 10 version 1809 (build 17763) or later, or Windows 11, x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) (for the installer)
- Microsoft Edge WebView2 Evergreen Runtime on the target machine (preinstalled on Windows 11; also offered by the app if missing)

From PowerShell in the repository root:

```powershell
./windows/scripts/build.ps1 -Configuration Release -Version 1.0.0
```

This runs the `NuXe.Core` xUnit tests, publishes a self-contained `win-x64` build, builds the Inno Setup installer and writes:

- `windows/artifacts/nuXe-Setup-1.0.0.exe` — per-user installer (also supports elevation when chosen)
- `windows/artifacts/nuXe-Portable-1.0.0.zip` — portable copy of the published app

To run directly from source:

```powershell
dotnet run --project windows/src/NuXe/NuXe.csproj -c Release -r win-x64
```

The GitHub Actions workflow [`.github/workflows/windows-client.yml`](../.github/workflows/windows-client.yml) builds the same artifacts on a `windows-2022` runner, runs the 46 Core unit tests, smoke-tests the installer (silent install, launch, startup log check, WebView2 Runtime check, silent uninstall) and uploads the `nuXe-Windows-<version>` artifact.

## Install

1. Download and run `nuXe-Setup-<version>.exe`.
2. nuXe installs per user by default and creates a Start menu shortcut named **𝕏** (the desktop shortcut is optional in the installer).
3. Start **𝕏** and sign in on the official X page. The login session is retained in the WebView2 profile for later launches.

To remove it, use Windows **Settings → Apps → Installed apps → 𝕏 → Uninstall** or run `unins000.exe` from the install folder. App data can be removed by deleting `%LOCALAPPDATA%\nuXe`.

## Project layout

- `src/NuXe` — WinUI 3 application: window, WebView2 host, keyboard hook, injected probe, notifications and startup splash.
- `src/NuXe.Core` — testable policy code: navigation classification, CSS color/theme derivation and the startup splash state machine.
- `tests/NuXe.Core.Tests` — xUnit tests for navigation policy, theme colors and startup flow.
- `installer/nuXe.iss` — Inno Setup script.
- `scripts/build.ps1` — local build script.

## Known limitations

- The installer is not code-signed, so Windows SmartScreen may show a warning until a certificate is added.
- The app requires the WebView2 Evergreen Runtime to be installed; it intentionally does not bundle Chromium or a WebView2 runtime.
- Automated CI tests cover the installer, app launch, WebView2 initialization, uninstall and Core logic. A real signed-in X timeline, live timeline reveal animation and live toast delivery depend on an X account and network access and must be verified manually on a Windows desktop.
- Sign-in with Google or Apple uses a separate popup window rather than navigating the main window. Some third-party sites reached from X may themselves open additional windows or block embedding; only X, Twitter and supported identity hosts stay in-app.
- Toast clicking while nuXe is running focuses the window and reports the click to the page; full route restoration when the app is completely closed is not implemented.
- There is no auto-update mechanism and no custom download manager; downloads use WebView2's native download UI.
- The legacy ARM32 UWP prototype under `src/nuXe/` is unrelated to this Windows desktop client and remains in the repository for reference.
