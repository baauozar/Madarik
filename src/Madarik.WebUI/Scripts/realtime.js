import { manageToast } from "./toast.js";
import { spriteUrl } from "./icon-sprite.js";
import { buildHub, startWithRetry } from "./hub-connection.js";

// Live notices are not needed to show the page: the connection is built in idle time after `load`, and started in a task
// of its own, so none of it lands in the page's first tasks.
const whenIdle = window.requestIdleCallback ?? ((fn) => setTimeout(fn, 300));
const afterLoad = (fn) => {
    const go = () => whenIdle(fn, { timeout: 3000 });
    if (document.readyState === "complete") go(); else window.addEventListener("load", go, { once: true });
};

afterLoad(() => {
    const toastHost = document.getElementById("realtimeToastContainer");
    if (!toastHost) return;

    const connection = buildHub("/hubs/notifications");

    const isRtl = document.documentElement.dir === "rtl";
    // Titles come from resx via _UiStrings (data-notify on #uiStrings).
    const titles = JSON.parse(document.getElementById("uiStrings")?.dataset.notify || "{}");
    const eventTitle = (type) => titles[type] || titles.default || type || "";

    // The server sends time in UTC (ISO), and we show it in the user's device time zone.
    // The page language, not the browser language, with Western digits and the Gregorian calendar (an Arabic browser used to print "٠١:٣٠ م").
    // (The formatter is made when the first notice arrives, not at start.)
    let timeFormat = null;
    const formatLocalTime = (iso) => {
        const d = iso ? new Date(iso) : new Date();
        timeFormat ??= new Intl.DateTimeFormat(isRtl ? "ar-u-nu-latn-ca-gregory" : "en", { hour: "2-digit", minute: "2-digit" });
        return isNaN(d.getTime()) ? "" : timeFormat.format(d);
    };

    // The type comes from the event type only; messages carry no symbols to sniff.
    const typeByEvent = { ProjectReviewed: "success", CourseSubmittedForReview: "warning" };
    const icons = { success: "circle-check", error: "circle-x", info: "info", warning: "triangle-alert" };
    const classify = (eventType) => typeByEvent[eventType] || "info";
    const svgNs = "http://www.w3.org/2000/svg";
    const icon = (id, cls) => {
        const svg = document.createElementNS(svgNs, "svg");
        svg.setAttribute("class", cls);
        svg.setAttribute("aria-hidden", "true");
        svg.setAttribute("focusable", "false");
        const use = document.createElementNS(svgNs, "use");
        use.setAttribute("href", `${spriteUrl()}#${id}`);
        svg.appendChild(use);
        return svg;
    };

    const renderToast = (payload) => {
        const type = classify(payload.eventType);
        const card = document.createElement("div");
        card.className = "toast";
        card.dataset.type = type;
        // No role here: the host is the aria-live region, and a role on the card made screen readers read it twice.

        const body = document.createElement("div");
        body.className = "toast__body";
        const title = document.createElement("span");
        title.className = "toast__title";
        title.textContent = eventTitle(payload.eventType);
        const msg = document.createElement("span");
        msg.className = "toast__msg";
        const label = document.createElement("span");
        label.className = "sr-only";
        label.textContent = (toastHost.dataset["label" + type[0].toUpperCase() + type.slice(1)] || "") + ": ";
        // The server sends both languages, and the page shows its own.
        const text = (isRtl ? payload.messageAr : payload.messageEn) || payload.messageEn || payload.messageAr || "";
        // The text can carry course titles and names in the other language (or fall back to it): isolate its direction.
        const said = document.createElement("bdi");
        said.dir = "auto";
        said.textContent = text;
        msg.append(said, " · " + formatLocalTime(payload.timestampUtc));
        body.append(label, title, msg);

        const close = document.createElement("button");
        close.type = "button";
        close.className = "icon-btn toast__close";
        close.dataset.toastClose = "";
        close.setAttribute("aria-label", toastHost.dataset.labelClose || "");
        close.appendChild(icon("x", "ic"));

        card.append(icon(icons[type], "ic toast__ic"), body, close);
        toastHost.appendChild(card);
        manageToast(card);
    };

    connection.on("ReceiveAdminNotification", renderToast);
    connection.on("ReceiveUserNotification", renderToast);
    // The account was locked or deleted: we close the connection and reload, and the server turns the next request into a sign-out.
    let stopRetrying = () => { };
    connection.on("SessionEnded", () => { stopRetrying(); connection.stop().finally(() => window.location.reload()); });
    // Notices are best effort and have no status light: keep retrying quietly with backoff.
    setTimeout(() => { stopRetrying = startWithRetry(connection); }, 0);
});