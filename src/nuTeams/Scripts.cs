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
    }
}
