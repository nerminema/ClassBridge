/* Open camera quizzes (StudentQuiz.razor, StudentQuizAttempt.razor).
   The camera is asked for before the attempt starts, so the timer does not run
   while the browser is asking. While the attempt runs it is recorded (picture
   only, no sound) and sent to the server a few seconds at a time. A reload or
   a camera that stopped begins a new part of the recording.
   It also lets the teacher's player seek (QuizRecordingPage.razor). */
(function () {
    'use strict';

    var PIECE_MS = 5000;                 // how often a piece is sent
    var MAX_PIECE = 4 * 1024 * 1024;     // the server takes 5 MB at most
    var TYPES = ['video/webm;codecs=vp8', 'video/webm', 'video/mp4'];

    var stream = null;      // the open camera
    var opening = null;     // the request for it that is waiting for an answer
    var run = null;         // the recorder now running: { attempt, page, recorder, part }
    var queue = [];         // pieces waiting to be sent, oldest first
    var sending = false;
    var token = null;       // antiforgery
    var view = null;        // the student's small picture of themselves
    var releaseTimer = 0;
    var generation = 0;     // grows on stop(), so a late answer is dropped

    function recorderType() {
        if (!navigator.mediaDevices || !navigator.mediaDevices.getUserMedia || !window.MediaRecorder) return null;
        return TYPES.filter(function (type) { return MediaRecorder.isTypeSupported(type); })[0] || null;
    }

    function track() { return stream ? stream.getVideoTracks()[0] : null; }

    function live() { return !!track() && track().readyState === 'live'; }

    // Resolves to '' when the camera is open, or to why it is not.
    function open() {
        if (!recorderType()) return Promise.resolve('unsupported');
        if (live()) return Promise.resolve('');
        if (opening) return opening;

        // The browser's permission box is not the student leaving the quiz.
        if (window.cbExam) window.cbExam.hold(true);

        opening = navigator.mediaDevices.getUserMedia({
            audio: false,
            video: { facingMode: 'user', width: { ideal: 480 }, height: { ideal: 360 }, frameRate: { ideal: 10, max: 15 } }
        }).then(function (opened) {
            stream = opened;
            return '';
        }, function (error) {
            var name = error && error.name;
            if (name === 'NotAllowedError' || name === 'SecurityError') return 'denied';
            if (name === 'NotFoundError' || name === 'OverconstrainedError') return 'none';
            return 'busy';
        }).then(function (problem) {
            opening = null;
            setTimeout(function () { if (window.cbExam) window.cbExam.hold(false); }, 500);
            return problem;
        });
        return opening;
    }

    function release() {
        clearTimeout(releaseTimer);
        if (stream) stream.getTracks().forEach(function (item) { item.stop(); });
        stream = null;
    }

    function show() {
        if (!view) {
            view = document.createElement('div');
            view.className = 'cb-camera';
            view.innerHTML = '<video muted playsinline autoplay></video><span>Recording</span>';
            document.body.appendChild(view);
        }
        var video = view.querySelector('video');
        video.muted = true;
        if (video.srcObject !== stream) video.srcObject = stream;
        var playing = video.play();
        if (playing) playing.catch(function () { });
    }

    function hide() {
        if (view) view.remove();
        view = null;
    }

    function record(page, attempt) {
        var type = recorderType();
        var recorder = new MediaRecorder(stream, { mimeType: type, videoBitsPerSecond: 150000 });
        var part = {
            attempt: attempt,
            key: Date.now(),
            type: type.indexOf('video/mp4') === 0 ? 'mp4' : 'webm',
            offset: 0,          // bytes the server has
            started: Date.now(),
            dead: false
        };
        recorder.ondataavailable = function (event) {
            if (!event.data || !event.data.size) return;
            var elapsed = Date.now() - part.started;
            for (var at = 0; at < event.data.size; at += MAX_PIECE) {
                queue.push({ part: part, data: event.data.slice(at, at + MAX_PIECE), elapsed: elapsed });
            }
            send();
        };
        recorder.onerror = lost;
        recorder.start(PIECE_MS);
        return { attempt: attempt, page: page, recorder: recorder, part: part };
    }

    // Ends the running part; its last piece is still sent.
    function end() {
        if (!run) return;
        var recorder = run.recorder;
        run = null;
        if (recorder.state !== 'inactive') recorder.stop();
    }

    function stop() {
        generation++;
        end();
        release();
        hide();
    }

    // The camera stopped by itself (unplugged, switched off, taken by
    // another app): the page hides the questions until it is back.
    function lost() {
        if (!run) return;
        var page = run.page;
        stop();
        page.invokeMethodAsync('CameraLost').catch(function () { });
    }

    function watchCamera() {
        var camera = track();
        camera.onended = lost;
        camera.onmute = function () {
            // A short pause is normal; a lasting one records nothing.
            setTimeout(function () {
                if (track() === camera && camera.muted && !document.hidden) lost();
            }, 4000);
        };
    }

    // Phones stop the camera while the page is in the background.
    document.addEventListener('visibilitychange', function () {
        if (document.hidden || !run) return;
        setTimeout(function () {
            if (run && !document.hidden && (!live() || track().muted)) lost();
        }, 4000);
    });

    function wait(ms) {
        return new Promise(function (done) { setTimeout(done, ms); });
    }

    // The HTTP status of sending one piece, or 0 when the server was not reached.
    async function post(item) {
        try {
            for (var attempt = 0; attempt < 2; attempt++) {
                if (!token) {
                    var asked = await fetch('api/antiforgery-token', { credentials: 'same-origin' });
                    if (asked.redirected) return 401;
                    if (!asked.ok) return asked.status;
                    token = (await asked.json()).token;
                }
                var part = item.part;
                var response = await fetch('api/student/attempts/' + part.attempt + '/recording?key=' + part.key +
                    '&offset=' + part.offset + '&elapsedMs=' + item.elapsed + '&type=' + part.type, {
                    method: 'POST',
                    credentials: 'same-origin',
                    headers: { 'X-CSRF-TOKEN': token, 'Content-Type': 'application/octet-stream' },
                    body: item.data
                });
                if (response.redirected) return 401;
                if (response.status !== 400) return response.status;
                token = null;   // it was out of date
            }
            return 400;
        } catch (error) {
            return 0;
        }
    }

    // One piece at a time, in order, so each lands where the last one ended.
    async function send() {
        if (sending) return;
        sending = true;
        while (queue.length) {
            var item = queue[0];
            if (item.part.dead) { queue.shift(); continue; }

            var status = await post(item);

            if (status === 204) {
                item.part.offset += item.data.size;
                queue.shift();
            } else if (status === 409) {
                // The server lost the earlier pieces: record a new part.
                item.part.dead = true;
                queue.shift();
                if (run && run.part === item.part) {
                    if (!live()) lost();
                    else {
                        var page = run.page, number = run.attempt;
                        end();
                        run = record(page, number);
                    }
                }
            } else if (status === 0 || status === 429 || status >= 500) {
                await wait(3000);
            } else {
                // The attempt takes no more (it ended long ago, or the
                // student is signed out).
                var over = item.part.attempt;
                queue = queue.filter(function (other) { return other.part.attempt !== over; });
            }
        }
        sending = false;
    }

    window.cbCamera = {
        // Before the attempt starts: opens the camera and keeps it for the
        // attempt page. Gives it back after a minute if no attempt follows.
        prepare: async function () {
            var problem = await open();
            clearTimeout(releaseTimer);
            if (!problem) releaseTimer = setTimeout(function () { if (!run) release(); }, 60000);
            return problem;
        },
        // The attempt did not start after all.
        cancel: function () {
            if (!run) release();
        },
        // Records the running attempt: '' when recording, or why not.
        start: async function (page, attempt) {
            clearTimeout(releaseTimer);
            if (run && run.attempt === attempt && run.recorder.state === 'recording' && live()) {
                run.page = page;
                show();
                return '';
            }
            end();
            var asked = generation;
            var problem = await open();
            if (asked !== generation) {   // the page was left meanwhile
                release();
                return 'busy';
            }
            if (problem) {
                hide();
                return problem;
            }
            try {
                end();
                run = record(page, attempt);
            } catch (error) {
                stop();
                return 'unsupported';
            }
            watchCamera();
            show();
            return '';
        },
        // Submitted or left: stops the camera. What was recorded is still sent.
        stop: stop
    };

    // A browser's recording does not say how long it is, so the player cannot
    // seek in it. Jumping far past the end makes the browser work it out.
    document.addEventListener('loadedmetadata', function (event) {
        var video = event.target;
        if (!video || !video.hasAttribute || !video.hasAttribute('data-recording') || isFinite(video.duration)) return;
        video.addEventListener('timeupdate', function () { video.currentTime = 0; }, { once: true });
        video.currentTime = 1e101;
    }, true);
})();
