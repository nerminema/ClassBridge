/* Phones only: gives every table cell the name of its column, so the stylesheet
   can show each row as a small card (see .cb-stack in classbridge.css). On wider
   screens this does nothing. */
(function () {
  var phone = window.matchMedia('(max-width:600px)');
  var timer = 0;

  function label(table) {
    var head = table.tHead;
    if (!head || head.rows.length !== 1) { table.classList.remove('cb-stack'); return; }
    var names = Array.prototype.map.call(head.rows[0].cells, function (th) { return th.textContent.replace(/\s+/g, ' ').trim(); });
    var rows = table.tBodies.length ? table.tBodies[0].rows : [];
    var any = false;
    Array.prototype.forEach.call(rows, function (row) {
      if (row.cells.length !== names.length) return;
      any = true;
      Array.prototype.forEach.call(row.cells, function (cell, i) {
        if (names[i]) cell.setAttribute('data-label', names[i]); else cell.removeAttribute('data-label');
      });
    });
    table.classList.toggle('cb-stack', any || rows.length === 0);
  }

  function run() {
    timer = 0;
    if (!phone.matches) return;
    document.querySelectorAll('.cb-content table:is(.table,.cb-table):not(.cb-keep)').forEach(label);
  }

  function schedule() {
    if (!timer) timer = window.setTimeout(run, 120);
  }

  // The menus are fixed to the window; put each one right under the bar it came from.
  function placeMenu(event) {
    if (!window.matchMedia('(max-width:640px)').matches) return;
    var drop = event.target && event.target.closest ? event.target.closest('.cb-drop') : null;
    if (!drop) return;
    var bar = drop.closest('.cb-topbar') || drop.closest('.cb-tabs');
    if (!bar) return;
    var bottom = bar.getBoundingClientRect().bottom;
    document.documentElement.style.setProperty('--cb-pop-top', Math.max(0, Math.round(bottom)) + 4 + 'px');
  }
  document.addEventListener('click', placeMenu, true);
  document.addEventListener('toggle', placeMenu, true);

  new MutationObserver(schedule).observe(document.documentElement, { childList: true, subtree: true, characterData: true });
  if (phone.addEventListener) phone.addEventListener('change', schedule);
  schedule();
})();
