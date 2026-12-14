/* Runs in <head> before the first paint. The server already renders <html> from
   the cb-lang and cb-theme cookies; this covers a first visit (no cookies yet),
   where the device's own light/dark setting decides. */
(function () {
  var h = document.documentElement;
  function saved(name) {
    var m = document.cookie.match('(?:^|; )' + name + '=([^;]*)');
    if (m) return m[1];
    try { return localStorage.getItem(name); } catch (e) { return null; }
  }
  var theme = saved('cb-theme');
  var dark = theme ? theme === 'dark' : matchMedia('(prefers-color-scheme: dark)').matches;
  h.classList.toggle('theme-dark', dark);
  h.setAttribute('data-bs-theme', dark ? 'dark' : 'light');
  h.classList.add('js');
  var meta = document.querySelector('meta[name=theme-color]');
  if (meta) meta.content = dark ? '#121212' : '#F6FAF9';
})();
