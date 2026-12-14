// Same-document View Transitions, called in one place. A transition the browser skips (another one started, the page is
// hidden, the document is not ready) rejects its `ready` and `finished` promises with AbortError/InvalidStateError; nothing
// awaits them, so each one was reported as an unhandled rejection. The update itself always runs; a real failure inside it
// is still logged. Returns the transition (or null when the update ran at once) so a caller can clean up after it.
export function withTransition(update, { reduced = false } = {}) {
    if (!document.startViewTransition || reduced) {
        update();
        return null;
    }
    const quiet = (err) => {
        if (err?.name === "AbortError" || err?.name === "InvalidStateError") return;
        console.error(`[Madarik] view transition failed: ${err}`, err);
    };
    const transition = document.startViewTransition(update);
    transition.ready.catch(quiet);
    transition.finished.catch(quiet);
    return transition;
}
