// A lazy chunk refused while the page is being left is not reported; any other failure is, with its message.
import test from "node:test";
import assert from "node:assert/strict";

const listeners = new Set();
globalThis.window = {
    addEventListener: (type, fn) => type === "beforeunload" && listeners.add(fn),
    removeEventListener: (type, fn) => type === "beforeunload" && listeners.delete(fn),
};
const { startLazyPart } = await import("../lazy-part.js");

function captureErrors() {
    const logged = [];
    const original = console.error;
    console.error = (...args) => logged.push(args[0]);
    return { logged, restore: () => { console.error = original; } };
}

test("a failure is logged with the error text, and the listener is removed", async () => {
    const c = captureErrors();
    try {
        await startLazyPart("builder", () => Promise.reject(new TypeError("boom")));
    } finally { c.restore(); }
    assert.deepEqual(c.logged, ["[Madarik] builder failed: TypeError: boom"]);
    assert.equal(listeners.size, 0);
});

test("a chunk aborted because the page is being left is not logged", async () => {
    const c = captureErrors();
    try {
        await startLazyPart("builder", () => {
            for (const fn of listeners) fn(); // the person leaves while the chunk downloads
            return Promise.reject(new TypeError("error loading dynamically imported module"));
        });
    } finally { c.restore(); }
    assert.deepEqual(c.logged, []);
    assert.equal(listeners.size, 0);
});

test("a load that throws before returning a promise is logged, and the listener is removed", async () => {
    const c = captureErrors();
    try {
        await startLazyPart("builder", () => { throw new TypeError("sync"); });
    } finally { c.restore(); }
    assert.deepEqual(c.logged, ["[Madarik] builder failed: TypeError: sync"]);
    assert.equal(listeners.size, 0);
});

test("after a cancelled leave (the page is still here a second later) a failure is logged again", async (t) => {
    t.mock.timers.enable({ apis: ["setTimeout"] });
    const c = captureErrors();
    let fail;
    try {
        const done = startLazyPart("builder", () => new Promise((_, reject) => { fail = reject; }));
        await Promise.resolve(); // load runs on the next microtask
        for (const fn of listeners) fn(); // the person starts to leave, then answers "stay" at the prompt
        t.mock.timers.tick(1000);
        fail(new TypeError("boom"));
        await done;
    } finally { c.restore(); }
    assert.deepEqual(c.logged, ["[Madarik] builder failed: TypeError: boom"]);
    assert.equal(listeners.size, 0);
});

test("a part that starts is not logged", async () => {
    const c = captureErrors();
    let started = false;
    try {
        await startLazyPart("builder", async () => { started = true; });
    } finally { c.restore(); }
    assert.ok(started);
    assert.deepEqual(c.logged, []);
});
