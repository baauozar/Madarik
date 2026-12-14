// Tabs and the command palette (shell.js): the rules behind the keys, the hash and the search.
import test from "node:test";
import assert from "node:assert/strict";
import { tabTarget, tabFromHash, paletteMatches, wrapIndex, addressNamingLanguage } from "../shell-logic.js";

test("the page a language switch leaves names its own language, so Back shows it whatever the cookie says", () => {
    assert.equal(addressNamingLanguage("https://x/courses", "ar"), "https://x/courses?culture=ar");
    assert.equal(addressNamingLanguage("https://x/courses?q=css#list", "en"), "https://x/courses?q=css&culture=en#list");
    assert.equal(addressNamingLanguage("https://x/courses?culture=en", "en"), null);
    assert.equal(addressNamingLanguage("https://x/courses?Culture=ar", "ar"), null);
    assert.equal(addressNamingLanguage("https://x/courses", "fr"), null);
});

test("arrow keys move between tabs and wrap at both ends", () => {
    assert.equal(tabTarget("ArrowRight", 0, 3, false), 1);
    assert.equal(tabTarget("ArrowRight", 2, 3, false), 0);
    assert.equal(tabTarget("ArrowLeft", 0, 3, false), 2);
});

test("in a right-to-left page the arrows swap sides", () => {
    assert.equal(tabTarget("ArrowRight", 1, 3, true), 0);
    assert.equal(tabTarget("ArrowLeft", 1, 3, true), 2);
});

test("Home and End jump to the ends, other keys do nothing", () => {
    assert.equal(tabTarget("Home", 2, 4, false), 0);
    assert.equal(tabTarget("End", 0, 4, false), 3);
    assert.equal(tabTarget("a", 0, 4, false), null);
    assert.equal(tabTarget("Tab", 1, 4, true), null);
});

test("the URL hash picks the tab by name", () => {
    assert.equal(tabFromHash(["questions", "notes"], "#notes"), 1);
    assert.equal(tabFromHash(["questions", "notes"], "#other"), -1);
    assert.equal(tabFromHash(["questions", "notes"], ""), -1);
});

const items = [
    { title: "Courses", key: "courses دورات", href: "/admin/courses" },
    { title: "Users", key: "users مستخدمون", href: "/admin/users" }
];

test("the palette lists everything for an empty query and filters otherwise, in any letter case", () => {
    assert.equal(paletteMatches(items, "").length, 2);
    assert.equal(paletteMatches(items, "   ").length, 2);
    assert.deepEqual(paletteMatches(items, "  USE ").map((i) => i.title), ["Users"]);
    assert.deepEqual(paletteMatches(items, "دورات").map((i) => i.title), ["Courses"]);
    assert.equal(paletteMatches(items, "zzz").length, 0);
});

test("the active option wraps and an empty list stays at zero", () => {
    assert.equal(wrapIndex(-1, 3), 2);
    assert.equal(wrapIndex(3, 3), 0);
    assert.equal(wrapIndex(1, 3), 1);
    assert.equal(wrapIndex(5, 0), 0);
});
