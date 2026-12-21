"""Read-only Chromium probe for public X pages using approximate EdgeHTML profiles."""
import argparse
import json
import re
from urllib.parse import urlsplit

from playwright.sync_api import Error, sync_playwright

PROFILES = {"1607": "14.14393", "1709": "15.15254"}
PAGES = {"home": "https://x.com/", "login": "https://x.com/i/flow/login"}
CSS_FEATURES = {
    "cascade layer": r"@layer\b",
    "container query": r"@container\b",
    "relational selector": r":has\(",
    "colour mixing": r"color-mix\(",
    "aspect ratio": r"\baspect-ratio\s*:",
    "logical margin": r"\bmargin-inline-start\s*:",
}

PARSE_PROFILE = """
source => [2019, 2020, 'latest'].map(version => {
    try {
        acorn.parse(source, {ecmaVersion: version, sourceType: 'module'});
        return {ecmaVersion: version, parsed: true};
    } catch (error) {
        return {ecmaVersion: version, parsed: false, error: error.message};
    }
})
"""

# Deliberately approximate. These masks exercise feature detection in Chromium.
# They do not reproduce Chakra parsing or EdgeHTML's DOM and CSS implementation.
MASK = """
(() => {
    for (const [owner, names] of [
        [window, ['ResizeObserver', 'IntersectionObserver', 'AbortController',
                  'BigInt', 'ReadableStream', 'TextEncoder', 'TextDecoder']],
        [Object, ['fromEntries']],
        [Array.prototype, ['flat', 'flatMap']],
        [Promise.prototype, ['finally']]
    ]) {
        for (const name of names) delete owner[name];
    }
})();
"""

FEATURES = """
() => {
    const syntax = {};
    for (const [name, expression] of [
        ['optional chaining', 'return ({}).value?.key'],
        ['nullish coalescing', 'return null ?? 1'],
        ['private fields', 'return class { #value = 1 }']
    ]) {
        try { new Function(expression); syntax[name] = true; }
        catch (_) { syntax[name] = false; }
    }
    return {
        chromiumSyntax: syntax,
        chromiumCss: {
            grid: CSS.supports('display', 'grid'),
            gapProperty: CSS.supports('gap', '1px'),
            logicalMargin: CSS.supports('margin-inline-start', '1px'),
            aspectRatio: CSS.supports('aspect-ratio', '1 / 1')
        },
        render: {
            title: document.title,
            readyState: document.readyState,
            hasLoginInput: !!document.querySelector('input[autocomplete="username"]'),
            hasTimelineArticle: !!document.querySelector('article'),
            bodyTextLength: (document.body?.innerText || '').length
        }
    };
}
"""


def public_url(url):
    parsed = urlsplit(url)
    return f"{parsed.scheme}://{parsed.hostname or ''}{parsed.path}"


def inspect_resources(responses, parser_page):
    report = {"scripts": [], "stylesheets": []}
    stylesheets = [response for response in responses
                   if response.request.resource_type == "stylesheet"]
    scripts = [response for response in responses
               if response.request.resource_type == "script"]
    # Sample the startup assets only. Keep URLs and diagnostics, never the bodies.
    for response in stylesheets[:2]:
        try:
            source = response.text()
            report["stylesheets"].append({
                "url": public_url(response.url),
                "features": [name for name, pattern in CSS_FEATURES.items()
                             if re.search(pattern, source)]
            })
        except Error as error:
            report["stylesheets"].append({
                "url": public_url(response.url), "readError": str(error).splitlines()[0]
            })
    if parser_page is not None:
        for response in scripts[:5]:
            try:
                source = response.text()
                report["scripts"].append({
                    "url": public_url(response.url),
                    "moduleParse": parser_page.evaluate(PARSE_PROFILE, source)
                })
            except Error as error:
                report["scripts"].append({
                    "url": public_url(response.url), "readError": str(error).splitlines()[0]
                })
    return report


def probe(browser, profile, page_name, settle_ms, mask, parser_page):
    settings = {"viewport": {"width": 360, "height": 640}, "is_mobile": True, "has_touch": True}
    if profile != "chromium":
        settings["user_agent"] = (
            "Mozilla/5.0 (Windows Phone 10.0; Android 4.2.1; Microsoft; Lumia 735) "
            "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/52.0 Mobile Safari/537.36 "
            f"Edge/{PROFILES[profile]}"
        )

    context = browser.new_context(**settings)
    try:
        if mask:
            context.add_init_script(MASK)
        page = context.new_page()
        report = {
            "profile": profile, "page": page_name, "apiMask": mask,
            "resources": [], "errors": []
        }
        static_responses = []

        def record_response(response):
            kind = response.request.resource_type
            if kind in {"document", "script", "stylesheet", "xhr", "fetch"}:
                report["resources"].append({
                    "kind": kind, "status": response.status,
                    "url": public_url(response.url)
                })
            if (kind in {"script", "stylesheet"} and response.ok
                    and urlsplit(response.url).hostname == "abs.twimg.com"):
                static_responses.append(response)

        def record_failure(request):
            report["errors"].append({
                "url": public_url(request.url), "error": request.failure
            })

        page.on("response", record_response)
        page.on("requestfailed", record_failure)
        page.on("pageerror", lambda error: report["errors"].append({"pageError": error.message[:300]}))
        try:
            page.goto(PAGES[page_name], wait_until="domcontentloaded", timeout=25000)
            page.wait_for_timeout(settle_ms)
            report.update(page.evaluate(FEATURES))
            report["finalUrl"] = public_url(page.url)
        except Error as error:
            report["navigationError"] = str(error).splitlines()[0]
        report["startupSamples"] = inspect_resources(static_responses, parser_page)
        return report
    finally:
        context.close()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--profile", choices=["chromium", *PROFILES], action="append")
    parser.add_argument("--page", choices=PAGES, action="append")
    parser.add_argument("--channel", default="chrome", help="Installed Chromium channel")
    parser.add_argument("--ua-only", action="store_true", help="Skip missing-API masks")
    parser.add_argument("--acorn", help="Path to Acorn's dist/acorn.js for module syntax diagnostics")
    parser.add_argument("--settle-ms", type=int, default=5000)
    args = parser.parse_args()

    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(channel=args.channel)
        try:
            parser_page = None
            if args.acorn:
                parser_page = browser.new_page()
                parser_page.add_script_tag(path=args.acorn)
            results = [
                probe(browser, profile, page, args.settle_ms,
                      profile != "chromium" and not args.ua_only, parser_page)
                for profile in args.profile or ["chromium", *PROFILES]
                for page in args.page or PAGES
            ]
            print(json.dumps({"engine": "Chromium", "results": results}, indent=2))
        finally:
            browser.close()


if __name__ == "__main__":
    main()
