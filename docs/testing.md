# Browser testing

## Current environment

The development Mac is Apple M3. UTM and VirtualBox have Linux guests, with no Windows guest installed. Microsoft's SDK archive lists Windows 10 Mobile emulator images for builds 14393 and 15254. The Microsoft phone emulator requires an x64 Windows host with Hyper-V. UTM can emulate x86 guests, but installing a Windows host and running Hyper-V inside emulation is a separate feasibility problem. A desktop Windows 10 14393 VM would provide EdgeHTML 14 on x86, but would still differ from the phone's ARM and Mobile environment.

- [Microsoft Windows SDK and emulator archive](https://learn.microsoft.com/en-us/windows/apps/windows-sdk/downloads-archive)
- [Microsoft emulator hardware requirements](https://learn.microsoft.com/en-us/visualstudio/cross-platform/develop-apps-for-the-universal-windows-platform-uwp)
- [Microsoft emulator architecture limitation](https://github.com/microsoft/WinObjC/wiki/Using-the-SDK)

No EdgeHTML browser, Windows Phone emulator or physical device was available for this test. Chrome API masking is a controlled experiment and does not emulate EdgeHTML or reproduce the target JavaScript parser. The 2016 ChakraCore parser provides closer JavaScript syntax evidence, but its x64 classic-script parsing is not the phone's module loader, DOM, networking stack, CSS or UWP WebView.

## Repeatable probes

Run the public HTTP probe from macOS or Windows.

```sh
python3 tools/http_probe.py > http-report.json
python3 tools/http_probe.py --assets-dir /tmp/nuxe-startup > http-report.json
```

The probe uses curl and both approximate legacy user agents. It follows HTTPS redirects, reports response status and selected headers, redacts CSP nonce values, omits cookies and stores public startup scripts only when requested. The Windows workflow `ChakraCore startup probe` downloads the official ChakraCore 1.3.0 release, verifies its pinned SHA-256 and calls `JsParseScript` without running the captured scripts. It uploads HTTP and parser reports.

Run the existing Chromium experiment with `python tools/probe.py`. `--ua-only` supplies a control without the deliberate missing-API masks. An Acorn path enables additional module syntax checks. These are separate from the ChakraCore report.

## Observations

On 2026-12-21, curl received HTTP 200 for both home and login with each approximate phone user agent. All four responses identified HTML, `no-cache, no-store`, HSTS and a CSP. The observed home document advertises an X startup module hosted at abs.twimg.com.

The Chromium probe with legacy API masks reported `BigInt is not defined` for both pages under both user agents, with zero body text. This error is produced by Chromium with an imposed mask. It identifies a possible API dependency, not an observed EdgeHTML error.

The [Windows ChakraCore run](https://github.com/truehenry/nuxe/actions/runs/50738599616) parsed its control successfully and returned `0x00030002` with `SyntaxError: Syntax error` for the X entry script in classic-script mode. The captured file's SHA-256 was `002aa7f92ee870c46b0a728d483dbe0218c5d874972101a96469cd48a8876756`. The parser did not identify the failing token. Independent source inspection found `import.meta` and top-level `await`; classic-script parsing alone cannot establish how the target browser's module loader behaves.

The entry module includes JavaScript module constructs that need a pre-execution transformation path. The documented UWP WebView interception API postdates both targeted phone builds, and injecting after document load cannot intercept the original module graph. A compatibility patch should wait for evidence from an actual EdgeHTML environment and a viable origin-preserving integration path.
