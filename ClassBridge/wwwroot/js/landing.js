/* Landing page: menu sheet, role panels, number pop-ins and the fee calculator.
   Everything is readable without this file; it only adds motion and controls. */
(function () {
  const h = document.documentElement;
  const $ = s => document.querySelector(s), $$ = s => [...document.querySelectorAll(s)];
  const still = CB.reduced();
  const rise = (el, delay = 0, y = 16) => el.animate(
    [{ opacity: 0, transform: `translateY(${y}px)` }, { opacity: 1, transform: 'none' }],
    { duration: 600, delay, easing: CB.EASE, fill: 'backwards' });

  /* ---------- top bar and menu sheet ---------- */
  const nav = $('.nav');
  const edge = () => nav.classList.toggle('scrolled', scrollY > 8);
  addEventListener('scroll', edge, { passive: true });
  edge();

  const sheet = $('#menu'), scrim = $('.scrim'), menuButton = $('.menu-btn');
  function setMenu(open, returnFocus) {
    sheet.style.transform = '';
    sheet.classList.toggle('open', open);
    scrim.classList.toggle('open', open);
    sheet.inert = !open;
    menuButton.setAttribute('aria-expanded', String(open));
    document.body.style.overflow = open ? 'hidden' : '';
    if (open) sheet.querySelector('a').focus({ preventScroll: true });
    else if (returnFocus) menuButton.focus({ preventScroll: true });
  }
  menuButton.addEventListener('click', () => setMenu(!sheet.classList.contains('open'), true));
  scrim.addEventListener('click', () => setMenu(false, true));
  sheet.addEventListener('click', e => { if (e.target.closest('a')) setMenu(false); });
  addEventListener('keydown', e => {
    if (e.key === 'Escape' && sheet.classList.contains('open')) setMenu(false, true);
  });
  // Swipe the sheet down to close it; it follows the finger and keeps its speed.
  let startY = null, dy = 0, lastY = 0, lastT = 0, speed = 0;
  sheet.addEventListener('pointerdown', e => { startY = lastY = e.clientY; dy = speed = 0; lastT = e.timeStamp; });
  sheet.addEventListener('pointermove', e => {
    if (startY === null) return;
    dy = Math.max(0, e.clientY - startY);
    if (dy < 6) return;
    if (!sheet.hasPointerCapture(e.pointerId)) sheet.setPointerCapture(e.pointerId);
    speed = (e.clientY - lastY) / Math.max(1, e.timeStamp - lastT);
    lastY = e.clientY; lastT = e.timeStamp;
    sheet.style.transition = 'none';
    sheet.style.transform = `translateY(${dy}px)`;
  });
  const drop = () => {
    if (startY === null) return;
    startY = null;
    sheet.style.transition = '';
    if (dy > 90 || speed > .5) setMenu(false, true); else sheet.style.transform = '';
  };
  sheet.addEventListener('pointerup', drop);
  sheet.addEventListener('pointercancel', drop);

  /* ---------- the three role panels ---------- */
  // The stylesheet moves the panels (transforms only); this keeps the arch on
  // the dots while they travel and, on phones, slides the page below.
  const row = $('#trio'), arch = $('#trioPath');
  const below = [...$$('main > section:not(.trio)'), $('.foot')];
  const panels = $$('.tp');
  const wide = () => innerWidth > 900;

  function drawArch() {
    if (!wide()) return;
    const r = row.getBoundingClientRect();
    const [a, b, c] = panels.map(p => {
      const n = p.querySelector('.tp-node').getBoundingClientRect();
      return [n.left - r.left + n.width / 2, n.top - r.top + n.height / 2, n.width / 2];
    });
    const bend = (p, q) => [
      [p[0] + (q[0] - p[0]) * .18, p[1] - (p[1] - q[1]) * .85],
      [q[0] - (q[0] - p[0]) * .5, q[1]]];
    // Both halves stop at the edge of the amber dot (6 = half the line width).
    const side = Math.sign(b[0] - a[0]), gap = b[2] + 6;
    const left = [b[0] - side * gap, b[1]], right = [b[0] + side * gap, b[1]];
    const [a1, a2] = bend(a, left), [c1, c2] = bend(c, right);
    arch.setAttribute('d', `M${a[0]},${a[1]} C${a1} ${a2} ${left} M${right} C${c2} ${c1} ${c[0]},${c[1]}`);
  }
  // Redraw while the panels are moving, then stop.
  let frame = 0, until = 0;
  function follow(ms) {
    until = performance.now() + ms;
    if (frame || !wide()) return;
    const step = () => { drawArch(); frame = performance.now() < until ? requestAnimationFrame(step) : 0; };
    frame = requestAnimationFrame(step);
  }
  function openPanel(target) {
    const closing = panels.find(p => p !== target && p.classList.contains('open'));
    const apply = () => {
      panels.forEach(p => {
        const on = p === target, was = p.classList.contains('open');
        p.classList.toggle('open', on);
        p.querySelector('.tp-hit').setAttribute('aria-expanded', String(on));
        p.querySelector('.tp-body').inert = !on;
        if (on && !was && !still) {
          p.querySelectorAll('.tp-body h3, .tp-body li, .tp-actions').forEach((el, i) => rise(el, (wide() ? 160 : 60) + i * 50, 12));
        }
      });
      row.classList.toggle('has-open', !!target);
      row.classList.remove('arriving');
    };
    if (wide()) { apply(); follow(900); return; }
    CB.shift([...panels.slice(1), ...below], apply, gap => {
      // Carry the closing panel's colour down until the next one has slid up.
      if (!gap || !closing) return;
      const colour = getComputedStyle(closing).backgroundColor;
      closing.style.boxShadow = `0 ${gap}px 0 ${colour}`;
      setTimeout(() => { closing.style.boxShadow = ''; }, 430);
    });
  }
  panels.forEach(p => {
    const hit = p.querySelector('.tp-hit');
    hit.addEventListener('click', () => openPanel(p.classList.contains('open') ? null : p));
    p.querySelector('.tp-close').addEventListener('click', () => { openPanel(null); hit.focus({ preventScroll: true }); });
    p.addEventListener('mouseenter', () => follow(800));
    p.addEventListener('mouseleave', () => follow(800));
  });
  // "For teachers" and "For parents" bring up the trio with that panel open.
  $$('a[data-open]').forEach(a => a.addEventListener('click', e => {
    e.preventDefault();
    const panel = $(`.tp[data-role="${a.dataset.open}"]`);
    if (!panel.classList.contains('open')) openPanel(panel);
    // On a phone the panels are stacked, so go to the one that opened.
    const goal = wide() ? row.closest('section') : panel;
    setTimeout(() => goal.scrollIntoView({ behavior: still ? 'auto' : 'smooth', block: 'start' }), wide() ? 0 : 450);
    panel.querySelector('.tp-hit').focus({ preventScroll: true });
  }));
  addEventListener('keydown', e => {
    const open = panels.find(p => p.classList.contains('open'));
    if (e.key !== 'Escape' || !open || sheet.classList.contains('open')) return;
    openPanel(null);
    open.querySelector('.tp-hit').focus({ preventScroll: true });
  });
  new ResizeObserver(drawArch).observe(row);
  document.addEventListener('cb:lang', () => follow(900));
  if (document.fonts) document.fonts.ready.then(drawArch);

  /* ---------- questions ---------- */
  const questions = $$('.faq details');
  questions.forEach((d, i) => d.querySelector('summary').addEventListener('click', e => {
    e.preventDefault();
    const rest = [...questions.slice(i + 1), ...below.slice(below.indexOf(d.closest('section')) + 1)];
    CB.shift(rest, () => { d.open = !d.open; });
    if (d.open && !still) rise(d.querySelector('p'), 60, 8);
  }));

  /* ---------- entrances ---------- */
  const numbers = $$('.pop-num');
  numbers.forEach(el => {
    el.replaceChildren(...[...el.dataset.to].map((c, i) => {
      const d = document.createElement('span');
      d.className = 'd';
      d.style.setProperty('--i', i);
      d.textContent = c;
      return d;
    }));
    el.style.setProperty('--delay', (el.dataset.delay || 0) + 'ms');
  });

  calculator();
  if (still) return;

  $$('.hero .reveal').forEach((el, i) => rise(el, i * 70, 18));

  // The arch draws itself across the panels once.
  if (wide()) {
    drawArch();
    row.classList.add('pre-in', 'arriving');
    requestAnimationFrame(() => requestAnimationFrame(() => {
      row.classList.remove('pre-in');
      const length = arch.getTotalLength();
      arch.animate([{ strokeDasharray: length, strokeDashoffset: length }, { strokeDasharray: length, strokeDashoffset: 0 }],
        { duration: 1100, delay: 250, easing: 'cubic-bezier(.65,0,.35,1)', fill: 'backwards' });
      setTimeout(() => row.classList.remove('arriving'), 1600);
    }));
  }

  // Things below the fold rise as they come into view. Nothing is hidden ahead
  // of time, so a missed event can never leave the page blank.
  const seen = new IntersectionObserver(entries => {
    entries.filter(e => e.isIntersecting).forEach((e, i) => {
      seen.unobserve(e.target);
      rise(e.target, Math.min(i, 5) * 60);
      e.target.querySelectorAll('.pop-num').forEach(n => { n.classList.remove('wait'); n.classList.add('go'); });
    });
  }, { rootMargin: '0px 0px -6% 0px', threshold: .1 });
  $$('.sec-title,.stagger,.calc').forEach(el => {
    if (el.getBoundingClientRect().top < innerHeight) return;
    el.querySelectorAll('.pop-num').forEach(n => n.classList.add('wait'));
    seen.observe(el);
  });

  /* ---------- fee calculator ---------- */
  function calculator() {
    const students = $('#students'), fee = $('#fee');
    const paint = () => {
      const ar = h.lang === 'ar';
      const number = n => new Intl.NumberFormat(ar ? 'ar-EG' : 'en-US').format(Math.round(n));
      const money = n => ar ? number(n) + ' ج.م' : 'EGP ' + number(n);
      const total = (+students.value || 0) * Math.max(0, Math.min(100000, +fee.value || 0));
      $('#studentsOut').textContent = number(+students.value);
      $('#oTotal').textContent = money(total);
      $('#oCut').textContent = money(total * .1);
      $('#oYou').textContent = money(total * .9);
    };
    students.addEventListener('input', paint);
    fee.addEventListener('input', paint);
    document.addEventListener('cb:lang', paint);
    paint();
  }
})();
