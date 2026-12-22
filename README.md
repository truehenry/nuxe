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

The legacy ARM32 UWP prototype documentation follows below.

---

# nuXe ARM32 UWP prototype

ARM32 UWP prototype for the Lumia 735. One full-screen EdgeHTML WebView opens the original X site over HTTPS. System Back follows WebView history. Cookies and HTTP caching use the platform's normal storage.

Both target Mobile builds lack the WebView hook needed to rewrite X's modern modules before execution. Expect an incomplete or blank page on the phone. See [platform feasibility](docs/feasibility.md) and [X startup observations](docs/x-probe.md).

## Build and package

The **nuXe ARM32 APPX** GitHub Actions workflow uses the Windows Server 2022 runner. On a Windows development machine with Visual Studio's managed UWP workload and Windows SDK 10.0.19041.0, run the same build with `./tools/build-arm32.ps1` from Windows PowerShell.

A successful run publishes the `nuXe-ARM32` artifact with the signed `nuXe-ARM32.appx`, its public `nuXe-Development.cer`, and required framework APPX files under `Dependencies/`. The signing certificate is generated for each build. Package upgrades may require a stable publisher certificate and an incremented manifest version. Reinstalling from scratch can clear app data.

## Sideload on the Lumia

1. Download and extract the artifact from a successful Actions run.
2. On the phone, check **Settings → System → About** for the OS build. The package targets build **14393** or later.
3. Enable **Developer mode** and **Device Portal** under **Settings → Update & security → For developers**.
4. Import the matching `nuXe-Development.cer` on the phone. Use the certificate upload in Device Portal if the phone build offers it. In the portal's **Apps** page, select `nuXe-ARM32.appx` and add the supplied framework packages as dependencies, then deploy.
5. Launch nuXe. Check full-screen behavior, hardware Back and session continuity across app restarts. The `nuXe` ETW channel reports top-level WebView navigation outcomes and memory pressure without capturing URLs, cookies or page content.

The [Windows Device Portal guide](https://learn.microsoft.com/en-us/previous-versions/windows/uwp/debug-test-perf/device-portal) covers connecting to the device and deploying packages.
