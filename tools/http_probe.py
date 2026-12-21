"""Capture non-sensitive HTTP and startup asset diagnostics using curl."""
import argparse
import hashlib
import json
import re
import subprocess
import tempfile
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import urljoin, urlsplit

PROFILES = {"1607": "14.14393", "1709": "15.15254"}
ROUTES = {"home": "https://x.com/", "login": "https://x.com/i/flow/login"}
SAFE_HEADERS = {"content-type", "cache-control", "strict-transport-security",
                "x-frame-options", "content-security-policy", "location"}
UA = ("Mozilla/5.0 (Windows Phone 10.0; Android 4.2.1; Microsoft; Lumia 735) "
      "AppleWebKit/537.36 (KHTML, like Gecko) Chrome/52.0 Mobile Safari/537.36 Edge/{}")


class StartupAssets(HTMLParser):
    def __init__(self):
        super().__init__()
        self.assets = []

    def handle_starttag(self, tag, attributes):
        attrs = dict(attributes)
        if tag == "link" and attrs.get("rel") in ("modulepreload", "stylesheet"):
            self.assets.append((attrs["rel"], attrs.get("href", "")))
        if tag == "script" and attrs.get("src"):
            self.assets.append(("script", attrs["src"]))


def clean_url(url):
    parsed = urlsplit(url)
    return "{}://{}{}".format(parsed.scheme, parsed.hostname or "", parsed.path)


def fetch(url, agent, directory):
    headers = directory / "headers"
    body = directory / "body"
    command = ["curl", "--silent", "--show-error", "--location", "--max-time", "30",
               "--proto", "=https", "--proto-redir", "=https", "--user-agent", agent,
               "--dump-header", str(headers), "--output", str(body),
               "--write-out", "%{http_code}\n%{url_effective}", url]
    result = subprocess.run(command, capture_output=True, text=True, timeout=35)
    lines = result.stdout.splitlines()
    report = {"requestedUrl": clean_url(url), "curlExitCode": result.returncode}
    if result.returncode or len(lines) < 2:
        report["error"] = result.stderr.strip()[:500]
        return report, b""
    report["status"] = int(lines[-2])
    report["finalUrl"] = clean_url(lines[-1])
    if urlsplit(lines[-1]).hostname != urlsplit(url).hostname:
        raise ValueError("Unexpected HTTP redirect destination")
    blocks = re.split(r"\r?\n\r?\n", headers.read_text(encoding="iso-8859-1"))
    header_lines = next((block.splitlines() for block in reversed(blocks)
                         if block.startswith("HTTP/")), [])
    selected = {}
    for line in header_lines[1:]:
        key, separator, value = line.partition(":")
        if separator and key.lower() in SAFE_HEADERS:
            value = value.strip()
            if key.lower() == "content-security-policy":
                value = re.sub(r"'nonce-[^']+'", "'nonce-REDACTED'", value)
            if key.lower() == "location":
                value = clean_url(urljoin(url, value))
            selected[key.lower()] = value
    data = body.read_bytes()
    report.update({"headers": selected, "bytes": len(data),
                   "sha256": hashlib.sha256(data).hexdigest()})
    return report, data


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--assets-dir", type=Path,
                        help="Optionally save public startup scripts and a manifest for syntax analysis")
    args = parser.parse_args()
    output = {"profiles": []}
    saved = []
    with tempfile.TemporaryDirectory() as temporary:
        directory = Path(temporary)
        for profile, version in PROFILES.items():
            for page, url in ROUTES.items():
                result, body = fetch(url, UA.format(version), directory)
                result.update({"profile": profile, "page": page})
                assets = StartupAssets()
                if result.get("status") == 200:
                    assets.feed(body.decode("utf-8", errors="replace"))
                result["startupAssets"] = [
                    {"kind": kind, "url": clean_url(urljoin(url, asset))}
                    for kind, asset in assets.assets if asset
                ]
                output["profiles"].append(result)
                if args.assets_dir and profile == "1607" and page == "home":
                    args.assets_dir.mkdir(parents=True, exist_ok=True)
                    for kind, asset in assets.assets:
                        full_url = urljoin(url, asset)
                        if kind not in ("modulepreload", "script"):
                            continue
                        if urlsplit(full_url).hostname != "abs.twimg.com":
                            continue
                        resource, contents = fetch(full_url, UA.format(version), directory)
                        if resource.get("status") != 200:
                            continue
                        filename = "startup-{}.js".format(len(saved) + 1)
                        (args.assets_dir / filename).write_bytes(contents)
                        saved.append({"file": filename, "url": clean_url(full_url),
                                      "sha256": resource["sha256"], "kind": kind})
    if args.assets_dir:
        (args.assets_dir / "manifest.json").write_text(json.dumps(saved, indent=2))
    print(json.dumps(output, indent=2))


if __name__ == "__main__":
    main()
