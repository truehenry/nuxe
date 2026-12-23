using System;
using System.Globalization;
using System.Text;

namespace NuXe
{
    internal static class Scripts
    {
        public const string Ping = "(function(){return 'pong';})()";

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
        p.indexOf('/i/flow/signup') === 0 ||
        p.indexOf('/i/jf/onboarding') === 0;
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
