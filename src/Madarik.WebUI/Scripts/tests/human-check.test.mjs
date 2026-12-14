// The pure rules of the human-check widget: language, theme, render options and when a theme change redraws it.
import test from "node:test";
import assert from "node:assert/strict";
import { API_URL, mountsNow, renderOptions, themeChanged, widgetLanguage, widgetTheme } from "../human-check-logic.js";

test("the page language maps to Cloudflare's codes, and unknown languages fall back to auto", () => {
    assert.equal(widgetLanguage("ar"), "ar-eg");
    assert.equal(widgetLanguage("ar-SA"), "ar-eg");
    assert.equal(widgetLanguage("en-US"), "en");
    assert.equal(widgetLanguage("fr"), "auto");
    assert.equal(widgetLanguage(undefined), "auto");
});

test("the theme is light, dark or auto", () => {
    assert.equal(widgetTheme("dark"), "dark");
    assert.equal(widgetTheme("light"), "light");
    assert.equal(widgetTheme(null), "auto");
});

test("render options carry the key, the action, a flexible size and the field name", () => {
    const o = renderOptions({ sitekey: " KEY ", action: "contact" }, { lang: "ar", theme: "dark" });
    assert.deepEqual(o, {
        sitekey: "KEY", action: "contact", theme: "dark", language: "ar-eg", size: "flexible",
        appearance: "always", "response-field-name": "cf-turnstile-response", retry: "auto",
    });
});

test("a container without a key or an action renders nothing", () => {
    assert.equal(renderOptions({ action: "contact" }, { lang: "en", theme: "light" }), null);
    assert.equal(renderOptions({ sitekey: "k", action: " " }, { lang: "en", theme: "light" }), null);
});

test("only a real theme change redraws the widget", () => {
    assert.equal(themeChanged("light", "dark"), true);
    assert.equal(themeChanged("light", "light"), false);
    assert.equal(themeChanged(null, "something"), false);
});

test("a widget in a closed section waits for it to open; others mount at once", () => {
    assert.equal(mountsNow(false, undefined), true);
    assert.equal(mountsNow(true, false), false);
    assert.equal(mountsNow(true, undefined), false);
    assert.equal(mountsNow(true, true), true);
});

test("the script comes from Cloudflare with explicit rendering", () => {
    assert.equal(API_URL, "https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit");
});
