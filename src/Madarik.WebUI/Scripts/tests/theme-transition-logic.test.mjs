// The theme switch (theme-transition.js): the next theme, where the reveal starts and how far it grows, and which home
// photos are loaded before it.
import test from "node:test";
import assert from "node:assert/strict";
import { nextTheme, revealGeometry, revealKeyframes, heroImagesToWarm, createSwitchGate, alreadyShowing, REVEAL_MS, REVEAL_EASING } from "../theme-transition-logic.js";

test("the toggle switches away from the theme shown: a saved choice first, else the system's", () => {
    assert.equal(nextTheme("dark", false), "light");
    assert.equal(nextTheme("light", true), "dark");
    assert.equal(nextTheme(undefined, true), "light");
    assert.equal(nextTheme(undefined, false), "dark");
    assert.equal(nextTheme("sepia", false), "dark"); // an unknown stored value counts as no choice
});

test("the circle starts at the button's centre and reaches the farthest corner, soft edge included", () => {
    const g = revealGeometry({ left: 1080, top: 10, width: 40, height: 40 }, 1440, 900, false);
    assert.equal(g.x, 1100);
    assert.equal(g.y, 30);
    const far = Math.ceil(Math.hypot(1100, 870)); // the bottom-left corner
    assert.equal(g.feather, 64);
    assert.equal(g.r, far + g.feather + 1);
});

test("in a right-to-left page the button sits on the left and the far corner is on the right", () => {
    const g = revealGeometry({ left: 300, top: 10, width: 40, height: 40 }, 1440, 900, true);
    assert.equal(g.x, 320);
    assert.equal(g.r, Math.ceil(Math.hypot(1120, 870)) + g.feather + 1);
});

test("a button that is not drawn starts the circle at the top corner on the inline-end side", () => {
    assert.deepEqual([revealGeometry(null, 390, 844, false).x, revealGeometry(null, 390, 844, false).y], [390, 0]);
    const hidden = { left: 0, top: 0, width: 0, height: 0 };
    assert.equal(revealGeometry(hidden, 390, 844, true).x, 0);
});

test("a point outside the window is pulled back to its edge", () => {
    const g = revealGeometry({ left: 1500, top: -60, width: 40, height: 40 }, 1440, 900, false);
    assert.deepEqual([g.x, g.y], [1440, 0]);
});

test("the soft edge is 5% of the radius, never under 24px or over 64px", () => {
    assert.equal(revealGeometry(null, 390, 844, false).feather, Math.round(Math.ceil(Math.hypot(390, 844)) * 0.05));
    assert.equal(revealGeometry(null, 200, 200, false).feather, 24);
    assert.equal(revealGeometry(null, 2560, 1440, false).feather, 64);
});

test("the reveal grows only its radius, from nothing to the far corner, about one point", () => {
    const g = { x: 773, y: 44, r: 1300, feather: 64 };
    const [from, to] = revealKeyframes(g);
    assert.equal(from["--theme-reveal"], "0px");
    assert.equal(to["--theme-reveal"], "1300px");
    for (const k of [from, to]) {
        assert.equal(k["--theme-x"], "773px");
        assert.equal(k["--theme-y"], "44px");
        assert.equal(k["--theme-feather"], "64px");
    }
});

test("the reveal lasts 450-650ms on an ease-out curve", () => {
    assert.ok(REVEAL_MS >= 450 && REVEAL_MS <= 650);
    assert.match(REVEAL_EASING, /^ease-out$|^cubic-bezier\(/);
});

const desk = { light: "/d-l?v=1", dark: "/d-d?v=2" };
const pages = { light: "/pl-l?v=3 /pr-l?v=4", dark: "/pl-d?v=5 /pr-d?v=6" };

test("a still hero loads the next stage photo only when it is not the system theme's (that one is the page's own <img>)", () => {
    assert.deepEqual(heroImagesToWarm({ next: "dark", systemDark: false, storyLive: false, desk, pages }), ["/d-d?v=2"]);
    assert.deepEqual(heroImagesToWarm({ next: "dark", systemDark: true, storyLive: false, desk, pages }), []);
});

test("a live story also loads the next theme's cover face and both inner pages", () => {
    assert.deepEqual(heroImagesToWarm({ next: "light", systemDark: false, storyLive: true, desk, pages }), ["/d-l?v=1", "/pl-l?v=3", "/pr-l?v=4"]);
    assert.deepEqual(heroImagesToWarm({ next: "dark", systemDark: false, storyLive: true, desk, pages }), ["/d-d?v=2", "/pl-d?v=5", "/pr-d?v=6"]);
});

test("pages without the hero have nothing to load", () => {
    assert.deepEqual(heroImagesToWarm({ next: "dark", systemDark: false, storyLive: true, desk: {}, pages: {} }), []);
});

test("a press during a running reveal waits for it to finish, and a newer press supersedes it", async () => {
    const gate = createSwitchGate();
    let end;
    gate.track({ finished: new Promise((r) => { end = r; }) });
    assert.equal(gate.busy, true);
    const second = gate.begin();
    const order = [];
    const turn = gate.turn(second).then((ok) => order.push(ok));
    await Promise.resolve();
    assert.deepEqual(order, []); // still waiting: the running reveal has not finished
    const third = gate.begin(); // superseded while waiting
    end();
    await turn;
    assert.deepEqual(order, [false]);
    assert.equal(await gate.turn(third), true);
    assert.equal(gate.isStale(second), true);
});

test("the running reveal is forgotten once it has finished, rejected or not", async () => {
    const gate = createSwitchGate();
    gate.track({ finished: Promise.reject(new Error("skipped")) });
    await new Promise((r) => setTimeout(r, 0));
    assert.equal(gate.busy, false);
    assert.equal(await gate.turn(gate.begin()), true);
});

test("a press for the theme already shown has nothing to reveal", () => {
    assert.equal(alreadyShowing("dark", "dark"), true);
    assert.equal(alreadyShowing("light", "dark"), false);
});
