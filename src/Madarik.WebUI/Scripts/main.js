// Every feature starts independently: if one throws, the others still run, and content is never left hidden.
import { initMotion } from "./motion.js";
import { afterFirstPaint, initShell, initShellAfterPaint } from "./shell.js";
import { initEnrolButtons } from "./course-page.js";
import { initSaveCourses } from "./save-courses.js";
import { initReportDialog } from "./report-dialog.js";
import { initPublicBell } from "./public-bell.js";
import { initArticleContents } from "./article-page.js";
import { focusServerErrors, initForms } from "./forms.js";
import { embedUrl } from "./embed-url.js";
import { fontsSettled, startLazyPart } from "./lazy-part.js";

const safe = (name, fn) => {
    try {
        fn();
    } catch (err) {
        console.error(`[Madarik] ${name} failed: ${err}`, err);
    }
};

window.addEventListener("error", (e) => console.warn("[UI Boundary]:", e.message));
window.addEventListener("unhandledrejection", (e) => console.warn("[Async Boundary]:", e.reason));

// A trigger can name what it deletes: data-confirm-title / -body / -label replace the dialog's generic words for this one
// opening (textContent only), and the returned function puts the generic words back when the dialog closes.
function setConfirmWords(dialog, trigger) {
    const slots = [
        ["confirmTitle", "[data-confirm-title-text]"],
        ["confirmBody", "[data-confirm-body-text]"],
        ["confirmLabel", "[data-confirm-label-text]"]
    ];
    const saved = [];
    for (const [key, selector] of slots) {
        const el = dialog.querySelector(selector);
        const text = trigger.dataset[key];
        if (!el || !text) continue;
        saved.push([el, el.textContent]);
        el.textContent = text;
    }
    return () => saved.forEach(([el, text]) => { el.textContent = text; });
}

// ---------- 2. Delegated click & change actions ----------
// Destructive forms: [data-confirm-submit] opens #globalConfirmDialog, [data-confirm-proceed] submits the pending form.
function initDelegatedUiActions() {
    let pendingConfirmForm = null;
    let pendingConfirmTrigger = null;

    document.addEventListener("click", (e) => {
        // a) Open native <dialog> ONLY when data-dialog-open has a non-empty ID
        const openBtn = e.target.closest("[data-dialog-open]");
        if (openBtn) {
            const id = openBtn.getAttribute("data-dialog-open");
            if (id && id.trim().length > 0) {
                e.preventDefault();
                const dlg = document.getElementById(id.trim());
                // Opened from a row menu: close the menu, and give focus back to that row's "More actions" button afterwards.
                const menu = openBtn.closest("[popover].menu");
                const returnTo = menu ? document.querySelector(`[popovertarget="${menu.id}"]`) : openBtn;
                if (menu?.matches(":popover-open")) menu.hidePopover();
                if (dlg && typeof dlg.showModal === "function") {
                    dlg.addEventListener("close", () => returnTo?.focus(), { once: true });
                    dlg.showModal();
                }
                return;
            }
        }

        // a2) Free-preview lecture player (Course details page)
        const previewBtn = e.target.closest("[data-preview-src]");
        if (previewBtn) {
            e.preventDefault();
            const dlg = document.getElementById("lecturePreviewDialog");
            const frame = dlg?.querySelector("[data-preview-frame]");
            const heading = dlg?.querySelector("[data-preview-heading]");
            if (dlg && frame && typeof dlg.showModal === "function") {
                frame.src = embedUrl(previewBtn.getAttribute("data-preview-src")) ?? "about:blank";
                if (heading) heading.textContent = previewBtn.getAttribute("data-preview-title") || heading.textContent;
                dlg.addEventListener("close", () => { frame.src = "about:blank"; }, { once: true });
                dlg.showModal();
            }
            return;
        }

        // a3) Copy a value (error page trace id, ledger reference): once the clipboard has it, the label switches to its
        // data-copied-label and the icon to a check (data-done, one small pop in buttons.css) for two seconds.
        const copyBtn = e.target.closest("[data-copy]");
        if (copyBtn) {
            if (copyBtn.hasAttribute("data-done")) return;
            const label = copyBtn.querySelector("[data-copy-label]");
            const original = label?.textContent;
            const use = copyBtn.querySelector("svg use");
            const href = use?.getAttribute("href");
            navigator.clipboard?.writeText(copyBtn.getAttribute("data-copy") || "")?.then(() => {
                if (label) label.textContent = copyBtn.getAttribute("data-copied-label") || original;
                if (href) use.setAttribute("href", href.replace(/#.*$/, "#check"));
                copyBtn.setAttribute("data-done", "");
                setTimeout(() => {
                    if (label) label.textContent = original;
                    if (href) use.setAttribute("href", href);
                    copyBtn.removeAttribute("data-done");
                }, 2000);
            }).catch(() => { /* clipboard blocked: the id is selectable text */ });
            return;
        }

        // b) Close native <dialog> via data-dialog-close
        const closeBtn = e.target.closest("[data-dialog-close]");
        if (closeBtn) {
            e.preventDefault();
            const dlg = closeBtn.closest("dialog");
            if (dlg && typeof dlg.close === "function") dlg.close();
            return;
        }

        // c) Confirm destructive form submission via data-confirm-submit
        const confirmTrigger = e.target.closest("[data-confirm-submit]");
        // .form also finds a form named by the button's form="" attribute (the curriculum builder's single #builderPost).
        if (confirmTrigger?.form) {
            e.preventDefault();
            pendingConfirmForm = confirmTrigger.form;
            pendingConfirmTrigger = confirmTrigger;
            const dlg = document.getElementById("globalConfirmDialog");
            // An item of a row menu disappears when the menu closes: focus goes back to that row's "More actions" button.
            const menu = confirmTrigger.closest("[popover].menu");
            const returnTo = menu ? document.querySelector(`[popovertarget="${menu.id}"]`) : confirmTrigger;
            if (menu?.matches(":popover-open")) menu.hidePopover();
            if (dlg && typeof dlg.showModal === "function") {
                const restoreWords = setConfirmWords(dlg, confirmTrigger);
                dlg.addEventListener("close", () => {
                    restoreWords();
                    returnTo?.focus();
                }, { once: true });
                dlg.showModal();
            }
            return;
        }

        // d) Proceed with confirmed destructive form via data-confirm-proceed
        const proceedBtn = e.target.closest("[data-confirm-proceed]");
        if (proceedBtn) {
            // The "confirm" button was bound to Alpine (proceed), which does not know the pending form here, so the delete never happened
            e.preventDefault();
            proceedBtn.closest("dialog")?.close();
            const form = pendingConfirmForm;
            const trigger = pendingConfirmTrigger;
            pendingConfirmForm = null;
            pendingConfirmTrigger = null;
            // A button with its own formaction (the builder's deletes) must be the submitter, or its target is lost.
            if (form && trigger?.hasAttribute("formaction") && form.requestSubmit) form.requestSubmit(trigger);
            else if (form) HTMLFormElement.prototype.submit.call(form);
            return;
        }
    });
}

// Page-specific code (the classroom player, the rich-text editor, the Alpine components) is a separate chunk, fetched only where it is used.
function loadWhen(selector, name, load) {
    if (!document.querySelector(selector)) return;
    startLazyPart(name, load);
}

// ---------- Boot: each part independent ----------
function boot() {
    safe("shell", initShell);
    safe("forms", initForms);
    safe("motion", initMotion);
    loadWhen("[data-classroom]", "classroom", () => import("./classroom.js").then((m) => m.initClassroom()));
    loadWhen("[data-builder]", "builder", () => import("./builder.js").then((m) => m.initBuilder()));
    safe("ui-actions", initDelegatedUiActions);
    // A dialog form refused by the server comes back open, with what was typed and the errors under the fields. The
    // page-level focus ran while the dialog was still closed, and showModal() then focused its Close button: focus the
    // first error again, now that it can take focus.
    safe("reopen-dialog", () => {
        const dialog = document.querySelector("dialog[data-dialog-reopen=\"true\"]");
        if (!dialog) return;
        dialog.showModal();
        focusServerErrors(dialog);
    });
    loadWhen('textarea[data-editor]:not([data-editor=""])', "rich-editors", () => import("./editor.js").then((m) => m.initRichEditors()));
    // Parts that measure the page (header scroll state, the course page's two "Enrol" buttons) or wait for the user (the
    // palette, the status badge, the Alpine components) start after the first frame, so this task does not also pay for
    // the first layout. So does a page turn's end on a page boot.js covered, once the fonts in use settle (at most 520ms, the word and its hold; else it fades at 1.8s), but its chunk is asked for now, so it loads while the first frame is drawn.
    loadWhen(":root.turn-cover", "page-turn", () => Promise.all([import("./page-turn/page-turn.js"), new Promise(afterFirstPaint).then(() => fontsSettled(520))]).then(([m]) => m.turnAwayOnArrival()));
    afterFirstPaint(() => {
        safe("shell-after-paint", initShellAfterPaint);
        safe("course-page", initEnrolButtons);
        safe("save-courses", initSaveCourses);
        safe("report-dialog", initReportDialog);
        safe("public-bell", initPublicBell);
        safe("article-contents", initArticleContents);
        loadWhen("[data-human-check]", "human-check", () => import("./human-check.js").then((m) => m.initHumanCheck()));
        loadWhen("[x-data]", "components", () => import("./components.js").then((m) => m.startComponents()));
        document.documentElement.dataset.js = "ready"; // visible marker for debugging: <html data-js="ready">
    });
}

if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", boot, { once: true });
else boot();
