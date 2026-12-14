// Opens the shared report dialog (Views/Shared/Components/_ReportDialog) for any [data-report-open] menu item and copies what
// is being reported into its hidden fields. The blog comments and the course lounge both use it.
export function initReportDialog() {
    if (typeof HTMLDialogElement === "undefined") return;
    document.addEventListener("click", (e) => {
        const opener = e.target.closest?.("[data-report-open]");
        if (!opener) return;
        // The lesson-video report has its own dialog (data-report-dialog); every other opener uses the shared one.
        const dialog = document.getElementById(opener.dataset.reportDialog || "reportDialog");
        if (!dialog) return;
        e.preventDefault();
        const set = (field, value) => { const el = dialog.querySelector(`[data-report-field="${field}"]`); if (el) el.value = value || ""; };
        set("target", opener.dataset.reportTarget);
        set("id", opener.dataset.reportId);
        dialog.querySelector("form")?.reset();
        // Set again after reset: reset restores the hidden inputs' (empty) default values.
        set("target", opener.dataset.reportTarget);
        set("id", opener.dataset.reportId);
        const menu = opener.closest("[popover]");
        menu?.hidePopover?.();
        const returnTo = menu ? document.querySelector(`[popovertarget="${menu.id}"]`) : opener;
        dialog.addEventListener("close", () => returnTo?.focus(), { once: true });
        dialog.showModal();
    });
}
