// Dashboards are motion level 1: hover colours, progress bars filling once (CSS), the sidebar and the toasts. Nothing else.
// What is left here is starting the server toasts; their lifecycle is in toast.js. Content never depends on this script.
import { manageToast } from "./toast.js";

export function initMotion() {
    document.querySelectorAll(".toast").forEach(manageToast);
}
