// Article page: the contents list marks the section being read (aria-current), found with one IntersectionObserver.
export function initArticleContents() {
    const links = Array.from(document.querySelectorAll(".article-aside__list a[href^='#']"));
    if (!links.length || !("IntersectionObserver" in window)) return;
    const byId = new Map(links.map((a) => [a.getAttribute("href").slice(1), a]));
    const heads = Array.from(byId.keys()).map((id) => document.getElementById(id)).filter(Boolean);
    const mark = (id) => links.forEach((a) => (byId.get(id) === a ? a.setAttribute("aria-current", "true") : a.removeAttribute("aria-current")));
    const head = document.querySelector(".site-head");
    // The band just under the header: the heading inside it is the current one; between two headings the last one stays.
    const observer = new IntersectionObserver((entries) => {
        entries.forEach((e) => { if (e.isIntersecting) mark(e.target.id); });
    }, { rootMargin: `-${head ? head.offsetHeight : 64}px 0px -70% 0px` });
    heads.forEach((h) => observer.observe(h));
    window.addEventListener("pagehide", () => observer.disconnect(), { once: true });
}
