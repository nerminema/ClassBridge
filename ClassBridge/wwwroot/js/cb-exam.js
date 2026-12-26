/* Quiz attempt pages (StudentQuizAttempt.razor).
   Copying: text copied from the questions takes the exam notice with it, so an
   AI tool it is pasted into reads the rule too. It only discourages cheating:
   the pasted notice can be deleted.
   Leaving: while an attempt runs, time spent away from the page (another tab,
   app, window or page) is reported to the server, which warns the student and
   then flags the attempt. It cannot see a second phone, or a tool that reads
   the page without leaving it. */
(function () {
    'use strict';

    document.addEventListener('copy', function (event) {
        var questions = document.querySelector('[data-exam]');
        var selection = window.getSelection();
        if (!questions || !selection || !event.clipboardData) return;

        // What the student selected inside an answer box copies as it is. (A
        // radio or tick box has no selection, so both ends read the same.)
        var field = document.activeElement;
        if (field && (field.tagName === 'TEXTAREA' || field.tagName === 'INPUT') &&
            field.selectionStart !== field.selectionEnd) return;

        var text = selection.toString();
        if (!text.trim() || !selection.containsNode(questions, true)) return;

        var note = questions.querySelector('[data-exam-note]');
        if (!note) return;

        var rule = note.innerText.replace(/\s+/g, ' ').trim();
        // Nothing to add when the selection already holds the notice.
        if (text.replace(/\s+/g, ' ').indexOf(rule) !== -1) return;

        event.clipboardData.setData('text/plain', text + '\n\n' + rule);
        event.preventDefault();
    });

    /* ---- leaving the quiz ---- */

    // Shorter than this is a slip (a stray click, a popup). Same value as
    // QuizLeaves.MinAwayMs on the server.
    var LIMIT = 2000;
    // A reload takes the page away for a moment; that is not leaving.
    var RELOAD = 15000;

    var watch = null;   // { page, attempt, since, timer }
    var held = false;   // the browser is asking for the camera (cb-camera.js)
    var reloading = (performance.getEntriesByType('navigation')[0] || {}).type === 'reload';

    // A departure still to be reported outlives a reload or a closed tab.
    function read(attempt) {
        try { return JSON.parse(localStorage.getItem('cb-quiz-away-' + attempt)); } catch (e) { return null; }
    }

    function write(attempt, value) {
        try {
            if (value) localStorage.setItem('cb-quiz-away-' + attempt, JSON.stringify(value));
            else localStorage.removeItem('cb-quiz-away-' + attempt);
        } catch (e) { /* storage is switched off */ }
    }

    // The moment the student left names the departure, so reporting it twice
    // counts it once.
    function tell(target, since, ms, returned, tries) {
        target.page.invokeMethodAsync('ReportAway', since, Math.round(ms), returned).then(function () {
            var saved = read(target.attempt);
            if (returned && saved && saved.since === since) write(target.attempt, null);
        }, function () {
            // The connection may still be coming back.
            if (watch === target && (tries || 0) < 20) {
                setTimeout(function () { tell(target, since, ms, returned, (tries || 0) + 1); }, 3000);
            }
        });
    }

    function leave() {
        if (!watch || watch.since) return;
        var target = watch, since = Date.now();
        target.since = since;
        write(target.attempt, { since: since });
        // Reported while still away, in case the student never comes back.
        target.timer = setTimeout(function () {
            if (target.since === since) tell(target, since, Date.now() - since, false);
        }, LIMIT);
    }

    function back() {
        if (!watch || !watch.since || watch.gone || document.hidden) return;
        var since = watch.since, ms = Date.now() - since;
        watch.since = 0;
        clearTimeout(watch.timer);
        if (ms < LIMIT) { write(watch.attempt, null); return; }
        write(watch.attempt, { since: since, ms: ms });
        tell(watch, since, ms, true);
    }

    document.addEventListener('visibilitychange', function () {
        if (!watch) return;
        if (document.hidden) leave();
        // Visible again. Phones do not always say the page has focus.
        else setTimeout(function () {
            if (document.hasFocus() || matchMedia('(pointer: coarse)').matches) back();
        }, 300);
    });
    window.addEventListener('blur', function () {
        // Focus moving into a frame on the page is not leaving it.
        setTimeout(function () {
            if (watch && (document.hidden || (!held && !document.hasFocus()))) leave();
        }, 0);
    });
    window.addEventListener('focus', back);
    document.addEventListener('pointerdown', back, true);
    document.addEventListener('keydown', back, true);
    window.addEventListener('pagehide', function () {
        if (watch && !watch.since) write(watch.attempt, { since: Date.now() });
    });

    function stop(forget) {
        if (!watch) return;
        clearTimeout(watch.timer);
        if (forget) write(watch.attempt, null);
        else if (!watch.since) write(watch.attempt, { since: Date.now() });
        watch = null;
    }

    window.cbExam = {
        // The attempt is running: watch for the student leaving it.
        start: function (page, attempt) {
            if (watch && watch.attempt === attempt) { watch.page = page; return; }
            stop(false);
            watch = { page: page, attempt: attempt, since: 0, timer: 0 };

            // Left before the page was (re)loaded, or for another page.
            var saved = read(attempt), reloaded = reloading;
            reloading = false;
            if (saved) {
                var ms = saved.ms || Date.now() - saved.since;
                if (saved.counted) tell(watch, saved.since, ms, true);
                else if (ms < LIMIT || (reloaded && !saved.ms && ms < RELOAD)) write(attempt, null);
                else tell(watch, saved.since, ms, true);
            }
            if (document.hidden) leave();
        },
        // The student chose to open another page: the page counts it now and
        // the time away is added when they return.
        go: function () {
            if (!watch) return 0;
            clearTimeout(watch.timer);
            watch.since = watch.since || Date.now();
            watch.gone = true;   // nothing on the way out ends this one
            write(watch.attempt, { since: watch.since, counted: true });
            return watch.since;
        },
        stop: stop,
        // While a permission box is open, losing focus alone does not count.
        hold: function (on) { held = on; }
    };
})();
