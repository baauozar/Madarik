// Alpine (CSP build) and the three components the views use: roleRegistration (sign-up), submitOnce (forms that create
// something) and curriculumTree (course page, curriculum editor). A separate chunk, fetched by main.js only on a page
// that has an [x-data] element, and after the first frame: as it loads, the CSP build reads every global of the window,
// scroll position included, which before the first frame would make the browser lay the whole page out inside a script.
import Alpine from "@alpinejs/csp";
import { toast } from "./save-courses.js";
import { mailComposer } from "./composer.js";

Alpine.data("roleRegistration", () => ({
    selectedRole: "Student",
    // After a failed submit the server re-renders the form with the chosen track checked.
    init() {
        const checked = this.$el.querySelector('input[name="SelectedRole"]:checked');
        if (checked) this.selectedRole = checked.value;
    },
    selectStudent() {
        this.selectedRole = "Student";
    },
    selectInstructor() {
        this.selectedRole = "Instructor";
    },
    isInstructor() {
        return this.selectedRole === "Instructor";
    }
}));

// One submit per click on forms that create something (sign-in, sign-up, enrollment). A form stopped by the field checks in
// forms.js never reaches this handler (they stop the event in the capture phase), so it stays usable; a page restored from
// the back-forward cache starts fresh; and a navigation that never finishes (stopped by the user) frees it after a while.
Alpine.data("submitOnce", () => ({
    busy: false,
    init() {
        window.addEventListener("pageshow", (e) => { if (e.persisted) this.busy = false; });
    },
    submitted(e) {
        if (this.busy) {
            e.preventDefault();
            return;
        }
        this.busy = true;
        setTimeout(() => { this.busy = false; }, 15000);
    }
}));

Alpine.data("curriculumTree", () => ({
    allOpen: false,
    // One button, one label that follows the state: "Expand all" while anything is closed, "Collapse all" once all are open.
    get label() {
        const btn = this.$root.querySelector("[data-expand]");
        return this.allOpen ? btn?.dataset.collapse : btn?.dataset.expand;
    },
    // Announced state of the one toggle: "true" once every section is open.
    get expanded() {
        return this.allOpen ? "true" : "false";
    },
    init() {
        const sync = () => { this.allOpen = [...this.$root.querySelectorAll("details")].every((dt) => dt.open); };
        sync();
        this.$root.addEventListener("toggle", sync, true); // toggle does not bubble
    },
    // $el is the clicked button, not the component, so search from the component root.
    // Opens everything if anything is closed, otherwise closes everything.
    toggleAll() {
        const sections = [...this.$root.querySelectorAll("details")];
        const open = sections.some((dt) => !dt.open);
        sections.forEach((dt) => {
            dt.open = open;
        });
        this.allOpen = open;
    }
}));

// Admin "Create promo coupon": the page arrives with a server-made code and its signed token. The button asks the server
// for a new pair (nothing is saved there) and puts both in the form; the server accepts only a code whose token matches.
// The field is read-only, and the button is hidden in the markup, so without JS the form keeps the code it came with.
Alpine.data("couponCodeGenerator", () => ({
    busy: false,
    init() {
        this.$refs.button.hidden = false;
    },
    async generate() {
        if (this.busy) return;
        this.busy = true;
        const form = this.$root.closest("form");
        const token = form?.querySelector('input[name="__RequestVerificationToken"]')?.value || "";
        try {
            const res = await fetch("/admin/couponsandoutbox/generate-code", {
                method: "POST",
                headers: { RequestVerificationToken: token, Accept: "application/json" },
                credentials: "same-origin"
            });
            if (!res.ok) throw new Error(String(res.status));
            const data = await res.json();
            const codeToken = form?.querySelector('input[name="codeToken"]');
            if (!data.code || !data.token || !codeToken) throw new Error("empty");
            const input = this.$root.querySelector("#coupon-code");
            input.value = data.code;
            codeToken.value = data.token;
            // Lets the field checks clear an earlier "required" message.
            input.dispatchEvent(new Event("input", { bubbles: true }));
        } catch (err) {
            console.error(err);
            toast(document.getElementById("uiStrings")?.dataset.codeGenerateFailed, "warning");
        } finally {
            this.busy = false;
        }
    }
}));

// Admin email composer: the two form steps, the markup toolbar and the counters (Scripts/composer.js).
Alpine.data("mailComposer", mailComposer);

export function startComponents() {
    Alpine.start();
    // Every component on the page is live from here on: tests wait for this instead of racing the chunk.
    document.querySelectorAll("[x-data]").forEach((el) => { el.dataset.ready = "true"; });
}
