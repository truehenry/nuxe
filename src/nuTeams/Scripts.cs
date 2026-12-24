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
    }
}
