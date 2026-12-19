/* Protection for the lesson videos students watch (ShieldedVideo.razor).
   One set of listeners on the document, so it keeps working while Blazor
   re-renders the page. This makes copying harder; it cannot stop a camera
   or a determined screen recorder - the student's code over the picture is
   what identifies a leak. */
(function () {
    'use strict';

    var SELECTOR = '[data-shield]';

    // Any player box marked data-auto-ar takes its shape from the file's own
    // resolution the moment the browser reports it, the way YouTube's player
    // does - instead of guessing 16:9 and then cropping or letterboxing a
    // video shot in a different shape. 'loadedmetadata' does not bubble, so
    // this listens on the capture phase to still catch it from the document.
    document.addEventListener('loadedmetadata', function (event) {
        var video = event.target;
        if (!video || video.tagName !== 'VIDEO' || !video.videoWidth || !video.videoHeight) return;
        var box = video.closest('[data-auto-ar]');
        if (box) box.style.setProperty('--ar', video.videoWidth + ' / ' + video.videoHeight);
    }, true);

    function shields() {
        return Array.prototype.slice.call(document.querySelectorAll(SELECTOR));
    }

    function cover(on) {
        shields().forEach(function (box) {
            box.classList.toggle('is-covered', on);
            if (on) {
                var video = box.querySelector('video');
                if (video && !video.paused) video.pause();
            }
        });
    }

    // Snipping tools and other windows take focus: hide and pause.
    window.addEventListener('blur', function () { cover(true); });
    window.addEventListener('focus', function () { cover(false); });
    document.addEventListener('visibilitychange', function () { cover(document.hidden); });

    // Right-click menu ("Save video as"), dragging out, and printing.
    document.addEventListener('contextmenu', function (event) {
        if (event.target.closest && event.target.closest(SELECTOR)) event.preventDefault();
    });
    document.addEventListener('dragstart', function (event) {
        if (event.target.closest && event.target.closest(SELECTOR)) event.preventDefault();
    });

    // PrintScreen, Win+Shift+S, Cmd+Shift+3/4/5 and printing: hide the picture
    // for a moment and empty the clipboard.
    var timer = 0;
    function flash() {
        cover(true);
        clearTimeout(timer);
        timer = setTimeout(function () { if (document.hasFocus()) cover(false); }, 2500);
    }

    document.addEventListener('keydown', function (event) {
        var key = event.key;
        var snip = key === 'PrintScreen' ||
            ((event.metaKey || event.ctrlKey) && event.shiftKey && (key === 'S' || key === 's' || key === '3' || key === '4' || key === '5')) ||
            ((event.ctrlKey || event.metaKey) && (key === 'p' || key === 'P'));
        if (snip && shields().length) flash();
    }, true);

    document.addEventListener('keyup', function (event) {
        if (event.key === 'PrintScreen' && shields().length) {
            flash();
            try { navigator.clipboard.writeText(''); } catch (e) { /* not allowed */ }
        }
    }, true);

    window.addEventListener('beforeprint', function () { cover(true); });
    window.addEventListener('afterprint', function () { cover(false); });

    // Full screen on the whole player, so the watermark stays on screen.
    document.addEventListener('click', function (event) {
        var button = event.target.closest && event.target.closest('[data-shield-fs]');
        if (!button) return;
        var box = button.closest(SELECTOR);
        if (!box) return;
        if (document.fullscreenElement) {
            document.exitFullscreen();
        } else if (box.requestFullscreen) {
            box.requestFullscreen().catch(function () { });
        }
    });
})();
