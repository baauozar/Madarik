// The home's sections under the desk story are content-visibility: auto (home.css): the browser skips them until they come
// near the screen. site-motion.js sets up their motion and keeps the scroll triggers right through these two helpers.
// The scheduling is here so a fast fling never meets the setup or the re-measure mid-motion (frames of 150-250 ms at 4x CPU).

// Once for each section: parts(section) lists its setup steps, each run in a task of its own, in order. While the visitor
// is still on the first screen the sections are set up in idle time, one step per idle period, top to bottom; a section
// that comes within a screen of the window first gets its remaining steps at once.
export function whenNear(sections, parts) {
    if (!sections.length) return null;
    const queue = [], started = new Set();
    let timer = 0, idle = 0;
    const drain = () => {
        timer = 0;
        queue.shift()?.();
        if (queue.length) timer = setTimeout(drain, 0);
    };
    const start = (section, urgent) => {
        if (!started.has(section)) {
            started.add(section);
            observer.unobserve(section);
            queue.push(...parts(section));
        }
        if (urgent && queue.length && !timer) timer = setTimeout(drain, 0);
    };
    const observer = new IntersectionObserver((entries) => {
        for (const entry of entries) if (entry.isIntersecting) start(entry.target, true);
    }, { rootMargin: "100% 0px" });
    sections.forEach((el) => observer.observe(el));
    const whenIdle = window.requestIdleCallback ? (fn) => window.requestIdleCallback(fn, { timeout: 5000 }) : (fn) => setTimeout(fn, 200);
    const cancelIdle = window.cancelIdleCallback ? (id) => window.cancelIdleCallback(id) : clearTimeout;
    const onIdle = () => {
        idle = 0;
        if (!queue.length) {
            const next = sections.find((s) => !started.has(s));
            if (next) start(next, false);
        }
        if (!queue.length) return;
        queue.shift()();
        idle = whenIdle(onIdle);
    };
    idle = whenIdle(onIdle);
    return () => { observer.disconnect(); clearTimeout(timer); cancelIdle(idle); queue.length = 0; };
}

// Node.DOCUMENT_POSITION_FOLLOWING (a literal, so the rule also runs in node tests).
const FOLLOWING = 4;

// Does a trigger element move when `first` changes height? It is first, holds it, sits in it, or comes after it. Without
// an element (or a first) it may depend on anything: yes.
export function movesWith(el, first) {
    if (!el || !first) return true;
    return el === first || el.contains(first) || first.contains(el) || (first.compareDocumentPosition(el) & FOLLOWING) !== 0;
}

// When a skipped section takes its real height, the scroll triggers at or below it are measured again, one by one. Not
// ScrollTrigger.refresh(): that re-records the whole desk story above them (a 230 ms frame as a fast scroll came to rest).
export function refreshWhenResized(sections, triggers) {
    if (!sections.length || !("ResizeObserver" in window)) return null;
    const heights = new WeakMap();
    let timer = 0, first = null;
    const observer = new ResizeObserver((entries) => {
        for (const entry of entries) {
            const h = Math.round(entry.contentRect.height);
            if (heights.has(entry.target) && Math.abs(heights.get(entry.target) - h) > 1) {
                if (!first || sections.indexOf(entry.target) < sections.indexOf(first)) first = entry.target;
            }
            heights.set(entry.target, h);
        }
        if (!first) return;
        clearTimeout(timer);
        timer = setTimeout(() => {
            const from = first;
            first = null;
            triggers().filter((st) => movesWith(st.trigger, from)).forEach((st) => st.refresh());
        }, 120);
    });
    sections.forEach((el) => observer.observe(el));
    return () => { clearTimeout(timer); observer.disconnect(); };
}
