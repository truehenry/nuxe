# Windows Mobile feasibility

| Phone OS | Build | Browser target |
| --- | --- | --- |
| Windows 10 Mobile 1607 | 14393 | EdgeHTML 14 |
| Windows 10 Mobile 1709 | 15254 | EdgeHTML 15 |

Mobile 1709 uses a different build from desktop 1709 (16299 / EdgeHTML 16). Keep 14393 as the package floor until the device build is confirmed. See [Mobile builds](https://en.wikipedia.org/wiki/Windows_10_Mobile_version_history) and [EdgeHTML versions](https://en.wikipedia.org/wiki/Microsoft_Edge_Legacy).

- Preserve the HTTPS origin by navigating the XAML WebView directly to X. WebView owns network requests, cookie policy, security checks and caching. Session continuity across restarts still requires a device test.
- Native HTTP resource interception is available through XAML WebView's [WebResourceRequested](https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.webview.webresourcerequested), introduced in build 17763. Neither phone build provides it.
- [NavigateToLocalStreamUri](https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.webview.navigatetolocalstreamuri) gives the resolver control over local stream content, whose document URL uses the ms-local-stream scheme. An absolute HTTPS subresource remains outside that resolver. Serving X HTML under the local scheme changes the document origin and does not preserve X's origin-bound cookies, storage and policy.
- [InvokeScriptAsync](https://learn.microsoft.com/en-us/windows/uwp/ui-input/web-view) runs against an existing document. DOMContentLoaded can follow execution of parser-blocking scripts. Injection there cannot repair a bundle that already failed to parse.
- [AppContainer loopback](https://learn.microsoft.com/en-us/windows/uwp/communication/interprocess-communication) is restricted. Even if a local endpoint can be reached, it has a different origin. There is no demonstrated path to serve rewritten X resources as their original HTTPS URLs in this WebView.
- The [Windows Server 2022 runner inventory](https://github.com/actions/runner-images/blob/main/images/windows/Windows2022-Readme.md) lists SDK 19041. Use it as compile SDK with a 14393 app minimum and require ARM output and packaging tools in CI. A runner build, package verification and a legacy-engine test remain separate evidence.

The direct-navigation host can be built and measured independently. Rewriting, dynamic loader changes and a transformed-resource cache are gated on finding an origin-preserving pre-execution hook on the target.

The desktop interop WebView does not provide an earlier path. The control first appeared in build 17134, and its [AddInitializeScript method](https://learn.microsoft.com/en-us/windows/uwp/whats-new/windows-10-build-17763-api-diff) arrived in 17763. Initial script injection alone would still leave X's module loader and imported source files to handle.

The [public probe](x-probe.md) establishes a concrete stop condition for the compatibility engine: the original loader expects native module execution, and the entry bundle requires modern module syntax. A post-load API patch cannot reach that stage on the target engines. The prototype therefore uses direct navigation to measure baseline transport and browser behavior.
