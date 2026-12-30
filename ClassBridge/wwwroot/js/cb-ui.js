/* Behaviour shared by every page: theme, language, navigation search, page
   transitions and confirm dialogs. No dependencies.
   Motion uses the Web Animations API on transform/opacity only, so it runs on
   the compositor and stays smooth while Blazor is busy. */
(function () {
  const h = document.documentElement;
  // Motion is off when the visitor's system asks for less of it or they pressed the
  // "stop motion" button (the html element then has .no-motion).
  const systemReduced = matchMedia('(prefers-reduced-motion: reduce)');
  const reduced = { get matches() { return systemReduced.matches || h.classList.contains('no-motion'); } };
  const EASE = 'cubic-bezier(.22,1,.36,1)';
  const isArabic = () => h.lang !== 'en';
  const isDark = () => h.classList.contains('theme-dark');

  function remember(name, value) {
    document.cookie = name + '=' + value + ';path=/;max-age=31536000;samesite=lax' +
      (location.protocol === 'https:' ? ';secure' : '');
    try { localStorage.setItem(name, value); } catch (e) { /* private mode */ }
  }

  /* ------------------------------------------------------------- theme */
  function labelThemeButtons() {
    const text = isDark() ? (isArabic() ? 'الوضع الفاتح' : 'Light mode')
      : (isArabic() ? 'الوضع الداكن' : 'Dark mode');
    document.querySelectorAll('.theme-btn').forEach(b => {
      if (b.getAttribute('aria-label') !== text) b.setAttribute('aria-label', text);
      if (b.title !== text) b.title = text;
      b.setAttribute('aria-pressed', String(isDark()));
    });
  }

  function applyTheme(dark) {
    h.classList.toggle('theme-dark', dark);
    h.setAttribute('data-bs-theme', dark ? 'dark' : 'light');
    remember('cb-theme', dark ? 'dark' : 'light');
    const meta = document.querySelector('meta[name=theme-color]');
    if (meta) meta.content = dark ? '#121212' : '#F6FAF9';
    labelThemeButtons();
  }

  function toggleTheme(button) {
    const next = !isDark();
    if (!document.startViewTransition || reduced.matches) { applyTheme(next); return; }
    const r = button.getBoundingClientRect();
    const x = r.left + r.width / 2, y = r.top + r.height / 2;
    const size = Math.hypot(Math.max(x, innerWidth - x), Math.max(y, innerHeight - y));
    h.classList.add('vt-theme');
    const t = document.startViewTransition(() => applyTheme(next));
    t.ready.then(() => h.animate(
      { clipPath: [`circle(0px at ${x}px ${y}px)`, `circle(${size}px at ${x}px ${y}px)`] },
      { duration: 550, easing: EASE, pseudoElement: '::view-transition-new(root)' })).catch(() => {});
    t.finished.finally(() => h.classList.remove('vt-theme'));
  }

  /* ------------------------------------------------------------ motion */
  function labelMotionButtons() {
    const still = h.classList.contains('no-motion');
    const text = still ? (isArabic() ? 'تشغيل الحركة' : 'Turn motion on')
      : (isArabic() ? 'إيقاف الحركة' : 'Stop motion');
    document.querySelectorAll('.motion-btn').forEach(b => {
      if (b.getAttribute('aria-label') !== text) b.setAttribute('aria-label', text);
      if (b.title !== text) b.title = text;
      b.setAttribute('aria-pressed', String(still));
    });
  }

  function toggleMotion() {
    const still = !h.classList.contains('no-motion');
    h.classList.toggle('no-motion', still);
    remember('cb-motion', still ? 'off' : 'on');
    // Running animations stop at once instead of finishing their cycle.
    if (still) document.getAnimations().forEach(a => { try { a.finish(); } catch (e) { a.cancel(); } });
    labelMotionButtons();
  }

  /* ---------------------------------------------------------- language */
  // Signed-in pages are written in English. cb-ar.js holds the Arabic for their
  // labels; text without an entry (and people's own text) stays as written.
  const originals = new WeakMap();      // node -> { key: [english, shown] }
  const ATTRS = ['placeholder', 'aria-label', 'title', 'data-label'];
  const SKIP_ALL = 'script,style,[data-no-tr],.lang,.theme-btn,.motion-btn';
  // What is typed in a textarea is never translated, but its placeholder and label are.
  const SKIP = SKIP_ALL + ',textarea';
  const translates = () => document.body && document.body.hasAttribute('data-translate');

  // The same labels come back on every page, so each is worked out once.
  const seenText = new Map();
  function arabic(text) {
    let value = seenText.get(text);
    if (value === undefined) {
      value = lookUp(text);
      if (seenText.size > 4000) seenText.clear();
      seenText.set(text, value);
    }
    return value;
  }

  function lookUp(text) {
    const dict = window.CB_AR || {}, key = text.replace(/\s+/g, ' ').trim();
    if (!key) return text;
    let value = Object.prototype.hasOwnProperty.call(dict, key) ? dict[key] : undefined;
    if (value === undefined && window.CB_AR_PATTERNS) {
      // A captured piece can itself need a pattern ("joining Maths" inside a payment notice).
      const piece = s => {
        if (dict[s]) return dict[s];
        for (const [re, fn] of window.CB_AR_PATTERNS) {
          const found = s.match(re);
          if (found) return fn(found, piece);
        }
        return phrases(s, dict) || s;
      };
      for (const [re, fn] of window.CB_AR_PATTERNS) {
        const m = key.match(re);
        if (m) { value = fn(m, piece); break; }
      }
    }
    if (value === undefined) value = inParts(key, dict);
    if (value === undefined) return text;
    // A name first ("Sherif's Workspace · تنبيه تحت 85%") would turn the whole line
    // left to right; the invisible mark keeps Arabic lines running right to left.
    if (/^[^؀-ۿ]*[A-Za-z]/.test(value) && /[؀-ۿ]/.test(value)) value = '‏' + value;
    return text.match(/^\s*/)[0] + value + text.match(/\s*$/)[0];
  }

  const has = (dict, key) => Object.prototype.hasOwnProperty.call(dict, key);

  // Puts a part together from the longest known phrases. One unknown word and
  // the part stays as written, so people's names and titles are never mixed up.
  function phrases(part, dict) {
    const words = part.split(' '), out = [];
    for (let i = 0; i < words.length;) {
      let size = Math.min(words.length - i, 24), found;
      for (; size > 0 && found === undefined; size--) {
        const raw = words.slice(i, i + size).join(' ');
        if (has(dict, raw)) { found = dict[raw]; break; }
        const m = raw.match(/^([("“(·–-]*)(.*?)([)"”.,:;…-]*)$/);
        if (m[2] && m[2] !== raw && has(dict, m[2])) { found = m[1] + dict[m[2]] + m[3].replace(',', '،'); break; }
      }
      if (found !== undefined) { out.push(found); i += size; }
      else if (/[A-Za-z]/.test(words[i])) return undefined;
      else out.push(words[i++]);
    }
    return out.join(' ');
  }

  // "Physics · Due Sun 13 Dec": each side of a separator on its own.
  function inParts(key, dict) {
    if (/^← /.test(key) && has(dict, key.slice(2))) return '→ ' + dict[key.slice(2)];
    if (!/\d|(^| )·( |$)|[()✓•]|^[—–.-]/.test(key)) return undefined;
    let changed = false;
    const out = key.split(/(^· |\s·\s| ·$)/).map(part => {
      if (!/[A-Za-z]/.test(part)) return part;
      let value = has(dict, part) ? dict[part] : undefined;
      for (const [re, fn] of value === undefined && window.CB_AR_PATTERNS || []) {
        const m = part.match(re);
        if (m) { value = fn(m, s => dict[s] || phrases(s, dict) || s); break; }
      }
      if (value === undefined) value = phrases(part, dict);
      if (value === undefined) return part;
      changed = true;
      return value;
    }).join('');
    return changed ? out : undefined;
  }

  function swap(node, key, read, write) {
    const now = read();
    if (!now) return;
    let store = originals.get(node);
    if (!store) originals.set(node, store = {});
    const known = store[key];
    // Unchanged since we last wrote it: work from the English original.
    const english = known && known[1] === now ? known[0] : now;
    // "Open" on a button is something to do; anywhere else it is a status.
    const action = key === 'text' && english.trim() === 'Open' && node.parentElement && node.parentElement.matches('a,button,.btn');
    const shown = !isArabic() ? english : action ? 'افتح' : arabic(english);
    store[key] = [english, shown];
    if (shown !== now) write(shown);
  }

  function translateElement(el) {
    for (const a of ATTRS) {
      if (el.hasAttribute(a)) swap(el, a, () => el.getAttribute(a), v => el.setAttribute(a, v));
    }
  }

  function translate(root) {
    if (root.nodeType === 3) {
      if (root.parentElement && !root.parentElement.closest(SKIP)) {
        swap(root, 'text', () => root.nodeValue, v => { root.nodeValue = v; });
      }
      return;
    }
    if (root.nodeType !== 1 || root.closest(SKIP_ALL)) return;
    translateElement(root);
    if (root.matches('textarea')) return;
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT, {
      acceptNode: n => {
        if (n.nodeType !== 1 || !n.matches(SKIP)) return NodeFilter.FILTER_ACCEPT;
        if (!n.matches(SKIP_ALL)) translateElement(n);
        return NodeFilter.FILTER_REJECT;
      }
    });
    let n;
    while ((n = walker.nextNode())) {
      if (n.nodeType === 1) translateElement(n);
      else swap(n, 'text', () => n.nodeValue, v => { n.nodeValue = v; });
    }
  }

  let observer;
  function watch() {
    if (!translates() || observer) return;
    observer = new MutationObserver(list => {
      if (!isArabic()) return;
      for (const m of list) {
        if (m.type === 'childList') m.addedNodes.forEach(translate);
        else if (m.type === 'characterData') translate(m.target);
        else if (!m.target.closest(SKIP_ALL)) translateElement(m.target);
      }
    });
    observer.observe(document.body, {
      childList: true, subtree: true, characterData: true, attributes: true, attributeFilter: ATTRS
    });
    observer.observe(document.head, { childList: true, subtree: true, characterData: true });
    if (isArabic()) { translate(document.body); translateTitle(); }
  }

  function translateTitle() {
    const title = document.querySelector('title');
    if (title && title.firstChild) translate(title.firstChild);
  }

  // The landing page is written in Arabic; js/i18n.js holds its English by key.
  const arabicMarkup = new Map();
  const arabicTitle = document.title;
  function paintKeys() {
    const english = window.CB_LANDING_EN;
    if (!english) return;
    const paint = (el, key, read, write) => {
      const id = el.dataset[key];
      if (!arabicMarkup.has(el)) arabicMarkup.set(el, {});
      const saved = arabicMarkup.get(el);
      if (!(key in saved)) saved[key] = read();
      write(isArabic() ? saved[key] : english[id] || saved[key]);
    };
    document.querySelectorAll('[data-i]').forEach(e =>
      paint(e, 'i', () => e.textContent, v => { e.textContent = v; }));
    document.querySelectorAll('[data-i-aria]').forEach(e =>
      paint(e, 'iAria', () => e.getAttribute('aria-label'), v => e.setAttribute('aria-label', v)));
    document.title = isArabic() ? arabicTitle : document.body.dataset.title;
  }

  // Bootstrap ships separate left-to-right and right-to-left files.
  function matchBootstrap(lang, done) {
    const link = document.getElementById('bootstrap-css');
    const href = link && link.dataset[lang === 'ar' ? 'rtl' : 'ltr'];
    if (!link || link.getAttribute('href') === href) { done(); return; }
    const fresh = link.cloneNode();
    fresh.setAttribute('href', href);
    fresh.onload = () => { done(); link.remove(); };
    fresh.onerror = () => { done(); fresh.remove(); };
    link.after(fresh);
  }

  function setLanguage(lang) {
    matchBootstrap(lang, () => {
      const change = () => {
        h.lang = lang;
        h.dir = lang === 'ar' ? 'rtl' : 'ltr';
        remember('cb-lang', lang);
        paintKeys();
        if (translates()) { translate(document.body); translateTitle(); }
        labelThemeButtons();
        document.dispatchEvent(new CustomEvent('cb:lang'));
      };
      if (!document.startViewTransition || reduced.matches) change();
      else document.startViewTransition(change);
    });
  }

  /* --------------------------------------------------- navigation search */
  function searchBox(input) {
    const panel = input.closest('.cb-search').querySelector('.cb-search-panel');
    const links = () => [...new Map([...document.querySelectorAll('[data-cb-nav] a[href]')]
      .map(a => [a.getAttribute('href'), a])).values()];
    let at = -1;

    // People, groups and lessons come from the server, a moment after typing.
    let found = { q: '', hits: [], done: false }, timer, asked;
    const KINDS = {
      user: { en: 'People', ar: 'الأشخاص', icon: 'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8M22 21v-2a4 4 0 0 0-3-3.9M16 3.1a4 4 0 0 1 0 7.8' },
      group: { en: 'Groups', ar: 'المجموعات', icon: 'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z' },
      lesson: { en: 'Lessons', ar: 'الدروس', icon: 'M2 4h6a4 4 0 0 1 4 4v13a3 3 0 0 0-3-3H2zM22 4h-6a4 4 0 0 0-4 4v13a3 3 0 0 1 3-3h7z' }
    };
    const ROLES = { Student: 'طالب', Parent: 'ولي أمر', Teacher: 'معلم', Assistant: 'مساعد' };
    const make = (tag, text, cls) => {
      const el = document.createElement(tag);
      el.setAttribute('data-no-tr', '');
      if (cls) el.className = cls;
      if (text) el.textContent = text;
      return el;
    };
    const drawn = (d) => {
      const ns = 'http://www.w3.org/2000/svg';
      const svg = document.createElementNS(ns, 'svg'), line = document.createElementNS(ns, 'path');
      for (const [k, v] of Object.entries({ width: 19, height: 19, viewBox: '0 0 24 24', fill: 'none',
        stroke: 'currentColor', 'stroke-width': 1.8, 'stroke-linecap': 'round', 'stroke-linejoin': 'round',
        'aria-hidden': 'true' })) svg.setAttribute(k, v);
      line.setAttribute('d', d);
      svg.append(line);
      return svg;
    };
    const ask = q => {
      clearTimeout(timer);
      if (asked) asked.abort();
      if (q.length < 2 || found.q === q) return;
      found = { q, hits: [], done: false };
      timer = setTimeout(async () => {
        asked = new AbortController();
        try {
          const reply = await fetch('/api/search?q=' + encodeURIComponent(q),
            { credentials: 'same-origin', headers: { Accept: 'application/json' }, signal: asked.signal });
          found = { q, hits: reply.ok ? await reply.json() : [], done: true };
        } catch (error) {
          if (error.name === 'AbortError') return;
          found = { q, hits: [], done: true };
        }
        if (!panel.hidden && input.value.trim() === q) render();
      }, 220);
    };

    // Closing forgets the answer, so reopening shows what is there now.
    const close = () => {
      panel.hidden = true; input.setAttribute('aria-expanded', 'false'); at = -1;
      found = { q: '', hits: [], done: false };
    };
    const mark = i => {
      const rows = [...panel.querySelectorAll('a')];
      if (!rows.length) return;
      at = (i + rows.length) % rows.length;
      rows.forEach((r, n) => r.setAttribute('aria-selected', String(n === at)));
      rows[at].scrollIntoView({ block: 'nearest' });
    };
    const render = () => {
      const q = input.value.trim().toLowerCase();
      panel.replaceChildren();
      const hits = links().filter(a => {
        const span = a.querySelector('span');
        const english = (originals.get(span.firstChild) || {}).text;
        return !q || span.textContent.toLowerCase().includes(q) || (english && english[0].toLowerCase().includes(q));
      });
      for (const a of hits) {
        const row = document.createElement('a');
        row.href = a.getAttribute('href');
        row.setAttribute('role', 'option');
        if (a.dataset.enhanceNav) row.dataset.enhanceNav = a.dataset.enhanceNav;
        const icon = a.querySelector('svg');
        if (icon) row.append(icon.cloneNode(true));
        const label = document.createElement('span');
        label.setAttribute('data-no-tr', '');
        label.textContent = a.querySelector('span').textContent;
        row.append(label);
        panel.append(row);
      }
      const typed = input.value.trim();
      ask(typed);
      const mine = found.q === typed && typed.length >= 2 ? found : null;
      const lang = isArabic() ? 'ar' : 'en';
      if (mine) {
        for (const [kind, group] of Object.entries(KINDS)) {
          const list = mine.hits.filter(h => h.kind === kind);
          if (!list.length) continue;
          panel.append(make('h2', group[lang], 'cb-search-head'));
          for (const hit of list) {
            const row = make('a');
            row.href = hit.url;
            row.setAttribute('role', 'option');
            const label = make('span', hit.title);
            const note = isArabic() && Object.hasOwn(ROLES, hit.note || '') ? ROLES[hit.note] : hit.note;
            if (note) label.append(make('small', note));
            row.append(drawn(group.icon), label);
            panel.append(row);
          }
        }
      }
      if (!panel.querySelector('a')) {
        // Say nothing is there only once the server has answered too.
        panel.append(make('p', mine && !mine.done
          ? (isArabic() ? 'بندوّر…' : 'Searching…')
          : (isArabic() ? 'مفيش نتايج. جرّب كلمة تانية.' : 'Nothing found. Try another word.')));
      }
      panel.hidden = false;
      input.setAttribute('aria-expanded', 'true');
      if (q && panel.querySelector('a')) mark(0);
    };

    input.addEventListener('input', render);
    input.addEventListener('focus', render);
    input.addEventListener('keydown', e => {
      if (e.key === 'Escape') { input.value = ''; close(); input.blur(); }
      else if (e.key === 'ArrowDown') { e.preventDefault(); mark(at + 1); }
      else if (e.key === 'ArrowUp') { e.preventDefault(); mark(at - 1); }
      else if (e.key === 'Enter') {
        const row = panel.querySelectorAll('a')[Math.max(at, 0)];
        if (row) { e.preventDefault(); row.click(); }
      }
    });
    panel.addEventListener('click', e => {
      if (e.target.closest('a')) { input.value = ''; close(); input.blur(); }
    });
    input.closest('.cb-search').addEventListener('focusout', e => {
      if (!e.currentTarget.contains(e.relatedTarget)) close();
    });
    // Keeps focus inside while a result is being pressed.
    panel.addEventListener('mousedown', e => e.preventDefault());
  }

  // Blazor replaces the prerendered markup once, so attach on demand.
  document.addEventListener('focusin', e => {
    const input = e.target.closest && e.target.closest('[data-cb-search]');
    if (!input || input.cbSearch) return;
    input.cbSearch = true;
    searchBox(input);
    input.dispatchEvent(new Event('focus'));
  });

  document.addEventListener('keydown', e => {
    if (e.key !== '/' || e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.target.closest('input,textarea,select,[contenteditable]')) return;
    const input = document.querySelector('[data-cb-search]');
    if (input && input.offsetParent) { e.preventDefault(); input.focus(); }
  });

  /* ------------------------------------------------------ top-bar drop-downs */
  // One open at a time; a tap outside, a chosen page or Escape closes it.
  const openDrops = () => [...document.querySelectorAll('details.cb-drop[open]')];
  document.addEventListener('click', e => {
    const summary = e.target.closest('details.cb-drop > summary'), chosen = e.target.closest('.cb-drop a');
    const closer = e.target.closest('[data-cb-close]');
    openDrops().forEach(d => { if (chosen || closer || !d.contains(e.target) || (summary && summary.parentElement !== d)) d.open = false; });
  });
  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape') return;
    openDrops().forEach(d => { d.open = false; if (d.contains(document.activeElement)) d.querySelector('summary').focus(); });
  });

  /* ---------------------------------------------------- page transitions */
  // Opening a page plays in three steps: empty boxes move from what was clicked
  // to where it goes, then the logo draws itself, then the page's text and
  // buttons fade in. Only the empty boxes ever change size, never text.
  const MOVE_MS = 460, LOGO_MS = 700, LOGO_MAX_MS = 3000;
  let path = location.pathname, trip = null, clicked = null;

  // Sections marked data-flip exist before and after the change, in another place.
  const plain = r => ({ left: r.left, top: r.top, width: r.width, height: r.height });
  const places = () => new Map([...document.querySelectorAll('[data-view] [data-flip]')]
    .map(e => [e.dataset.flip, plain(e.getBoundingClientRect())]).filter(([, r]) => r.width && r.height));

  document.addEventListener('click', e => {
    const el = e.target.closest('a[href],button');
    if (!el || (el.href && el.origin !== location.origin)) return;
    const menu = el.href && el.closest('.cb-pop'), rects = new Map();
    if (menu) menu.querySelectorAll('a[href]').forEach(a => {
      const r = plain(a.getBoundingClientRect());
      if (r.width) rects.set(a.pathname, r);
    });
    // A button has no address; the page it opens starts from the button.
    clicked = { dest: el.href ? el.pathname : null, at: Date.now(), rect: plain(el.getBoundingClientRect()), rects };
    // A page that loads in full forgets everything, so the places travel with it.
    if (el.href && el.dataset.enhanceNav === 'false') {
      try {
        sessionStorage.setItem('cb-flip', JSON.stringify({
          dest: clicked.dest, at: clicked.at, rect: clicked.rect, all: [...new Map([...rects, ...places()])]
        }));
      } catch (x) { /* private mode */ }
    }
  }, true);
  addEventListener('DOMContentLoaded', () => {
    let saved = null;
    try { saved = JSON.parse(sessionStorage.getItem('cb-flip')); sessionStorage.removeItem('cb-flip'); } catch (x) { /* nothing saved */ }
    if (saved && saved.dest === location.pathname && Date.now() - saved.at < 6000 && startTrip(new Map(saved.all), saved.rect))
      trip.arrive();
  });

  // Called just before the address changes, while the old page is still there.
  function leave(dest) {
    // Moving between chats keeps the list on screen, so nothing is played.
    const chat = p => p.startsWith('/conversations');
    if (trip) trip.end();
    if (chat(dest) && chat(path)) return;
    const tap = clicked && (!clicked.dest || clicked.dest === dest) && Date.now() - clicked.at < 1500 ? clicked : null;
    const from = places();
    if (tap) {
      tap.rects.forEach((r, key) => { if (!from.has(key)) from.set(key, r); });
      if (!from.has(dest)) from.set(dest, tap.rect);
    }
    const old = document.querySelector('[data-view]')?.dataset.view;
    if (!startTrip(from, tap && tap.rect)) return;
    // The new page is drawn a moment later: another section opens, or the page body is replaced.
    const go = () => { watcher.disconnect(); clearTimeout(timer); mine.arrive(); };
    const mine = trip, timer = setTimeout(go, 500);
    const watcher = new MutationObserver(list => {
      if (document.querySelector('[data-view]')?.dataset.view !== old ||
          list.some(m => m.type === 'childList' && m.target.matches('.cb-spot-body'))) go();
    });
    watcher.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ['data-view'] });
  }

  const isLoading = content => [...content.querySelectorAll('[role=status],p.text-muted')]
    .some(e => /^\s*(Loading|جار)/.test(e.textContent));

  function startTrip(from, tapped) {
    const content = document.querySelector('.cb-content');
    if (!content || !content.querySelector('.cb-spot-body') || reduced.matches) return false;
    const stage = document.createElement('div');
    stage.className = 'cb-stage';
    stage.setAttribute('aria-hidden', 'true');
    stage.setAttribute('data-no-tr', '');
    document.body.append(stage);
    h.classList.add('cb-arriving');
    let alive = true, arrived = false;
    const me = trip = {
      end() {
        if (!alive) return;
        alive = false;
        clearTimeout(safety);
        stage.remove();
        h.classList.remove('cb-arriving');
        if (trip === me) trip = null;
      },
      // Waits for the next frame, when the new page has its final layout.
      arrive() {
        if (arrived) return;
        arrived = true;
        requestAnimationFrame(() => { if (alive) move(); });
      }
    };
    // Whatever goes wrong, the page itself must appear.
    const safety = setTimeout(me.end, 6000);

    const box = (a, b) => {
      const el = document.createElement('i');
      const at = r => ({ left: r.left + 'px', top: r.top + 'px', width: r.width + 'px', height: r.height + 'px' });
      Object.assign(el.style, at(b));
      stage.append(el);
      el.animate(a ? [at(a), at(b)] : [{ opacity: 0 }, { opacity: 1 }], { duration: MOVE_MS, easing: EASE });
    };
    const inWindow = r => ({ ...r, height: Math.max(80, Math.min(r.top + r.height, innerHeight - 16) - r.top) });

    function move() {
      const main = content.querySelector('.is-spot>.cb-spot-main'), first = content.querySelector('.cb-spot-body>*');
      const outer = plain((main || first || content).getBoundingClientRect());
      const room = inWindow(main ? outer : { ...outer, height: innerHeight });
      let covered = false;
      document.querySelectorAll('[data-view] [data-flip]').forEach(e => {
        const a = from.get(e.dataset.flip), b = plain(e.getBoundingClientRect());
        if (!a || !b.width || !b.height || b.top > innerHeight) return;
        if (['left', 'top', 'width', 'height'].every(k => Math.abs(a[k] - b[k]) < 2)) return;
        if (e === main || !main) covered = true;
        box(inWindow(a), inWindow(b));
        e.animate([{ opacity: 0 }, { opacity: 0 }], { duration: MOVE_MS });
      });
      if (!covered) box(tapped, room);
      setTimeout(() => { if (alive) logo(room); }, MOVE_MS);
    }

    function logo(room) {
      const mark = document.createElement('div');
      mark.className = 'cb-stage-logo';
      mark.innerHTML = BUSY_MARK;
      mark.style.left = room.left + room.width / 2 + 'px';
      mark.style.top = room.top + room.height / 2 + 'px';
      stage.append(mark);
      const shown = Date.now();
      // Stays while the page is still fetching what it shows.
      const wait = () => {
        if (!alive) return;
        const time = Date.now() - shown;
        if (time < LOGO_MS || (time < LOGO_MAX_MS && isLoading(content))) { setTimeout(wait, 60); return; }
        show();
      };
      setTimeout(wait, LOGO_MS);
    }

    function show() {
      h.classList.remove('cb-arriving');
      content.querySelectorAll('.cb-spot-body>*').forEach(e =>
        e.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 280, easing: 'ease-out' }));
      stage.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 200, fill: 'forwards' }).onfinish = me.end;
    }
    return true;
  }

  function pageChanged() {
    if (location.pathname === path) return;
    path = location.pathname;
    const main = document.getElementById('main-content');
    // Pages that do not play the steps above get a short fade.
    if (!main || reduced.matches || trip) return;
    main.getAnimations().forEach(a => { if (a.id === 'cb-page') a.cancel(); });
    main.animate([{ opacity: 0, transform: 'translateY(10px)' }, { opacity: 1, transform: 'none' }],
      { id: 'cb-page', duration: 320, easing: EASE });
  }
  for (const name of ['pushState', 'replaceState']) {
    const original = history[name];
    history[name] = function (state, title, url) {
      const dest = url ? new URL(url, location.href).pathname : location.pathname;
      if (dest !== location.pathname) leave(dest);
      const r = original.apply(this, arguments); queueMicrotask(pageChanged); return r;
    };
  }
  addEventListener('popstate', () => { if (location.pathname !== path) leave(location.pathname); queueMicrotask(pageChanged); });

  // Opening or closing a block moves everything after it. The page is laid out
  // once and those elements then slide from where they were, so nothing is
  // measured again during the motion. Calling it mid-way continues smoothly.
  function shift(elements, change, after) {
    const before = elements.map(e => e.getBoundingClientRect().top);
    change();
    if (reduced.matches) { if (after) after(0); return; }
    elements.forEach(e => e.getAnimations().forEach(a => { if (a.id === 'cb-shift') a.cancel(); }));
    const deltas = elements.map((e, i) => before[i] - e.getBoundingClientRect().top);
    elements.forEach((e, i) => {
      // Nothing to show for parts that stay out of sight.
      if (Math.abs(deltas[i]) < 1 || Math.min(before[i], before[i] - deltas[i]) > innerHeight) return;
      e.animate([{ transform: `translateY(${deltas[i]}px)` }, { transform: 'none' }],
        { id: 'cb-shift', duration: 420, easing: EASE });
    });
    if (after) after(Math.max(0, ...deltas));
  }

  /* ------------------------------------------------------------- dialogs */
  function confirmDialog(message, okText) {
    // One question at a time: the browser's back button can raise a second one
    // over the first, which then answers "no".
    document.querySelectorAll('dialog[data-confirm]').forEach(open => open.close(''));
    return new Promise(resolve => {
      const d = document.createElement('dialog');
      d.className = 'cb-dialog';
      d.setAttribute('data-no-tr', '');
      d.setAttribute('data-confirm', '');
      const p = document.createElement('p');
      p.id = 'cb-dialog-text';
      p.textContent = isArabic() ? arabic(message) : message;
      d.setAttribute('aria-labelledby', p.id);
      const row = document.createElement('div');
      const button = (text, cls, value) => {
        const b = document.createElement('button');
        b.type = 'button'; b.className = 'btn ' + cls; b.textContent = text;
        b.addEventListener('click', () => d.close(value));
        row.append(b);
        return b;
      };
      const cancel = button(isArabic() ? 'رجوع' : 'Cancel', 'btn-outline-secondary', '');
      button(okText || (isArabic() ? 'تأكيد' : 'Confirm'), 'btn-primary', 'yes');
      d.append(p, row);
      d.addEventListener('close', () => { d.remove(); resolve(d.returnValue === 'yes'); });
      d.addEventListener('click', e => { if (e.target === d) d.close(''); });
      document.body.append(d);
      d.showModal();
      cancel.focus();
    });
  }

  /* ------------------------------------------------------------ sign out */
  // Asks over the current page. Without JavaScript the link still opens
  // /account/logout, which asks the same question.
  async function signOut() {
    const ok = isArabic() ? 'تسجيل الخروج' : 'Sign out';
    if (!await confirmDialog(isArabic() ? 'هل تريد تسجيل الخروج؟' : 'Are you sure you want to sign out?', ok)) return;
    try {
      // That page carries the antiforgery token the sign-out post needs.
      const response = await fetch('/account/logout', { credentials: 'same-origin' });
      const page = new DOMParser().parseFromString(await response.text(), 'text/html');
      const token = page.querySelector('input[name="__RequestVerificationToken"]');
      const form = document.createElement('form');
      form.method = 'post';
      form.action = '/account/logout';
      form.hidden = true;
      form.append(document.importNode(token, true));
      document.body.append(form);
      form.submit();
    } catch {
      location.assign('/account/logout');
    }
  }
  // Capture phase, so Blazor's own link handling never sees the click.
  document.addEventListener('click', e => {
    const link = e.target.closest('a[href="/account/logout"]');
    if (!link || e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey) return;
    e.preventDefault();
    link.closest('details')?.removeAttribute('open');
    signOut();
  }, true);

  /* -------------------------------------------------------------- wiring */
  document.addEventListener('click', e => {
    const theme = e.target.closest('.theme-btn');
    if (theme) { toggleTheme(theme); return; }
    if (e.target.closest('.motion-btn')) { toggleMotion(); return; }
    if (e.target.closest('.lang')) { setLanguage(isArabic() ? 'en' : 'ar'); return; }
    // Menus built with <details> close when you press elsewhere.
    document.querySelectorAll('details.cb-account-menu[open]').forEach(d => {
      if (!d.contains(e.target)) d.removeAttribute('open');
    });
  });
  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape') return;
    document.querySelectorAll('details.cb-account-menu[open]').forEach(d => {
      d.removeAttribute('open');
      d.querySelector('summary').focus();
    });
  });
  /* ---------------------------------------------------- busy buttons
     A button that starts an action locks while it works and shows the bridge
     animation. Blazor does not tell the page when a handler ends, so the lock
     lifts once the page changes and settles, or after 20 seconds. Buttons that
     toggle, close or copy opt out with data-no-busy. */
  const BUSY_SKIP = '[data-no-busy],[data-bs-toggle],[aria-expanded],.btn-close,.cb-icon-button,.eye,.lang,.theme-btn,[data-check] .submit,summary,[disabled]';
  const BUSY_MARK = '<span class="cb-busy-mark" aria-hidden="true"><svg viewBox="0 0 64 64" width="30" height="30" focusable="false">' +
    '<path class="cbl-arch" d="M8 40 C14 18 50 18 56 40" pathLength="100"/><circle class="cbl-pier cbl-pier-l" cx="8" cy="40" r="6.5"/>' +
    '<circle class="cbl-pier cbl-pier-r" cx="56" cy="40" r="6.5"/><circle class="cbl-dot" cx="0" cy="0" r="7"/></svg></span>';

  function lockButton(button) {
    if (!button.isConnected || button.classList.contains('is-busy')) return;
    button.classList.add('is-busy');
    button.setAttribute('aria-busy', 'true');
    button.insertAdjacentHTML('beforeend', BUSY_MARK);
    button.disabled = true;

    let quiet = 0, observer = null;
    const done = () => {
      clearTimeout(quiet);
      clearTimeout(limit);
      observer && observer.disconnect();
      if (!button.isConnected) return;
      button.disabled = false;
      button.removeAttribute('aria-busy');
      button.classList.remove('is-busy');
      button.querySelectorAll('.cb-busy-mark').forEach(m => m.remove());
    };
    const limit = setTimeout(done, 20000);
    observer = new MutationObserver(records => {
      // Only changes elsewhere on the page count, not the button's own.
      if (!records.some(r => !button.contains(r.target) && r.target !== button)) return;
      clearTimeout(quiet);
      quiet = setTimeout(done, 350);
    });
    observer.observe(document.body, { childList: true, subtree: true, characterData: true, attributes: true });
  }

  document.addEventListener('click', e => {
    const button = e.target.closest('button.cb-button,button.btn,button[type=submit]');
    if (!button || e.defaultPrevented || button.matches(BUSY_SKIP) || button.closest('[data-no-busy]')) return;
    // After the click has reached its handler and the form has been collected.
    setTimeout(() => lockButton(button));
  });
  addEventListener('pageshow', e => {
    if (!e.persisted) return;
    document.querySelectorAll('button.is-busy').forEach(b => {
      b.disabled = false; b.classList.remove('is-busy'); b.removeAttribute('aria-busy');
      b.querySelectorAll('.cb-busy-mark').forEach(m => m.remove());
    });
  });

  // Only the sign-in pages animate between documents (register.css).
  addEventListener('pageswap', e => {
    const to = e.activation && e.activation.entry && e.activation.entry.url;
    if (e.viewTransition && !(to && /^\/account\/(login|register)/.test(new URL(to).pathname))) {
      e.viewTransition.ready.catch(() => {});
      e.viewTransition.skipTransition();
    }
  });
  // iOS only shows :active styles when a touch listener exists.
  document.addEventListener('touchstart', () => {}, { passive: true });

  new MutationObserver(() => { labelThemeButtons(); labelMotionButtons(); }).observe(document.documentElement, { childList: true, subtree: true });

  window.CB = {
    confirm: confirmDialog, shift, reduced: () => reduced.matches, EASE,
    lang: () => (isArabic() ? 'ar' : 'en'),
    // Scrolls so the element with this id is fully in view (after Blazor has drawn it).
    scrollToId: id => requestAnimationFrame(() => {
      const el = document.getElementById(id);
      if (el) el.scrollIntoView({ block: 'nearest', behavior: reduced.matches ? 'auto' : 'smooth' });
    }),
    scrollEnd: el => { if (el) el.scrollTo({ top: el.scrollHeight, behavior: reduced.matches ? 'auto' : 'smooth' }); }
  };
  // WhatsApp-style chat helpers: Enter sends, Shift+Enter adds a line, the box grows with the text.
  const grow = box => { box.style.height = 'auto'; box.style.height = Math.min(box.scrollHeight, 140) + 'px'; };
  window.cbChat = {
    // False while the box is not on the page yet; the page then asks again after its next render.
    attach: (box, dotnet) => {
      if (!(box instanceof Element)) return false;
      if (box.__cbChat) return true;
      box.__cbChat = true;
      box.addEventListener('input', () => grow(box));
      box.addEventListener('keydown', e => {
        if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) {
          e.preventDefault();
          // Make sure Blazor has the last typed characters before it sends.
          box.dispatchEvent(new Event('input', { bubbles: true }));
          setTimeout(() => dotnet.invokeMethodAsync('Submit'), 0);
        }
      });
      // Opening a chat must not scroll the page and hide the chat's name.
      box.focus({ preventScroll: true });
      return true;
    },
    reset: box => { if (box) { box.style.height = 'auto'; box.focus(); } },
    scroll: el => { if (el) el.scrollTop = el.scrollHeight; }
  };
  // Dates day first. A date field follows the device's own language, which is
  // often month first, so Chromium browsers get the date drawn over the field
  // (see input[data-day] in classbridge.css). The value is set by script too,
  // which raises no event, so the fields are read again twice a second.
  if (window.chrome) {
    const showDays = () => document.querySelectorAll('input[type=date],input[type=datetime-local]').forEach(input => {
      const m = input.value.match(/^(\d{4})-(\d\d)-(\d\d)(?:T(\d\d:\d\d))?/);
      const text = m ? `${m[3]}/${m[2]}/${m[1]}${m[4] ? '  ' + m[4] : ''}`
        : (isArabic() ? 'يوم/شهر/سنة' : 'dd/mm/yyyy') + (input.type === 'date' ? '' : '  --:--');
      if (input.dataset.day !== text) input.dataset.day = text;
    });
    showDays();
    setInterval(showDays, 500);
    document.addEventListener('change', showDays, true);
  }
  // Loaded at the end of <body>, so the page above is already there.
  labelThemeButtons();
  labelMotionButtons();
  watch();
  if (!isArabic()) paintKeys();
})();
