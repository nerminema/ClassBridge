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

    // Full screen on the whole player box (shared by the student's shielded
    // player and the teacher's plain one), so overlays stay on screen too.
    document.addEventListener('click', function (event) {
        var button = event.target.closest && event.target.closest('[data-player-fs]');
        if (!button) return;
        var box = button.closest('[data-fs-target]');
        if (!box) return;
        if (document.fullscreenElement) {
            document.exitFullscreen();
        } else if (box.requestFullscreen) {
            box.requestFullscreen().catch(function () { });
        }
    });

    // Quality menu (next to the full-screen button): swap the <video src>
    // to a lower-resolution encode VideoTranscodeService made in the
    // background, keeping the current playback position and paused state.
    document.addEventListener('click', function (event) {
        var toggle = event.target.closest && event.target.closest('[data-quality-toggle]');
        if (toggle) {
            var menu = toggle.parentElement.querySelector('[data-quality-list]');
            if (menu) menu.hidden = !menu.hidden;
            return;
        }

        var option = event.target.closest && event.target.closest('[data-quality]');
        if (option) {
            var box = option.closest('[data-auto-ar]');
            var video = box && box.querySelector('video');
            var list = option.closest('[data-quality-list]');

            if (video) {
                var base = video.getAttribute('data-src-base') || video.src;
                var quality = option.getAttribute('data-quality');
                var url = quality
                    ? base + (base.indexOf('?') >= 0 ? '&' : '?') + 'quality=' + encodeURIComponent(quality)
                    : base;

                var time = video.currentTime;
                var wasPlaying = !video.paused;

                video.addEventListener('loadedmetadata', function resume() {
                    video.removeEventListener('loadedmetadata', resume);
                    video.currentTime = time;
                    if (wasPlaying) video.play().catch(function () { });
                });

                video.src = url;
                video.load();

                if (list) {
                    Array.prototype.forEach.call(
                        list.querySelectorAll('[data-quality]'),
                        function (item) { item.classList.remove('is-active'); });
                    option.classList.add('is-active');
                }
            }

            if (list) list.hidden = true;
            return;
        }

        if (!(event.target.closest && event.target.closest('[data-quality-menu]'))) {
            Array.prototype.forEach.call(
                document.querySelectorAll('[data-quality-list]:not([hidden])'),
                function (list) { list.hidden = true; });
        }
    });

    // Browsers put their OWN fullscreen on the bare <video> - via a control
    // "controlslist" doesn't hide in Firefox/Safari, a double-click on the
    // picture, or the 'f' key - which skips the watermark overlay entirely
    // since it's a sibling of <video>, not inside it. Redirect all three to
    // the shielded box instead.
    function fullscreenVideo() {
        return document.fullscreenElement || document.webkitFullscreenElement || null;
    }
    document.addEventListener('fullscreenchange', redirectVideoFullscreen);
    document.addEventListener('webkitfullscreenchange', redirectVideoFullscreen);
    function redirectVideoFullscreen() {
        var el = fullscreenVideo();
        if (!el || el.tagName !== 'VIDEO') return;
        var box = el.closest(SELECTOR);
        if (!box) return;
        var exit = document.exitFullscreen ? document.exitFullscreen()
            : (document.webkitExitFullscreen ? Promise.resolve(document.webkitExitFullscreen()) : Promise.resolve());
        exit.then(function () { if (box.requestFullscreen) return box.requestFullscreen(); }).catch(function () { });
    }
    document.addEventListener('dblclick', function (event) {
        if (event.target && event.target.tagName === 'VIDEO' && event.target.closest(SELECTOR)) {
            event.preventDefault();
        }
    });
    document.addEventListener('keydown', function (event) {
        if ((event.key === 'f' || event.key === 'F') && event.target && event.target.tagName === 'VIDEO' && event.target.closest(SELECTOR)) {
            var box = event.target.closest(SELECTOR);
            event.preventDefault();
            if (document.fullscreenElement) document.exitFullscreen();
            else if (box.requestFullscreen) box.requestFullscreen().catch(function () { });
        }
    }, true);

    // Theater mode: when a lesson video is on screen, let the "spot" side
    // rail (other pages in this menu) drop below the player instead of
    // squeezing it into a narrow column, the way a video site gives the
    // player the width first. Driven by a MutationObserver since Blazor
    // navigates without full page reloads.
    function syncTheater() {
        var frame = document.querySelector('.cb-frame.is-spot');
        if (!frame) return;
        var hasVideo = !!frame.querySelector('[data-auto-ar] video');
        frame.classList.toggle('is-theater', hasVideo);
    }
    var theaterQueued = false;
    function queueSyncTheater() {
        if (theaterQueued) return;
        theaterQueued = true;
        requestAnimationFrame(function () { theaterQueued = false; syncTheater(); });
    }
    new MutationObserver(queueSyncTheater).observe(document.body, { childList: true, subtree: true });
    document.addEventListener('DOMContentLoaded', syncTheater);
    syncTheater();
})();
