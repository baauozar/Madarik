// Field validation for .field components: checks on blur, then re-checks while typing once a field is invalid.
// On submit the first invalid field is focused and the request is not sent. Messages come from data-msg-* on the control
// (rendered from resx), so they follow the page language, not the browser's. Server errors render in the same slot and stay until the user edits.
// Also: show/hide password buttons. Without this script the browser's own validation still works (no novalidate in the markup).
const $$ = (s, c = document) => Array.from(c.querySelectorAll(s));

// Fallbacks for states without a data-msg-* on the control (layouts render #validationStrings from resx).
const pageMessages = () => document.getElementById("validationStrings")?.dataset ?? {};
const fill = (text, value) => (text ? text.replace("{0}", value) : "");

// A field with data-match="<other id>" (a confirm-password box) must hold the same text as that field.
const mismatch = (el) => Boolean(el.dataset.match) && el.value !== document.getElementById(el.dataset.match)?.value;

export const messageFor = (el, page = pageMessages()) => {
    const v = el.validity;
    const d = el.dataset;
    const pick = (...texts) => texts.find(Boolean) || page.invalid || el.validationMessage;
    // A read-only field is exempt from the browser's required check, so an empty one is "missing" here (the coupon code, filled by a button).
    if (v.valueMissing || (el.readOnly && el.required && !el.value.trim())) return pick(d.msgRequired, page.required);
    if (mismatch(el)) return pick(d.msgMatch);
    // A type mismatch is an email or a link: each gets its own message (a bad link used to ask for an email address).
    if (v.typeMismatch) return el.type === "url" ? pick(d.msgUrl, page.url) : pick(d.msgEmail, page.email);
    if (v.patternMismatch) return pick(d.msgPattern);
    if (v.tooShort) return pick(d.msgMinlength, fill(page.minlength, el.minLength));
    if (v.tooLong) return pick(d.msgMaxlength, fill(page.maxlength, el.maxLength));
    if (v.rangeUnderflow) return pick(d.msgRange, fill(page.rangeMin, el.min));
    if (v.rangeOverflow) return pick(d.msgRange, fill(page.rangeMax, el.max));
    // badInput (letters in a number field), stepMismatch and anything newer: one page-language message.
    return pick();
};

const setState = (field, el, message) => {
    const text = field.querySelector("[data-error-text]");
    const invalid = Boolean(message);
    field.dataset.invalid = invalid ? "true" : "false";
    el.setAttribute("aria-invalid", invalid ? "true" : "false");
    if (text) text.textContent = message || "";
};

const check = (el) => {
    const field = el.closest("[data-field]");
    if (!field || el.disabled || el.type === "hidden") return true;
    if (el.offsetParent === null) return true; // hidden section (e.g. the instructor dossier): nothing to validate
    const emptyReadOnly = el.readOnly && el.required && !el.value.trim();
    const ok = el.checkValidity() && !mismatch(el) && !emptyReadOnly;
    setState(field, el, ok ? "" : messageFor(el));
    return ok;
};

// After a failed post the server re-renders the page: focus its error summary (role="alert", tabindex="-1") so keyboard and
// screen-reader users start at the reason, or else the first field the server marked invalid.
/** Focuses the error summary, or else the first field the server refused, inside root (a reopened dialog, or the page). */
export function focusServerErrors(root = document) {
    const summary = root.querySelector("[data-error-summary]");
    if (summary && summary.textContent.trim()) {
        summary.focus();
        return true;
    }
    const field = root.querySelector('[data-field][data-server="true"] :is(input, textarea, select)');
    field?.focus();
    return Boolean(field);
}

/**
 * A note that belongs to one choice of a select: data-show-when="<select id>=<value>" is hidden unless that select holds that
 * value (the contact form's refund policy under the "Refund" topic). The server renders the right state first; this keeps it live.
 */
function initShowWhen() {
    const sync = () => $$("[data-show-when]").forEach((note) => {
        const [id, value] = note.dataset.showWhen.split("=");
        const control = document.getElementById(id);
        if (control) note.hidden = control.value !== value;
    });
    document.addEventListener("change", (e) => {
        if (e.target.matches?.("select")) sync();
    });
    sync();
}

export function initForms() {
    $$("form").forEach((form) => {
        if (form.querySelector("[data-field]")) form.noValidate = true; // our messages replace the browser bubbles
    });

    document.addEventListener("focusout", (e) => {
        const el = e.target;
        // Leaving a password field from its show/hide button (Tab, Tab) is leaving the field: check the password then.
        if (el.matches?.("[data-reveal-toggle]")) {
            const field = el.closest("[data-field]");
            const input = field?.querySelector("input");
            if (input && !field.contains(e.relatedTarget) && !(field.hasAttribute("data-server") && !input.dataset.touched)) check(input);
            return;
        }
        if (!el.matches?.("[data-field] :is(input, textarea, select)")) return;
        const field = el.closest("[data-field]");
        if (field?.hasAttribute("data-server") && !el.dataset.touched) return; // keep the server's message until the user edits
        // Moving to this field's own show/hide button is not leaving the field: no "required" error under the eye click.
        if (e.relatedTarget?.matches?.("[data-reveal-toggle]") && field?.contains(e.relatedTarget)) return;
        check(el);
    });
    document.addEventListener("input", (e) => {
        const el = e.target;
        if (!el.matches?.("[data-field] :is(input, textarea, select)")) return;
        el.dataset.touched = "1";
        const field = el.closest("[data-field]");
        if (field?.dataset.invalid === "true") check(el); // live-correct once invalid, including server-side errors
        // Editing the first password re-checks a confirm box that already has text.
        if (el.id) $$(`[data-match="${el.id}"]`).forEach((other) => { if (other.value) check(other); });
    });

    // Capture phase: runs before a form's own submit handler (Alpine submitOnce) and stops it when something is invalid.
    document.addEventListener("submit", (e) => {
        const form = e.target;
        if (!(form instanceof HTMLFormElement) || !form.noValidate) return;
        const controls = $$("[data-field] :is(input, textarea, select)", form);
        let first = null;
        controls.forEach((el) => { if (!check(el) && !first) first = el; });
        if (first) {
            e.preventDefault();
            e.stopPropagation();
            first.focus();
        }
    }, true);

    focusServerErrors();
    initShowWhen();

    document.addEventListener("click", (e) => {
        const btn = e.target.closest("[data-reveal-toggle]");
        if (!btn) return;
        const input = document.getElementById(btn.getAttribute("aria-controls"));
        if (!input) return;
        const show = input.type === "password";
        input.type = show ? "text" : "password";
        // One name ("Show password") and a pressed state: swapping the name too was read as "Hide password, pressed".
        btn.setAttribute("aria-pressed", String(show));
    });

    // Back/forward restores the page from memory: a password must not come back readable.
    window.addEventListener("pagehide", () => {
        $$("[data-reveal-toggle][aria-pressed='true']").forEach((btn) => {
            const input = document.getElementById(btn.getAttribute("aria-controls"));
            if (input) input.type = "password";
            btn.setAttribute("aria-pressed", "false");
        });
    });
}
