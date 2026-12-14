// B2, headings arrive by line. Lines only: Arabic letters join, so never words or characters.
// The start state (a line pushed under its mask) is applied here, by the script that plays it, so a page without script
// shows every heading. autoSplit splits again after the web font loads and on resize.
import { gsap } from "gsap";
import { SplitText } from "gsap/SplitText";
import { ScrollTrigger } from "gsap/ScrollTrigger";

const $$ = (s, c = document) => Array.from(c.querySelectorAll(s));

// root and keep: which headings this call takes (site-motion.js starts the home's lower sections one by one, later).
export function headingLines(root = document, keep = () => true) {
    // The desk story owns the Courses head: its scrubbed timeline raises its lines with the rest of the hand-off.
    const targets = $$(".section-head h2, .page-head h1", root).filter((el) => keep(el) && !el.closest("[data-desk-story]"));
    const splits = [], triggers = [];

    const split = (el, { onScroll }) => {
        let played = false, tween = null;
        const play = () => { played = true; tween?.play(); };
        let s = null;
        // A split that fails must never leave a heading hidden: the text is shown as it is, without the line animation.
        try {
            s = SplitText.create(el, {
            type: "lines", mask: "lines", linesClass: "split-line", autoSplit: true,
            onSplit: (self) => {
                gsap.set(el, { autoAlpha: 1 });
                // Split again after play (font load, resize): the lines are simply shown, no second performance.
                if (played) { tween = null; return gsap.set(self.lines, { yPercent: 0 }); }
                tween = gsap.from(self.lines, { yPercent: 110, duration: 0.72, ease: "power3.out", stagger: 0.08, paused: true });
                if (!onScroll) play();
                return tween;
            }
            });
        } catch {
            gsap.set(el, { clearProps: "opacity,visibility" });
            return;
        }
        splits.push(s);
        if (onScroll) triggers.push(ScrollTrigger.create({ trigger: el, start: "top 88%", once: true, onEnter: play }));
    };

    targets.forEach((el) => split(el, { onScroll: true }));

    return () => {
        triggers.forEach((t) => t.kill());
        splits.forEach((s) => s.revert());
    };
}
