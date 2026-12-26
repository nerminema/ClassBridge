// Tells a lesson page that its video is playing in front of the student, so
// the server can count the time (the QR attendance under a lesson video).
(function () {
    var ref = null, id = null, timer = null, active = false;
    // Media events do not bubble: they are caught on the way down.
    var MEDIA = ['playing', 'pause', 'ended', 'waiting', 'seeking', 'emptied'];

    function inFront() {
        if (document.hidden) return false;
        // Phones do not always report focus.
        return document.hasFocus() || window.matchMedia('(pointer: coarse)').matches;
    }

    // Running, not only started: a video waiting for data does not count.
    function playing() {
        return Array.prototype.some.call(document.querySelectorAll('[data-shield] video'), function (video) {
            return !video.paused && !video.ended && video.readyState > 2;
        });
    }

    function report(watched) {
        if (ref) ref.invokeMethodAsync('ReportAsync', watched).catch(function () { });
    }

    function update() {
        var now = inFront() && playing();
        if (now === active) return;
        // Stopping: the time until now counts. Starting: count from here,
        // without the time in between.
        report(active);
        active = now;
    }

    // Moving the focus into an embedded file blurs the window for a moment.
    function later() { setTimeout(update, 0); }

    function tick() {
        update();
        if (active) report(true);
    }

    function stop(which) {
        if (which && which !== id) return;
        clearInterval(timer);
        document.removeEventListener('visibilitychange', update);
        window.removeEventListener('focus', update);
        window.removeEventListener('blur', later);
        MEDIA.forEach(function (name) { document.removeEventListener(name, update, true); });
        ref = id = timer = null;
        active = false;
    }

    window.cbWatch = {
        start: function (dotNet, which) {
            stop();
            ref = dotNet;
            id = which;
            document.addEventListener('visibilitychange', update);
            window.addEventListener('focus', update);
            window.addEventListener('blur', later);
            MEDIA.forEach(function (name) { document.addEventListener(name, update, true); });
            timer = setInterval(tick, 10000);
            update();
        },
        stop: stop
    };
})();
