// Public header, on every screen: it slides away on the way down and comes back on any upward scroll (B4), its bottom line
// appears after the first few pixels, and on wide screens one shared highlight glides between the nav links (C3).
// Both are progressive: without this script the header is a plain sticky bar with a per-link hover background.
const root = document.documentElement;
const AWAY_AFTER = 480; // px scrolled before the header may leave
const JITTER = 6;       // px of movement that counts as a direction

export function initSiteHeader() {
    const head = document.querySelector(".site-head");
    if (!head) return;
    const reduce = window.matchMedia("(prefers-reduced-motion: reduce)");

    // ---- hide on scroll down, show on scroll up ----
    let last = window.scrollY, queued = false;
    const update = () => {
        queued = false;
        const y = Math.max(0, window.scrollY);
        head.classList.toggle("is-scrolled", y > 8);
        // Never away: reduced motion, an open drawer, the pinned home story, keyboard focus inside the header.
        const hold = reduce.matches || root.classList.contains("drawer-lock") || root.hasAttribute("data-story-pin") || head.matches(":focus-within");
        if (hold || y <= AWAY_AFTER) head.classList.remove("is-away");
        else if (y - last > JITTER) head.classList.add("is-away");
        else if (last - y > JITTER) head.classList.remove("is-away");
        if (Math.abs(y - last) > JITTER) last = y;
    };
    window.addEventListener("scroll", () => { if (!queued) { queued = true; requestAnimationFrame(update); } }, { passive: true });
    update();

    initInk(head, reduce);
}

// One shared highlight glides between the nav links (C3). Wide screens with a fine pointer only; without it the links
// keep their own hover ground.
function initInk(head, reduce) {
    const nav = head.querySelector(".site-nav");
    if (!nav || !window.matchMedia("(min-width: 861px) and (hover: hover)").matches) return;
    const ink = document.createElement("span");
    ink.className = "site-nav__ink";
    ink.setAttribute("aria-hidden", "true");
    nav.prepend(ink);
    nav.classList.add("has-ink");
    const links = Array.from(nav.querySelectorAll("a"));
    const place = (a) => {
        if (!a) { ink.style.opacity = "0"; return; }
        const n = nav.getBoundingClientRect(), r = a.getBoundingClientRect();
        // Physical pixels from the nav's left edge; the CSS box is 96px wide and as tall as its first measurement.
        ink.style.height = `${r.height}px`;
        ink.style.transform = `translate(${r.left - n.left}px, ${r.top - n.top}px) scaleX(${r.width / 96})`;
        ink.style.opacity = "1";
    };
    const current = () => nav.querySelector('a[aria-current="page"]');
    let first = true;
    const go = (a) => {
        if (first && !reduce.matches) { first = false; ink.style.transition = "opacity var(--dur-2) var(--ease-out)"; place(a); requestAnimationFrame(() => { ink.style.transition = ""; }); return; }
        first = false;
        place(a);
    };
    links.forEach((a) => {
        a.addEventListener("pointerenter", () => go(a));
        a.addEventListener("focus", () => go(a));
    });
    nav.addEventListener("pointerleave", () => go(current()));
    nav.addEventListener("focusout", () => go(current()));
    window.addEventListener("resize", () => place(current()));
    place(current());
    first = false;
}
