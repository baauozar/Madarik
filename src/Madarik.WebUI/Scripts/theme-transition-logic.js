// Pure rules behind the theme switch (theme-transition.js): which theme comes next, where the reveal starts, how far it must
// grow, and which hero photos must be ready first. No DOM here, so the rules are tested in Scripts/tests/theme-transition-logic.test.mjs.

/** The longest the switch waits for the next theme's photos before it starts anyway (a slow first download). */
export const WARM_WAIT_MS = 400;

/**
 * The reveal's length and curve. The plain CSS ease-out, not --ease-out: the radius
 * drives an area, and --ease-out's fast start covered most of the window in the first 120ms, then spent its tail on the
 * corners where nothing shows; this one grows the circle at an even pace and settles on the last corner.
 */
export const REVEAL_MS = 560;
export const REVEAL_EASING = "ease-out";

/** The theme the toggle switches to: the opposite of the one shown now (a saved choice, else the system's). */
export function nextTheme(saved, systemDark) {
    const shown = saved === "light" || saved === "dark" ? saved : systemDark ? "dark" : "light";
    return shown === "dark" ? "light" : "dark";
}

/**
 * The reveal's centre, the radius that covers the whole window from there, and the width of its soft edge.
 * rect: the toggle's bounding box (viewport pixels), or null. A button that is not drawn (zero size) gives no usable point:
 * the reveal then starts at the top corner on the inline-end side, where every header keeps the toggle in both directions.
 * The edge is about 5% of the radius (24-64px): soft on a desktop window, still a clear circle on a phone.
 */
export function revealGeometry(rect, width, height, rtl) {
    const drawn = rect && rect.width > 0 && rect.height > 0;
    let x = drawn ? rect.left + rect.width / 2 : rtl ? 0 : width;
    let y = drawn ? rect.top + rect.height / 2 : 0;
    x = Math.round(Math.min(Math.max(x, 0), width));
    y = Math.round(Math.min(Math.max(y, 0), height));
    const far = Math.ceil(Math.hypot(Math.max(x, width - x), Math.max(y, height - y)));
    const feather = Math.min(64, Math.max(24, Math.round(far * 0.05)));
    // The circle grows past the far corner by its soft edge plus a pixel, so the last frame leaves nothing of the old theme.
    return { x, y, feather, r: far + feather + 1 };
}

/**
 * The keyframes of the new theme's picture (Styles/motion.css draws the mask from these). Everything rides on the pseudo-
 * element's own animation: a custom property set on <html> instead would be inherited by every element and restyle the
 * whole page twice per switch. Only --theme-reveal is registered (a length), so it is the one value that interpolates.
 */
export function revealKeyframes({ x, y, r, feather }) {
    const at = { "--theme-x": `${x}px`, "--theme-y": `${y}px`, "--theme-feather": `${feather}px` };
    return [{ ...at, "--theme-reveal": "0px" }, { ...at, "--theme-reveal": `${r}px` }];
}

/**
 * The hero photos the next theme shows that may not be loaded yet (home only; urls as the page lists them).
 * The stage photo of a theme that differs from the system is a CSS background, fetched the moment it shows; the system's own
 * photo is an <img> the page already has. The notebook (front face and the two pages) shows only while the story is live.
 */
export function heroImagesToWarm({ next, systemDark, storyLive, desk, pages }) {
    const system = systemDark ? "dark" : "light";
    const urls = [];
    if (next !== system || storyLive) urls.push(desk?.[next]);
    if (storyLive) urls.push(...(pages?.[next] || "").split(/\s+/));
    return [...new Set(urls.filter(Boolean))];
}

/** True when the page already shows `next`: a press that lands before an earlier switch applied has nothing left to reveal. */
export const alreadyShowing = (shown, next) => shown === next;

/**
 * The order of presses: each press takes a number, only the newest may start, and it starts after the running reveal has
 * finished (a new View Transition would skip the running one and snap the whole window to the new theme for a frame).
 */
export function createSwitchGate() {
    let latest = 0;
    let running = null;
    return {
        begin: () => ++latest,
        isStale: (id) => id !== latest,
        /** Resolves true when `id` is still the newest press once the running reveal (if any) has finished. */
        async turn(id) {
            if (id !== latest) return false;
            if (running) {
                await running.finished.catch(() => { /* a skipped reveal still ends the wait */ });
                if (id !== latest) return false;
            }
            return true;
        },
        track(transition) {
            running = transition;
            const clear = () => { if (running === transition) running = null; };
            transition.finished.then(clear, clear);
        },
        get busy() { return running !== null; }
    };
}
