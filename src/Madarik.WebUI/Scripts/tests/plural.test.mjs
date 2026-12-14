// Runs with `node --test` (part of npm run verify). The cases live in plural-cases.json, which the C# rule's test also reads.
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { pluralForm } from "../plural.js";

const cases = JSON.parse(readFileSync(new URL("./plural-cases.json", import.meta.url), "utf8"));

for (const { n, form } of cases) {
    test(`pluralForm(${n}) is ${form}`, () => assert.equal(pluralForm(n), form));
}
