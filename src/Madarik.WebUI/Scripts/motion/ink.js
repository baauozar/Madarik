// B3, the ruled sheets are ruled in: the margin line grows from the top, then the rows rise one by one.
// CSS hides nothing: `.is-inking` (the start state) is added by this script and removed when it plays, so a sheet is complete
// when the script never runs. Phones get the same margin line from a scroll-driven CSS animation (pages/home.css).
import { gsap } from "gsap";
import { ScrollTrigger } from "gsap/ScrollTrigger";

const $$ = (s, c = document) => Array.from(c.querySelectorAll(s));

// root and keep: which sheets this call takes (site-motion.js starts the home's lower sections one by one, later).
export function inkedSheets(root = document, keep = () => true) {
    const sheets = $$(".ledger, .closing__sheet, .syllabus", root).filter(keep);
    if (!sheets.length) return null;
    const triggers = [], tweens = [];
    sheets.forEach((sheet) => {
        const rows = $$(".ledger__row, .syllabus__mod", sheet);
        const nums = $$(".ledger__n, .syllabus__n", sheet);
        sheet.classList.add("is-inking");
        if (rows.length) gsap.set(rows, { y: 12 });
        if (nums.length) gsap.set(nums, { opacity: 0 });
        triggers.push(ScrollTrigger.create({
            trigger: sheet, start: "top 80%", once: true,
            onEnter: () => {
                sheet.classList.add("is-inked"); // the CSS transition draws the margin line
                if (nums.length) tweens.push(gsap.to(nums, { opacity: 1, duration: 0.2, stagger: 0.09, delay: 0.1 }));
                if (rows.length) tweens.push(gsap.to(rows, { y: 0, duration: 0.5, ease: "power2.out", stagger: 0.09, delay: 0.22 }));
            }
        }));
    });
    return () => {
        triggers.forEach((t) => t.kill());
        tweens.forEach((t) => t.kill());
        sheets.forEach((sheet) => {
            sheet.classList.remove("is-inking", "is-inked");
            gsap.set($$(".ledger__row, .syllabus__mod, .ledger__n, .syllabus__n", sheet), { clearProps: "all" });
        });
    };
}
