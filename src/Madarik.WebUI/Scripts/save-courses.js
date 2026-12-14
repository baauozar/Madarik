// "Save for later". Pages are cached and carry only the button: this fills in the pressed state after
// load, for a signed-in student, and posts the toggle with the antiforgery token the sign-out form already carries.
import { manageToast } from "./toast.js";
import { spriteUrl } from "./icon-sprite.js";

const token = () => document.querySelector('input[name="__RequestVerificationToken"]')?.value || "";

function setPressed(btn, pressed) {
    btn.setAttribute("aria-pressed", pressed ? "true" : "false");
    const name = pressed ? btn.dataset.labelRemove : btn.dataset.labelSave;
    if (name) btn.setAttribute("aria-label", name);
}

export function toast(message, type) {
    if (!message) return;
    let host = document.querySelector(".toast-host:not(.toast-host--top)");
    if (!host) {
        host = document.createElement("div");
        host.className = "toast-host";
        document.body.appendChild(host);
    }
    const card = document.createElement("div");
    card.className = "toast";
    card.dataset.type = type;
    card.setAttribute("role", type === "warning" ? "alert" : "status");
    const body = document.createElement("p");
    body.className = "toast__body";
    body.textContent = message;
    card.appendChild(body);
    host.appendChild(card);
    manageToast(card);
}

// Cards the live search draws afterwards call this too: it only touches buttons that are not filled in yet.
export async function fillSavedState(root = document) {
    const buttons = [...root.querySelectorAll("button[data-save]:not([data-save-ready])")];
    if (!buttons.length) return;
    let data = { saved: [], enrolled: [] };
    try {
        const res = await fetch("/saved-courses/ids", { headers: { Accept: "application/json" }, credentials: "same-origin" });
        if (res.ok) data = await res.json();
    } catch { /* the buttons stay "Save": pressing one still works */ }
    const saved = new Set(data.saved || []);
    const enrolled = new Set(data.enrolled || []);
    buttons.forEach((b) => {
        b.dataset.saveReady = "";
        // An enrolled course needs no "Save": the card already links to it.
        if (enrolled.has(b.dataset.save)) { b.hidden = true; return; }
        setPressed(b, saved.has(b.dataset.save));
    });
}

export function initSaveCourses() {
    if (!document.querySelector("button[data-save]")) return;
    fillSavedState();
    // One listener for every button, including cards added by the live search.
    document.addEventListener("click", async (e) => {
        const btn = e.target.closest?.("button[data-save]");
        if (!btn || btn.disabled) return;
        e.preventDefault();
        const wasPressed = btn.getAttribute("aria-pressed") === "true";
        btn.disabled = true;
        try {
            // A page opened with ?culture= (the English address, or the ar override) may have no matching language cookie:
            // the answer's text must follow the page, so the post carries it. A bare Arabic page sends none (Arabic is the default).
            const culture = new URLSearchParams(location.search).get("culture");
            const url = `/saved-courses/${encodeURIComponent(btn.dataset.save)}${wasPressed ? "/remove" : ""}${culture ? `?culture=${encodeURIComponent(culture)}` : ""}`;
            const res = await fetch(url, { method: "POST", headers: { RequestVerificationToken: token(), Accept: "application/json" }, credentials: "same-origin" });
            if (!res.ok) throw new Error(String(res.status));
            const data = await res.json();
            setPressed(btn, !!data.saved);
            toast(data.message, data.warning ? "warning" : "success");
        } catch (err) {
            console.error(err);
        } finally {
            btn.disabled = false;
        }
    });
}

// The live-search card template (catalog.js) builds the button from the grid's data attributes.
export function saveButtonHtml(grid, id, title) {
    const mode = grid.dataset.saveMode; // "in" signed-in, "out" visitor, absent: not offered
    if (!mode) return "";
    const name = (grid.dataset.saveName || "").replace("{0}", title);
    const esc = (v) => String(v ?? "").replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
    const ic = (n, c) => `<svg class="ic ic--sm ${c}" aria-hidden="true" focusable="false"><use href="${esc(spriteUrl())}#${n}"></use></svg>`;
    if (mode === "in") {
        return `<button type="button" class="save-btn" data-save="${esc(id)}" aria-pressed="false" aria-label="${esc(name)}" data-label-save="${esc(name)}" data-label-remove="${esc((grid.dataset.saveRemoveName || "").replace("{0}", title))}">${ic("bookmark", "off")}${ic("bookmark-check", "on")}</button>`;
    }
    return `<a class="save-btn" href="/account/login?returnUrl=${encodeURIComponent(location.pathname + location.search)}" aria-label="${esc(name)}" title="${esc(grid.dataset.saveSignin)}">${ic("bookmark", "off")}</a>`;
}
