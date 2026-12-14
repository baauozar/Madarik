// Runs with `node --test` (part of npm run verify).
import test from "node:test";
import assert from "node:assert/strict";
import { shortcutKey } from "../keys.js";
import { HubErrors, hubErrorCode } from "../hub-errors.js";

test("an Arabic layout still gives the physical key", () => {
    assert.equal(shortcutKey({ key: "ف", code: "KeyT" }), "t");
    assert.equal(shortcutKey({ key: "ى", code: "KeyN" }), "n");
    assert.equal(shortcutKey({ key: "ن", code: "KeyK" }), "k");
});

test("a Latin layout that moves the letters gives the typed letter", () => {
    assert.equal(shortcutKey({ key: "x", code: "KeyB" }), "x");   // Dvorak: Ctrl+X cuts, it is not Bold
    assert.equal(shortcutKey({ key: "e", code: "KeyK" }), "e");   // Colemak
    assert.equal(shortcutKey({ key: "K", code: "KeyK" }), "k");   // Shift held
});

test("keys without a letter code fall back to the typed key", () => {
    assert.equal(shortcutKey({ key: "Escape", code: "Escape" }), "escape");
    assert.equal(shortcutKey({ key: "?", code: "Slash" }), "?");
});

test("hub error codes are read from the HubException message", () => {
    assert.equal(hubErrorCode(new Error("An unexpected error occurred invoking 'SendMessageToCourse' on the server. HubException: slow-down")), HubErrors.slowDown);
    assert.equal(hubErrorCode(new Error("HubException: not-enrolled")), HubErrors.notEnrolled);
    assert.equal(hubErrorCode(new Error("Connection lost")), null);
    assert.equal(hubErrorCode(undefined), null);
});
