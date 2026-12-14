// Public pages: a small gate in front of the motion code. GSAP + ScrollTrigger + Lenis (about 130 KB) download only when
// they will run: a desktop pointer (>= 900px, hover, fine pointer), motion allowed, and something on the page to animate
// (<body data-smooth> or .reveal items). Phones, tablets and reduced motion never fetch them; CSS does
// the reveals there with scroll-driven animations. Content is never hidden before the motion code runs.
import { startLazyPart } from "./lazy-part.js";

const DESKTOP_MOTION = "(min-width: 900px) and (hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference)";

// shell.js stops and restarts smooth scroll while a drawer is open; site-motion.js fills this in when Lenis runs.
window.__cx = { lenis: null };

const desktop = window.matchMedia(DESKTOP_MOTION);
const hasWork = () => document.body.dataset.smooth === "true" || document.querySelector(".reveal, .page-head, [data-desk]") !== null;

let loading = null;
function maybeStart() {
    if (loading || !desktop.matches || !hasWork()) return;
    // The chunk's own evaluation (GSAP and its plugins) is one task; starting the motion is the next one, not its tail.
    loading = startLazyPart("motion", () => import("./site-motion.js")
        .then((m) => new Promise((done) => setTimeout(() => done(m), 0)))
        .then((m) => m.startMotion(DESKTOP_MOTION)));
}

if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", maybeStart, { once: true });
else maybeStart();
// A window that grows into the desktop range (or turns reduced motion off) gets the motion then.
desktop.addEventListener("change", maybeStart);
