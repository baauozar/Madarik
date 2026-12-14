// The human check: turns each [data-human-check] container into Cloudflare's Turnstile
// widget. Cloudflare's api.js is fetched only when such a container exists. The widget adds the token to its form as
// "cf-turnstile-response". Every refused post re-renders the page, so the widget starts fresh; a page restored from the
// back/forward cache gets its widget reset. If api.js is blocked or fails, the server-rendered notice
// ([data-human-check-blocked], localized, hidden) is shown, and the <noscript> line covers no JavaScript.
import { API_URL, mountsNow, renderOptions, themeChanged } from "./human-check-logic.js";

const THEME_ATTRIBUTE = "data-theme-effective";
const LOAD_TIMEOUT_MS = 15000;

let apiPromise;

function loadApi() {
    apiPromise ??= new Promise((resolve, reject) => {
        if (window.turnstile) return resolve(window.turnstile);
        const script = document.createElement("script");
        script.src = API_URL;
        script.async = true;
        script.defer = true;
        const timer = setTimeout(() => reject(new Error("timeout")), LOAD_TIMEOUT_MS);
        script.onload = () => {
            clearTimeout(timer);
            window.turnstile ? resolve(window.turnstile) : reject(new Error("no turnstile object"));
        };
        script.onerror = () => {
            clearTimeout(timer);
            reject(new Error("blocked"));
        };
        document.head.append(script);
    });
    return apiPromise;
}

const currentTheme = (container) => document.documentElement.getAttribute(container.dataset.themeSource || THEME_ATTRIBUTE);

function showBlocked(container) {
    container.classList.add("human-check--blocked"); // gives back the reserved height
    const notice = container.parentElement?.querySelector("[data-human-check-blocked]");
    if (notice) notice.hidden = false;
}

function mount(turnstile, container) {
    let theme = currentTheme(container);
    let widgetId;

    const draw = () => {
        const options = renderOptions(container.dataset, { lang: document.documentElement.lang, theme });
        if (!options) return;
        widgetId = turnstile.render(container, options);
    };
    draw();

    // The widget cannot change theme after render: draw it again when the page's theme toggles.
    new MutationObserver(() => {
        const next = currentTheme(container);
        if (!themeChanged(theme, next)) return;
        theme = next;
        if (widgetId !== undefined) turnstile.remove(widgetId);
        draw();
    }).observe(document.documentElement, { attributes: true, attributeFilter: [THEME_ATTRIBUTE] });

    window.addEventListener("pageshow", (e) => {
        if (e.persisted && widgetId !== undefined) turnstile.reset(widgetId);
    });
}

function mountAll(containers) {
    return loadApi().then(
        (turnstile) => containers.forEach((c) => mount(turnstile, c)),
        () => containers.forEach(showBlocked),
    );
}

// A <details> opened by its address (#resend) is not opened by the browser itself.
function openTargetedDetails() {
    const target = location.hash.length > 1 ? document.getElementById(decodeURIComponent(location.hash.slice(1))) : null;
    if (target instanceof HTMLDetailsElement) target.open = true;
}

export function initHumanCheck() {
    const containers = [...document.querySelectorAll("[data-human-check]")];
    if (!containers.length) return Promise.resolve();

    const now = [];
    for (const container of containers) {
        const details = container.closest("details");
        if (mountsNow(Boolean(details), details?.open)) {
            now.push(container);
            continue;
        }
        // Inside a closed section: Cloudflare is not contacted until the visitor opens it.
        details.addEventListener("toggle", () => {
            if (details.open && !container.dataset.humanCheckMounted) {
                container.dataset.humanCheckMounted = "1";
                mountAll([container]);
            }
        });
    }
    openTargetedDetails();
    window.addEventListener("hashchange", openTargetedDetails);
    return now.length ? mountAll(now) : Promise.resolve();
}
