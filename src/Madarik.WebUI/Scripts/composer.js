// The official email composer (admin, /admin/mail/compose). One Alpine (CSP build) component that does three things:
//  1. shows the two steps of the form one at a time (the markup carries data-step; CSS shows the matching section, so a page
//     without this script, or before it loads, shows both steps and still posts to the preview),
//  2. types the markup marks (`# `, `**`, `- `, `1. `, `[text](https://)`) for the toolbar buttons and Ctrl+B,
//  3. keeps the character counters and sets the direction that belongs to the chosen language.
// It writes only marks, never words, so there is no text here to translate; labels come from the markup (resx).

const lineStart = (text, at) => text.lastIndexOf("\n", at - 1) + 1;
const lineEnd = (text, at) => {
    const i = text.indexOf("\n", at);
    return i === -1 ? text.length : i;
};

export function mailComposer() {
    return {
        init() {
            const root = this.$root;
            this.body = root.querySelector("#mail-body");
            this.subject = root.querySelector("#mail-subject");
            root.addEventListener("click", (e) => this.onClick(e));
            root.addEventListener("input", () => this.count());
            root.addEventListener("change", (e) => this.onChange(e));
            this.body?.addEventListener("keydown", (e) => this.onKey(e));
            this.count();
            this.mark(root.dataset.step || "write");
        },

        // Which step shows is the data-step of the form; the markers and the focus follow it.
        mark(step) {
            const root = this.$root;
            root.dataset.step = step;
            root.querySelectorAll("[data-step-mark]").forEach((li) => {
                if (li.dataset.stepMark === step) li.setAttribute("aria-current", "step");
                else if (li.dataset.stepMark !== "preview") li.removeAttribute("aria-current");
            });
        },

        go(step) {
            this.mark(step);
            const target = step === "write" ? this.body : this.$root.querySelector("[data-step-settings] :is(input, select)");
            target?.focus();
            this.$root.scrollIntoView({ block: "start" });
        },

        next() {
            // An empty or blank text is refused here, with the site's own field message (forms.js checks on focusout).
            if (!this.body) return;
            if (!this.body.value.trim()) this.body.value = "";
            this.body.dispatchEvent(new FocusEvent("focusout", { bubbles: true }));
            if (!this.body.checkValidity()) {
                this.body.focus();
                return;
            }
            this.go("settings");
        },

        onClick(e) {
            const tool = e.target.closest("[data-tool]");
            if (tool) {
                this.tool(tool.dataset.tool);
                return;
            }
            const act = e.target.closest("[data-act]")?.dataset.act;
            if (act === "next") this.next();
            else if (act === "back") this.go("write");
        },

        onChange(e) {
            // The direction follows the language until the admin picks the other one on purpose.
            if (e.target.name !== "Language") return;
            const direction = this.$root.querySelector('[name="Direction"]');
            if (direction) direction.value = e.target.value === "English" ? "LeftToRight" : "RightToLeft";
        },

        onKey(e) {
            // Ctrl+K is the site's quick-jump palette, so the link has its toolbar button only.
            if (!(e.ctrlKey || e.metaKey) || e.altKey || e.shiftKey || e.code !== "KeyB") return;
            this.tool("bold");
            e.preventDefault();
        },

        count() {
            const body = this.$root.querySelector("[data-count-body]");
            if (body && this.body) body.textContent = String(this.body.value.length);
            const subject = this.$root.querySelector("[data-count-subject]");
            if (subject && this.subject) subject.textContent = String(this.subject.value.length);
        },

        // Replaces [from, to) with text through the browser's own edit command, so Ctrl+Z undoes a toolbar action; setRangeText
        // is the fallback where the command is missing. Then selects [selFrom, selTo).
        put(from, to, text, selFrom, selTo) {
            const ta = this.body;
            ta.focus();
            ta.setSelectionRange(from, to);
            let done = false;
            try {
                done = text !== "" && document.execCommand("insertText", false, text);
            } catch {
                done = false;
            }
            if (!done) {
                ta.setRangeText(text, from, to, "end");
                ta.dispatchEvent(new Event("input", { bubbles: true }));
            }
            ta.setSelectionRange(selFrom, selTo);
        },

        tool(name) {
            if (!this.body) return;
            if (name === "bold") this.bold();
            else if (name === "link") this.link();
            else if (name === "heading") this.prefixLines(() => "# ", /^#{1,6} /);
            else if (name === "bullets") this.prefixLines(() => "- ", /^[-*] /);
            else if (name === "numbers") this.prefixLines((i) => `${i + 1}. `, /^\d+\. /);
        },

        bold() {
            const { value, selectionStart: s, selectionEnd: e } = this.body;
            const picked = value.slice(s, e);
            // Marks around the selection already: take them off.
            if (value.slice(s - 2, s) === "**" && value.slice(e, e + 2) === "**") {
                this.put(s - 2, e + 2, picked, s - 2, s - 2 + picked.length);
                return;
            }
            this.put(s, e, `**${picked}**`, s + 2, s + 2 + picked.length);
        },

        link() {
            const { value, selectionStart: s, selectionEnd: e } = this.body;
            const picked = value.slice(s, e);
            const scheme = "https://";
            // A selected word is the link text, and the scheme is selected so typing a whole address (https:// or mailto:) replaces it;
            // with nothing selected the caret goes between the brackets, for the link text.
            const at = s + picked.length + 3;
            this.put(s, e, `[${picked}](${scheme})`, ...(picked ? [at, at + scheme.length] : [s + 1, s + 1]));
        },

        // Heading, bullets and numbers work on whole lines: every line the selection touches gets the mark, or loses it when
        // all of them have it already.
        prefixLines(markFor, markPattern) {
            const { value, selectionStart: s, selectionEnd: e } = this.body;
            const from = lineStart(value, s);
            const to = lineEnd(value, e);
            const lines = value.slice(from, to).split("\n");
            const allMarked = lines.every((line) => markPattern.test(line));
            const out = lines.map((line, i) => (allMarked ? line.replace(markPattern, "") : markFor(i) + line.replace(markPattern, "")));
            const text = out.join("\n");
            // Nothing selected: the caret ends the line, so typing goes on after the mark; a selection stays selected.
            const end = from + text.length;
            this.put(from, to, text, s === e ? end : from, end);
        }
    };
}
