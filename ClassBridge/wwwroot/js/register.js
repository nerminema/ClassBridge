/* Sign in, registration and password forms. The server checks everything again;
   this only answers sooner. Messages are the server's own English ones, which
   cb-ui.js shows in Arabic when that is the language. */
(function () {
  const $ = (s, root = document) => root.querySelector(s), $$ = (s, root = document) => [...root.querySelectorAll(s)];
  const still = CB.reduced();
  const form = $('form[data-check]');
  const shown = el => !!el.offsetParent;
  const icon = name => `<svg class="ico" aria-hidden="true"><use href="/img/icons.svg#${name}"/></svg>`;

  const shake = el => {
    if (still) return;
    el.animate({ transform: ['none', 'translateX(-6px)', 'translateX(6px)', 'translateX(-4px)', 'translateX(4px)', 'none'] },
      { duration: 400, easing: 'ease-out' });
  };
  if (!still) {
    $$('.view > *').forEach((el, i) => el.animate(
      [{ opacity: 0, transform: 'translateY(8px)' }, { opacity: 1, transform: 'none' }],
      { duration: 420, delay: Math.min(i, 6) * 30, easing: CB.EASE, fill: 'backwards' }));
  }
  if (!form) return;

  /* ---------- show / hide password, strength ---------- */
  $$('input[type=password]', form).forEach(input => {
    const box = document.createElement('div');
    box.className = 'input-group';
    input.replaceWith(box);
    const eye = document.createElement('button');
    eye.type = 'button';
    eye.className = 'eye';
    const paint = () => {
      const hidden = input.type === 'password';
      eye.innerHTML = icon(hidden ? 'eye' : 'eye-off');
      eye.setAttribute('aria-label', hidden ? 'Show password' : 'Hide password');
    };
    eye.addEventListener('click', () => { input.type = input.type === 'password' ? 'text' : 'password'; paint(); });
    box.append(input, eye);
    paint();

    if (!input.dataset.strong) return;
    const meter = document.createElement('div');
    meter.className = 'meter';
    meter.setAttribute('aria-hidden', 'true');
    meter.innerHTML = '<i></i><i></i><i></i>';
    box.after(meter);
    input.addEventListener('input', () => {
      const v = input.value;
      meter.dataset.s = !v ? 0 : !strong(v) ? 1 : v.length < 12 ? 2 : 3;
    });
  });
  function strong(v) { return v.length >= 8 && /[a-z]/.test(v) && /[A-Z]/.test(v) && /\d/.test(v) && /[^a-zA-Z0-9]/.test(v); }

  /* ---------- checks ---------- */
  // Numbers typed on an Arabic keyboard become the digits the server expects.
  $$('input[type=tel]', form).forEach(i => i.addEventListener('input', () => {
    const latin = i.value.replace(/[٠-٩]/g, d => d.charCodeAt(0) - 0x660).replace(/[۰-۹]/g, d => d.charCodeAt(0) - 0x6f0);
    if (latin !== i.value) i.value = latin;
  }));

  const role = () => ($('input[name="Input.Role"]:checked', form) || {}).value || '';
  const slot = input => $(`[data-valmsg-for="${input.name}"]`, form);

  function problem(input) {
    const v = input.value, d = input.dataset;
    if (!v.trim()) return d.valRequired || d['required' + role()] || '';
    if (d.pattern && !new RegExp(d.pattern).test(v.trim())) return d.patternMsg;
    if (d.strong && !strong(v)) return d.strong;
    if (d.valEmail && !/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(v.trim())) return d.valEmail;
    if (d.valEqualto && v !== $('[data-strong]', form).value) return d.valEqualto;
    return '';
  }
  function show(input, message) {
    const s = slot(input);
    if (!s) return;
    s.textContent = message;
    s.classList.toggle('field-validation-error', !!message);
    s.classList.toggle('field-validation-valid', !message);
    input.classList.toggle('input-validation-error', !!message);
    input.setAttribute('aria-invalid', String(!!message));
  }
  const fields = $$('input.input:not([readonly])', form);
  fields.forEach(input => {
    input.addEventListener('blur', () => { if (input.value) show(input, problem(input)); });
    input.addEventListener('input', () => { if (input.classList.contains('input-validation-error')) show(input, problem(input)); });
  });

  form.noValidate = true;
  form.addEventListener('submit', e => {
    if (e.submitter && e.submitter.formNoValidate) return;
    let first = null;
    const pick = $('.roles-pick', form);
    if (pick && !role()) {
      const s = $('.err', pick);
      s.textContent = 'Choose an account type.';
      s.className = 'err field-validation-error';
      first = pick;
    }
    fields.filter(shown).forEach(input => {
      const message = problem(input);
      show(input, message);
      if (message && !first) first = input.closest('.field');
    });
    if (first) {
      e.preventDefault();
      first.scrollIntoView({ behavior: still ? 'auto' : 'smooth', block: 'center' });
      $('input', first).focus({ preventScroll: true });
      shake(first);
      return;
    }
    // After the browser has collected the form, so the button's own value is sent.
    const button = e.submitter || $('.submit', form);
    setTimeout(() => {
      button.disabled = true;
      button.insertAdjacentHTML('afterbegin', '<span class="spin" aria-hidden="true"></span>');
    });
  });
  // Coming back with the browser's Back button.
  addEventListener('pageshow', e => {
    if (!e.persisted) return;
    $$('.spin', form).forEach(s => s.remove());
    $$('button[disabled]', form).forEach(b => { b.disabled = false; });
  });

  const failed = $('.form-err.validation-summary-errors', form) ||
    ($('.field-validation-error', form) || form).closest('.field,.roles-pick');
  if (failed) setTimeout(() => shake(failed), still ? 0 : 250);

  /* ---------- sign in: the email tells the account type ---------- */
  if (form.hasAttribute('data-signin')) {
    const sideBridge = $('.auth-side');
    const email = $('input[autocomplete=username]', form); // an email or a phone number
    let last = '', timer = 0;
    const light = value => {
      if (!sideBridge) return;
      if (!value) { delete sideBridge.dataset.role; last = ''; return; }
      if (sideBridge.dataset.role === value) return;
      sideBridge.dataset.role = value;
      if (still) return;
      const node = $({ Teacher: '.n-t', Student: '.n-s', Parent: '.n-p' }[value], sideBridge);
      if (node) node.animate({ transform: ['scale(1.5)', 'scale(1)'] }, { duration: 500, easing: 'cubic-bezier(.34,1.56,.64,1)' });
    };
    const lookup = () => {
      const v = email.value.trim();
      if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(v)) { light(''); return; }
      if (v === last) return;
      last = v;
      fetch('/account/role-hint?email=' + encodeURIComponent(v), { credentials: 'same-origin' })
        .then(r => r.ok ? r.json() : { role: null })
        .then(d => { if (email.value.trim() === v) light(d.role || ''); })
        .catch(() => {});
    };
    email.addEventListener('input', () => { clearTimeout(timer); timer = setTimeout(lookup, 350); });
    email.addEventListener('blur', lookup);
    if (email.value) lookup();
    return;
  }

  /* ---------- account type ---------- */
  if (!form.hasAttribute('data-register')) return;
  const linked = $('[data-linked]', form), teacher = $('[data-teacher]', form), passwords = $('[data-passwords]', form);
  const side = $('.auth-side');

  function setRole(value, animate) {
    const apply = () => {
      linked.hidden = value !== 'Student' && value !== 'Parent';
      teacher.hidden = value !== 'Teacher';
      passwords.hidden = value === 'Parent';
      $$('[data-for]', form).forEach(el => { el.hidden = (el.dataset.for === 'Parent') !== (value === 'Parent'); });
    };
    if (side) side.dataset.role = value;
    if (!animate) { apply(); return; }

    const wasLinked = !linked.hidden, wasTeacher = !teacher.hidden, hadPasswords = !passwords.hidden;
    CB.shift([passwords, $('.submit', form), $('.switch', form)], apply);
    if (still) return;
    const appear = el => el.animate([{ opacity: 0, transform: 'translateY(-8px)' }, { opacity: 1, transform: 'none' }],
      { duration: 320, easing: CB.EASE });
    if (!linked.hidden) appear(wasLinked ? $('.cond-title', linked) : linked);
    if (!teacher.hidden && !wasTeacher) appear(teacher);
    if (!passwords.hidden && !hadPasswords) appear(passwords);
    if (side) {
      $({ Teacher: '.n-t', Student: '.n-s', Parent: '.n-p' }[value], side).animate(
        { transform: ['scale(1.5)', 'scale(1)'] }, { duration: 500, easing: 'cubic-bezier(.34,1.56,.64,1)' });
    }
  }
  $$('input[name="Input.Role"]', form).forEach(r => r.addEventListener('change', () => {
    const s = $('.roles-pick .err', form);
    s.textContent = '';
    s.className = 'err field-validation-valid';
    show($('#Input_LinkedPhoneNumber'), '');
    setRole(r.value, true);
  }));
  // The browser may have restored a different choice than the server rendered.
  if (role()) setRole(role(), false);
})();
