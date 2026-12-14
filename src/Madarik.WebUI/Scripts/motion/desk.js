// The home desk story: one scrubbed timeline mapped 1:1 from
// the approved demo. Desktop motion tier only (site-motion.js runs it inside
// gsap.matchMedia); phones, reduced motion and no script keep the static frame 0 and the Courses section in flow.
// Live: the stage and the Courses section are sticky in one grid cell (home.css .is-live); this script sets the wrapper's
// height, so the pin is plain CSS sticky (no pin-spacer). Every hidden thing stays in the tab order (opacity and
// pointer-events, never visibility): a keyboard focus inside jumps the scroll to where it is visible.
import { gsap } from "gsap";
import { ScrollTrigger } from "gsap/ScrollTrigger";
import { SplitText } from "gsap/SplitText";
import {
    zoomIn, zoomSpread, spreadDx, spreadPage, storyLength, frameShift, strokeWindows, doodleWindows, coverShades, leafOnPage, riseTimes,
    cardTimes, focusWindow, isLanded, isScaling, RISE, HEAD, INTRO, TAIL_START
} from "./desk-logic.js";

const $$ = (s, c = document) => Array.from(c.querySelectorAll(s));

// An element's offset inside an ancestor that is its offsetParent chain's end (transforms are ignored, as wanted).
function offsetWithin(el, ancestor) {
    let x = 0, y = 0;
    for (let n = el; n && n !== ancestor; n = n.offsetParent) { x += n.offsetLeft; y += n.offsetTop; }
    return { x, y };
}

// getLenis: the page's Lenis instance (or null), for a jump that Lenis must not smooth.
export function deskStory(getLenis = () => null) {
    const story = document.querySelector("[data-desk-story]");
    const stage = story?.querySelector(".desk-stage");
    const world = story?.querySelector("[data-world]");
    const cover = story?.querySelector("[data-cover]");
    const intro = story?.querySelector("[data-intro]");
    const courses = story?.querySelector("[data-courses]");
    if (!stage || !world || !cover || !intro || !courses) return null;

    const root = document.documentElement;
    const page = story.querySelector("[data-page]");
    const paper = story.querySelector("[data-paper]");
    const title = courses.querySelector(".section-head h2");
    // The heading's lead and its link: they fade in after the heading's lines.
    const headRest = $$(".section-head__note, .section-head .link-arrow", courses);
    const list = courses.querySelector(".courses");
    const items = $$(".courses > li", courses);
    const cards = items.map((li) => li.querySelector(".course-card")).filter(Boolean);
    const cast = story.querySelector("[data-cast]");
    const shadePage = story.querySelector('[data-shade="page"]');
    const shadeBack = story.querySelector('[data-shade="back"]');
    const pens = $$("[data-t0]", story);
    const doodles = $$("[data-doodle]", story);
    // In document order; on the left page (under the name) the underline comes first.
    const leftDoodles = doodles.filter((d) => page?.contains(d));
    const rightDoodles = doodles.filter((d) => !page?.contains(d));
    const styled = [world, cover, cast, shadePage, shadeBack].filter(Boolean);

    story.classList.add("is-live");
    // One paper leaf per course (decoration): it rises off the open notebook with its shadow, flies to its card, the real card
    // appears on it, then it fades.
    const shadows = [];
    const leaves = items.map((li) => {
        const leaf = document.createElement("span");
        leaf.className = "leaf";
        leaf.setAttribute("aria-hidden", "true");
        const shadow = document.createElement("span");
        shadow.className = "leaf__shadow";
        leaf.append(shadow);
        shadows.push(shadow);
        li.prepend(leaf);
        return leaf;
    });

    // Geometry, measured before every ScrollTrigger refresh (refreshInit), so the wrapper height, the start below the header,
    // the zooms and the tail all follow a resize.
    let g = null;
    const measure = () => {
        const rem = parseFloat(getComputedStyle(root).fontSize) || 16;
        const stageBox = { w: stage.clientWidth, h: stage.clientHeight };
        const content = list ? offsetWithin(list, courses).y + list.offsetHeight : courses.scrollHeight;
        const len = storyLength({ viewportH: window.innerHeight, stageH: stageBox.h, contentH: content + 2 * rem });
        story.style.setProperty("--desk-h", `${stageBox.h + len.scroll}px`);
        // The photo box at scale 1 in the stage (offsets ignore desk.js's transform).
        const worldBox = { x: world.offsetLeft, y: world.offsetTop, w: world.offsetWidth, h: world.offsetHeight };
        // The photo's frame-0 drop (home.css .world --shift, sized from the real title), taken back during the first zoom.
        const shift = frameShift(stageBox.h, worldBox);
        g = {
            stage: stageBox,
            world: worldBox,
            shift,
            top: parseFloat(getComputedStyle(stage).top) || 0,
            rem,
            len
        };
        // The open right page once the spread zoom is reached, in the Courses block's coordinates (the stage and the block share
        // one grid cell and one sticky top; only their left edges differ).
        const s = zoomSpread(stageBox, worldBox);
        const open = spreadPage(worldBox, s, spreadDx(stageBox, worldBox, s), shift, "right");
        open.x += stage.offsetLeft - courses.offsetLeft;
        // Every leaf's start, read here with the rest: read inside the tweens' function values, each one forced a layout
        // after the previous tween had written its transform (86 ms of forced reflow per refresh at 4x CPU).
        g.leaves = items.map((li) => {
            const o = offsetWithin(li, courses);
            return { ...leafOnPage({ x: o.x, y: o.y, w: li.offsetWidth, h: li.offsetHeight }, open), lift: RISE.liftY * open.h };
        });
    };
    measure();

    const s2 = () => zoomSpread(g.stage, g.world);

    const setCast = cast && { x: gsap.quickSetter(cast, "scaleX"), o: gsap.quickSetter(cast, "opacity") };
    const setPage = shadePage && gsap.quickSetter(shadePage, "opacity");
    const setBack = shadeBack && gsap.quickSetter(shadeBack, "opacity");
    let landed = null, scaling = null, past = null, tl = null;

    // The one onUpdate: the cover's shadows from its angle, and the states that follow the timeline both ways.
    const apply = () => {
        const t = tl.time();
        const s = coverShades(gsap.getProperty(cover, "rotationY"));
        if (setCast) { setCast.x(s.castScaleX); setCast.o(s.castOpacity); }
        setPage?.(s.pageOpacity);
        setBack?.(s.backOpacity);
        // A layer only while the world scales; dropped past 4.3 so the ink is drawn at its final scale, sharp.
        const sc = isScaling(t);
        if (sc !== scaling) { scaling = sc; world.style.willChange = cover.style.willChange = sc ? "transform" : ""; }
        const ld = isLanded(t);
        if (ld !== landed) { landed = ld; story.classList.toggle("is-landed", ld); }
        const gone = t > INTRO.pastAt;
        if (gone !== past) { past = gone; story.classList.toggle("is-past-intro", gone); }
    };

    const ctx = gsap.context(() => {
        // Pen strokes and doodles start undrawn (pathLength 1). Without this script they stay fully drawn.
        gsap.set([...pens, ...doodles], { strokeDasharray: "1 2", strokeDashoffset: 1 });

        tl = gsap.timeline({
            defaults: { ease: "none" },
            onUpdate: apply,
            scrollTrigger: {
                trigger: story,
                start: () => `top top+=${g.top}`,
                end: () => `+=${g.len.scroll}`,
                // Lenis already eases the scroll position (lerp 0.1); a full second of scrub on top of it made the story trail
                // the wheel twice. Without Lenis the scrub is the only smoothing and keeps its second.
                scrub: getLenis() ? 0.4 : 1,
                invalidateOnRefresh: true,
                // The header never hides while the story is stuck under it (site-header.js reads this).
                onToggle: (self) => (self.isActive ? root.setAttribute("data-story-pin", "") : root.removeAttribute("data-story-pin"))
            }
        });

        // The title leaves early and late in its window (power1.in): its actions stay readable while they can be clicked and
        // are not left half-faded over the zooming photo.
        tl.to(intro, { opacity: 0, y: -30, duration: INTRO.fade, ease: "power1.in" }, 0)
            .to(world, { scale: () => zoomIn(g.stage, g.world), y: () => -g.shift, duration: 2.2, ease: "power1.inOut" }, 0)
            .set(page, { opacity: 1 }, 2.2)
            .to(cover, { rotationY: 178, duration: 2, ease: "power2.inOut" }, 2.3)
            .to(world, { scale: () => s2(), x: () => spreadDx(g.stage, g.world, s2()), duration: 2, ease: "power2.inOut" }, 2.3);

        // The word, stroke by stroke in pen order, each in its window of the demo's 4.4-6.6 (ink-strokes.json).
        const windows = strokeWindows(pens.map((p) => ({ t0: parseFloat(p.dataset.t0), t1: parseFloat(p.dataset.t1) })));
        pens.forEach((p, i) => tl.to(p, { strokeDashoffset: 0, duration: windows[i].duration }, windows[i].at));

        // The doodles wait for the pen: the right page from 5.4, the underline only once the name is written.
        const drawn = doodleWindows({ right: rightDoodles.length, left: leftDoodles.length });
        rightDoodles.forEach((d, i) => tl.to(d, { strokeDashoffset: 0, duration: drawn.right[i].duration }, drawn.right[i].at));
        leftDoodles.forEach((d, i) => tl.to(d, { strokeDashoffset: 0, duration: drawn.left[i].duration, ease: i ? "none" : "power1.out" }, drawn.left[i].at));
        // The notebook gives way to the site's background only after the last page has lifted off it.
        if (paper) tl.to(paper, { opacity: 1, duration: RISE.paperFor }, RISE.paperAt);

        // The deal: each leaf lies on the open right page (its li scaled to the page's rect),
        // appears and lifts off with its shadow, flies to its card's cell, and its shadow fades as it lands; its own card
        // fades in on it as it comes to rest, then the leaf fades (cardTimes; the last leaf is gone by 10.4). One tween set
        // per leaf (a staggered fromTo renders only its first target at once). The first to rise stays on top (z-index, set once).
        const n = items.length;
        items.forEach((li, i) => {
            const r = riseTimes(i), c = cardTimes(i);
            const tilt = i % 2 ? RISE.tilt : -RISE.tilt;
            const on = () => g.leaves[i];
            gsap.set(li, { zIndex: n - i });
            tl.fromTo(li,
                { x: () => on().x, y: () => on().y, scaleX: () => on().scaleX, scaleY: () => on().scaleY, rotation: 0 },
                {
                    x: () => on().x, y: () => on().y - on().lift,
                    scaleX: () => on().scaleX * RISE.liftScale, scaleY: () => on().scaleY * RISE.liftScale, rotation: tilt,
                    duration: RISE.lift, ease: "power2.out"
                }, r.at)
                .fromTo(leaves[i], { opacity: 0 }, { opacity: 1, duration: RISE.appear }, r.at)
                .fromTo(shadows[i], { opacity: 0 }, { opacity: 1, duration: RISE.lift, ease: "power2.out" }, r.at)
                .to(li, { x: 0, y: 0, scaleX: 1, scaleY: 1, rotation: 0, duration: RISE.fly, ease: "power3.out" }, r.fly)
                .to(shadows[i], { opacity: 0, duration: RISE.settle }, r.shadowOff)
                .to(leaves[i], { opacity: 0, duration: c.leafFade }, c.leafOff);
            if (cards[i]) tl.to(cards[i], { opacity: 1, duration: c.duration }, c.at);
        });
        if (headRest.length) tl.to(headRest, { opacity: 1, duration: HEAD.restFor }, HEAD.restAt);
    });

    // The Courses heading arrives by line like every other heading (motion/lines.js: lines only, Arabic letters join), but
    // on the scrub. SplitText splits again after the web font loads and on resize, so the tween is rebuilt on each split
    // and put back in the timeline at the same place. A split that fails leaves a plain fade.
    let split = null, rise = null;
    const setRise = (targets, from) => {
        if (rise) { tl.remove(rise); rise.kill(); }
        ctx.add(() => {
            rise = gsap.fromTo(targets, from, { opacity: 1, yPercent: 0, duration: HEAD.duration, ease: "power3.out", stagger: HEAD.stagger, immediateRender: true });
        });
        tl.add(rise, HEAD.at);
        // The new lines take the timeline's present state at once (a split can come while the story is at rest).
        tl.render(tl.time(), true, true);
    };
    if (title) {
        try {
            split = SplitText.create(title, {
                type: "lines", mask: "lines", linesClass: "split-line", autoSplit: true,
                onSplit: (self) => {
                    gsap.set(title, { opacity: 1 });
                    setRise(self.lines, { yPercent: 110 });
                }
            });
        } catch {
            split = null;
        }
        if (!rise) { gsap.set(title, { clearProps: "opacity" }); setRise(title, { opacity: 0 }); }
    }

    // The tail: after a 0.3 hold (the heading is read in place), the rest of the demo's 0.6, longer when the Courses block is
    // taller than the stage, scrolling the block up by its overflow 1:1 with the wheel. Rebuilt when a refresh changes its
    // length (the timeline's length follows).
    let tail = null;
    const setTail = () => {
        if (tail && Math.abs(tail.duration() - g.len.tail) < 1e-6) return;
        if (tail) { tl.remove(tail); tail.kill(); }
        ctx.add(() => {
            tail = gsap.fromTo(courses, { y: 0 }, { y: () => -g.len.overflow, duration: g.len.tail, ease: "none", immediateRender: false });
        });
        tl.add(tail, TAIL_START);
    };
    setTail();
    const onRefreshInit = () => { measure(); setTail(); };
    ScrollTrigger.addEventListener("refreshInit", onRefreshInit);
    // A refresh renders the timeline at 0 (events on) and puts it back silently, which left the landed and faded-title
    // classes off at the end of the story: derive them again once the refresh is over.
    const onRefreshed = () => apply();
    ScrollTrigger.addEventListener("refresh", onRefreshed);

    // The scrub (1s of catch-up) is skipped where the visitor did not scroll: a restored position, a page from the
    // back-forward cache and a focus jump show the right state at once instead of replaying the story.
    const snap = () => {
        const st = tl.scrollTrigger;
        if (!st) return;
        st.getTween()?.progress(1);
        tl.progress(st.progress);
    };
    const jump = (y) => {
        const lenis = getLenis();
        if (lenis) lenis.scrollTo(y, { immediate: true, force: true });
        else window.scrollTo({ top: y, behavior: "instant" });
        ScrollTrigger.update();
        snap();
    };
    // Keyboard focus only (a click never moves the page). Inside the Courses block: before the cards landed, to the latest
    // point of the story where the focused thing (its card for a card's link) is wholly on the stage; after, only when the
    // tail has carried it out of view, to the nearest such point. Back on the faded title or its actions, to the start.
    const onFocus = (e) => {
        const st = tl.scrollTrigger;
        if (!st || !e.target.matches?.(":focus-visible")) return;
        if (courses.contains(e.target)) {
            const y = st.scroll();
            if (y > st.end) return; // past the story the block is in flow: the browser's own focus scroll is right
            const el = e.target.closest(".course-card") ?? e.target;
            const top = offsetWithin(el, courses).y;
            const w = focusWindow({
                top, bottom: top + el.offsetHeight, stageH: g.stage.h, overflow: g.len.overflow, tail: g.len.tail, margin: g.rem
            });
            const at = (t) => st.start + (t / g.len.units) * (st.end - st.start);
            const lo = at(w.from), hi = at(w.to);
            if (!isLanded(tl.time())) jump(hi);
            else if (y < lo - 1 || y > hi + 1) jump(Math.min(hi, Math.max(lo, y)));
        } else if (intro.contains(e.target) && tl.time() > 0.01 && st.scroll() <= st.end) jump(st.start);
    };
    const onShow = (e) => { if (e.persisted) { ScrollTrigger.update(); snap(); } };
    const onLoad = () => snap();
    story.addEventListener("focusin", onFocus);
    window.addEventListener("pageshow", onShow);
    if (document.readyState !== "complete") window.addEventListener("load", onLoad, { once: true });

    ScrollTrigger.refresh();
    snap();
    apply();

    return () => {
        story.removeEventListener("focusin", onFocus);
        window.removeEventListener("pageshow", onShow);
        window.removeEventListener("load", onLoad);
        ScrollTrigger.removeEventListener("refreshInit", onRefreshInit);
        ScrollTrigger.removeEventListener("refresh", onRefreshed);
        ctx.revert();
        split?.revert();
        if (title) gsap.set(title, { clearProps: "opacity" });
        leaves.forEach((leaf) => leaf.remove());
        styled.forEach((el) => el.removeAttribute("style"));
        story.style.removeProperty("--desk-h");
        story.classList.remove("is-live", "is-landed", "is-past-intro");
        root.removeAttribute("data-story-pin");
    };
}
