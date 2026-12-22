namespace NuXe.Services;

/// <summary>
/// Read-only DOM probe injected into top-level X pages. It observes only launch/theme
/// readiness and never reads input values, password fields, cookies or storage.
/// </summary>
internal static class ProbeScript
{
    public const string Source = """
        (function () {
            "use strict";

            if (window.top !== window) return;

            var hostname = (location.hostname || "").toLowerCase();
            if (!/(^|\.)(x|twitter)\.com$/.test(hostname)) return;

            var bridge = window.chrome && window.chrome.webview;
            if (!bridge || !bridge.postMessage) return;
            if (window.__nuXeProbeInstalled) return;
            window.__nuXeProbeInstalled = true;

            var startedAt = Date.now();
            var lastKey = "";
            var delay = 100;
            var stopped = false;

            function parseCssColor(value) {
                if (!value) return null;
                var m = /rgba?\(\s*([\d.]+)[,\s]+([\d.]+)[,\s]+([\d.]+)(?:[,\s\/]+([\d.]+%?))?\s*\)/i.exec(value);
                if (!m) return null;
                var alpha = 1;
                if (m[4]) {
                    alpha = m[4].slice(-1) === "%" ? parseFloat(m[4]) / 100 : parseFloat(m[4]);
                }
                if (!(alpha > 0.01)) return null;

                function hex(part) {
                    var n = Math.max(0, Math.min(255, Math.round(parseFloat(part))));
                    return (n < 16 ? "0" : "") + n.toString(16);
                }

                return "#" + hex(m[1]) + hex(m[2]) + hex(m[3]);
            }

            function readTheme() {
                var root = document.documentElement;
                var themeAttr = root && root.dataset ? (root.dataset.theme || "") : "";
                var systemDark = false;
                try {
                    systemDark = !!(window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches);
                } catch (e) { }
                var dark = themeAttr === "dark" || (themeAttr !== "light" && systemDark);

                var bg = null;
                try {
                    if (document.body) bg = parseCssColor(getComputedStyle(document.body).backgroundColor);
                } catch (e) { }
                if (!bg) {
                    try {
                        if (root) bg = parseCssColor(getComputedStyle(root).backgroundColor);
                    } catch (e) { }
                }
                if (!bg) bg = dark ? "#000000" : "#ffffff";

                return { dark: dark, background: bg };
            }

            function hasNativeSplash() {
                var root = document.documentElement;
                if (!root || root.hasAttribute("data-rendered")) return false;
                return !!(document.getElementById("loading-x-anim-svgs") &&
                    document.getElementById("loading-x-anim-0"));
            }

            function pathIsLogin(path) {
                var p = (path || "").toLowerCase();
                return p.indexOf("/i/flow/login") === 0 ||
                    p.indexOf("/login") === 0 ||
                    p.indexOf("/account/access") === 0 ||
                    p.indexOf("/i/flow/signup") === 0;
            }

            function signedOutHint() {
                var path = location.pathname || "";
                if (pathIsLogin(path)) return true;
                if (path === "/" || path === "") {
                    return !!(document.querySelector('a[href="/login"]') ||
                        document.querySelector('[data-testid="loginButton"]') ||
                        document.querySelector('[data-testid="signupButton"]'));
                }
                return false;
            }

            function timelineReady() {
                if (!document.body) return false;
                var path = location.pathname || "";
                if (pathIsLogin(path)) return false;

                if (document.querySelector('article[data-testid="tweet"]')) return true;

                var primary = document.querySelector('[data-testid="primaryColumn"]');
                var homeLink = document.querySelector('[data-testid="AppTabBar_Home_Link"]');
                if (primary && homeLink && primary.querySelector('[data-testid="cellInnerDiv"]')) {
                    return true;
                }
                return false;
            }

            function send(force) {
                if (stopped) return;
                var theme = readTheme();
                var payload = {
                    source: "nuxe",
                    type: "probe",
                    nativeSplash: hasNativeSplash(),
                    ready: timelineReady(),
                    signedOut: signedOutHint(),
                    dark: theme.dark,
                    background: theme.background,
                    path: (location.pathname || "") + (location.search || "")
                };

                var key = [
                    payload.nativeSplash,
                    payload.ready,
                    payload.signedOut,
                    payload.dark,
                    payload.background,
                    payload.path
                ].join("|");

                if (!force && key === lastKey) return;
                lastKey = key;

                try {
                    bridge.postMessage(payload);
                } catch (e) {
                    return;
                }

                var elapsed = Date.now() - startedAt;
                if (payload.ready) delay = 600;
                else if (elapsed > 15000) delay = 500;
                else delay = 120;
                if (payload.signedOut) {
                    // Keep watching briefly in case the user signs in from the login page.
                    delay = 1000;
                }
            }

            function schedule() {
                if (stopped) return;
                send(false);
                window.setTimeout(schedule, delay);
            }

            send(true);
            window.setTimeout(schedule, 80);

            document.addEventListener("DOMContentLoaded", function () { send(true); }, { once: true });
            window.addEventListener("load", function () { send(true); }, { once: true });
        })();
        """;
}
