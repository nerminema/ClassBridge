/* The Back button at the top of every signed-in page (MainLayout.razor):
   one page back in the browser history, or the user's home page when this
   is the first page they opened. One listener on the document, so it keeps
   working while Blazor re-renders. */
(function () {
    'use strict';

    document.addEventListener('click', function (event) {
        var button = event.target.closest && event.target.closest('[data-cb-back]');
        if (!button) return;

        event.preventDefault();

        var cameFromHere = false;
        try {
            cameFromHere = !!document.referrer &&
                new URL(document.referrer).origin === location.origin;
        } catch (e) { /* no usable referrer */ }

        if (history.length > 1 || cameFromHere) {
            history.back();
        } else {
            location.assign(button.getAttribute('data-home') || '/');
        }
    });
})();
