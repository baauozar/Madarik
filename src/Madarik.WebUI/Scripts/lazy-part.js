// Starts a page part that lives in a lazy chunk and reports a failure as "[Madarik] <name> failed: <error>".
// Leaving the page while the chunk still downloads aborts it, and Firefox and Safari then reject the import() right
// after beforeunload, before pagehide (which comes only when the next page arrives): that is the navigation, not a
// broken part, so it is not reported. A leave can be cancelled ("leave with unsaved changes?"), so a page still here a
// second later stayed and later failures count again. The listener exists only while the chunk is pending, because a
// permanent one keeps the page out of Firefox's back/forward cache.
export function startLazyPart(name, load) {
    let leaving = false;
    let stayed;
    const leave = () => {
        leaving = true;
        clearTimeout(stayed);
        stayed = setTimeout(() => { leaving = false; }, 1000);
    };
    window.addEventListener("beforeunload", leave);
    return Promise.resolve()
        .then(load)
        .catch((err) => {
            if (!leaving) console.error(`[Madarik] ${name} failed: ${err}`, err);
        })
        .finally(() => {
            clearTimeout(stayed);
            window.removeEventListener("beforeunload", leave);
        });
}

// Resolves once every font face the page has started to use is loaded, or after `ms`. A part that must not be
// interrupted waits for it: a face still loading ends in a FontFaceSet loadingdone, and the line-split headings then
// split again in one long task (82-95ms in traces), which landed in the middle of the language turn's curl. Faces the
// page has not asked for ("unloaded") are left alone, so this never fetches a font file (Geist Mono on a page without
// mono text).
export const fontsSettled = (ms) => Promise.race([
    Promise.all([...document.fonts].filter((f) => f.status !== "unloaded").map((f) => f.loaded.catch(() => {}))),
    new Promise((r) => setTimeout(r, ms))
]);
