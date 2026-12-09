// Uploads a lesson material straight from the browser's file input.
// The browser streams the file from disk, so there is no size limit and
// nothing is held in memory (Blazor would otherwise copy the whole file
// through .NET first). Progress is reported back to the component.

let current = null;

export async function upload(input, url, title, progress) {
    const file = input && input.files && input.files[0];

    if (!file) {
        return { status: 0, body: "Choose a file to upload." };
    }

    const tokenResponse = await fetch("api/antiforgery-token", { credentials: "same-origin" });

    if (!tokenResponse.ok) {
        return { status: tokenResponse.status, body: "" };
    }

    const token = (await tokenResponse.json()).token;

    // The server reads the title before the file, so keep this order.
    const form = new FormData();

    if (title && title.trim()) {
        form.append("title", title.trim());
    }

    form.append("file", file, file.name);

    return await new Promise(resolve => {
        const xhr = new XMLHttpRequest();
        current = xhr;
        let lastReport = 0;

        xhr.open("POST", url);
        xhr.setRequestHeader("X-CSRF-TOKEN", token);
        xhr.withCredentials = true;

        xhr.upload.onprogress = e => {
            const now = Date.now();

            // At most a few updates a second; Blazor re-renders on each.
            if (e.lengthComputable && (now - lastReport > 250 || e.loaded === e.total)) {
                lastReport = now;
                progress.invokeMethodAsync("OnUploadProgress", e.loaded, e.total).catch(() => { });
            }
        };

        xhr.onload = () => { current = null; resolve({ status: xhr.status, body: xhr.responseText }); };
        xhr.onerror = () => { current = null; resolve({ status: 0, body: "The connection was lost during the upload." }); };
        xhr.onabort = () => { current = null; resolve({ status: -1, body: "Upload cancelled." }); };

        xhr.send(form);
    });
}

export function cancel() {
    if (current) {
        current.abort();
    }
}
