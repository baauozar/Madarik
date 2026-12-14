// Blocking <head> script: runs before first paint. Theme follows the system unless the visitor saved a choice.
(function () {
    // Alpine's CSP parser walks every global; reading HTMLFencedFrameElement logs the deprecated Fenced Frame API (Lighthouse Best Practices). The site uses no fenced frames.
    // "fence" (and its constructor) must go too: reading any of the four logs the deprecation.
    for (const k of ["fence", "Fence", "FencedFrameConfig", "HTMLFencedFrameElement"]) {
        try { Object.defineProperty(globalThis, k, { value: undefined, configurable: true, writable: true }); } catch (e) { }
    }
    var d = document.documentElement;
    d.classList.add("js");
    var saved = null;
    try { saved = localStorage.getItem("theme"); } catch (e) { }
    if (saved === "light" || saved === "dark") d.setAttribute("data-theme", saved);
    // Dashboard sidebar: restore the collapsed state before first paint so it never flashes open.
    var side = null;
    try { side = localStorage.getItem("sidebar"); } catch (e) { }
    if (side === "collapsed") d.setAttribute("data-sidebar", "collapsed");
    var mq = window.matchMedia("(prefers-color-scheme: dark)");
    var effective = function () {
        return d.getAttribute("data-theme") || (mq.matches ? "dark" : "light");
    };
    d.setAttribute("data-theme-effective", effective());
    mq.addEventListener("change", function () { d.setAttribute("data-theme-effective", effective()); });
    // Home desk story: the same query as the live tier in site.js. It sets a height only (home.css, :root.desk-tall) so the
    // document is as tall as the pinned story before the motion script runs, and a restored scroll position does not jump.
    if (window.matchMedia("(min-width: 900px) and (hover: hover) and (pointer: fine) and (prefers-reduced-motion: no-preference)").matches) d.classList.add("desk-tall");

    // The new page of a language switch: the old page left a flag once
    // its ink covered it, so this page starts covered too (:root.turn-cover in Styles/motion.css) and the old page never
    // flashes. The flag is {to, word, at, w, kb}: the target language, the brand word, when it was set (ms), the word's
    // width in em (sizes its overlay) and kb = the press came from the keyboard (focus is shown on the new page). The rule
    // of readFlag in Scripts/page-turn/page-turn-logic.js: at most 8 seconds old, for this page's language, a short word.
    // Read once: a reload or a later visit is never covered.
    var turnKey = "madarik:turn";
    var turn = null;
    try {
        var raw = sessionStorage.getItem(turnKey);
        if (raw) {
            sessionStorage.removeItem(turnKey);
            var f = JSON.parse(raw);
            var age = Date.now() - (f && f.at);
            if (f && f.to === d.lang && age >= 0 && age < 8000 && typeof f.word === "string" && f.word.length <= 40) turn = f;
        }
    } catch (e) { }
    if (turn && !window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
        d.classList.add("turn-cover");
        d.setAttribute("data-turn-word", turn.word);
        if (turn.kb === true) d.setAttribute("data-turn-kb", "1");
        if (typeof turn.w === "number" && turn.w > 0 && turn.w < 20) d.style.setProperty("--turn-word-w", String(turn.w));
    }
    // A page restored from the back-forward cache is never left covered.
    window.addEventListener("pageshow", function (e) {
        if (e.persisted) { d.classList.remove("turn-cover", "turn-out"); d.removeAttribute("data-turn-word"); }
    });
    // While a page turn covers the navigation, no cross-document View Transition (root fade, morphs) runs under it.
    var turning = function () {
        if (d.classList.contains("turn-cover")) return true;
        try { return !!sessionStorage.getItem(turnKey); } catch (e) { return false; }
    };

    // Cross-document View Transitions: [data-vt="cover-<slug>"] becomes view-transition-name on both the leaving and the arriving page,
    // so a course card's cover and title morph into the course page. Set through CSSOM (no style attribute, CSP-safe) and only while a transition runs.
    // Arabic letters are valid in a CSS ident, so they are kept: mapping them to "_" gave every Arabic slug of the same length the same name,
    // and a duplicate view-transition-name makes the browser skip the whole transition.
    var nameVt = function () {
        var els = document.querySelectorAll("[data-vt]");
        for (var i = 0; i < els.length; i++) els[i].style.viewTransitionName = els[i].getAttribute("data-vt").replace(/[^\p{L}\p{N}_-]/gu, "_");
    };
    // A transition the browser skips (a quick second navigation, a hidden tab) rejects its promises; nothing awaits them here, so each
    // one would be reported as an unhandled rejection ("Transition was aborted because of invalid state").
    var quiet = function (t) { try { t.ready.catch(function () {}); t.finished.catch(function () {}); t.updateCallbackDone.catch(function () {}); } catch (_) { /* old engine */ } };
    // The browser can also reject a cross-document transition before any handler could attach (the page is left while it starts):
    // that is not a fault of the page.
    window.addEventListener("unhandledrejection", function (e) {
        var r = e.reason;
        if (r && (r.name === "InvalidStateError" || r.name === "AbortError") && /transition/i.test(r.message || "")) e.preventDefault();
    });
    // A language switch that runs as a plain navigation (no page turn: the curl cannot run here, or its chunk was not ready in time) goes between
    // mirrored layouts, where a heading or card morphing from the Arabic page into the English one only shows a ghost. Such
    // a navigation keeps the root cross-fade (200ms) and names nothing on either page: the old page notes the press on a
    // switch (/culture/setculture, link or form) and hands the note to the new page through sessionStorage.
    var plainKey = "madarik:vt-plain";
    var langPress = false;
    window.addEventListener("pageshow", function (e) { if (e.persisted) langPress = false; });
    document.addEventListener("click", function (e) {
        var t = e.target;
        if (e.button || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || !t || !t.closest) return;
        if (t.closest("a[href^='/culture/setculture'], form[action^='/culture/setculture'] button")) langPress = true;
    }, true);
    var unnameVt = function () {
        var els = document.querySelectorAll("[data-vt]");
        for (var i = 0; i < els.length; i++) els[i].style.viewTransitionName = "";
    };
    var onSwap = function (e) {
        var plain = false;
        if (e.type === "pageswap") plain = langPress;
        else try { plain = !!sessionStorage.getItem(plainKey); sessionStorage.removeItem(plainKey); } catch (_) { }
        if (!e.viewTransition) return;
        quiet(e.viewTransition);
        if (turning()) e.viewTransition.skipTransition();
        else if (plain) {
            unnameVt(); // this page may still carry the names its own arrival set
            if (e.type === "pageswap") try { sessionStorage.setItem(plainKey, "1"); } catch (_) { }
        } else nameVt();
    };
    window.addEventListener("pageswap", onSwap);
    window.addEventListener("pagereveal", onSwap);
})();
