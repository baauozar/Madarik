// Course page: one primary "Enrol" at a time. While the hero's buy row is on screen the side card's button stays ghost;
// once it has left, html[data-hero-cta="out"] turns the side button primary (colour only) and the phone bar slides in.
export function initEnrolButtons() {
    const hero = document.querySelector("[data-hero-buy] .btn--primary");
    if (!hero || !("IntersectionObserver" in window)) return;
    const root = document.documentElement;
    const bar = document.querySelector("[data-buy-bar]");
    // Visible means below the sticky site header, so its height is read like the home story does.
    const head = document.querySelector(".site-head");
    const top = head ? head.offsetHeight : 64;
    const observer = new IntersectionObserver(([e]) => {
        // Only "scrolled past upward" counts as out: a hero below the viewport (after a jump) keeps the bar hidden.
        const out = !e.isIntersecting && e.boundingClientRect.top < top;
        if (out) root.setAttribute("data-hero-cta", "out"); else root.removeAttribute("data-hero-cta");
        if (bar) bar.setAttribute("data-show", out ? "true" : "false");
    }, { rootMargin: `-${top}px 0px 0px 0px` });
    observer.observe(hero);
    window.addEventListener("pagehide", () => { observer.disconnect(); root.removeAttribute("data-hero-cta"); }, { once: true });
}
