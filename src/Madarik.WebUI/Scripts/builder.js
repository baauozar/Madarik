// The curriculum builder. The page holds no form: a click clones one <template> next to the thing it
// belongs to, one at a time (Esc or Cancel closes it and returns focus). Moves and deletes are plain buttons that submit
// #builderPost, so this file only deals with the forms, a refused form opening again and the "moved" marker.
const $ = (s, c = document) => c.querySelector(s);
const $$ = (s, c = document) => Array.from(c.querySelectorAll(s));

let current = null; // { form, opener, focusBack }

function closeMenus() {
    $$("[popover].menu:popover-open").forEach((m) => m.hidePopover());
}

function closeForm(restoreFocus) {
    if (!current) return;
    const { form, opener, focusBack } = current;
    form.remove();
    opener.setAttribute("aria-expanded", "false");
    current = null;
    if (restoreFocus && focusBack?.isConnected && focusBack.offsetParent !== null) focusBack.focus();
}

function showReasons(form, reasons) {
    const box = $("[data-form-errors]", form);
    if (!box || !reasons?.length) return;
    box.replaceChildren();
    const list = document.createElement("ul");
    for (const reason of reasons) {
        const item = document.createElement("li");
        item.textContent = reason;
        list.append(item);
    }
    box.append(list);
    box.hidden = false;
}

function openForm(button, reopen) {
    closeMenus();
    closeForm(false);
    const template = document.getElementById(`tpl-${button.dataset.form}`);
    const anchor = document.getElementById(button.dataset.anchor);
    if (!template || !anchor) return;

    const mode = button.dataset.mode || "add";
    const form = template.content.firstElementChild.cloneNode(true);
    form.id = "open-form";
    form.dataset.mode = mode;
    form.noValidate = true;
    form.action = button.dataset.post;

    // New lessons and sections bind through a prefix (Lecture.TitleEn); the edit forms post flat names.
    const prefix = mode === "add" ? template.dataset.prefixAdd : "";
    const nameOf = (flat) => (prefix ? `${prefix}.${flat}` : flat);
    if (prefix) {
        $$("[name]", form).forEach((el) => {
            if (el.name !== "__RequestVerificationToken") el.name = nameOf(el.name);
        });
    }
    // The target (which course, section or lesson) comes from where the form opened, never from a field.
    for (const [name, value] of Object.entries(JSON.parse(button.dataset.ctx || "{}"))) {
        const hidden = document.createElement("input");
        hidden.type = "hidden";
        hidden.name = name;
        hidden.value = value;
        form.append(hidden);
    }
    const control = (name) => form.elements.namedItem(name);
    for (const [key, value] of Object.entries(JSON.parse(button.dataset.fill || "{}"))) {
        const el = control(nameOf(key));
        if (!el) continue;
        if (el.type === "checkbox") el.checked = Boolean(value);
        else el.value = value ?? "";
    }
    if (reopen) {
        const typed = new Map(Object.entries(reopen.typed).map(([k, v]) => [k.toLowerCase(), v]));
        for (const el of Array.from(form.elements)) {
            if (!el.name || el.type === "hidden") continue;
            const value = typed.get(el.name.toLowerCase());
            if (el.type === "checkbox") el.checked = value !== undefined;
            else if (el.type === "radio") el.checked = value === el.value;
            else if (value !== undefined) el.value = value;
        }
        showReasons(form, reopen.reasons);
    }

    anchor.insertAdjacentElement(button.dataset.place || "afterend", form);
    const menu = button.closest("[popover].menu");
    const opener = menu ? $(`[popovertarget="${menu.id}"]`) : button;
    opener.setAttribute("aria-expanded", "true");
    current = { form, opener, focusBack: opener };

    $$("[data-close]", form).forEach((c) => c.addEventListener("click", () => closeForm(true)));
    form.addEventListener("keydown", (e) => {
        if (e.key !== "Escape") return;
        e.stopPropagation();
        closeForm(true);
    });
    const errors = $("[data-form-errors]:not([hidden])", form);
    const first = errors ?? $("input:not([type=hidden]):not([type=radio]), textarea", form);
    first?.focus({ preventScroll: true });
    form.scrollIntoView({ block: "nearest" });
}

// A refused post comes back with what was typed: open the same form again, in the same place.
function reopenRefused(root) {
    if (!root.dataset.reopen) return;
    // The server writes PascalCase (Kind, Mode, Owner, Typed, Reasons): read them by lower-cased name.
    const raw = JSON.parse(root.dataset.reopen);
    const state = { kind: raw.Kind ?? raw.kind, mode: raw.Mode ?? raw.mode, owner: raw.Owner ?? raw.owner ?? "", typed: raw.Typed ?? raw.typed ?? {}, reasons: raw.Reasons ?? raw.reasons ?? [] };
    const sameOwner = (b) => b.dataset.form === state.kind && (b.dataset.owner ?? "") === state.owner;
    // A quiz opened as the first question may come back for a section that has questions by now: match the kind and owner alone.
    const opener = $$("[data-form]").find((b) => sameOwner(b) && b.dataset.mode === state.mode) ?? $$("[data-form]").find(sameOwner);
    if (opener) openForm(opener, state);
}

// After a move the page shows the new order: mark the row once, say where it went and put focus back on its menu button.
function showMoved(root) {
    const id = new URLSearchParams(location.search).get("moved");
    if (!id) return;
    const row = document.getElementById(`r-${id}`) ?? document.getElementById(`h-${id}`);
    if (!row) return;
    const item = row.closest("li[data-id]");
    const position = Array.from(item.parentElement.children).indexOf(item) + 1;
    row.dataset.moved = "";
    setTimeout(() => row.removeAttribute("data-moved"), 1200);
    const live = $("#builderLive");
    if (live) live.textContent = root.dataset.movedText.replace("{0}", position);
    $(`[popovertarget="m-${id}"]`)?.focus({ preventScroll: true });
    row.scrollIntoView({ block: "nearest" });
    const url = new URL(location.href);
    url.searchParams.delete("moved");
    history.replaceState(null, "", url);
}

// After a save the page is new and focus sits on the body: put it back where the person was working (?focus=<element id>), then
// drop the marker from the address.
function restoreFocus() {
    const id = new URLSearchParams(location.search).get("focus");
    if (!id) return;
    const target = document.getElementById(id) ?? $(`[popovertarget="${CSS.escape(id)}"]`);
    target?.focus({ preventScroll: false });
    const url = new URL(location.href);
    url.searchParams.delete("focus");
    history.replaceState(null, "", url);
}

export function initBuilder() {
    const root = $("[data-builder]");
    if (!root) return;

    document.addEventListener("click", (e) => {
        // The first or last item of a menu cannot move further: it stays focusable (aria-disabled) but does nothing.
        const dead = e.target.closest('[aria-disabled="true"][form="builderPost"]');
        if (dead) {
            e.preventDefault();
            return;
        }
        const opener = e.target.closest("[data-form]");
        if (opener && root.contains(opener)) {
            e.preventDefault();
            openForm(opener);
            return;
        }
        // "Lesson without a video" in the checklist opens that lesson's edit form.
        const jump = e.target.closest("[data-goto-edit]");
        if (jump) {
            e.preventDefault();
            const edit = $(`.ol-row__edit[data-owner="${jump.dataset.gotoEdit}"]`);
            if (edit) openForm(edit);
        }
    });

    reopenRefused(root);
    showMoved(root);
    restoreFocus();
    root.dataset.ready = ""; // the click handler is attached (the end-to-end test waits for it)
}
