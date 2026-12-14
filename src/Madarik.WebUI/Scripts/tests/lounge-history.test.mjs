// Runs with `node --test` (part of npm run verify).
import test from "node:test";
import assert from "node:assert/strict";
import { addLive, mergeHistory } from "../lounge-history.js";
import { Refusals, refusalCode } from "../hub-errors.js";

const msg = (id, minute) => ({ id, senderName: "S", messageText: id, sentAtUtc: `2026-12-04T10:${String(minute).padStart(2, "0")}:00Z` });
const ids = (list) => list.map((m) => m.id);

test("a second history payload replaces the first instead of repeating it", () => {
    const first = mergeHistory([], [msg("a", 1), msg("b", 2)]);
    assert.deepEqual(ids(mergeHistory(first, [msg("a", 1), msg("b", 2)])), ["a", "b"]);
});

test("a live message and its history copy merge by id", () => {
    const live = addLive([], msg("c", 3));
    assert.deepEqual(ids(mergeHistory(live, [msg("b", 2), msg("c", 3)])), ["b", "c"]);
    assert.equal(addLive(mergeHistory([], [msg("c", 3)]), msg("c", 3)), null);
});

test("a message that arrives before the history is not lost", () => {
    const live = addLive(mergeHistory([], [msg("a", 1)]), msg("d", 4));
    assert.deepEqual(ids(mergeHistory(live, [msg("a", 1), msg("b", 2)])), ["a", "b", "d"]);
});

test("messages older than the history window drop out on rejoin", () => {
    const old = mergeHistory([], [msg("a", 1)]);
    assert.deepEqual(ids(mergeHistory(old, [msg("b", 2), msg("c", 3)])), ["b", "c"]);
});

test("each refusal is told apart, other errors are not refusals", () => {
    assert.equal(refusalCode(new Error("HubException: not-enrolled")), Refusals.notEnrolled);
    assert.equal(refusalCode(new Error("HubException: staff-2fa-required")), Refusals.staffTwoFactor);
    assert.equal(refusalCode(new Error("Failed to complete negotiation with the server: Error: Forbidden: Status code '403'")), Refusals.forbidden);
    assert.equal(refusalCode({ statusCode: 403 }), Refusals.forbidden);
    assert.equal(refusalCode(new Error("HubException: slow-down")), null);
    assert.equal(refusalCode(new Error("Connection lost")), null);
});
