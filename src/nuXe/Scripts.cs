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

        public const string NetDiag = @"(function(){
  try {
    if (window.__nuxeNetDiag) return 'already';
    window.__nuxeNetDiag = true;
    var count = 0;
    function clip(s, n) {
      s = String(s == null ? '' : s);
      return s.length > n ? s.slice(0, n) + '...[len=' + s.length + ']' : s;
    }
    function log(s) {
      if (count++ >= 350) return;
      try { console.log('[nuxe-net] ' + clip(s, 1900)); } catch (e) {}
    }
    function tv(fn, d) {
      try { return fn(); } catch (e) { return d !== undefined ? d : ('err:' + (e && e.name)); }
    }
    function bv(fn) { try { return !!fn(); } catch (e) { return false; } }
    function mm(q) {
      try { return window.matchMedia && window.matchMedia(q).matches; } catch (e) { return 'err'; }
    }
    function push(arr, k, v) {
      if (v === undefined) return;
      arr.push(k + '=' + v);
    }
    try {
      var e = [];
      push(e, 'ua', navigator.userAgent);
      push(e, 'platform', navigator.platform);
      push(e, 'vendor', navigator.vendor);
      push(e, 'appName', navigator.appName);
      push(e, 'lang', navigator.language);
      push(e, 'langs', (navigator.languages || []).join(','));
      push(e, 'tz', tv(function(){ return Intl.DateTimeFormat().resolvedOptions().timeZone; }, ''));
      push(e, 'intl', tv(function(){ var o = Intl.DateTimeFormat().resolvedOptions(); return o.locale + '/' + o.calendar + '/' + o.numberingSystem; }, ''));
      push(e, 'offset', new Date().getTimezoneOffset());
      push(e, 'screen', screen.width + 'x' + screen.height);
      push(e, 'avail', screen.availWidth + 'x' + screen.availHeight);
      push(e, 'depth', screen.colorDepth + '/' + (screen.pixelDepth || 0));
      push(e, 'win', window.innerWidth + 'x' + window.innerHeight);
      push(e, 'outer', window.outerWidth + 'x' + window.outerHeight);
      push(e, 'dpr', window.devicePixelRatio);
      push(e, 'orient', tv(function(){ return screen.orientation ? screen.orientation.type + '/' + screen.orientation.angle : 'none'; }, 'none'));
      push(e, 'touch', navigator.maxTouchPoints);
      push(e, 'cookie', navigator.cookieEnabled);
      push(e, 'dnt', navigator.doNotTrack);
      push(e, 'cores', navigator.hardwareConcurrency);
      push(e, 'mem', navigator.deviceMemory);
      push(e, 'standalone', navigator.standalone);
      push(e, 'webdriver', navigator.webdriver);
      push(e, 'uad', navigator.userAgentData ? 'yes' : 'no');
      push(e, 'pdf', navigator.pdfViewerEnabled);
      push(e, 'plugins', navigator.plugins ? navigator.plugins.length + ':' + Array.prototype.map.call(navigator.plugins, function(p){ return p.name; }).join('|') : 'none');
      push(e, 'vis', document.visibilityState + '/' + document.hidden);
      push(e, 'secure', window.isSecureContext);
      push(e, 'mm', ['(pointer: coarse)','(pointer: fine)','(hover: hover)','(hover: none)','(any-pointer: coarse)','(prefers-color-scheme: dark)','(display-mode: standalone)','(prefers-reduced-motion: reduce)'].map(function(q){ return q.indexOf('color-scheme') >= 0 ? (mm(q) ? 'dark' : 'light') : (mm(q) ? '1' : '0'); }).join(''));
      log('env ' + e.join(' '));
    } catch (err) { log('env-err ' + err); }

    try {
      var f = [];
      f.push('subtle=' + bv(function(){ return window.crypto && crypto.subtle; }));
      f.push('urlparse=' + typeof URL.parse);
      f.push('withResolvers=' + typeof Promise.withResolvers);
      f.push('idle=' + typeof requestIdleCallback);
      f.push('worker=' + typeof Worker);
      f.push('blob=' + typeof Blob);
      f.push('bloburl=' + (window.URL && typeof URL.createObjectURL));
      f.push('idbdb=' + (window.indexedDB && typeof indexedDB.databases));
      f.push('ls=' + bv(function(){ return window.localStorage; }));
      f.push('ss=' + bv(function(){ return window.sessionStorage; }));
      f.push('sw=' + (navigator.serviceWorker ? 'yes' : 'no'));
      f.push('caches=' + (window.caches ? 'yes' : 'no'));
      f.push('locks=' + (navigator.locks ? 'yes' : 'no'));
      f.push('notif=' + (window.Notification ? Notification.permission : 'none'));
      f.push('push=' + (window.PushManager ? 'yes' : 'no'));
      f.push('md=' + (navigator.mediaDevices ? 'yes' : 'no'));
      f.push('mc=' + (navigator.mediaCapabilities ? 'yes' : 'no'));
      f.push('share=' + (navigator.share ? 'yes' : 'no'));
      f.push('clip=' + (navigator.clipboard ? 'yes' : 'no'));
      f.push('webgl2=' + (window.WebGL2RenderingContext ? 'yes' : 'no'));
      f.push('offscreen=' + (window.OffscreenCanvas ? 'yes' : 'no'));
      f.push('touchEv=' + ('ontouchstart' in window) + '/' + (window.TouchEvent ? 1 : 0) + '/' + (window.PointerEvent ? 1 : 0));
      f.push('safari=' + (window.safari ? 'yes' : 'no'));
      f.push('chrome=' + (window.chrome ? 'yes' : 'no'));
      f.push('webkit=' + (window.webkit ? 'yes' : 'no'));
      log('feat ' + f.join(' '));
    } catch (err2) { log('feat-err ' + err2); }

    try {
      var kw = ['caption','icon','menu','message-box','small-caption','status-bar'];
      var div = document.createElement('div');
      (document.body || document.documentElement).appendChild(div);
      var seen = [];
      for (var i = 0; i < kw.length; i++) {
        div.setAttribute('style', 'font: ' + kw[i] + ' !important');
        var ff = tv(function(){ return getComputedStyle(div).fontFamily; }, '');
        if (seen.indexOf(ff) < 0) seen.push(ff);
      }
      if (div.parentNode) div.parentNode.removeChild(div);
      log('sysfont ' + seen.join(' | '));
    } catch (err3) { log('sysfont-err ' + err3); }

    try {
      var cv = document.createElement('canvas');
      cv.width = 260; cv.height = 50;
      var cx = cv.getContext('2d');
      if (cx) {
        var fonts = ['-apple-system','system-ui','Helvetica Neue','Helvetica','Arial','Times New Roman','Courier New','Georgia','Verdana','Trebuchet MS','Avenir','Avenir Next','Optima','Futura','Gill Sans','Baskerville','Didot','American Typewriter','Palatino','Segoe UI','Tahoma','Calibri','Cambria','Consolas','Courier','Lucida Grande','Menlo','Monaco','SF Pro Text','Roboto'];
        var found = [];
        var bases = ['monospace','serif','sans-serif'];
        for (var fi = 0; fi < fonts.length; fi++) {
          var name = fonts[fi];
          var hit = false;
          for (var bi = 0; bi < bases.length; bi++) {
            cx.font = '40px monospace';
            var w0 = cx.measureText('mmmmmmmmmmlli').width;
            cx.font = '40px serif';
            var w1 = cx.measureText('mmmmmmmmmmlli').width;
            cx.font = '40px sans-serif';
            var w2 = cx.measureText('mmmmmmmmmmlli').width;
            var base = bi === 0 ? w0 : (bi === 1 ? w1 : w2);
            cx.font = '40px ""' + name + '"", ' + bases[bi];
            var w = cx.measureText('mmmmmmmmmmlli').width;
            if (Math.abs(w - base) > 0.5) { hit = true; break; }
          }
          if (hit) found.push(name);
        }
        log('fonts ' + found.join('|'));
      }
    } catch (err4) { log('fonts-err ' + err4); }

    try {
      var gcv = document.createElement('canvas');
      var gl = gcv.getContext('webgl') || gcv.getContext('experimental-webgl');
      if (gl) {
        var g = [];
        g.push('vendor=' + gl.getParameter(gl.VENDOR));
        g.push('renderer=' + gl.getParameter(gl.RENDERER));
        g.push('version=' + gl.getParameter(gl.VERSION));
        var ext = gl.getExtension('WEBGL_debug_renderer_info');
        if (ext) {
          g.push('uvendor=' + gl.getParameter(ext.UNMASKED_VENDOR_WEBGL));
          g.push('urenderer=' + gl.getParameter(ext.UNMASKED_RENDERER_WEBGL));
        }
        log('webgl ' + g.join(' '));
      } else {
        log('webgl null');
      }
    } catch (err5) { log('webgl-err ' + err5); }

    try {
      if (navigator.permissions && navigator.permissions.query) {
        var pnames = ['notifications','geolocation','camera','microphone','clipboard-read','clipboard-write','persistent-storage','push','storage-access','top-level-storage-access','midi','screen-wake-lock','bluetooth','local-fonts'];
        var out = [], left = pnames.length;
        for (var pi = 0; pi < pnames.length; pi++) {
          (function(nm){
            try {
              navigator.permissions.query({ name: nm }).then(function(st){
                out.push(nm + '=' + (st && st.state));
                if (--left === 0) log('perms ' + out.join(' '));
              }, function(er){
                out.push(nm + '=err:' + (er && er.name));
                if (--left === 0) log('perms ' + out.join(' '));
              });
            } catch (er) {
              out.push(nm + '=throw:' + (er && er.name));
              if (--left === 0) log('perms ' + out.join(' '));
            }
          })(pnames[pi]);
        }
      } else {
        log('perms none');
      }
    } catch (err6) { log('perms-err ' + err6); }

    try {
      if (window.indexedDB && indexedDB.databases) {
        indexedDB.databases().then(function(dbs){
          log('idbs ' + dbs.length + ':' + dbs.map(function(d){ return d.name; }).join('|'));
        }, function(er){ log('idbs-err ' + (er && er.name)); });
      }
    } catch (err7) { log('idbs-throw ' + err7); }

    try {
      if (navigator.mediaCapabilities && navigator.mediaCapabilities.decodingInfo) {
        var codecs = ['audio/ogg; codecs=vorbis','audio/ogg; codecs=flac','audio/mp4; codecs=""mp4a.40.2""','audio/mpeg; codecs=""mp3""','video/mp4; codecs=""avc1.42E01E""'];
        var mleft = codecs.length, mout = [];
        codecs.forEach(function(cc){
          var cfg = { type: 'file' };
          if (/^video/.test(cc)) cfg.video = { contentType: cc, width: 1920, height: 1080, bitrate: 120000, framerate: 60 };
          else cfg.audio = { contentType: cc, channels: '2', bitrate: 300000, samplerate: 5200 };
          try {
            navigator.mediaCapabilities.decodingInfo(cfg).then(function(r){ mout.push(cc.split(';')[0] + '=' + r.supported); if (--mleft === 0) log('mediacap ' + mout.join(' ')); },
              function(er){ mout.push(cc.split(';')[0] + '=err:' + (er && er.name)); if (--mleft === 0) log('mediacap ' + mout.join(' ')); });
          } catch (er) {
            mout.push(cc.split(';')[0] + '=throw'); if (--mleft === 0) log('mediacap ' + mout.join(' '));
          }
        });
      }
    } catch (err8) { log('mediacap-err ' + err8); }

    function redactField(k, v) {
      var lk = String(k || '').toLowerCase();
      var val = String(v == null ? '' : v);
      if (/pass/.test(lk)) return k + ':<pwd len=' + val.length + '>';
      if (/user|email|phone|login|identifier|handle/.test(lk)) return k + ':<id len=' + val.length + '>';
      if (/castle|prelude|signal|token|csrf|auth|secret|session|device/.test(lk)) {
        return k + ':len=' + val.length + ',pre=' + val.slice(0, 6) + ',suf=' + val.slice(-4);
      }
      return k + ':len=' + val.length + (val.length <= 24 ? ',v=' + val : '');
    }
    function describeParams(s) {
      try {
        var parts = String(s).split('&');
        var out = [];
        for (var i = 0; i < parts.length && out.length < 24; i++) {
          var p = parts[i];
          if (!p) continue;
          var eq = p.indexOf('=');
          var k = eq >= 0 ? p.slice(0, eq) : p;
          var v = eq >= 0 ? p.slice(eq + 1) : '';
          try { k = decodeURIComponent(k.replace(/\+/g, ' ')); } catch (e1) {}
          try { v = decodeURIComponent(v.replace(/\+/g, ' ')); } catch (e2) {}
          out.push(redactField(k, v));
        }
        return out.join(', ');
      } catch (e) { return 'params-err'; }
    }
    function describeBody(body) {
      if (body == null) return '';
      try {
        if (typeof body === 'string') {
          if (body.indexOf('=') >= 0 && body.indexOf('&') >= 0 || /^[^=&]+=/.test(body)) return describeParams(body);
          return 'text len=' + body.length;
        }
        if (typeof URLSearchParams !== 'undefined' && body instanceof URLSearchParams) return describeParams(body.toString());
        if (typeof FormData !== 'undefined' && body instanceof FormData) {
          var out = [];
          body.forEach(function(v, k){
            if (out.length < 24) out.push(redactField(k, typeof v === 'string' ? v : '[file]'));
          });
          return out.join(', ');
        }
        if (typeof ArrayBuffer !== 'undefined' && (body instanceof ArrayBuffer || ArrayBuffer.isView(body))) return 'binary len=' + (body.byteLength || 0);
        if (body.size !== undefined) return 'blob len=' + body.size;
        return 'obj ' + clip(JSON.stringify(body), 120);
      } catch (e) { return 'body-err ' + e; }
    }
    function sanitize(obj, depth) {
      if (depth > 4) return '[deep]';
      if (obj === null || typeof obj !== 'object') {
        if (typeof obj === 'string' && obj.length > 220) return '[str len=' + obj.length + ']';
        return obj;
      }
      if (Array.isArray(obj)) {
        var arr = [];
        for (var i = 0; i < obj.length && i < 10; i++) arr.push(sanitize(obj[i], depth + 1));
        if (obj.length > 10) arr.push('[+' + (obj.length - 10) + ']');
        return arr;
      }
      var out = {};
      for (var k in obj) {
        if (!Object.prototype.hasOwnProperty.call(obj, k)) continue;
        if (/pass|secret|cookie|session|csrf|authenticity/i.test(k)) { out[k] = '[redacted]'; continue; }
        out[k] = sanitize(obj[k], depth + 1);
      }
      return out;
    }
    function b64(u8, max) {
      try {
        var n = Math.min(u8.length, max);
        var s = '';
        for (var i = 0; i < n; i++) s += String.fromCharCode(u8[i]);
        return btoa(s);
      } catch (e) { return ''; }
    }
    function handleResp(url, status, ct, ab) {
      try {
        var u8 = new Uint8Array(ab);
        var head = '';
        try { head = String.fromCharCode.apply(null, u8.subarray(0, 4)); } catch (e) {}
        var looksJson = /json/i.test(ct || '') || head.charAt(0) === '{' || head.charAt(0) === '[';
        if (looksJson) {
          try {
            var txt = new TextDecoder('utf-8').decode(u8);
            var parsed = JSON.parse(txt);
            log('rbody ' + clip(url, 100) + ' json ' + clip(JSON.stringify(sanitize(parsed, 0)), 1500));
            return;
          } catch (e1) {}
          try {
            var txt2 = new TextDecoder('utf-8').decode(u8);
            log('rtext ' + clip(url, 100) + ' ' + clip(txt2.replace(/\s+/g, ' '), 1200));
            return;
          } catch (e2) {}
        }
        log('rb64 ' + clip(url, 100) + ' len=' + u8.length + ' b64=' + b64(u8, 900));
      } catch (e) { log('rbody-err ' + e); }
    }
    function describeInputs(label) {
      try {
        var els = document.querySelectorAll('input, textarea, select');
        var out = [];
        for (var i = 0; i < els.length && out.length < 24; i++) {
          var el = els[i];
          var nm = el.getAttribute('name') || '';
          var id = el.id || '';
          var ty = el.getAttribute('type') || el.tagName.toLowerCase();
          var val = el.value || '';
          var lk = (nm + ' ' + id + ' ' + ty).toLowerCase();
          var desc = (nm || id || '?') + ':' + ty + ':len=' + val.length;
          if (/pass/.test(lk)) desc += ':pwd';
          else if (/user|email|phone|login|identifier/.test(lk)) desc += ':id';
          else if (val.length && /castle|prelude|signal|token|csrf|auth|secret|session|device/.test(lk)) desc += ':pre=' + val.slice(0, 6) + ':suf=' + val.slice(-4);
          else if (val.length && val.length <= 32 && !/hidden/.test(ty)) desc += ':v=' + val;
          out.push(desc);
        }
        log('inputs ' + label + ' ' + out.join(' | '));
      } catch (e) { log('inputs-err ' + e); }
    }
    function pageState(label) {
      try {
        var body = document.body;
        var txt = body ? String(body.innerText || body.textContent || '').replace(/\s+/g, ' ').trim() : '';
        log('page ' + label + ' href=' + clip(location.href, 160) + ' title=' + clip(document.title, 80) + ' text=' + clip(txt, 700));
      } catch (e) { log('page-err ' + e); }
    }
    function shouldLog(url, method) {
      if (!url) return false;
      if (/abs\.twimg\.com|pbs\.twimg\.com|video\.twimg\.com/i.test(url)) return false;
      if (/api\.x\.com\/1\.1\/(flow\/timeline\.json|graphql\/viewer_context\.json|help\/settings\.json)/i.test(url)) return false;
      return true;
    }
    var origFetch = window.fetch;
    if (origFetch) {
      window.fetch = function(input, init) {
        var url = '';
        try { url = typeof input === 'string' ? input : ((input && input.url) || String(input)); } catch (e) {}
        var method = 'GET';
        try { method = (init && init.method) || (input && input.method) || 'GET'; } catch (e) {}
        var tx = false;
        try {
          var h = (init && init.headers) || (input && input.headers);
          if (h && typeof h.has === 'function') tx = h.has('x-client-transaction-id');
          else if (h && typeof h === 'object') {
            for (var k in h) if (String(k).toLowerCase() === 'x-client-transaction-id') tx = true;
          }
        } catch (e) {}
        var show = shouldLog(url, method);
        var started = Date.now();
        if (show) {
          var bd = '';
          try { bd = (init && init.body != null) ? describeBody(init.body) : ''; } catch (e) {}
          var hn = '';
          try {
            var hh = (init && init.headers);
            if (hh && typeof hh.forEach === 'function') { var an = []; hh.forEach(function(v, k){ an.push(k); }); hn = an.join(','); }
            else if (hh && typeof hh === 'object') { hn = Object.keys(hh).join(','); }
          } catch (e) {}
          log('F> ' + method + ' ' + clip(url, 220) + ' tx=' + (tx ? '1' : '0') + (hn ? ' h=[' + hn + ']' : '') + (bd ? ' body=[' + bd + ']' : ''));
        }
        return origFetch.apply(this, arguments).then(function(resp) {
          if (show) {
            var hd = '';
            try { hd = ' ct=' + resp.headers.get('content-type') + ' ce=' + resp.headers.get('content-encoding') + ' jf=' + resp.headers.get('x-jf-tag') + ' srv=' + resp.headers.get('server'); } catch (e) {}
            log('F< ' + method + ' ' + clip(url, 190) + ' -> ' + resp.status + ' ' + (Date.now() - started) + 'ms' + hd);
            try {
              if (/onboarding\/web\/actions|jf\.x\.com|prelude|castle/i.test(url)) {
                resp.clone().arrayBuffer().then(function(ab){ handleResp(url, resp.status, tv(function(){ return resp.headers.get('content-type'); }, ''), ab); }, function(er){ log('rbody-fail ' + clip(url, 100) + ' ' + er); });
              }
            } catch (e) {}
            if (/onboarding\/web\/actions\/(login_enter_password|begin_login)/i.test(url)) {
              setTimeout(function(){ pageState('after-' + method + '-1'); describeInputs('after-1'); }, 1200);
              setTimeout(function(){ pageState('after-' + method + '-2'); describeInputs('after-2'); }, 2800);
            }
          }
          return resp;
        }, function(err) {
          if (show) log('F!! ' + method + ' ' + clip(url, 220) + ' ' + clip((err && (err.name + ':' + err.message)) || err, 220));
          throw err;
        });
      };
    }
    try {
      var oxmlopen = XMLHttpRequest && XMLHttpRequest.prototype.open;
      var oxmlsend = XMLHttpRequest && XMLHttpRequest.prototype.send;
      var oxmlset = XMLHttpRequest && XMLHttpRequest.prototype.setRequestHeader;
      if (oxmlopen && oxmlsend) {
        XMLHttpRequest.prototype.open = function(m, u) {
          try { this.__nuxe = { m: m, u: String(u || ''), tx: false, b: arguments.length > 4 }; } catch (e) {}
          return oxmlopen.apply(this, arguments);
        };
        if (oxmlset) {
          XMLHttpRequest.prototype.setRequestHeader = function(n, v) {
            try { if (this.__nuxe && String(n).toLowerCase() === 'x-client-transaction-id') this.__nuxe.tx = true; } catch (e) {}
            return oxmlset.apply(this, arguments);
          };
        }
        XMLHttpRequest.prototype.send = function(body) {
          try {
            var meta = this.__nuxe;
            if (meta && shouldLog(meta.u, meta.m)) {
              var started = Date.now();
              var bd = body != null ? describeBody(body) : '';
              log('X> ' + meta.m + ' ' + clip(meta.u, 220) + ' tx=' + (meta.tx ? '1' : '0') + (bd ? ' body=[' + bd + ']' : ''));
              this.addEventListener('loadend', function(){
                try {
                  log('X< ' + meta.m + ' ' + clip(meta.u, 190) + ' -> ' + this.status + ' ' + (Date.now() - started) + 'ms ct=' + (this.getResponseHeader ? this.getResponseHeader('content-type') : ''));
                  if (/onboarding\/web\/actions|jf\.x\.com|prelude|castle/i.test(meta.u) && (this.status >= 200 && this.status < 500)) {
                    if (this.responseType === '' || this.responseType === 'text') log('Xbody ' + clip(meta.u, 100) + ' ' + clip(String(this.responseText || '').replace(/\s+/g, ' '), 500));
                  }
                } catch (e) {}
              });
            }
          } catch (e) {}
          return oxmlsend.apply(this, arguments);
        };
      }
    } catch (e) {}
    try {
      if (navigator.sendBeacon) {
        var ob = navigator.sendBeacon.bind(navigator);
        navigator.sendBeacon = function(url, data) {
          try { log('B> ' + clip(url, 220) + ' body=[' + describeBody(data) + ']'); } catch (e) {}
          return ob(url, data);
        };
      }
    } catch (e) {}
    try {
      if (window.Worker) {
        var OW = window.Worker;
        var NW = function(url, opts) {
          log('worker new ' + clip(url, 200) + ' opts=' + clip(opts ? JSON.stringify(opts) : '', 60));
          try {
            var w = new OW(url, opts);
            try { w.addEventListener('error', function(ev){ log('worker error ' + clip((ev && (ev.message || ev.filename)) || 'unknown', 200)); }); } catch (e) {}
            return w;
          } catch (e) { log('worker throw ' + clip(e, 200)); throw e; }
        };
        NW.prototype = OW.prototype;
        window.Worker = NW;
      }
    } catch (e) {}
    try {
      window.addEventListener('unhandledrejection', function(ev) {
        try { log('reject ' + clip((ev && ev.reason && (ev.reason.message || ev.reason)) || 'unknown', 220)); } catch (e) {}
      });
    } catch (e) {}
    try {
      window.addEventListener('error', function(ev) {
        try {
          var t = ev && ev.target;
          if (t && (t.tagName === 'SCRIPT' || t.tagName === 'LINK')) log('res-error ' + clip(t.src || t.href || '', 200));
          else if (ev && ev.message) log('js-error ' + clip(ev.message, 200));
        } catch (e) {}
      }, true);
    } catch (e) {}

    try {
      var hnames = [];
      var oh = origFetch;
      log('cookies ' + String(document.cookie || '').split(';').map(function(x){ return x.trim().split('=')[0]; }).filter(Boolean).join(','));
    } catch (e) {}
    try {
      var extra = [];
      extra.push('webglCtx=' + (typeof WebGLRenderingContext) + '/' + (typeof WebGL2RenderingContext));
      var cg = document.createElement('canvas');
      var gerr = '';
      cg.addEventListener('webglcontextcreationerror', function(ev){ gerr = (ev && (ev.statusMessage || ev.message)) || 'evt'; });
      var g1 = null, g2 = null;
      try { g1 = cg.getContext('webgl'); } catch (e1) { gerr += ' throw1=' + (e1 && e1.name); }
      try { var cg2 = document.createElement('canvas'); g2 = cg2.getContext('webgl2') || cg2.getContext('experimental-webgl'); } catch (e2) { gerr += ' throw2=' + (e2 && e2.name); }
      extra.push('webgl=' + !!g1 + '/' + !!g2 + ' gerr=' + gerr);
      try { extra.push('gl=' + (g1 ? g1.getParameter(g1.VENDOR) + ',' + g1.getParameter(g1.RENDERER) + ',' + g1.getParameter(g1.VERSION) : 'none')); } catch (e3) {}
      var ac = window.AudioContext || window.webkitAudioContext;
      var osc = window.OfflineAudioContext || window.webkitOfflineAudioContext;
      extra.push('audio=' + (typeof ac) + '/' + (typeof osc));
      extra.push('offscreen=' + (typeof OffscreenCanvas) + ' rtc=' + (typeof RTCPeerConnection) + ' authn=' + (typeof PublicKeyCredential) + ' wake=' + (typeof WakeLock));
      extra.push('speech=' + (typeof webkitSpeechRecognition) + ' speechSyn=' + (typeof speechSynthesis) + ' gamepad=' + (typeof Gamepad) + ' bt=' + (typeof Bluetooth) + ' usb=' + (typeof USB));
      extra.push('payment=' + (typeof PaymentRequest) + ' xr=' + (typeof XRSystem) + ' gpu=' + (typeof navigator.gpu) + ' cred=' + (typeof Credential));
      extra.push('devmem=' + navigator.deviceMemory + ' concurrency=' + navigator.hardwareConcurrency + ' standalone=' + navigator.standalone + ' appbadge=' + (typeof navigator.clearAppBadge) + ' saf=' + (typeof window.safari));
      extra.push('mcap=' + (typeof navigator.mediaCapabilities) + ' md=' + (typeof navigator.mediaDevices) + ' sw=' + (typeof navigator.serviceWorker) + ' notif=' + (typeof Notification) + '/' + (window.Notification ? Notification.permission : 'x'));
      extra.push('databases=' + (window.indexedDB && typeof indexedDB.databases) + ' storage=' + (navigator.storage ? typeof navigator.storage.estimate + '/' + typeof navigator.storage.getDirectory : 'none') + ' fontcheck=' + (document.fonts ? typeof document.fonts.check + '/' + document.fonts.size : 'none'));
      log('probe2 ' + extra.join(' '));
    } catch (e) { log('probe2-err ' + e); }
    try {
      if (window.fetch) {
        fetch('https://kittens.sh/api/all?n=' + Date.now(), { cache: 'no-store', credentials: 'omit' }).then(function(resp){
          return resp.text().then(function(t){ return { st: resp.status, t: t }; });
        }).then(function(o){
          try {
            var d = JSON.parse(o.t);
            var h2 = d.http2 || {};
            var hs = (h2.headers || []).map(function(pair){ return pair[0] + '=' + String(pair[1]).slice(0, 160); }).join(' ; ');
            log('kitst=' + o.st + ' ja3=' + d.ja3_hash + ' ja4=' + d.ja4 + ' proto=' + d.protocol + ' ak=' + h2.akamai_fingerprint_hash + ' h2set=' + JSON.stringify(h2.settings || []) + ' porder=' + JSON.stringify(h2.pseudo_header_order || []) + ' hdrs=[' + hs + ']');
          } catch (e4) { log('kittens-bad ' + clip(o.t, 300)); }
        }, function(er){ log('kittens-err ' + clip((er && (er.name + ':' + er.message)) || er, 200)); });
      }
    } catch (e) {}

    log('installed ' + location.href);
    setTimeout(function(){ pageState('t5'); describeInputs('t5'); }, 5000);
    setTimeout(function(){ pageState('t12'); describeInputs('t12'); }, 12000);
    return 'ok';
  } catch (e) {
    return 'err ' + e;
  }
})()

";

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
