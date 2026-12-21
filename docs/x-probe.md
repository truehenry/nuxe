# Public X probe

Run on macOS with Google Chrome installed.

```sh
python3 -m venv .venv
.venv/bin/python -m pip install -r tools/requirements.txt
.venv/bin/python tools/probe.py
.venv/bin/python tools/probe.py --profile 1607 --ua-only
```

The probe uses fresh contexts, a mobile viewport and approximate user-agent/API profiles. It records resource statuses, script exceptions, basic render signals, Chromium feature support and modern CSS features found in startup stylesheets. To check the startup modules with Acorn 8.15.0, extract its [npm package](https://registry.npmjs.org/acorn/-/acorn-8.15.0.tgz) and pass `--acorn /path/to/package/dist/acorn.js`. Acorn runs in a separate local browser context and parses captured public scripts as source text.

The syntax diagnostics use ECMAScript version baselines. The CSS inventory flags features present in a stylesheet. Actual Chakra parsing, EdgeHTML layout and Mobile device policy require a legacy runtime. No credentials or account actions are needed.

## Observed on 2026-12-21

- Stock headless Chrome received HTTP 403 for both public entry URLs. Both legacy-UA profiles received HTTP 200 and loaded the shell stylesheet and scripts.
- Masked profiles stopped with `BigInt is not defined` on home and login, with zero rendered body text. The 1607 UA-only control rendered the public landing page and reached the signup/onboarding route from the login URL. No account authentication was attempted.
- The inline loader appends a module script. Acorn 8.15.0 rejected `import.meta` in the publicly referenced entry bundle and two route chunks when parsed as ECMAScript 2019 modules. The entry also used top-level `await`, which required a later parse mode than ECMAScript 2020. All three parsed using Acorn's latest mode. A runtime polyfill cannot resolve these parse-time requirements.
- The 485,510-byte shell stylesheet used cascade layers, `:has()`, container queries, `color-mix()`, logical margins and `aspect-ratio`. The fallback rendering impact is unmeasured. In particular, declarations inside an unsupported at-rule are discarded together.

For the next legacy-engine experiment, first prove that the initial HTML loader and its dynamically imported module graph can be transformed before execution while keeping the HTTPS origin. Then add runtime API and CSS fixes for failures reproduced on that engine.
