// The reconnect backoff and the refusal rule (hub-connection.js).
import test from "node:test";
import assert from "node:assert/strict";
import { steps, delayFor, isRefusal } from "../hub-connection.js";

test("the first retry is immediate and the delay climbs the steps", () => {
    assert.equal(delayFor(0), 0);
    for (let attempt = 1; attempt < steps.length; attempt++) {
        const d = delayFor(attempt);
        assert.ok(d >= steps[attempt] && d < steps[attempt] + 1000, `attempt ${attempt}: ${d}`);
    }
});

test("the delay stops growing at the last step", () => {
    const last = steps[steps.length - 1];
    for (const attempt of [steps.length, 50, 1000]) {
        const d = delayFor(attempt);
        assert.ok(d >= last && d < last + 1000);
    }
});

test("a refused account is not retried, a lost connection is", () => {
    assert.equal(isRefusal(new Error("HubException: staff-2fa-required")), true);
    assert.equal(isRefusal(new Error("HubException: not-enrolled")), true);
    assert.equal(isRefusal({ statusCode: 403 }), true);
    assert.equal(isRefusal(new Error("Connection lost")), false);
});
