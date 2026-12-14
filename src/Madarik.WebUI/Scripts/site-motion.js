// Public-page motion (level 2), imported on demand by site.js (desktop pointer, motion allowed, something to animate).
// Everything runs inside gsap.matchMedia, so leaving the desktop query (window resized, reduced motion turned on) undoes it:
//   desktop (>= 900px, fine pointer, no reduced motion): Lenis smooth scroll (pages with <body data-smooth>) and short
//   reveals ([.reveal], batch, once), and the home desk story (motion/desk.js). The home sheet's notes are written in by CSS (app.css, .sheet__note), on every screen.
//   phones and tablets: nothing here; CSS does the reveals with scroll-driven animations. Reduced motion: nothing at all.
// Content is never hidden by CSS: the start state of a reveal is applied here, by the script that will undo it.
import { gsap } from "gsap";
import { ScrollTrigger } from "gsap/ScrollTrigger";
import { SplitText } from "gsap/SplitText";
import Lenis from "lenis";
import { headingLines } from "./motion/lines.js";
import { inkedSheets } from "./motion/ink.js";
import { deskStory } from "./motion/desk.js";
import { whenNear, refreshWhenResized } from "./motion/lazy-sections.js";

gsap.registerPlugin(ScrollTrigger, SplitText);

const $$ = (s, c = document) => Array.from(c.querySelectorAll(s));
// The running Lenis instance (null without smooth scroll), for the desk story's focus jumps.
let lenisNow = null;

export function startMotion(query) {
    const mm = gsap.matchMedia();
    mm.add(query, () => {
        const cleanups = [];

        if (document.body.dataset.smooth === "true") cleanups.push(smoothScroll());
        // The home's sections under the story are not laid out until they come near the screen (content-visibility,
        // home.css). Measuring anything inside one would make the browser lay it out after all, so each of them gets its
        // headings, sheets and reveals later (idle time, or when it is about a screen away); everything else starts now.
        const lazy = skippedSections();
        const now = (el) => !lazy.some((section) => section.contains(el));
        // Each step is a task of its own (a slow machine would otherwise
        // spend a quarter of a second in one): same order, with the browser free to paint and take input in between.
        // The home desk story first: it is the first screen.
        const steps = [
            () => deskStory(() => lenisNow),
            () => headingLines(document, now),
            () => inkedSheets(document, now),
            () => reveals(document, now),
            // One task per part, in idle time or when the section comes near (motion/lazy-sections.js).
            () => whenNear(lazy, (section) => [
                () => cleanups.push(headingLines(section)),
                () => cleanups.push(inkedSheets(section)),
                () => cleanups.push(reveals(section))
            ])
        ];
        let stopped = false;
        const next = () => {
            if (stopped || !steps.length) return;
            cleanups.push(steps.shift()());
            if (steps.length) setTimeout(next, 0);
        };
        next();
        cleanups.push(() => { stopped = true; });

        // Late layout changes (fonts, images, language switch) move the triggers.
        const refresh = () => ScrollTrigger.refresh();
        window.addEventListener("load", refresh);
        cleanups.push(() => window.removeEventListener("load", refresh));
        // So does a skipped section taking its real height as it comes near the screen: the triggers from it down.
        cleanups.push(refreshWhenResized(lazy, () => ScrollTrigger.getAll()));

        return () => cleanups.forEach((fn) => fn && fn());
    });
}

// The sections home.css marks content-visibility: auto. None where the browser does not skip them (nothing to wait for).
function skippedSections() {
    if (!window.CSS?.supports?.("content-visibility", "auto")) return [];
    try { return $$("main:has([data-desk-story]) > section"); } catch { return []; }
}

// ---------- Lenis: smooth scroll, driven by the GSAP ticker ----------
function smoothScroll() {
    // A calmer wheel, so the pinned story does not race past.
    const lenis = new Lenis({ lerp: 0.1, wheelMultiplier: 0.9, smoothWheel: true });
    lenis.on("scroll", ScrollTrigger.update);
    const tick = (t) => lenis.raf(t * 1000);
    gsap.ticker.add(tick);
    gsap.ticker.lagSmoothing(0);
    window.__cx.lenis = { start: () => lenis.start(), stop: () => lenis.stop() };
    lenisNow = lenis;

    // An open <dialog> (course preview player) must scroll natively.
    const dialogs = $$("dialog");
    const obs = new MutationObserver(() => (dialogs.some((d) => d.open) ? lenis.stop() : lenis.start()));
    dialogs.forEach((d) => obs.observe(d, { attributes: true, attributeFilter: ["open"] }));

    // In-page links scroll smoothly too (Lenis owns the scroll position, so the browser's own jump would fight it).
    // preventDefault also cancels the browser moving focus to the target, so do it here: keyboard and screen-reader
    // users continue from the section they jumped to (skip link, table of contents), and the URL keeps the hash.
    const onClick = (e) => {
        const href = e.target.closest('a[href^="#"]')?.getAttribute("href");
        if (!href || href.length < 2) return;
        let id;
        try { id = decodeURIComponent(href.slice(1)); } catch { return; } // a malformed %-escape: leave it to the browser
        const target = document.getElementById(id);
        if (!target) return;
        e.preventDefault();
        lenis.scrollTo(target, { offset: -80 });
        if (!target.matches("a[href], button, input, select, textarea, [tabindex]")) target.setAttribute("tabindex", "-1");
        target.focus({ preventScroll: true });
        // The same link twice adds one history entry (URL encodes both hashes the same way, Arabic ids included).
        if (new URL(href, location.href).hash !== location.hash) history.pushState(null, "", href);
    };
    document.addEventListener("click", onClick);

    return () => {
        document.removeEventListener("click", onClick);
        obs.disconnect();
        gsap.ticker.remove(tick);
        gsap.ticker.lagSmoothing(500, 33);   // GSAP's default, turned off above only while Lenis drives the ticker
        lenis.destroy();
        window.__cx.lenis = null;
        lenisNow = null;
    };
}

// ---------- Reveals: short, once, transform + opacity ----------
function reveals(root = document, keep = () => true) {
    // Section heads arrive by line (motion/lines.js); lifting the whole head as well would be two movements for one thing.
    const items = $$(".reveal", root).filter((el) => !el.matches(".section-head") && !el.closest("[data-desk-story]") && keep(el));
    if (!items.length) return null;
    // Transform only: a half-faded text reads as low contrast to audits, and the first screen is measured early.
    gsap.set(items, { y: 20 });
    const batch = ScrollTrigger.batch(items, {
        start: "top 88%",
        once: true,
        onEnter: (els) => gsap.to(els, { y: 0, duration: 0.55, ease: "power2.out", stagger: 0.07, overwrite: true })
    });
    // Anything that never reaches the trigger line (the very end of a short page) is shown when the bottom is reached.
    const end = ScrollTrigger.create({
        trigger: document.body, start: "bottom bottom+=2", once: true,
        onEnter: () => {
            const late = items.filter((el) => gsap.getProperty(el, "y") > 1);
            if (late.length) gsap.to(late, { y: 0, duration: 0.4 });
        }
    });
    return () => {
        end.kill();
        batch.forEach((t) => t.kill());
        gsap.set(items, { clearProps: "opacity,transform" });
    };
}
