using System;

namespace NuTeams
{
    internal static class Scripts
    {
        public const string Ping = "(function(){return 'pong';})()";

        // Keep the focused field visible above the keyboard.
        public const string ScrollActive = @"
(function(){
  try {
    var e = document.activeElement;
    if (!e || e === document.body || e === document.documentElement) return 'noactive';
    var r = e.getBoundingClientRect();
    if (r.height < 2 || r.width < 2 || (r.top >= 0 && r.bottom <= window.innerHeight)) return 'visible';
    try { e.scrollIntoView({ block: 'nearest', inline: 'nearest' }); }
    catch (x) { try { e.scrollIntoView(true); } catch (y) {} }
    return 'scrolled';
  } catch (err) { return 'err'; }
})()
";


        // Make the desktop-site layout usable on a 360x568 touch screen: keep the
        // viewport pinned to device width, expose coarse/no-hover media features so
        // responsive/touch CSS activates, and make taps immediate.
        public const string MobileFit = @"
(function(){
  try {
    var d = document;
    var vp = d.querySelector('meta[name=viewport]');
    if (!vp) {
      vp = d.createElement('meta');
      vp.setAttribute('name', 'viewport');
      (d.head || d.documentElement).appendChild(vp);
    }
    vp.setAttribute('content', 'width=device-width, initial-scale=1, maximum-scale=1, user-scalable=no, viewport-fit=cover');
    if (window.__nteamsMobile) return 'ok';
    window.__nteamsMobile = 1;
    try {
      var orig = window.matchMedia ? window.matchMedia.bind(window) : null;
      if (orig) {
        function fake(matches, media){
          return {
            matches: matches, media: media, onchange: null,
            addListener: function(){}, removeListener: function(){},
            addEventListener: function(){}, removeEventListener: function(){},
            dispatchEvent: function(){ return false; }
          };
        }
        window.matchMedia = function(q){
          q = String(q || '');
          if (/(pointer)\s*:\s*coarse/i.test(q) || /(any-pointer)\s*:\s*coarse/i.test(q)) return fake(true, q);
          if (/(pointer)\s*:\s*fine/i.test(q) || /(any-pointer)\s*:\s*fine/i.test(q)) return fake(false, q);
          if (/(hover)\s*:\s*none/i.test(q) || /(any-hover)\s*:\s*none/i.test(q)) return fake(true, q);
          if (/(hover)\s*:\s*hover/i.test(q) || /(any-hover)\s*:\s*hover/i.test(q)) return fake(false, q);
          return orig(q);
        };
      }
    } catch (e) {}
    var style = d.createElement('style');
    style.setAttribute('data-nteams', 'mobile');
    style.textContent = 'html,body{max-width:100vw!important;overflow-x:hidden!important;-webkit-text-size-adjust:100%!important}*{-webkit-tap-highlight-color:transparent}button,a,input,select,textarea,[role=button]{touch-action:manipulation}';
    var head = d.head || d.documentElement;
    if (head) head.appendChild(style);
    return 'ok';
  } catch (e) { return 'err ' + e; }
})()
";

        // Teams is animation-heavy. Short-circuit CSS animations/transitions and
        // report prefers-reduced-motion so the Web thread spends its time on the app,
        // not on motion, on this phone's CPU. Idempotent; runs once per document.
        public const string Calm = @"
(function(){
  try {
    if (window.__nteamsCalm) return 'ok';
    window.__nteamsCalm = 1;
    try {
      var orig = window.matchMedia ? window.matchMedia.bind(window) : null;
      if (orig) {
        function fake(matches, media){
          return {
            matches: matches, media: media, onchange: null,
            addListener: function(){}, removeListener: function(){},
            addEventListener: function(){}, removeEventListener: function(){},
            dispatchEvent: function(){ return false; }
          };
        }
        window.matchMedia = function(q){
          q = String(q || '');
          if (/prefers-reduced-motion\s*:\s*reduce/i.test(q)) return fake(true, q);
          if (/prefers-reduced-motion\s*:\s*no-preference/i.test(q)) return fake(false, q);
          return orig(q);
        };
      }
    } catch (e) {}
    var style = document.createElement('style');
    style.setAttribute('data-nteams', 'calm');
    style.textContent = '*,*::before,*::after{animation-duration:0.01ms !important;animation-delay:0ms !important;animation-iteration-count:1 !important;transition-duration:0.01ms !important;transition-delay:0ms !important;scroll-behavior:auto !important}';
    var head = document.head || document.documentElement;
    if (head) head.appendChild(style);
    return 'ok';
  } catch (e) { return 'err ' + e; }
})()
";

        // One-shot layout probe so device logs show how the page fits the phone.
        // Console lines are truncated by the host, so emit several short lines.
        public const string Probe = @"
(function(){
  function report(tag){
    try {
      var d = document, b = d.body || {}, de = d.documentElement || {};
      var coarse = window.matchMedia ? window.matchMedia('(pointer: coarse)').matches : '?';
      var hov = window.matchMedia ? window.matchMedia('(hover: none)').matches : '?';
      console.log('[probe ' + tag + '] win=' + window.innerWidth + 'x' + window.innerHeight +
        ' doc=' + de.scrollWidth + 'x' + de.scrollHeight + ' body=' + b.scrollWidth + 'x' + b.scrollHeight +
        ' coarse=' + coarse + ' hovnone=' + hov + ' touch=' + ('ontouchstart' in window) + ' mtp=' + (navigator.maxTouchPoints || 0));
      console.log('[probe ' + tag + '] title=' + String(d.title || '').slice(0, 50) + ' url=' + location.href.slice(0, 115));
      var els = d.querySelectorAll('input,button,a,textarea,select,[role=button]');
      var vis = 0, first = [];
      for (var i = 0; i < els.length && i < 500; i++) {
        var r = els[i].getBoundingClientRect();
        if (r.width > 0 && r.height > 0 && r.bottom > 0 && r.top < window.innerHeight && r.right > 0 && r.left < window.innerWidth) {
          vis++;
          if (first.length < 4 && els[i].tagName !== 'A') {
            var label = (els[i].innerText || els[i].getAttribute('aria-label') || els[i].name || '').replace(/\s+/g, ' ').trim().slice(0, 18);
            first.push(els[i].tagName + ':' + label + ' ' + Math.round(r.left) + ',' + Math.round(r.top) + ' ' + Math.round(r.width) + 'x' + Math.round(r.height));
          }
        }
      }
      console.log('[probe ' + tag + '] ctrl=' + vis + '/' + els.length + ' first=' + first.join(' | ').slice(0, 120));
      var txt = (b.textContent || '').replace(/\s+/g, ' ').trim();
      console.log('[probe ' + tag + '] txt=' + txt.slice(0, 145));
    } catch (e) { console.log('[probe ' + tag + '] err=' + e); }
  }
  setTimeout(function(){ report('5s'); }, 5000);
  setTimeout(function(){ report('15s'); }, 15000);
})()
";
        // This WebKit port has no ServiceWorker or CacheStorage support, and Teams calls
        // navigator.serviceWorker.getRegistration() / caches.open() without guarding.
        // Minimal in-memory shims let the experience loader finish instead of rejecting
        // or waiting on WebKit's broken SW-backed Cache API ("Context is stopped").
        public const string PlatformShim = @"
(function(){
  try {
    // Pick the smaller CDL worker (minimal GraphQL schema) via the experience
    // loader's own localStorage override; read by ecsSettings() when the
    // ExperienceLoader is constructed, after this script has run.
    var ek = 'tmp.react-web-client.experience-loader-ecs-flags';
    var ev = JSON.stringify({ enableMinimalSchemaWorker: true });
    if (localStorage.getItem(ek) !== ev) localStorage.setItem(ek, ev);
    console.log('[shim] ecs flags ' + localStorage.getItem(ek));
  } catch(e){}
  try {
    // Drop the other clouds' config bundles (ag08/ag09/dod/gallatin/gcchigh/life)
    // from the loader manifest: on prod only config-prod is used, and the others
    // were all fetched and evaluated at boot. loaderConfig is assigned inline in
    // the page head, so intercept that assignment synchronously and seed the
    // loader's localStorage override before the ExperienceLoader is constructed.
    var __ovKey = 'tmp.experienceLoaderOverrides';
    var __applyLoaderOverride = function(lc){
      try {
        if (!lc || !lc.manifest || !lc.manifest.buildTimeConfigs) return;
        var m = lc.manifest, all = m.buildTimeConfigs, keep = [];
        for (var i = 0; i < all.length; i++) {
          var p = String((all[i] && all[i].path) || '');
          if (p.indexOf('/config-') >= 0 && p.indexOf('/config-prod-') < 0) continue;
          keep.push(all[i]);
        }
        if (keep.length === all.length) return;
        var mm = {};
        for (var k in m) { if (Object.prototype.hasOwnProperty.call(m, k)) mm[k] = m[k]; }
        mm.buildTimeConfigs = keep;
        localStorage.setItem(__ovKey, JSON.stringify({ manifest: mm }));
        console.log('[shim] buildTimeConfigs ' + all.length + ' -> ' + keep.length);
      } catch(e){}
    };
    if (window.loaderConfig) {
      __applyLoaderOverride(window.loaderConfig);
    } else {
      var __lcVal;
      Object.defineProperty(window, 'loaderConfig', {
        configurable: true,
        get: function(){ return __lcVal; },
        set: function(v){ __lcVal = v; __applyLoaderOverride(v); }
      });
    }
  } catch(e){}
  try {
    if (window.__nteamsShim) return 'ok';
    window.__nteamsShim = 1;
    var nav = window.navigator;
    var noop = function(){};
    function defProp(obj, name, desc){
      try { Object.defineProperty(obj, name, desc); return true; } catch(e){ return false; }
    }
    if (!nav.serviceWorker) {
      function FakeRegistration(){
        this.scope = (location.origin || '') + '/';
        this.installing = null; this.waiting = null; this.active = null;
      }
      FakeRegistration.prototype.update = function(){ return Promise.resolve(new FakeRegistration()); };
      FakeRegistration.prototype.unregister = function(){ return Promise.resolve(true); };
      FakeRegistration.prototype.addEventListener = noop;
      FakeRegistration.prototype.removeEventListener = noop;
      FakeRegistration.prototype.dispatchEvent = function(){ return false; };
      var sw = {
        controller: null,
        ready: new Promise(function(){}),
        getRegistration: function(){ return Promise.resolve(undefined); },
        getRegistrations: function(){ return Promise.resolve([]); },
        register: function(){ return Promise.resolve(new FakeRegistration()); },
        addEventListener: noop,
        removeEventListener: noop,
        dispatchEvent: function(){ return false; },
        startMessages: noop
      };
      if (!defProp(Object.getPrototypeOf(nav), 'serviceWorker', { get: function(){ return sw; }, configurable: true })) {
        defProp(nav, 'serviceWorker', { value: sw, configurable: true, writable: true });
      }
    }
    // Fast in-memory CacheStorage.
    try {
      function keyOf(req){ try { return typeof req === 'string' ? req : String((req && req.url) || req); } catch(e){ return '' + req; } }
      function cloneOrSame(v){ try { return v && v.clone ? v.clone() : v; } catch(e){ return v; } }
      function FakeCache(name){ this.__name = name; this.__m = {}; }
      FakeCache.prototype.match = function(req){ var v = this.__m[keyOf(req)]; return Promise.resolve(v ? cloneOrSame(v) : undefined); };
      FakeCache.prototype.matchAll = function(){ var out = []; for (var x in this.__m) out.push(cloneOrSame(this.__m[x])); return Promise.resolve(out); };
      FakeCache.prototype.add = function(){ return Promise.resolve(); };
      FakeCache.prototype.addAll = function(){ return Promise.resolve(); };
      FakeCache.prototype.put = function(req, res){ return Promise.resolve(); };
      FakeCache.prototype.delete = function(req){ var k = keyOf(req), had = Object.prototype.hasOwnProperty.call(this.__m, k); try { delete this.__m[k]; } catch(e){} return Promise.resolve(had); };
      FakeCache.prototype.keys = function(){ return Promise.resolve([]); };
      var cachesMap = {};
      var cs = {
        open: function(n){ n = String(n); if (!cachesMap[n]) cachesMap[n] = new FakeCache(n); return Promise.resolve(cachesMap[n]); },
        keys: function(){ return Promise.resolve(Object.keys(cachesMap)); },
        has: function(n){ return Promise.resolve(!!cachesMap[String(n)]); },
        delete: function(n){ n = String(n); var had = !!cachesMap[n]; try { delete cachesMap[n]; } catch(e){} return Promise.resolve(had); },
        match: function(){ return Promise.resolve(undefined); },
        matchAll: function(){ return Promise.resolve([]); },
        addEventListener: noop, removeEventListener: noop, dispatchEvent: function(){ return false; }
      };
      if (!defProp(window, 'caches', { value: cs, configurable: true, writable: true })) {
        defProp(Object.getPrototypeOf(window), 'caches', { value: cs, configurable: true, writable: true });
      }
      if (!window.CacheStorage) window.CacheStorage = function(){};
    } catch(e){}
    // navigator.locks and BroadcastChannel (single tab: no cross-tab coordination needed).
    try {
      if (!nav.locks) {
        var locks = {
          request: function(name, opts, cb){
            var fn = (typeof opts === 'function') ? opts : cb;
            try { return Promise.resolve(fn ? fn({ name: String(name), mode: 'exclusive' }) : undefined); }
            catch(e){ return Promise.reject(e); }
          },
          query: function(){ return Promise.resolve({ held: [], pending: [] }); },
          addEventListener: noop, removeEventListener: noop
        };
        if (!defProp(Object.getPrototypeOf(nav), 'locks', { get: function(){ return locks; }, configurable: true })) {
          defProp(nav, 'locks', { value: locks, configurable: true, writable: true });
        }
      }
    } catch(e){}
    // Diagnostics: log Worker / SharedWorker / WebSocket creation and traffic so a
    // steady memory climb while the page is idle can be traced to its thread.
    try {
      var W = window.Worker;
      if (W && !window.__nuWrappedWorker) {
        window.__nuWrappedWorker = 1;
        var wcount = 0;
        var WrappedWorker = function(url, opts){
          wcount++;
          var id = wcount;
          var full = '';
          try { full = new URL(String(url), location.href).href; } catch(e){ full = String(url); }
          var path = full.split('#')[0];
          var st = '';
          try {
            var lines = String(new Error().stack || '').split('\n');
            var keep = [];
            for (var li = 1; li < lines.length && keep.length < 4; li++) {
              var ln = lines[li].trim();
              if (ln && ln.indexOf('WrappedWorker') < 0) keep.push(ln.replace(/https:\/\/[^\/]+/g, '').slice(0, 70));
            }
            st = ' @ ' + keep.join(' <- ');
          } catch(e){}
          console.log('[nu worker] #' + id + ' new ' + path.slice(-90) + ' hash=' + (full.length - path.length) + st);
          // The telemetry worker is a second JavaScript VM (~60 MB) that only batches
          // analytics events and never touches the UI: replace it with a tiny in-page
          // stub that answers the initialization/batch/flush handshake.
          if (path.indexOf('precompiled-telemetry-web-worker') >= 0) {
            console.log('[nu worker] #' + id + ' fake-telemetry');
            var self2 = {};
            var listeners = [], timers = [], sentInit = false;
            var emit = function(msg){
              var ev = { data: msg };
              try { if (typeof self2.onmessage === 'function') self2.onmessage(ev); } catch(e){}
              for (var i = 0; i < listeners.length; i++) { try { listeners[i].call(self2, ev); } catch(e){} }
            };
            var later = function(msg){ timers.push(setTimeout(function(){ emit(msg); }, 0)); };
            self2.onmessage = null; self2.onerror = null;
            self2.postMessage = function(data, transfer){
              try {
                var name = (data && typeof data === 'object') ? data.name : data;
                name = String(name || '');
                console.log('[nu worker] #' + id + ' fake recv ' + name.slice(0, 40));
                if (name === 'initialize') { if (!sentInit) { sentInit = true; later({ name: 'workerInitialized', params: undefined }); } }
                else if (name === 'batch') { later({ name: 'batchDone', params: undefined }); }
                else if (name === 'flush') { later({ name: 'flushed', params: undefined }); }
                else if (name === 'reinitTelemetryTransport') { later({ name: 'flushedForReinit', params: undefined }); }
                else if (name === 'getSessionId') { later({ name: 'sessionId', params: { value: '00000000-0000-0000-0000-000000000000' } }); }
              } catch(e){}
            };
            self2.addEventListener = function(t, fn){ if (t === 'message' && fn) listeners.push(fn); };
            self2.removeEventListener = function(t, fn){ var i = listeners.indexOf(fn); if (i >= 0) listeners.splice(i, 1); };
            self2.terminate = function(){ for (var i = 0; i < timers.length; i++) { try { clearTimeout(timers[i]); } catch(e){} } listeners = []; };
            return self2;
          }
          var w = opts !== undefined ? new W(url, opts) : new W(url);
          var msgs = 0;
          try {
            w.addEventListener('message', function(ev){
              try {
                msgs++;
                if (msgs <= 3 || msgs % 50 === 0) {
                  var d = ev && ev.data, s2 = '';
                  try {
                    if (typeof d === 'string') s2 = d.slice(0, 40);
                    else if (d && typeof d === 'object') s2 = (d.name || d.type || Object.keys(d).slice(0, 8).join(',')) + '';
                  } catch(x){}
                  console.log('[nu worker] #' + id + ' msg=' + msgs + ' ' + s2.slice(0, 60));
                }
              } catch(x){}
            }, true);
            w.addEventListener('error', function(ev){ try { console.log('[nu worker] #' + id + ' err ' + String((ev && ev.message) || ev).slice(0, 70)); } catch(x){} }, true);
            var ot = w.terminate;
            if (ot) w.terminate = function(){ try { console.log('[nu worker] #' + id + ' terminate msgs=' + msgs); } catch(x){} return ot.apply(this, arguments); };
          } catch(e){}
          return w;
        };
        WrappedWorker.prototype = W.prototype;
        try { window.Worker = WrappedWorker; } catch(e){ try { Object.defineProperty(window, 'Worker', { value: WrappedWorker, configurable: true, writable: true }); } catch(y){} }
      }
    } catch(e){}
    try {
      var SW = window.SharedWorker;
      if (SW && !window.__nuWrappedSharedWorker) {
        window.__nuWrappedSharedWorker = 1;
        var swcount = 0;
        var WrappedShared = function(url, opts){
          swcount++;
          var id = swcount;
          var full = '';
          try { full = new URL(String(url), location.href).href; } catch(e){ full = String(url); }
          console.log('[nu shared] #' + id + ' new ' + full.split('#')[0].slice(-90) + ' hash=' + (full.length - full.split('#')[0].length));
          var w = opts !== undefined ? new SW(url, opts) : new SW(url);
          try {
            var msgs = 0;
            w.port.addEventListener('message', function(ev){
              try { msgs++; if (msgs <= 3 || msgs % 50 === 0) console.log('[nu shared] #' + id + ' msg=' + msgs); } catch(x){}
            }, true);
            if (w.port.start) w.port.start();
          } catch(e){}
          return w;
        };
        WrappedShared.prototype = SW.prototype;
        try { window.SharedWorker = WrappedShared; } catch(e){}
      }
    } catch(e){}
    try {
      var WS = window.WebSocket;
      if (WS && !window.__nuWrappedWS) {
        window.__nuWrappedWS = 1;
        var wsn = 0;
        var WrappedWS = function(url, proto){
          wsn++;
          var id = wsn;
          console.log('[nu ws] #' + id + ' open ' + String(url).slice(0, 90));
          var s = proto !== undefined ? new WS(url, proto) : new WS(url);
          var msgs = 0, bytes = 0;
          try {
            s.addEventListener('message', function(ev){
              try {
                msgs++;
                var d = ev && ev.data;
                bytes += typeof d === 'string' ? d.length : ((d && d.byteLength) || 0);
                if (msgs <= 2 || msgs % 100 === 0) console.log('[nu ws] #' + id + ' msg=' + msgs + ' bytes=' + bytes);
              } catch(x){}
            }, true);
            s.addEventListener('close', function(){ try { console.log('[nu ws] #' + id + ' close msgs=' + msgs + ' bytes=' + bytes); } catch(x){} }, true);
            s.addEventListener('error', function(){ try { console.log('[nu ws] #' + id + ' error'); } catch(x){} }, true);
          } catch(e){}
          return s;
        };
        WrappedWS.prototype = WS.prototype;
        try { WrappedWS.CONNECTING = WS.CONNECTING; WrappedWS.OPEN = WS.OPEN; WrappedWS.CLOSING = WS.CLOSING; WrappedWS.CLOSED = WS.CLOSED; } catch(e){}
        try { window.WebSocket = WrappedWS; } catch(e){}
      }
    } catch(e){}
    try {
      if (!window.BroadcastChannel) {
        window.BroadcastChannel = function(name){ this.name = String(name); this.onmessage = null; };
        window.BroadcastChannel.prototype.postMessage = noop;
        window.BroadcastChannel.prototype.close = noop;
        window.BroadcastChannel.prototype.addEventListener = noop;
        window.BroadcastChannel.prototype.removeEventListener = noop;
        window.BroadcastChannel.prototype.dispatchEvent = function(){ return false; };
      }
    } catch(e){}
    return 'ok';
  } catch (e) { return 'err ' + e; }
})()
";

        // Diagnostic hooks: capture uncaught errors/rejections with details, log
        // network calls and a few DOM snapshots, to see where post-login bootstrap stalls.
        public const string Diag = @"
(function(){
  try {
    if (window.__nteamsDiag) return 'ok';
    window.__nteamsDiag = 1;
    function desc(x){
      try {
        if (!x) return String(x);
        if (x.stack) return (String(x.name||'Error') + ':' + String(x.message||'') + '|' + String(x.stack).replace(/\s+/g,' ')).slice(0,150);
        if (x.message) return (String(x.name||'Error') + ':' + String(x.message)).slice(0,150);
        return String(x).slice(0,150);
      } catch(e){ return 'desc-err'; }
    }
    window.addEventListener('error', function(e){
      try { console.log('[diag err] ' + desc(e.error || e.message) + ' @' + String(e.filename||'').slice(-36) + ':' + e.lineno + ':' + e.colno); } catch(x){}
    }, true);
    window.addEventListener('unhandledrejection', function(e){
      try { console.log('[diag rej] ' + desc(e.reason)); } catch(x){}
    }, true);
    try {
      var of = window.fetch;
      if (of) {
        window.fetch = function(input, init){
          var url = '';
          try { url = typeof input === 'string' ? input : (input && input.url) || ''; } catch(e){}
          var method = (init && init.method) || (input && input.method) || 'GET';
          url = String(url).replace(/[?#].*$/, '').slice(0, 90);
          console.log('[diag fetch] ' + String(method).slice(0,6) + ' ' + url);
          var p = of.apply(this, arguments);
          try {
            p.then(function(r){ console.log('[diag fetch] ' + (r ? r.status : '?') + ' ' + url); },
              function(err){ console.log('[diag fetch] ERR ' + desc(err).slice(0,90) + ' ' + url); });
          } catch(e){}
          return p;
        };
      }
    } catch(e){}
    try {
      var XO = window.XMLHttpRequest;
      if (XO && XO.prototype) {
        var oo = XO.prototype.open, os = XO.prototype.send;
        XO.prototype.open = function(m, u){ try { this.__nu = String(u||'').replace(/[?#].*$/, '').slice(0,90); this.__nm = m; } catch(e){} return oo.apply(this, arguments); };
        XO.prototype.send = function(){
          var x = this;
          try {
            x.addEventListener('loadend', function(){ console.log('[diag xhr] ' + x.status + ' ' + String(x.__nm||'').slice(0,6) + ' ' + String(x.__nu||'')); });
          } catch(e){}
          return os.apply(this, arguments);
        };
      }
    } catch(e){}
    try {
      console.log('[diag] secure=' + window.isSecureContext + ' sw=' + (navigator.serviceWorker ? 1 : 0) + ' tt=' + (window.trustedTypes ? 1 : 0) + ' idb=' + (window.indexedDB ? 1 : 0) + ' subtle=' + (window.crypto && window.crypto.subtle ? 1 : 0));
    } catch(e){}
    function logIframe(f){
      try {
        var src = String(f.src || f.getAttribute('src') || '');
        console.log('[diag ifr+] len=' + src.length + ' ' + src.slice(0, 260));
        if (!f.__nuWatched) {
          f.__nuWatched = 1;
          f.addEventListener('load', function(){ console.log('[diag ifr load] ' + String(f.src || '').slice(0, 150)); });
          f.addEventListener('error', function(){ console.log('[diag ifr err] ' + String(f.src || '').slice(0, 150)); });
        }
      } catch(e){}
    }
    try {
      window.addEventListener('message', function(e){
        try {
          var d = e.data, t = typeof d, s = '';
          if (typeof d === 'string') s = d.slice(0, 70);
          else if (d && typeof d === 'object') { try { s = Object.keys(d).slice(0, 12).join(','); } catch(x){} }
          console.log('[diag msg] from=' + String(e.origin || '').slice(0, 60) + ' t=' + t + ' ' + s);
        } catch(x){}
      }, true);
    } catch(e){}
    try {
      var mo = new MutationObserver(function(muts){
        try {
          for (var m = 0; m < muts.length; m++) {
            var added = muts[m].addedNodes;
            for (var k = 0; k < added.length && k < 20; k++) {
              var n = added[k];
              if (!n || n.nodeType !== 1) continue;
              if (n.tagName === 'IFRAME' || n.tagName === 'FRAME') {
                logIframe(n);
                continue;
              }
              var fs = n.querySelectorAll ? n.querySelectorAll('iframe') : [];
              for (var q = 0; q < fs.length && q < 4; q++) logIframe(fs[q]);
            }
          }
        } catch(e){}
      });
      mo.observe(document.documentElement || document, { childList: true, subtree: true });
    } catch(e){}
    function snap(tag){
      try {
        var app = document.getElementById('app') || document.body;
        var txt = (document.body ? (document.body.textContent || '') : '').replace(/\s+/g, ' ').trim();
        var res = (performance && performance.getEntriesByType) ? performance.getEntriesByType('resource') : [];
        var js = 0, jsBytes = 0;
        for (var i = 0; i < res.length; i++) { if (/\.js(\?|$)/.test(res[i].name)) { js++; jsBytes += res[i].encodedBodySize || res[i].transferSize || 0; } }
        var ifr = document.querySelectorAll('iframe');
        var ifs = '';
        for (var j = 0; j < ifr.length && j < 2; j++) ifs += '|' + String(ifr[j].src || ifr[j].getAttribute('src') || '-').slice(0, 60);
        var ls = 0, msal = 0;
        try { for (var k = 0; k < localStorage.length; k++) { var key = localStorage.key(k) || ''; ls++; if (key.toLowerCase().indexOf('msal') === 0) msal++; } } catch(e){}
        console.log('[diag ' + tag + '] applen=' + (app ? app.innerHTML.length : -1) + ' kids=' + (app ? app.children.length : -1) + ' res=' + res.length + ' js=' + js + '/' + Math.round(jsBytes/1024) + 'KB ifr=' + ifr.length + ifs + ' ls=' + ls + '/msal' + msal + ' ready=' + document.readyState + ' txt=' + txt.slice(0, 40));
      } catch(e){}
    }
    var seenRes = {};
    function resLog(tag){
      try {
        var res = (performance && performance.getEntriesByType) ? performance.getEntriesByType('resource') : [];
        var out = [];
        for (var i = 0; i < res.length; i++) {
          var n = String(res[i].name || '');
          if (!n || seenRes[n]) continue;
          seenRes[n] = 1;
          var m = n.match(/hashed-assets\/([^\/?#]+)|evergreen-assets\/([^?#]+)/);
          out.push((m ? (m[1] || m[2]) : n.slice(-40)).slice(0, 42) + ':' + Math.round((res[i].encodedBodySize || res[i].transferSize || 0) / 1024) + 'K');
        }
        if (out.length) console.log('[diag res ' + tag + '] n=' + out.length + ' ' + out.join(' ').slice(0, 1200));
      } catch(e){}
    }
    var times = [1000, 3000, 5000, 8000, 12000, 18000, 25000, 35000, 45000, 60000, 80000, 100000, 120000, 150000, 180000, 220000];
    for (var i = 0; i < times.length; i++) (function(t){ setTimeout(function(){ snap(t + 'ms'); resLog(t + 'ms'); }, t); })(times[i]);
    return 'ok';
  } catch (e) { return 'err ' + e; }
})()
";

    }
}
