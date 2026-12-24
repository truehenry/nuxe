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
        // This WebKit port has no ServiceWorker API, and Teams calls
        // navigator.serviceWorker.getRegistration() without guarding it. A minimal
        // no-op shim lets the experience loader finish instead of rejecting.
        public const string PlatformShim = @"
(function(){
  try {
    if (window.__nteamsShim) return 'ok';
    window.__nteamsShim = 1;
    var nav = window.navigator;
    if (!nav.serviceWorker) {
      var noop = function(){};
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
      try {
        Object.defineProperty(Object.getPrototypeOf(nav), 'serviceWorker', { get: function(){ return sw; }, configurable: true });
      } catch (e) {
        try { nav.serviceWorker = sw; } catch (e2) {}
      }
    }
    try {
      if (location.hostname === 'teams.cloud.microsoft' && (location.search || location.hash)) {
        var clean = location.pathname || '/';
        try { history.replaceState(null, '', clean); } catch (e) {}
        try { window.msalHashLocation = ''; } catch (e) {}
        console.log('[shim] stripped cloud url');
      }
    } catch (e) {}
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
    try {
      var mo = new MutationObserver(function(muts){
        try {
          for (var m = 0; m < muts.length; m++) {
            var added = muts[m].addedNodes;
            for (var k = 0; k < added.length && k < 20; k++) {
              var n = added[k];
              if (!n || n.nodeType !== 1) continue;
              if (n.tagName === 'IFRAME' || n.tagName === 'FRAME') {
                console.log('[diag ifr+] ' + String(n.src || n.getAttribute('src') || '').slice(0, 110));
                continue;
              }
              var fs = n.querySelectorAll ? n.querySelectorAll('iframe') : [];
              for (var q = 0; q < fs.length && q < 4; q++) console.log('[diag ifr+] ' + String(fs[q].src || fs[q].getAttribute('src') || '').slice(0, 110));
            }
          }
        } catch(e){}
      });
      mo.observe(document.documentElement || document, { childList: true, subtree: true });
    } catch(e){}
    function snap(tag){
      try {
        var app = document.getElementById('app') || document.body;
        var txt = (document.body ? (document.body.innerText || '') : '').replace(/\s+/g, ' ').trim();
        var res = (performance && performance.getEntriesByType) ? performance.getEntriesByType('resource') : [];
        var js = 0, jsBytes = 0;
        for (var i = 0; i < res.length; i++) { if (/\.js(\?|$)/.test(res[i].name)) { js++; jsBytes += res[i].encodedBodySize || res[i].transferSize || 0; } }
        var ifr = document.querySelectorAll('iframe');
        var ifs = '';
        for (var j = 0; j < ifr.length && j < 2; j++) ifs += ' ' + String(ifr[j].src || ifr[j].getAttribute('src') || '-').slice(0, 45);
        console.log('[diag ' + tag + '] applen=' + (app ? app.innerHTML.length : -1) + ' kids=' + (app ? app.children.length : -1) + ' res=' + res.length + ' js=' + js + '/' + Math.round(jsBytes/1024) + 'KB ifr=' + ifr.length + ifs + ' ready=' + document.readyState + ' txt=' + txt.slice(0, 50));
      } catch(e){}
    }
    var times = [1000, 3000, 5000, 8000, 12000, 18000, 25000, 35000];
    for (var i = 0; i < times.length; i++) (function(t){ setTimeout(function(){ snap(t + 'ms'); }, t); })(times[i]);
    return 'ok';
  } catch (e) { return 'err ' + e; }
})()
";

    }
}
