// The theme switch: the next theme is revealed by a soft-edged circle that grows from
// the toggle the visitor pressed (mouse, touch or keyboard alike) to the far corner of the window. A same-document View
// Transition: the browser freezes the old page as a picture, applies the new theme underneath, and a radial mask on the new
// picture (Styles/motion.css) grows with one registered length, --theme-reveal, animated on the pseudo-element itself.
// Nothing in the page moves or changes size, so the scroll position, Lenis and the pinned home story are untouched.
// Without View Transitions (or @property) the colours fade for a moment instead (motion.css :root.theme-fading); under
// reduced motion the theme simply changes.
import { WARM_WAIT_MS, REVEAL_MS, REVEAL_EASING, revealGeometry, revealKeyframes, heroImagesToWarm, createSwitchGate, alreadyShowing } from "./theme-transition-logic.js";
import { withTransition } from "./view-transition.js";

const root = document.documentElement;
const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
const systemDark = window.matchMedia("(prefers-color-scheme: dark)");
const canReveal = () => typeof document.startViewTransition === "function" && typeof CSS !== "undefined" && "registerProperty" in CSS;

// The home photos of the next theme, decoded before the switch, so they are in the new picture from its first frame instead
// of arriving after it. Each image object is kept: it holds the decoded photo in memory for the rest of the visit.
const warmed = new Map();
const warmUrl = (url) => {
    if (!warmed.has(url)) {
        const img = new Image();
        img.decoding = "async";
        img.src = url;
        warmed.set(url, img.decode().catch(() => { /* a failed photo must not block the switch */ }));
    }
    return warmed.get(url);
};

/** Starts loading the photos the given theme needs (home only). Called on hover and focus of the toggle, and by the switch. */
export function warmTheme(next) {
    const story = document.querySelector("[data-desk-story]");
    if (!story) return Promise.resolve();
    const d = story.dataset;
    const urls = heroImagesToWarm({
        next,
        systemDark: systemDark.matches,
        storyLive: story.classList.contains("is-live"),
        desk: { light: d.themeDeskLight, dark: d.themeDeskDark },
        pages: { light: d.themePagesLight, dark: d.themePagesDark }
    });
    return Promise.all(urls.map(warmUrl));
}

const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const gate = createSwitchGate();
let lifted = [];
const restore = () => {
    lifted.forEach(([el, name]) => { if (!el.style.viewTransitionName) el.style.viewTransitionName = name; });
    lifted = [];
    root.classList.remove("theme-reveal");
};

/**
 * Switches to `next` by calling `apply` (which writes data-theme and saves it), revealed from `button`.
 * Several quick presses are fine: a press during a running reveal waits for it to finish (a new View Transition would skip it
 * and snap the whole window to the new theme for a frame), and only the newest press goes on from there.
 */
export async function switchTheme(next, apply, button) {
    if (reduced.matches) { apply(); return; }
    const id = gate.begin();
    // The photos first (usually done on hover already); the page stays as it is meanwhile, never half switched.
    await Promise.race([warmTheme(next), wait(WARM_WAIT_MS)]);
    if (!(await gate.turn(id))) return; // a later press has taken over

    if (!canReveal()) {
        root.classList.add("theme-fading");
        apply();
        setTimeout(() => { if (!gate.isStale(id)) root.classList.remove("theme-fading"); }, 320);
        return;
    }
    // Already showing the asked theme (a press landed before an earlier switch applied): nothing to reveal.
    if (alreadyShowing(root.dataset.themeEffective, next)) { apply(); restore(); return; }
    const g = revealGeometry(button?.getBoundingClientRect() ?? null, window.innerWidth, window.innerHeight, root.dir === "rtl");
    root.classList.add("theme-reveal");
    // The whole page is one picture during the reveal: elements named for other transitions (boot.js data-vt morphs, the
    // classroom's theatre mode; always inline styles) would otherwise cross-fade on their own above the circle. Their names
    // are lifted here and put back after, on those few elements only (a CSS rule over every element cost two full restyles).
    // A press during a running reveal adds to the same list, so the names come back once, after the last reveal.
    document.querySelectorAll("[style*='view-transition-name']").forEach((el) => {
        lifted.push([el, el.style.viewTransitionName]);
        el.style.viewTransitionName = "";
    });
    const done = () => {
        if (gate.isStale(id)) return; // the next switch owns the class, the names and the geometry now
        restore();
    };
    const transition = withTransition(apply);
    if (!transition) { done(); return; }
    gate.track(transition);
    transition.finished.then(done, done);
    // The pictures exist once `ready` settles, before their first frame is drawn: the reveal starts on that very frame.
    // Until then the new picture is fully masked (motion.css), so the old theme is what shows.
    transition.ready.then(() => {
        root.animate(revealKeyframes(g), { duration: REVEAL_MS, easing: REVEAL_EASING, fill: "both", pseudoElement: "::view-transition-new(root)" });
    }, () => { /* skipped: nothing to reveal */ });
}
