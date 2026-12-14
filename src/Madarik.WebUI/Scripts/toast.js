// One toast lifecycle for the server toasts (Components/_Toast, via motion.js) and the live ones (realtime.js).
// Success and info fade out after 6s, paused while the pointer or keyboard focus is on the toast; errors and warnings stay
// until closed. At most 3 are visible: a 4th dismisses the oldest.

const AUTO_DISMISS_MS = 6000;
const MAX_VISIBLE = 3;
const dismissers = new WeakMap();

export function manageToast(toast) {
    if (dismissers.has(toast)) return;
    const sticky = ["error", "warning"].includes(toast.getAttribute("data-type"));
    let timer = 0;
    let remaining = AUTO_DISMISS_MS;
    let startedAt = 0;

    const dismiss = () => {
        clearTimeout(timer);
        if (toast.classList.contains("is-leaving")) return;
        toast.classList.add("is-leaving");
        toast.addEventListener("transitionend", () => toast.remove(), { once: true });
        setTimeout(() => toast.remove(), 400);
    };
    const run = () => {
        if (sticky || timer || toast.matches(":hover, :focus-within")) return;
        startedAt = Date.now();
        timer = setTimeout(dismiss, remaining);
    };
    const pause = () => {
        if (!timer) return;
        clearTimeout(timer);
        timer = 0;
        remaining = Math.max(1000, remaining - (Date.now() - startedAt));
    };

    dismissers.set(toast, dismiss);
    toast.addEventListener("mouseenter", pause);
    toast.addEventListener("mouseleave", run);
    toast.addEventListener("focusin", pause);
    toast.addEventListener("focusout", (e) => { if (!toast.contains(e.relatedTarget)) run(); });
    toast.querySelector("[data-toast-close]")?.addEventListener("click", dismiss, { once: true });

    const visible = [...(toast.parentElement?.querySelectorAll(".toast:not(.is-leaving)") ?? [])];
    visible.slice(0, Math.max(0, visible.length - MAX_VISIBLE)).forEach((old) => dismissers.get(old)?.());
    run();
}
