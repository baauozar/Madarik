// The classroom's completion rule and watch bar (classroom.js), plus the note time field.
import test from "node:test";
import assert from "node:assert/strict";
import { clock, toSeconds, westernDigits, requiredSeconds, watchedSeconds, watchPercent, isLocked } from "../classroom-logic.js";

test("the time field shows mm:ss and h:mm:ss from an hour on", () => {
    assert.equal(clock(65), "01:05");
    assert.equal(clock(3599), "59:59");
    assert.equal(clock(3600), "1:00:00");
    assert.equal(clock(4272), "1:11:12");
});

test("a typed time is read like the server reads it", () => {
    assert.equal(toSeconds("1:05"), 65);
    assert.equal(toSeconds("90"), 90);
    assert.equal(toSeconds("1:11:12"), 4272);
    assert.equal(toSeconds("1:75"), null);
    assert.equal(toSeconds("1:11:99"), null);
    assert.equal(toSeconds("abc"), null);
    assert.equal(toSeconds(""), null);
});

test("Arabic-Indic and Persian digits become Western digits", () => {
    assert.equal(westernDigits("١٢:٣٠"), "12:30");
    assert.equal(westernDigits("۱۲۳"), "123");
    assert.equal(westernDigits("12:30"), "12:30");
});

test("80 percent of the typed duration is required until the player reports its own length", () => {
    assert.equal(requiredSeconds(600, 0, 480), 480);
    assert.equal(requiredSeconds(0, 600, 0), 0);
    assert.equal(requiredSeconds(600, 600, 480), 480);
});

test("a video shorter than the typed duration sets the requirement, by at most one minute", () => {
    assert.equal(requiredSeconds(600, 570, 480), 456); // 570 s video: 80% = 456
    assert.equal(requiredSeconds(600, 300, 480), 432); // far shorter: clamped to 540 s, 80% = 432
    assert.equal(requiredSeconds(600, 700, 480), 480); // longer video: the typed duration still rules
});

test("watched seconds add the recorded, in-flight and counted parts", () => {
    assert.equal(watchedSeconds(100, 30, 12.9), 142);
    assert.equal(watchedSeconds(0, 0, undefined), 0);
});

test("the bar is capped at 100 and the complete button unlocks only at 100", () => {
    assert.equal(watchPercent(240, 480), 50);
    assert.equal(watchPercent(479, 480), 99);
    assert.equal(watchPercent(900, 480), 100);
    assert.equal(isLocked(99), true);
    assert.equal(isLocked(100), false);
});

test("seconds in flight keep the bar from dropping while a heartbeat is unanswered", () => {
    const before = watchPercent(watchedSeconds(400, 0, 80), 480);
    const during = watchPercent(watchedSeconds(400, 80, 0), 480);
    assert.equal(before, 100);
    assert.equal(during, 100);
});
