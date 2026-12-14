// Pure rules of the human-check widget (Scripts/human-check.js), kept free of the DOM so a node test can cover them.

export const API_URL = "https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit";

// Cloudflare's language codes for the two site languages; anything else lets the widget pick by itself.
export function widgetLanguage(htmlLang) {
    const base = String(htmlLang ?? "").toLowerCase().split("-")[0];
    if (base === "ar") return "ar-eg";
    if (base === "en") return "en";
    return "auto";
}

// The page's resolved theme (data-theme-effective) mapped to the widget's three themes.
export function widgetTheme(value) {
    return value === "dark" || value === "light" ? value : "auto";
}

// The options for turnstile.render(), from the container's data-* attributes. Null when the container has no site key
// or action, so nothing half-configured is rendered.
export function renderOptions(data, { lang, theme }) {
    const sitekey = (data.sitekey ?? "").trim();
    const action = (data.action ?? "").trim();
    if (!sitekey || !action) return null;
    return {
        sitekey,
        action,
        theme: widgetTheme(theme),
        language: widgetLanguage(lang),
        size: "flexible",
        appearance: "always",
        "response-field-name": "cf-turnstile-response",
        retry: "auto",
    };
}

// A widget inside a collapsed <details> (the resend-confirmation form) is mounted, and Cloudflare contacted, only once the
// section is open. A widget outside any <details> mounts at once.
export const mountsNow = (insideDetails, detailsOpen) => !insideDetails || detailsOpen === true;

// True once a theme change needs the widget drawn again (the widget cannot change its theme after render).
export const themeChanged = (rendered, current) => widgetTheme(rendered) !== widgetTheme(current);
