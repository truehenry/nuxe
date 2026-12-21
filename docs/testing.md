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

## Babel experiment

The [Babel and ChakraCore workflow](https://github.com/truehenry/nuxe/actions/runs/50740440620) processed the public entry module using Babel standalone 7.28.5 with SystemJS modules. Both the Edge 14 target and the IE 11 target parsed successfully in ChakraCore 1.3. The original captured module failed. This checks the generated source's classic-script syntax, without executing it or testing the module loader.

Run the same transformation against a capture with `node tools/babel_probe.cjs /path/to/babel.js /path/to/captured-assets /path/to/output`. The output is an experiment, not a deployable X bundle. It needs a SystemJS-compatible loader, original module URLs, transformed static and dynamic imports, and a way to run the loader before X's own loader.

The entry has nine dynamic imports and references APIs including `AbortController`, `ResizeObserver`, `URL`, `URLSearchParams`, `Promise`, `Symbol`, `Reflect`, `Set` and `globalThis`. These references are an inventory; whether each needs a polyfill depends on the actual engine and control flow. Analysis of its four direct imports found two modules with BigInt literals, including comparisons, multiplication and shifts involving `BigInt()`. Babel leaves BigInt syntax and operators intact. A `BigInt` function replacement cannot make those native operators work with arbitrary-precision objects. A viable implementation would need a semantics-preserving whole-program rewrite and compatible library, including interoperation and all dynamically loaded modules.

The original X HTTPS document and its resources are owned by the 14393/15254 WebView. The response substitution event was added in 17763, and the local-stream resolver serves a different `ms-local-stream` origin. Accordingly, the available documented host APIs do not establish a way to rewrite the initial X response or its HTTPS modules before execution while retaining X's origin. Potential paths include an ARM32 browser engine that supports modern X or controls network loading while preserving browser security semantics, or an upgraded target that provides an appropriate interception API. A local proxy with a distinct origin changes origin-bound authentication and security behavior, and is not a drop-in solution.
