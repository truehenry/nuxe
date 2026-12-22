using System;
using System.Globalization;
using System.Text;

namespace NuXe
{
    internal static class Scripts
    {
        public const string Ping = "(function(){return 'pong';})()";

        static string JsQuote(string value)
        {
            var sb = new StringBuilder();
            sb.Append('"');
            if (value != null)
            {
                foreach (char c in value)
                {
                    switch (c)
                    {
                        case '\\': sb.Append("\\\\"); break;
                        case '"': sb.Append("\\\""); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        case '\u2028': sb.Append("\\u2028"); break;
                        case '\u2029': sb.Append("\\u2029"); break;
                        default:
                            if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                            else sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        public static string ExtraCssScript(string css)
        {
            return @"
(function(){
  try {
    var css = " + JsQuote(css ?? "") + @";
    var id = 'nuxe-extra-css';
    var st = document.getElementById(id);
    if (!st) {
      var head = document.head || document.documentElement;
      if (!head) return 'nohead';
      st = document.createElement('style');
      st.id = id;
      head.appendChild(st);
    }
    if (st.textContent !== css) st.textContent = css;
    return 'extraCss=' + css.length;
  } catch (e) { return 'extraCss err ' + e; }
})()
";
        }

        public static string FontScript(string mode)
        {
            return @"
(function(){
  try {
    var mode = " + JsQuote(mode ?? "") + @";
    if (!mode || mode === 'default') return 'font noop';
    var family = '""Segoe WP"",""Segoe UI"",Arial,sans-serif"';
    function ensureStyle() {
      var id = 'nuxe-font-style';
      var st = document.getElementById(id);
      if (!st) {
        var head = document.head || document.documentElement;
        if (!head) return;
        st = document.createElement('style');
        st.id = id;
        head.appendChild(st);
      }
      var css = 'html body *:not(#nuxe-no-such-id),' +
        'html body *:not(#nuxe-no-such-id)::before,' +
        'html body *:not(#nuxe-no-such-id)::after,' +
        'html body *:not(#nuxe-no-such-id)::first-line,' +
        'html body *:not(#nuxe-no-such-id)::first-letter{' +
        'font-family:' + family + ' !important;}';
      if (st.textContent !== css) st.textContent = css;
    }
    function applyInline(el) {
      if (!el || el.nodeType !== 1) return;
      try {
        var tag = el.tagName;
        if (tag !== 'SCRIPT' && tag !== 'STYLE' && tag !== 'META' && tag !== 'LINK') {
          el.style.setProperty('font-family', family, 'important');
        }
        var all = el.querySelectorAll('*');
        for (var i = 0; i < all.length; i++) {
          var c = all[i];
          var t = c.tagName;
          if (t !== 'SCRIPT' && t !== 'STYLE' && t !== 'META' && t !== 'LINK') {
            c.style.setProperty('font-family', family, 'important');
          }
        }
      } catch(e) {}
    }
    function sweep() {
      try {
        var links = document.querySelectorAll('link[rel=""preload""][as=""font""], link[as=""font""]');
        for (var i = links.length - 1; i >= 0; i--) { try { links[i].parentNode.removeChild(links[i]); } catch(e){} }
      } catch(e) {}
      try {
        for (var s = 0; s < document.styleSheets.length; s++) {
          var sheet = document.styleSheets[s];
          var rules;
          try { rules = sheet.cssRules; } catch(e) { continue; }
          if (!rules) continue;
          for (var r = rules.length - 1; r >= 0; r--) {
            try { if (rules[r].type === 5) sheet.deleteRule(r); } catch(e) {}
          }
        }
      } catch(e) {}
      try {
        if (document.fonts && document.fonts.forEach) {
          var faces = [];
          document.fonts.forEach(function(f){ faces.push(f); });
          for (var k = 0; k < faces.length; k++) { try { document.fonts.delete(faces[k]); } catch(e) {} }
        }
      } catch(e) {}
    }
    function start() {
      ensureStyle();
      if (mode === 'inline' || mode === 'nofonts') applyInline(document.documentElement);
      if (mode === 'nofonts') sweep();
      if (!window.__nuxeFontObserver && document.documentElement) {
        window.__nuxeFontObserver = new MutationObserver(function(muts){
          ensureStyle();
          for (var i = 0; i < muts.length; i++) {
            var added = muts[i].addedNodes;
            for (var j = 0; j < added.length; j++) {
              var n = added[j];
              if (n && n.nodeType === 1) {
                if (mode === 'inline' || mode === 'nofonts') applyInline(n);
                if (mode === 'nofonts' && (n.tagName === 'LINK' || n.tagName === 'STYLE')) sweep();
              }
            }
          }
        });
        window.__nuxeFontObserver.observe(document.documentElement, { childList: true, subtree: true });
      }
      if ((mode === 'inline' || mode === 'nofonts') && !window.__nuxeFontTimer) {
        window.__nuxeFontTimer = setInterval(function(){
          try {
            ensureStyle();
            applyInline(document.documentElement);
            if (mode === 'nofonts') sweep();
          } catch(e) {}
        }, 1000);
      }
      return 'font=' + mode;
    }
    if (document.documentElement) return start();
    document.addEventListener('DOMContentLoaded', start, { once: true });
    return 'font waiting';
  } catch (e) { return 'font err ' + e; }
})()
";
        }

        public const string GsiScript = @"
(function(){
  try {
    var css = 'iframe[src*=""accounts.google.com""], iframe[src*=""gstatic.com""], #credential_picker_container, .g_id_signin, #g_id_onload { display:none !important; visibility:hidden !important; }';
    var id = 'nuxe-gsi-style';
    var st = document.getElementById(id);
    if (!st) {
      var head = document.head || document.documentElement;
      if (head) {
        st = document.createElement('style');
        st.id = id;
        head.appendChild(st);
      }
    }
    if (st && st.textContent !== css) st.textContent = css;
    function purge(root) {
      try {
        var els = root.querySelectorAll('iframe[src*=""accounts.google.com""], iframe[src*=""gstatic.com""], script[src*=""accounts.google.com""], #credential_picker_container');
        for (var i = els.length - 1; i >= 0; i--) { try { els[i].parentNode.removeChild(els[i]); } catch(e) {} }
      } catch(e) {}
    }
    purge(document);
    if (!window.__nuxeGsiObserver && document.documentElement) {
      window.__nuxeGsiObserver = new MutationObserver(function(muts){
        for (var i = 0; i < muts.length; i++) {
          var added = muts[i].addedNodes;
          for (var j = 0; j < added.length; j++) {
            var n = added[j];
            if (n && n.nodeType === 1) purge(n.parentNode || document);
          }
        }
      });
      window.__nuxeGsiObserver.observe(document.documentElement, { childList: true, subtree: true });
    }
    return 'gsi blocked';
  } catch (e) { return 'gsi err ' + e; }
})()
";

        public const string ScrollActive = @"
(function(){
  try {
    var e = document.activeElement;
    if (!e || e === document.body || e === document.documentElement) return 'noactive';
    try { e.scrollIntoView({ block: 'center', inline: 'nearest' }); }
    catch (x) { try { e.scrollIntoView(true); } catch (y) {} }
    return 'scrolled';
  } catch (err) { return 'err'; }
})()
";

        public const string Probe = @"
(function(){
  try {
    if (window.top !== window) return JSON.stringify({ child: true });
    var root = document.documentElement;
    var body = document.body;

    function parseColor(value) {
      if (!value) return null;
      var m = /rgba?\(\s*([\d.]+)[,\s]+([\d.]+)[,\s]+([\d.]+)(?:[,\s\/]+([\d.]+%?))?\s*\)/i.exec(value);
      if (!m) return null;
      var alpha = 1;
      if (m[4]) alpha = m[4].slice(-1) === '%' ? parseFloat(m[4]) / 100 : parseFloat(m[4]);
      if (!(alpha > 0.01)) return null;
      function hex(part) {
        var n = Math.max(0, Math.min(255, Math.round(parseFloat(part))));
        return (n < 16 ? '0' : '') + n.toString(16);
      }
      return '#' + hex(m[1]) + hex(m[2]) + hex(m[3]);
    }

    function readTheme() {
      var themeAttr = root && root.dataset ? (root.dataset.theme || '') : '';
      var systemDark = false;
      try { systemDark = !!(window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches); } catch (e) {}
      var dark = themeAttr === 'dark' || (themeAttr !== 'light' && systemDark);
      var bg = null;
      try { if (body) bg = parseColor(getComputedStyle(body).backgroundColor); } catch (e) {}
      if (!bg) { try { if (root) bg = parseColor(getComputedStyle(root).backgroundColor); } catch (e) {} }
      if (!bg) bg = dark ? '#000000' : '#ffffff';
      return { dark: dark, background: bg };
    }

    function hasNativeSplash() {
      if (!root || root.hasAttribute('data-rendered')) return false;
      return !!(document.getElementById('loading-x-anim-svgs') &&
        document.getElementById('loading-x-anim-0'));
    }

    function pathIsLogin(path) {
      var p = (path || '').toLowerCase();
      return p.indexOf('/i/flow/login') === 0 ||
        p.indexOf('/login') === 0 ||
        p.indexOf('/account/access') === 0 ||
        p.indexOf('/i/flow/signup') === 0;
    }

    function signedOutHint() {
      var path = location.pathname || '';
      if (pathIsLogin(path)) return true;
      if (path === '/' || path === '') {
        if (document.querySelector('a[href=\'/login\'], a[href*=\'/i/flow/login\']') ||
            document.querySelector('[data-testid=\'loginButton\'], [data-testid=\'signupButton\']')) return true;
        var els = document.querySelectorAll('a, button');
        for (var i = 0; i < els.length; i++) {
          var el = els[i];
          var t = ((el.innerText || el.textContent || '') + ' ' + (el.getAttribute('aria-label') || '') + ' ' + (el.getAttribute('data-testid') || '')).toLowerCase();
          if (t.indexOf('sign in') >= 0 || t.indexOf('log in') >= 0 || t.indexOf('login') >= 0 ||
              t.indexOf('sign up') >= 0 || t.indexOf('create account') >= 0) return true;
        }
      }
      return false;
    }

    function timelineReady() {
      if (!body) return false;
      var path = location.pathname || '';
      if (pathIsLogin(path)) return false;
      if (document.querySelector('article[data-testid=\'tweet\']')) return true;
      var primary = document.querySelector('[data-testid=\'primaryColumn\']');
      var homeLink = document.querySelector('[data-testid=\'AppTabBar_Home_Link\']');
      if (primary && homeLink && primary.querySelector('[data-testid=\'cellInnerDiv\']')) return true;
      return false;
    }

    var theme = readTheme();
    return JSON.stringify({
      nativeSplash: hasNativeSplash(),
      ready: timelineReady(),
      signedOut: signedOutHint(),
      dark: theme.dark,
      background: theme.background,
      path: (location.pathname || '') + (location.search || ''),
      href: location.href,
      readyState: document.readyState
    });
  } catch (e) {
    return JSON.stringify({ error: String(e) });
  }
})()
";

        public const string Diag = @"
(function(){
  try {
    function txt(el){ return ((el && (el.innerText || el.textContent)) || '').replace(/\s+/g, ' ').trim(); }
    var out = {};
    out.title = document.title || '';
    out.href = location.href;
    out.text = txt(document.body).slice(0, 500);
    var controls = [];
    var els = document.querySelectorAll('a[href],button,[role=button]');
    for (var i = 0; i < els.length && controls.length < 20; i++) {
      var e = els[i];
      controls.push({ tag: e.tagName, tid: e.getAttribute('data-testid') || '', href: e.getAttribute('href') || '',
        aria: e.getAttribute('aria-label') || '', text: txt(e).slice(0, 40) });
    }
    out.controls = controls;
    var vids = document.querySelectorAll('video');
    out.videos = vids.length;
    var vinfo = [];
    for (var v = 0; v < vids.length; v++) {
      var vd = vids[v];
      vinfo.push({ src: (vd.currentSrc || vd.src || '').slice(0, 100), paused: vd.paused,
        rs: vd.readyState, loop: vd.loop, t: vd.currentTime });
    }
    out.videoInfo = vinfo;
    out.canvases = document.querySelectorAll('canvas').length;
    out.svgs = document.querySelectorAll('svg').length;
    try { out.animations = document.getAnimations ? document.getAnimations().length : -1; } catch (e) { out.animations = -2; }
    out.bodyChildren = document.body ? document.body.children.length : 0;
    var vp = document.querySelector('meta[name=viewport]');
    out.viewport = vp ? vp.getAttribute('content') : '';
    return JSON.stringify(out);
  } catch (e) { return JSON.stringify({ error: String(e) }); }
})()
";

        public static string ThemeScript(bool dark)
        {
            return @"
(function(){
  var dark = " + (dark ? "true" : "false") + @";
  window.__osmosisTheme = dark ? 'dark' : 'light';
  try {
    var orig = window.matchMedia ? window.matchMedia.bind(window) : null;
    try { window.__osmosisNativeDark = orig ? orig('(prefers-color-scheme: dark)').matches : null; } catch(e) { window.__osmosisNativeDark = 'err'; }
    function fake(matches){
      return {
        matches: matches, media: '', onchange: null,
        addListener: function(){}, removeListener: function(){},
        addEventListener: function(){}, removeEventListener: function(){},
        dispatchEvent: function(){ return false; }
      };
    }
    window.matchMedia = function(q){
      q = String(q || '');
      if (/prefers-color-scheme\s*:\s*dark/i.test(q)) return fake(dark);
      if (/prefers-color-scheme\s*:\s*light/i.test(q)) return fake(!dark);
      return orig ? orig(q) : fake(false);
    };
  } catch(e) {}
  try {
    var root = document.documentElement;
    if (root) {
      root.style.colorScheme = dark ? 'dark' : 'light';
      root.setAttribute('data-osmosis-theme', dark ? 'dark' : 'light');
    }
  } catch(e) {}
  function rewrite(sheet, dark) {
    var rules;
    try { rules = sheet.cssRules; } catch(e) { return; }
    if (!rules) return;
    for (var i = rules.length - 1; i >= 0; i--) {
      var r = rules[i];
      if (r.media && r.cssRules) {
        var cond = r.conditionText || (r.media && r.media.mediaText) || '';
        if (cond.toLowerCase().indexOf('prefers-color-scheme') >= 0) {
          var wantsDark = /prefers-color-scheme\s*:\s*dark/i.test(cond);
          var wantsLight = /prefers-color-scheme\s*:\s*light/i.test(cond);
          var match = (wantsDark && dark) || (wantsLight && !dark);
          if (match) {
            for (var j = r.cssRules.length - 1; j >= 0; j--) {
              try { sheet.insertRule(r.cssRules[j].cssText, i); } catch(e) {}
            }
            try { sheet.deleteRule(i); } catch(e) {}
          } else {
            try { sheet.deleteRule(i); } catch(e) {}
          }
        } else if (r.cssRules) {
          rewrite(r, dark);
        }
      } else if (r.styleSheet) {
        rewrite(r.styleSheet, dark);
      }
    }
  }
  try {
    for (var s = 0; s < document.styleSheets.length; s++) rewrite(document.styleSheets[s], dark);
  } catch(e) {}
})();
";
        }

        public static string BuildViewportScript(double cssWidth)
        {
            int width = Math.Max(1, (int)Math.Round(cssWidth));
            return @"
(function(){
  try {
    var head = document.head || document.documentElement;
    if (!head) return 'nohead';
    var m = document.querySelector('meta[name=viewport]');
    if (!m) {
      m = document.createElement('meta');
      m.setAttribute('name', 'viewport');
      head.appendChild(m);
    }
    var content = 'width=__CSSWIDTH__';
    if (m.getAttribute('content') !== content) m.setAttribute('content', content);
    return 'viewport=' + content;
  } catch(e) { return 'err ' + e; }
})()
".Replace("__CSSWIDTH__", width.ToString(CultureInfo.InvariantCulture));
        }
    }
}
