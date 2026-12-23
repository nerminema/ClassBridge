/* The training player, on the landing page and on /training inside the app.
   Each lesson plays like a video made of screenshots of the real app: the whole
   screen is shown, the part being explained is lit up and the caption says what
   to do there. The lessons and screenshots are listed in training-data.js. */
(function () {
  const UI = {
    play: 'Play|تشغيل', pause: 'Pause|إيقاف مؤقت', back: 'Previous step|الخطوة السابقة', next: 'Next step|الخطوة التالية',
    again: 'Watch again|شوفه تاني', nextLesson: 'Next lesson|الدرس اللي بعده', first: 'Start from the first lesson|ابدأ من أول درس',
    full: 'Full screen|ملء الشاشة', open: 'Open this page|افتح الصفحة دي', text: 'All the steps in writing|كل الخطوات مكتوبة',
    done: 'Lesson finished|خلّصت الدرس', watched: 'Watched|اتشاف'
  };
  const PLAY = 'M7 4.5v15l12-7.5z', PAUSE = 'M8 5v14M16 5v14', BACK = 'm15 18-6-6 6-6', NEXT = 'm9 18 6-6-6-6',
    FULL = 'M8 3H5a2 2 0 0 0-2 2v3m18 0V5a2 2 0 0 0-2-2h-3m0 18h3a2 2 0 0 0 2-2v-3M3 16v3a2 2 0 0 0 2 2h3',
    TICK = 'M20 6 9 17l-5-5';
  const KEY = 'cb-training';

  /* ---------- small helpers ---------- */
  const ar = () => document.documentElement.lang === 'ar';
  const say = text => { const [en, arabic] = text.split('|'); return ar() ? arabic ?? en : en; };
  const digits = n => new Intl.NumberFormat(ar() ? 'ar-EG' : 'en-US').format(n);
  const clock = ms => {
    const s = Math.round(ms / 1000);
    return `${digits(Math.floor(s / 60))}:${new Intl.NumberFormat(ar() ? 'ar-EG' : 'en-US', { minimumIntegerDigits: 2 }).format(s % 60)}`;
  };
  function el(tag, cls, text) {
    const node = document.createElement(tag);
    if (cls) node.className = cls;
    if (text !== undefined) node.textContent = text;
    return node;
  }
  function svg(markup) {
    const holder = document.createElement('template');
    holder.innerHTML = markup;
    return holder.content.firstChild;
  }
  const icon = name => svg(`<svg class="tr-ico" aria-hidden="true"><use href="/img/icons.svg#${name}"/></svg>`);
  const line = d => svg(`<svg class="tr-ico" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${d}"/></svg>`);
  function button(cls, path, label, run) {
    const b = el('button', cls);
    b.type = 'button';
    b.append(line(path));
    b.setAttribute('aria-label', say(label));
    b.title = say(label);
    b.addEventListener('click', run);
    return b;
  }
  const caption = step => say(step.t.join('|'));
  // Long enough to read the caption and look at the screen.
  const lengthOf = step => Math.min(9500, Math.max(4500, 2600 + caption(step).length * 60));
  const shot = step => `/img/training/${ar() ? 'ar' : 'en'}/${step.img}`;

  let close = null;

  function init(root) {
    close?.();
    const LESSONS = window.CB_TRAINING;
    if (!root || !LESSONS) return;
    const player = root.querySelector('#tr-player'), list = root.querySelector('#tr-list'), count = root.querySelector('#tr-count');
    const tabs = [...root.querySelectorAll('.tr-tabs button')];

    let role = root.dataset.me === 'assistant' ? 'assistant' : 'teacher';
    let index = 0, step = 0, elapsed = 0, playing = false, started = false, ended = false, visible = true;
    let parts = {}, frame = 0, last = 0;
    const lesson = () => LESSONS[role][index];
    const steps = () => lesson().steps;

    /* which lessons were watched (kept in this browser) */
    let watched = new Set();
    try { watched = new Set(JSON.parse(localStorage.getItem(KEY)) || []); } catch { /* private window */ }
    function markWatched() {
      watched.add(`${role}:${lesson().id}`);
      try { localStorage.setItem(KEY, JSON.stringify([...watched])); } catch { /* private window */ }
    }

    // Texts written in the page's own markup, as data-t="English|Arabic".
    const translate = () => root.querySelectorAll('[data-t]').forEach(node => { node.textContent = say(node.dataset.t); });

    /* ---------- the playlist ---------- */
    function drawList() {
      tabs.forEach(tab => tab.setAttribute('aria-pressed', String(tab.dataset.role === role)));
      const lessons = LESSONS[role];
      const seen = lessons.filter(l => watched.has(`${role}:${l.id}`)).length;
      count.textContent = ar() ? `${digits(seen)} من ${digits(lessons.length)} اتشافوا` : `${seen} of ${lessons.length} watched`;
      list.replaceChildren(...lessons.map((l, i) => {
        const li = el('li'), b = el('button', 'tr-item'), done = watched.has(`${role}:${l.id}`);
        b.type = 'button';
        if (i === index) b.setAttribute('aria-current', 'true');
        const mark = el('span', 'tr-num' + (done ? ' is-done' : ''));
        mark.append(done ? line(TICK) : digits(i + 1));
        b.append(mark, el('span', 'tr-name', say(l.title)), el('span', 'tr-time', clock(l.steps.reduce((sum, s) => sum + lengthOf(s), 0))));
        if (done) b.append(el('span', 'tr-sr', say(UI.watched)));
        b.addEventListener('click', () => { choose(i, true); show(); });
        li.append(b);
        return li;
      }));
    }
    // Bring the whole player into view, from the screenshot down to its controls.
    function show() {
      const box = player.getBoundingClientRect(), margin = parseFloat(getComputedStyle(player).scrollMarginTop);
      if (box.top < margin - 4 || parts.play.getBoundingClientRect().bottom > innerHeight)
        player.scrollIntoView({ behavior: window.CB?.reduced() ? 'auto' : 'smooth', block: 'start' });
    }

    /* ---------- the player ---------- */
    function drawPlayer() {
      const l = lesson();
      player.replaceChildren();

      const head = el('div', 'tr-title'), name = el('div'), where = el('span', 'tr-place');
      name.append(el('h3', '', say(l.title)), where);
      head.append(icon(l.icon), name);

      // The screen. The captions say everything it shows, so it is hidden from screen readers.
      const stage = el('div', 'tr-stage'), view = el('div', 'tr-frame'), canvas = el('div', 'tr-canvas');
      const image = el('img'), ring = el('div', 'tr-ring'), pointer = el('span', 'tr-pointer'), cover = el('div', 'tr-cover');
      image.alt = '';
      image.decoding = 'async';
      canvas.append(image, ring, pointer);
      canvas.setAttribute('aria-hidden', 'true');
      view.append(canvas, cover);
      stage.append(view);

      const cap = el('div', 'tr-cap'), number = el('b'), words = el('p'), room = el('div', 'tr-words');
      // Hidden copies of every caption keep the box as tall as the longest one.
      room.append(words, ...l.steps.map(s => { const ghost = el('p', 'tr-ghost', caption(s)); ghost.setAttribute('aria-hidden', 'true'); return ghost; }));
      cap.append(number, room);
      cap.setAttribute('aria-live', 'polite');

      const progress = el('div', 'tr-progress');
      progress.setAttribute('aria-hidden', 'true');
      const bars = l.steps.map(() => { const s = el('span'), fill = el('i'); s.append(fill); progress.append(s); return fill; });

      const controls = el('div', 'tr-controls');
      const play = button('tr-btn is-play', PLAY, UI.play, () => playing ? pause() : resume());
      const back = button('tr-btn is-dir', BACK, UI.back, () => go(step - 1));
      const next = button('tr-btn is-dir', NEXT, UI.next, () => step === steps().length - 1 ? finish() : go(step + 1));
      const place = el('span', 'tr-count');
      controls.append(back, play, next, place, el('span', 'tr-space'));
      // Only people who can open the page get the link to it.
      if (root.dataset.me === role) {
        const link = el('a', 'tr-action', say(UI.open));
        link.href = l.url;
        controls.append(link);
      }
      if (document.fullscreenEnabled) controls.append(button('tr-btn', FULL, UI.full, () =>
        document.fullscreenElement ? document.exitFullscreen() : player.requestFullscreen()));

      const text = el('details', 'tr-text'), all = el('ol');
      all.append(...l.steps.map(s => el('li', '', caption(s))));
      text.append(el('summary', '', say(UI.text)), all);

      player.append(head, stage, cap, progress, controls, text);
      parts = { view, canvas, image, ring, pointer, cover, number, words, bars, play, back, place, where };
      view.addEventListener('click', e => { if (started && !ended && !e.target.closest('button')) playing ? pause() : resume(); });
      sizes.disconnect();
      sizes.observe(view);
      paint();
    }

    // Draw the current step: the screen, the lit part, the caption and the controls.
    function paint() {
      const now = steps()[step];
      if (parts.image.getAttribute('src') !== shot(now)) parts.image.src = shot(now);
      if (started && steps()[step + 1]) new Image().src = shot(steps()[step + 1]);
      parts.number.textContent = digits(step + 1);
      parts.words.textContent = caption(now);
      const total = steps().length, lessons = LESSONS[role].length;
      parts.place.textContent = ar() ? `خطوة ${digits(step + 1)} من ${digits(total)}` : `Step ${step + 1} of ${total}`;
      parts.where.textContent = ar() ? `الدرس ${digits(index + 1)} من ${digits(lessons)}` : `Lesson ${index + 1} of ${lessons}`;
      parts.back.disabled = !started || step === 0;
      parts.play.replaceChildren(line(playing ? PAUSE : PLAY));
      parts.play.setAttribute('aria-label', say(playing ? UI.pause : UI.play));
      parts.play.title = say(playing ? UI.pause : UI.play);
      parts.play.classList.toggle('is-playing', playing);
      drawCover();
      fill();
      point();
    }
    function fill() {
      parts.bars.forEach((bar, i) => {
        const part = ended || i < step ? 1 : i === step && started ? Math.min(1, elapsed / lengthOf(steps()[step])) : 0;
        bar.style.transform = `scaleX(${part})`;
      });
    }
    // Where the lit part is. On a small screen the picture also moves in closer to it.
    function point() {
      const on = started && !ended;
      const [x, y, w, h] = steps()[step][ar() ? 'ar' : 'en'];
      const left = Math.max(0, x - .5), top = Math.max(0, y - .8);
      Object.assign(parts.ring.style, {
        left: `${left}%`, top: `${top}%`,
        width: `${Math.min(100 - left, w + 1)}%`, height: `${Math.min(100 - top, h + 1.6)}%`
      });
      parts.pointer.style.left = `${Math.min(96, x + w * (ar() ? .2 : .8))}%`;
      parts.pointer.style.top = `${Math.min(94, y + h * .7)}%`;
      parts.ring.classList.toggle('is-on', on);
      parts.pointer.classList.toggle('is-on', on);
      const zoom = on && parts.view.clientWidth < 500 ? Math.min(2.4, Math.max(1, 70 / Math.max(w, h))) : 1;
      const shift = centre => Math.min(0, Math.max(100 - 100 * zoom, 50 - centre * zoom));
      parts.canvas.style.transform = `translate(${shift(x + w / 2)}%,${shift(y + h / 2)}%) scale(${zoom})`;
      parts.canvas.style.setProperty('--zoom', zoom);
    }
    // Before the lesson: a big play button. After it: what to do next.
    function drawCover() {
      const cover = parts.cover, state = ended ? 'end' : started ? '' : 'start';
      if (cover.dataset.state === state) return;
      cover.dataset.state = state;
      cover.replaceChildren();
      if (state === 'start') {
        const b = button('tr-big', PLAY, UI.play, () => { resume(); parts.play.focus({ preventScroll: true }); show(); });
        b.setAttribute('aria-label', `${say(UI.play)}: ${say(lesson().title)}`);
        cover.append(b);
      } else if (state === 'end') {
        const rest = index < LESSONS[role].length - 1, row = el('div', 'tr-after');
        const again = el('button', 'tr-action', say(UI.again)), next = el('button', 'tr-action is-main', say(rest ? UI.nextLesson : UI.first));
        again.type = next.type = 'button';
        const move = i => { choose(i, true); parts.play.focus({ preventScroll: true }); };
        again.addEventListener('click', () => move(index));
        next.addEventListener('click', () => move(rest ? index + 1 : 0));
        row.append(next, again);
        const badge = el('span', 'tr-badge');
        badge.append(line(TICK));
        cover.append(badge, el('strong', '', say(UI.done)));
        if (rest) cover.append(el('p', '', say(LESSONS[role][index + 1].title)));
        cover.append(row);
      }
    }

    /* ---------- playing ---------- */
    function choose(i, start) {
      index = i; step = 0; elapsed = 0; started = ended = playing = false;
      drawPlayer();
      drawList();
      if (start) resume();
    }
    function go(to) {
      step = Math.max(0, Math.min(steps().length - 1, to));
      elapsed = 0; started = true; ended = false;
      paint();
    }
    function resume() {
      if (ended) { step = 0; elapsed = 0; ended = false; }
      started = playing = true;
      last = 0;
      paint();
      if (!frame) frame = requestAnimationFrame(tick);
    }
    function pause() { playing = false; paint(); }
    function finish() {
      ended = true; playing = false; started = true;
      markWatched();
      paint();
      drawList();
    }
    function tick(time) {
      frame = 0;
      if (!playing) return;
      // Time only counts while the screenshot has arrived and the player is in view.
      if (last && visible && parts.image.complete) elapsed += Math.min(100, time - last);
      last = time;
      if (elapsed >= lengthOf(steps()[step])) { if (step === steps().length - 1) { finish(); return; } go(step + 1); }
      else fill();
      frame = requestAnimationFrame(tick);
    }

    const sizes = new ResizeObserver(() => point());
    const seen = new IntersectionObserver(([entry]) => { visible = entry.isIntersecting; }, { threshold: .15 });
    seen.observe(player);
    const chooseRole = e => {
      const tab = e.currentTarget;
      if (tab.dataset.role === role) return;
      role = tab.dataset.role;
      choose(0, false);
    };
    tabs.forEach(tab => tab.addEventListener('click', chooseRole));
    // The texts and screenshots change with the language; the lesson stays where it was, paused.
    const relabel = () => { playing = false; translate(); drawPlayer(); drawList(); };
    document.addEventListener('cb:lang', relabel);

    close = () => {
      playing = false;
      cancelAnimationFrame(frame);
      sizes.disconnect();
      seen.disconnect();
      tabs.forEach(tab => tab.removeEventListener('click', chooseRole));
      document.removeEventListener('cb:lang', relabel);
      close = null;
    };

    translate();
    choose(0, false);
  }

  window.CBTraining = { init, close: () => close?.() };
  const landing = document.querySelector('#training[data-auto]');
  if (landing) init(landing);
})();
