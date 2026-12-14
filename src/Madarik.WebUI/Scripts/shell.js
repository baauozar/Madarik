// Shared shell behaviour: theme toggle, drawers (public menu + dashboard sidebar below 900px), collapsible dashboard sidebar,
// the collapsed-rail tooltips, the dashboard Ctrl+K palette and the admin telemetry badge. Vanilla and CSP-safe: hooks are
// data-* attributes or ids in the layouts, nothing is evaluated.
import { shortcutKey } from "./keys.js";
import { withTransition } from "./view-transition.js";
import { initSiteHeader } from "./site-header.js";
import { tabTarget, tabFromHash, paletteMatches, wrapIndex, addressNamingLanguage } from "./shell-logic.js";
import { switchTheme, warmTheme } from "./theme-transition.js";
import { nextTheme, createSwitchGate } from "./theme-transition-logic.js";

const root = document.documentElement;
const $ = (s, c = document) => c.querySelector(s);
const $$ = (s, c = document) => Array.from(c.querySelectorAll(s));
const store = {
    get: (k) => { try { return localStorage.getItem(k); } catch { return null; } },
    set: (k, v) => { try { localStorage.setItem(k, v); } catch { /* private mode */ } }
};

// ---------- Page turn: the public theme and language switches ----------
// Its chunk is fetched on the first hover, focus or touch of a switch, never with the page and never under reduced motion.
// A press waits at most 120ms for it; not ready (or the curl cannot run here) = the circle reveal or a plain navigation.
const TURN_DECIDE_MS = 120;
const turnReduced = window.matchMedia("(prefers-reduced-motion: reduce)");
const turnGate = createSwitchGate();
let turnChunk = null;
let turnBusy = false;

function loadPageTurn() {
    if (turnReduced.matches) return Promise.resolve(null);
    turnChunk ??= import("./page-turn/page-turn.js").then(async (m) => ((await m.ready()) ? m : null), () => { turnChunk = null; return null; });
    return turnChunk;
}
const pageTurnWithin = (ms) => Promise.race([loadPageTurn(), new Promise((r) => setTimeout(() => r(null), ms))]);

/** Both switches are locked while a turn runs (aria-disabled, clicks ignored); focus stays where it is. */
function lockSwitches(on) {
    turnBusy = on;
    $$("[data-action='theme'], [data-action='lang']").forEach((el) => {
        if (on) el.setAttribute("aria-disabled", "true"); else el.removeAttribute("aria-disabled");
    });
}

// ---------- Back after a language switch ----------
// A bare address is answered in the language cookie's language, and the switch changes that cookie. Back re-requests the
// page whenever the browser has no copy of it (evicted, a certificate error, no HTTP cache), so the page left behind would
// come back in the new language. Before any switch navigates (captured, so every path counts: the turn, reduced motion,
// the signed-in form), the entry it leaves names its own language (?culture= is valid on every page, canonical to bare).
function initLanguageBack() {
    document.addEventListener("click", (e) => {
        if (!e.target.closest?.("[data-action='lang']") || e.button || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
        const named = addressNamingLanguage(location.href, root.lang.split("-")[0]);
        if (named) history.replaceState(history.state, "", named);
    }, true);
}

function initPageTurn() {
    if (!$("[data-turn-word]")) return;
    const preload = (e) => {
        const control = e.target.closest?.("[data-turn-word]");
        if (control) loadPageTurn().then((m) => m?.preloadWord(control.dataset.turnWord));
    };
    for (const type of ["pointerover", "focusin", "touchstart", "pointerdown"]) document.addEventListener(type, preload, { passive: true });
    // The language switch: covered on this page, finished on the next. A modified click (new tab) is left to the browser.
    document.addEventListener("click", async (e) => {
        const control = e.target.closest("[data-action='lang']");
        if (!control) return;
        if (turnBusy) { e.preventDefault(); return; }
        if (e.button || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey || turnReduced.matches) return;
        e.preventDefault();
        let went = false;
        const form = control.form;
        const go = () => {
            if (went) return;
            went = true;
            // Signed in: the form's POST carries the antiforgery token and saves the email language too.
            if (form) form.submit(); else window.location.assign(control.href);
        };
        lockSwitches(true);
        const turn = await pageTurnWithin(TURN_DECIDE_MS);
        const done = () => { lockSwitches(false); control.focus({ preventScroll: true }); };
        const covered = turn
            ? await turn.coverForLanguage(control, control.dataset.turnWord, control.dataset.turnTo, e.detail === 0, go, done).catch(() => false)
            : false;
        if (!covered) {
            // Nothing covers the page, so nothing would unlock it if the navigation is cancelled or fails.
            go();
            lockSwitches(false);
        }
    });
    // A page restored from the back-forward cache was frozen mid-switch: whatever path it took, unlock both switches.
    window.addEventListener("pageshow", (e) => { if (e.persisted && turnBusy) lockSwitches(false); });
}

// ---------- Theme ----------
// data-theme is absent while following the system, so the next theme is decided from the effective one.
function initTheme() {
    const mq = window.matchMedia("(prefers-color-scheme: dark)");
    const effective = () => root.dataset.theme || (mq.matches ? "dark" : "light");
    const sync = () => {
        const eff = effective();
        root.dataset.themeEffective = eff;
        $$("[data-action='theme']").forEach((b) => b.setAttribute("aria-pressed", String(eff === "dark")));
        // Browser bar colour follows a saved choice too, not only the system theme the meta media queries see.
        // Read the colour only then: asking for a computed style at start makes the browser style the whole page early.
        if (!root.dataset.theme) return;
        // After the next paint: reading a computed style inside the click (and inside the transition's update) makes the
        // browser restyle the whole page early, in the interaction's own task.
        // Only the latest request runs: an earlier pending frame/timer is cancelled first.
        scheduleBarColour();
    };
    let barFrame = 0;
    let barTimer = 0;
    const scheduleBarColour = () => {
        cancelAnimationFrame(barFrame);
        clearTimeout(barTimer);
        barFrame = requestAnimationFrame(() => {
            barTimer = setTimeout(() => {
                const bg = getComputedStyle(root).getPropertyValue("--bg").trim();
                if (bg) $$('meta[name="theme-color"]').forEach((m) => m.setAttribute("content", bg));
            });
        });
    };
    // A hidden tab never runs the frame; when it is shown again, apply the colour of the current theme.
    document.addEventListener("visibilitychange", () => {
        if (!document.hidden && root.dataset.theme) scheduleBarColour();
    });
    document.addEventListener("click", async (e) => {
        const button = e.target.closest("[data-action='theme']");
        if (!button) return;
        if (turnBusy) return; // a page turn is running: the switches are locked
        const next = nextTheme(root.dataset.theme, mq.matches);
        const apply = () => { root.dataset.theme = next; store.set("theme", next); sync(); };
        // Public pages: the page turn (Scripts/page-turn/), when it is ready within 120ms of the press. Otherwise, and on
        // every other page, the next theme grows from the pressed button as a soft circle (theme-transition.js); reduced
        // motion switches at once.
        if (!button.hasAttribute("data-turn-word") || turnReduced.matches) { switchTheme(next, apply, button); return; }
        const id = turnGate.begin();
        lockSwitches(true);
        const turn = await pageTurnWithin(TURN_DECIDE_MS);
        if (!turn) { lockSwitches(false); switchTheme(next, apply, button); return; }
        if (!(await turnGate.turn(id))) { lockSwitches(false); return; }
        const finished = turn.runThemeTurn(button, button.dataset.turnWord, next, apply, warmTheme)
            .then((ran) => { if (!ran) switchTheme(next, apply, button); })
            .catch((err) => console.error(`[Madarik] page turn failed: ${err}`, err));
        turnGate.track({ finished });
        await finished;
        lockSwitches(false);
        button.focus({ preventScroll: true });
    });
    // Hovering or focusing the toggle starts loading the other theme's home photos, so the switch rarely has to wait for them.
    const warmOther = (e) => {
        if (e.target.closest?.("[data-action='theme']")) warmTheme(nextTheme(root.dataset.theme, mq.matches));
    };
    document.addEventListener("pointerover", warmOther, { passive: true });
    document.addEventListener("focusin", warmOther);
    mq.addEventListener("change", sync);
    sync();
}

// ---------- Drawers ----------
// A drawer is any [data-drawer] panel (or the dashboard #sidebar) opened by [data-drawer-open="<id>"].
// It closes with [data-drawer-close], the scrim, or Escape; focus moves in, is trapped, and returns to the opener.
function initDrawers() {
    const scrim = $("[data-scrim]");
    const mobile = window.matchMedia("(max-width: 900px)");
    let panel = null;
    let opener = null;

    const focusable = () => $$("a[href], button:not([disabled]), input, [tabindex]:not([tabindex='-1'])", panel).filter((el) => el.offsetParent !== null);

    const close = (restoreFocus = true) => {
        if (!panel) return;
        panel.dataset.open = "false";
        // A drawer is only a modal dialog while it is open (on desktop the sidebar is plain navigation).
        panel.removeAttribute("role");
        panel.removeAttribute("aria-modal");
        scrim?.setAttribute("data-show", "false");
        opener?.setAttribute("aria-expanded", "false");
        root.classList.remove("drawer-lock");
        window.__cx?.lenis?.start();
        if (restoreFocus) opener?.focus();
        panel = null;
        opener = null;
    };
    const open = (target, trigger) => {
        if (panel) close(false);
        panel = target;
        opener = trigger;
        panel.dataset.open = "true";
        panel.setAttribute("role", "dialog");
        panel.setAttribute("aria-modal", "true");
        scrim?.setAttribute("data-show", "true");
        trigger.setAttribute("aria-expanded", "true");
        root.classList.add("drawer-lock");
        window.__cx?.lenis?.stop();
        (focusable()[0] || panel).focus();
    };

    document.addEventListener("click", (e) => {
        const trigger = e.target.closest("[data-drawer-open]");
        if (trigger) {
            const target = document.getElementById(trigger.dataset.drawerOpen);
            if (target) open(target, trigger);
            return;
        }
        if (e.target.closest("[data-drawer-close]") || e.target.closest("[data-scrim]")) close();
    });
    document.addEventListener("keydown", (e) => {
        if (!panel) return;
        if (e.key === "Escape") { close(); return; }
        if (e.key !== "Tab") return;
        const items = focusable();
        if (!items.length) return;
        const first = items[0];
        const last = items[items.length - 1];
        if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus(); }
        else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
    });
    // Growing past the drawer breakpoint (rotation, resize) must not leave the page locked.
    const widths = [window.matchMedia("(min-width: 861px)"), mobile];
    widths.forEach((m) => m.addEventListener("change", () => { if (panel && (panel.id === "sidebar" ? !mobile.matches : widths[0].matches)) close(false); }));
}

// ---------- Dashboard sidebar: collapse + tooltips ----------
function initSidebar() {
    const sidebar = $("#sidebar");
    const collapseBtn = $("[data-action='collapse']");
    if (!sidebar || !collapseBtn) return;

    const isCollapsed = () => root.dataset.sidebar === "collapsed";
    const reflect = () => {
        const c = isCollapsed();
        collapseBtn.setAttribute("aria-expanded", String(!c));
        collapseBtn.setAttribute("aria-label", c ? collapseBtn.dataset.labelExpand : collapseBtn.dataset.labelCollapse);
    };
    reflect(); // boot.js already applied the saved state before first paint
    collapseBtn.addEventListener("click", () => {
        if (isCollapsed()) { delete root.dataset.sidebar; store.set("sidebar", "open"); }
        else { root.dataset.sidebar = "collapsed"; store.set("sidebar", "collapsed"); }
        reflect();
    });

    // One shared tooltip, position: fixed so the sidebar's overflow never clips it. Hover and keyboard focus, RTL-aware.
    // aria-hidden: the link's accessible name already comes from its visually-hidden .side-label.
    const tip = document.createElement("div");
    tip.className = "tip";
    tip.setAttribute("aria-hidden", "true");
    document.body.appendChild(tip);
    const wide = window.matchMedia("(min-width: 901px)");
    let timer = 0;
    const textOf = (el) => (el.querySelector(".side-label")?.textContent || el.getAttribute("aria-label") || "").trim();
    const show = (el, delay) => {
        clearTimeout(timer);
        if (!isCollapsed() || !wide.matches) return;
        const text = textOf(el);
        if (!text) return;
        timer = setTimeout(() => {
            tip.textContent = text;
            const r = el.getBoundingClientRect();
            const gap = 8;
            const x = root.dir === "rtl" ? r.left - gap - tip.offsetWidth : r.right + gap;
            tip.style.left = `${Math.round(x)}px`;
            tip.style.top = `${Math.round(r.top + r.height / 2 - tip.offsetHeight / 2)}px`;
            tip.setAttribute("data-show", "true");
        }, delay);
    };
    const hide = () => { clearTimeout(timer); tip.setAttribute("data-show", "false"); };

    $$(".side-item, [data-action='collapse']", sidebar).forEach((el) => {
        el.addEventListener("mouseenter", () => show(el, 200));
        el.addEventListener("mouseleave", hide);
        el.addEventListener("focus", () => { if (el.matches(":focus-visible")) show(el, 0); });
        el.addEventListener("blur", hide);
    });
    collapseBtn.addEventListener("click", hide);
    sidebar.addEventListener("scroll", hide, { passive: true, capture: true });
    window.addEventListener("resize", hide);
    document.addEventListener("keydown", (e) => { if (e.key === "Escape") hide(); });
}

// ---------- Tables: below 640px the CSS turns rows into cards and prints each cell's column name before its value ----------
// The names come from the table's own header cells (already localized by the server), so no strings live in the script.
function initTables() {
    $$("table.table").forEach((table) => {
        const heads = $$("thead th", table).map((th) => (th.querySelector(".sr-only") ? "" : th.textContent.trim()));
        $$("tbody tr", table).forEach((row) => {
            Array.from(row.cells).forEach((cell, i) => {
                if (cell.colSpan > 1 || cell.hasAttribute("data-label")) return;
                if (heads[i]) cell.setAttribute("data-label", heads[i]);
            });
        });
    });
}

// ---------- Row menus: [popover].menu opened by a [popovertarget] button ----------
// A disclosure (no role=menu: it may hold a form with a field, which the menu pattern does not allow). The browser does
// the opening, light dismiss, Escape and focus return; Tab walks the items. This places the popover under its button
// (aligned to the button's inline-end edge, flipped upward at the bottom of the window) as it opens, then puts focus on the
// first item. CSS keeps it invisible until it is placed, so there is no first-frame jump.
function initRowMenus() {
    if (!("popover" in HTMLElement.prototype)) return;
    document.addEventListener("toggle", (e) => {
        const menu = e.target;
        if (!(menu instanceof HTMLElement) || !menu.matches("[popover].menu")) return;
        if (e.newState !== "open") { delete menu.dataset.placed; return; }
        const invoker = document.querySelector(`[popovertarget="${menu.id}"]`);
        if (!invoker) { menu.dataset.placed = "1"; return; }
        const r = invoker.getBoundingClientRect();
        const gap = 4;
        const margin = 8;
        const w = menu.offsetWidth;
        const h = menu.offsetHeight;
        let left = root.dir === "rtl" ? r.left : r.right - w;
        left = Math.max(margin, Math.min(left, window.innerWidth - w - margin));
        let top = r.bottom + gap;
        if (top + h > window.innerHeight - margin && r.top - gap - h > margin) top = r.top - gap - h;
        menu.style.left = `${Math.round(left)}px`;
        menu.style.top = `${Math.round(top)}px`;
        menu.dataset.placed = "1";
        // preventScroll: focusing the first item must not scroll the page (a scroll closes the menu below).
        $(".menu__item:not(:disabled):not([aria-disabled='true'])", menu)?.focus({ preventScroll: true });
    }, true);
    // Scrolling or resizing moves the button away from a menu that is still open: close it instead of leaving it adrift.
    const closeOpen = () => $$("[popover].menu:popover-open").forEach((m) => m.hidePopover());
    window.addEventListener("resize", closeOpen);
    window.addEventListener("scroll", closeOpen, { passive: true });
}

// ---------- Panel tabs: [data-tabs] with role=tab buttons and role=tabpanel panels ----------
// The server renders every panel (so nothing is missing without script); this hides the inactive ones, keeps the choice in
// the URL hash and cross-fades the switch with a same-document view transition unless motion is reduced.
function initTabs() {
    $$("[data-tabs]").forEach((group) => {
        const tabs = $$("[role=tab]", group);
        const panels = tabs.map((t) => document.getElementById(t.getAttribute("aria-controls")));
        if (tabs.length < 2 || panels.some((p) => !p)) return;
        const list = tabs[0].closest("[role=tablist]");
        const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");
        const apply = (index) => {
            tabs.forEach((t, i) => {
                t.setAttribute("aria-selected", String(i === index));
                t.tabIndex = i === index ? 0 : -1;
                panels[i].hidden = i !== index;
            });
        };
        const select = (index, { focus = false, remember = true } = {}) => {
            const change = () => apply(index);
            withTransition(change, { reduced: reduced.matches });
            if (focus) tabs[index].focus();
            if (remember) history.replaceState(null, "", `#${tabs[index].dataset.tab}`);
        };
        // Other scripts (the N shortcut) ask for a tab by name; it switches at once, with no transition, so the caller can focus right after.
        group.addEventListener("tabs:select", (e) => {
            const i = tabs.findIndex((t) => t.dataset.tab === e.detail?.tab);
            if (i >= 0) { apply(i); history.replaceState(null, "", `#${tabs[i].dataset.tab}`); }
        });
        const tabNames = tabs.map((t) => t.dataset.tab);
        const fromHash = tabFromHash(tabNames, location.hash);
        apply(fromHash >= 0 ? fromHash : 0);
        list.hidden = false;
        tabs.forEach((t, i) => t.addEventListener("click", () => select(i)));
        list.addEventListener("keydown", (e) => {
            const at = tabs.indexOf(document.activeElement);
            if (at < 0) return;
            const to = tabTarget(e.key, at, tabs.length, root.dir === "rtl");
            if (to === null) return;
            e.preventDefault();
            select(to, { focus: true });
        });
        window.addEventListener("hashchange", () => {
            const i = tabFromHash(tabNames, location.hash);
            if (i >= 0) select(i, { remember: false });
        });
        // The tabs answer clicks and keys from here on: tests (and anything else that drives them) wait for this.
        group.dataset.ready = "true";
    });
}

// ---------- Scrollable table wraps: keyboard reachable only while they actually scroll ----------
// A .table-wrap that scrolls sideways gets tabindex=0 and role=region, so keyboard users can scroll it. One that fits
// gets no extra tab stop. Its name is "Table: <panel name>" (Table_ScrollRegion via _UiStrings), never the panel's own
// name: the panel is usually a labelled <section>, i.e. a region landmark already, and two landmarks must not share a name.
function initScrollableTables() {
    const wraps = $$(".table-wrap");
    if (!wraps.length) return;
    const format = document.getElementById("uiStrings")?.dataset.tableRegion || "{0}";
    const text = (el) => (el?.textContent || "").replace(/\s+/g, " ").trim();
    const name = (wrap) => {
        const panel = wrap.closest(".panel, section, article");
        const by = panel?.getAttribute("aria-labelledby");
        const base = by ? by.split(/\s+/).map((id) => text(document.getElementById(id))).join(" ").trim()
            : panel?.getAttribute("aria-label") || text(panel?.querySelector("h2, h3")) || text(wrap.querySelector("caption"));
        return base ? format.replace("{0}", base) : null;
    };
    const sync = (wrap) => {
        const scrolls = wrap.scrollWidth > wrap.clientWidth + 1;
        if (scrolls && !wrap.hasAttribute("tabindex")) {
            const label = name(wrap);
            if (!label) return;
            wrap.tabIndex = 0;
            wrap.setAttribute("role", "region");
            wrap.setAttribute("aria-label", label);
            wrap.dataset.scrollFocus = "1";
        } else if (!scrolls && wrap.dataset.scrollFocus) {
            wrap.removeAttribute("tabindex");
            wrap.removeAttribute("role");
            wrap.removeAttribute("aria-label");
            delete wrap.dataset.scrollFocus;
        }
    };
    const ro = new ResizeObserver((entries) => entries.forEach((e) => sync(e.target.closest(".table-wrap") || e.target)));
    // No measuring here: a ResizeObserver reports every element once when it starts observing, after the browser's own
    // layout. Reading scrollWidth in this start-up task made the browser style and lay out the whole page inside the script
    // (the largest task of a dashboard page on a slow phone), right after initTables had written the cell labels.
    wraps.forEach((w) => { ro.observe(w); const t = w.querySelector("table"); if (t) ro.observe(t); });
}

// ---------- Trend chart: arrow keys move between the day columns ([data-trend-col]) ----------
function initTrendKeys() {
    document.addEventListener("keydown", (e) => {
        const col = e.target.closest?.("[data-trend-col]");
        if (!col || !["ArrowLeft", "ArrowRight", "Home", "End"].includes(e.key)) return;
        const cols = $$("[data-trend-col]", col.parentElement);
        const step = root.dir === "rtl" ? -1 : 1;
        const at = cols.indexOf(col);
        const to = e.key === "Home" ? 0 : e.key === "End" ? cols.length - 1 : at + (e.key === "ArrowRight" ? step : -step);
        if (to < 0 || to >= cols.length) return;
        e.preventDefault();
        // Roving tabindex: one tab stop for the whole chart, the arrows move it.
        cols.forEach((c, i) => { c.tabIndex = i === to ? 0 : -1; });
        cols[to].focus();
    });
}

// ---------- Print button (invoice): [data-print] ----------
function initPrint() {
    document.addEventListener("click", (e) => {
        if (e.target.closest("[data-print]")) window.print();
    });
}

// ---------- Dashboard command palette (Ctrl/Cmd + K) ----------
// Lists the sidebar links plus [data-palette-extra] links. Items are built as DOM nodes (textContent), never innerHTML.
function initPalette() {
    const dialog = $("#commandPaletteDialog");
    const input = $("#commandPaletteSearchInput");
    const list = $("#commandPaletteResultsList");
    if (!dialog || !input || !list) return;

    const items = $$("#workspaceNavLinks a, [data-palette-extra] a").map((a) => ({
        title: (a.querySelector(".side-label")?.textContent || a.textContent).trim(),
        key: `${a.dataset.cmdLabel || ""} ${a.textContent}`.toLowerCase(),
        href: a.getAttribute("href") || "/"
    }));

    // A combobox (WAI-ARIA 1.2): focus stays in the input, ArrowUp/ArrowDown move the active option
    // (aria-activedescendant + aria-selected), Enter opens the active one, not always the first.
    let active = 0;
    const options = () => $$("[role=option]", list);
    const select = (index) => {
        const all = options();
        if (!all.length) { input.setAttribute("aria-activedescendant", ""); return; }
        active = wrapIndex(index, all.length);
        all.forEach((li, i) => li.setAttribute("aria-selected", String(i === active)));
        input.setAttribute("aria-activedescendant", all[active].id);
        all[active].scrollIntoView({ block: "nearest" });
    };
    const render = () => {
        const matches = paletteMatches(items, input.value);
        if (!matches.length) {
            const li = document.createElement("li");
            li.className = "palette__empty";
            li.setAttribute("role", "presentation");
            li.textContent = list.dataset.emptyLabel || "";
            list.replaceChildren(li);
            select(0);
            return;
        }
        list.replaceChildren(...matches.map((it, i) => {
            const li = document.createElement("li");
            li.id = `palette-option-${i}`;
            li.setAttribute("role", "option");
            const a = document.createElement("a");
            a.href = it.href;
            a.tabIndex = -1;
            a.textContent = it.title;
            li.appendChild(a);
            return li;
        }));
        select(0);
    };
    const open = () => {
        input.value = "";
        render();
        dialog.showModal();
        input.focus();
    };

    $("[data-palette-open]")?.addEventListener("click", open);
    $("#closeCommandPaletteBtn")?.addEventListener("click", () => dialog.close());
    input.addEventListener("input", render);
    input.addEventListener("keydown", (e) => {
        if (e.key === "ArrowDown" || e.key === "ArrowUp") {
            e.preventDefault();
            select(active + (e.key === "ArrowDown" ? 1 : -1));
            return;
        }
        if (e.key !== "Enter") return;
        e.preventDefault();
        const link = $("a", options()[active] ?? list);
        if (link) window.location.href = link.href;
    });
    window.addEventListener("keydown", (e) => {
        if (!(e.ctrlKey || e.metaKey) || shortcutKey(e) !== "k") return;
        // Not over another open dialog (a delete confirmation): the palette would stack on it and take its focus.
        if (!dialog.open && $$("dialog[open]").length) return;
        e.preventDefault();
        if (dialog.open) dialog.close(); else open();
    });
    dialog.dataset.ready = "true"; // Ctrl+K is listened for from here on
}

// ---------- Admin status badge: polls /healthz every minute ----------
function initTelemetry() {
    const badge = $("[data-telemetry]");
    if (!badge) return;
    const text = $("[data-telemetry-text]", badge);
    const dot = $("[data-telemetry-dot]", badge);
    const poll = async () => {
        try {
            const res = await fetch("/healthz", { headers: { Accept: "application/json" } });
            if (!res.ok) throw new Error(String(res.status));
            const data = await res.json();
            // Signed out (or the session expired): the endpoint is admin-only, so show the offline label rather than "undefined".
            if (typeof data.dbLatencyMs !== "number") throw new Error("no detail");
            // A word in the page language; the figures (database ms, memory MB) stay in the tooltip for whoever wants them.
            const healthy = data.status === "Healthy";
            text.textContent = (healthy ? badge.dataset.okLabel : badge.dataset.slowLabel) || "";
            badge.title = `${badge.dataset.detailLabel || ""} ${data.dbLatencyMs} ms · ${data.managedMemoryMb} MB`;
            dot.dataset.state = healthy ? "ok" : "warn";
        } catch {
            text.textContent = badge.dataset.offlineLabel || "";
            dot.dataset.state = "down";
        }
    };
    // Only while the tab is visible: an unattended tab must not keep renewing the admin's sliding session cookie forever.
    const visible = () => document.visibilityState === "visible";
    poll();
    setInterval(() => { if (visible()) poll(); }, 60000);
    document.addEventListener("visibilitychange", () => { if (visible()) poll(); });
}

/**
 * Runs fn once the first frame is on screen (or after 200ms in a tab that is not painting). For work that reads layout
 * (scroll position, sizes) or that nobody can use before they see the page: done at start, it would make the browser lay
 * the whole page out inside the script's own task, one long task instead of two short ones.
 */
export function afterFirstPaint(fn) {
    let done = false;
    const run = () => {
        if (done) return;
        done = true;
        fn();
    };
    requestAnimationFrame(() => setTimeout(run, 0));
    setTimeout(run, 200);
}

// One failing part must not stop the others: each starts on its own and reports itself as [Madarik] <name> failed.
const safe = (name, fn) => {
    try {
        fn();
    } catch (err) {
        console.error(`[Madarik] ${name} failed: ${err}`, err);
    }
};

/** What the page needs before it is shown: the state of the theme button, the sidebar, the tables and the tabs. */
export function initShell() {
    safe("initTheme", initTheme);
    safe("initLanguageBack", initLanguageBack);
    safe("initPageTurn", initPageTurn);
    safe("initDrawers", initDrawers);
    safe("initSidebar", initSidebar);
    safe("initTables", initTables);
    safe("initRowMenus", initRowMenus);
    safe("initTabs", initTabs);
    safe("initTrendKeys", initTrendKeys);
    safe("initScrollableTables", initScrollableTables);
    safe("initPrint", initPrint);
}

/** After the first frame: the header reads the scroll position; the palette and the status badge wait for the user. */
export function initShellAfterPaint() {
    safe("initPalette", initPalette);
    safe("initTelemetry", initTelemetry);
    safe("initSiteHeader", initSiteHeader);
}
