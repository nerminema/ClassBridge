/* Drawing, moving and resizing the answer fields of an interactive ebook
   (pages/EbookEditor.razor). The browser tracks the pointer itself and tells
   .NET once, when the pointer is released, so a drag never waits for the
   server. Positions are fractions (0 to 1) of the page picture. */
let root = null;
let dotnet = null;
let tool = 'select';
let action = null;

const clamp = (value, min, max) => Math.min(Math.max(value, min), max);

function pageOf(element) {
    return element && element.closest ? element.closest('.eb-page') : null;
}

function fractionsOf(page, clientX, clientY) {
    const box = page.getBoundingClientRect();
    return {
        x: clamp((clientX - box.left) / box.width, 0, 1),
        y: clamp((clientY - box.top) / box.height, 0, 1)
    };
}

function place(element, x, y, w, h) {
    element.style.left = (x * 100) + '%';
    element.style.top = (y * 100) + '%';
    element.style.width = (w * 100) + '%';
    element.style.height = (h * 100) + '%';
}

function onDown(event) {
    if (event.button !== undefined && event.button !== 0) return;

    const handle = event.target.closest('.eb-h');
    const field = event.target.closest('.eb-f');
    const page = pageOf(event.target);

    if (!page) return;

    const start = fractionsOf(page, event.clientX, event.clientY);

    if (field) {
        const id = Number(field.dataset.id);
        const box = field.getBoundingClientRect();
        const pageBox = page.getBoundingClientRect();

        action = {
            mode: handle ? 'resize' : 'move',
            page,
            field,
            id,
            start,
            moved: false,
            x: (box.left - pageBox.left) / pageBox.width,
            y: (box.top - pageBox.top) / pageBox.height,
            w: box.width / pageBox.width,
            h: box.height / pageBox.height
        };
    } else if (tool !== 'select') {
        const preview = document.createElement('div');
        preview.className = 'eb-draw';
        page.appendChild(preview);

        action = { mode: 'draw', page, start, preview, moved: false, x: start.x, y: start.y, w: 0, h: 0 };
    } else {
        return;
    }

    event.preventDefault();
    document.addEventListener('pointermove', onMove);
    document.addEventListener('pointerup', onUp);
    document.addEventListener('pointercancel', onCancel);
}

function onMove(event) {
    if (!action) return;

    const now = fractionsOf(action.page, event.clientX, event.clientY);
    const dx = now.x - action.start.x;
    const dy = now.y - action.start.y;

    if (!action.moved && Math.abs(dx) < 0.004 && Math.abs(dy) < 0.004) return;
    action.moved = true;

    if (action.mode === 'move') {
        const x = clamp(action.x + dx, 0, 1 - action.w);
        const y = clamp(action.y + dy, 0, 1 - action.h);
        place(action.field, x, y, action.w, action.h);
        action.nx = x; action.ny = y; action.nw = action.w; action.nh = action.h;
    } else if (action.mode === 'resize') {
        const w = clamp(action.w + dx, 0.02, 1 - action.x);
        const h = clamp(action.h + dy, 0.012, 1 - action.y);
        place(action.field, action.x, action.y, w, h);
        action.nx = action.x; action.ny = action.y; action.nw = w; action.nh = h;
    } else {
        const x = Math.min(action.start.x, now.x);
        const y = Math.min(action.start.y, now.y);
        action.nx = x; action.ny = y;
        action.nw = Math.abs(dx); action.nh = Math.abs(dy);
        place(action.preview, x, y, action.nw, action.nh);
    }
}

function finish() {
    document.removeEventListener('pointermove', onMove);
    document.removeEventListener('pointerup', onUp);
    document.removeEventListener('pointercancel', onCancel);
}

function onUp() {
    const done = action;
    action = null;
    finish();

    if (!done) return;

    if (done.mode === 'draw') {
        done.preview.remove();
        const page = Number(done.page.dataset.page);

        // A click (no drag) makes a field of the usual size.
        dotnet.invokeMethodAsync(
            'OnDrawn',
            page,
            done.moved ? done.nx : done.start.x,
            done.moved ? done.ny : done.start.y,
            done.moved ? done.nw : 0,
            done.moved ? done.nh : 0);
        return;
    }

    if (!done.moved) {
        dotnet.invokeMethodAsync('OnSelect', done.id);
        return;
    }

    dotnet.invokeMethodAsync('OnFieldChanged', done.id, done.nx, done.ny, done.nw, done.nh);
}

function onCancel() {
    if (action && action.preview) action.preview.remove();
    action = null;
    finish();
}

export function init(element, reference) {
    dispose();
    root = element;
    dotnet = reference;
    root.addEventListener('pointerdown', onDown);
}

export function setTool(name) {
    tool = name;

    if (root) {
        root.classList.toggle('is-drawing', name !== 'select');
    }
}

export function dispose() {
    if (root) root.removeEventListener('pointerdown', onDown);
    root = null;
    dotnet = null;
    action = null;
}
