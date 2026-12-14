// The browser twin of BidiText: Latin runs in typed text are found the same way as on the server.
import test from "node:test";
import assert from "node:assert/strict";
import { splitLatin } from "../bidi-text.js";

const latin = (text) => splitLatin(text).filter((p) => p.latin).map((p) => p.text);

test("C++, .NET and C# keep their symbols inside the run", () => {
    assert.deepEqual(latin("تعلمت C++ و .NET و C# اليوم"), ["C++", ".NET", "C#"]);
});

test("a multi-word name is one run and Arabic stays outside", () => {
    assert.deepEqual(latin("دورة ASP.NET Core MVC ممتازة"), ["ASP.NET Core MVC"]);
    assert.equal(splitLatin("دورة ممتازة").some((p) => p.latin), false);
});

test("the parts rebuild the original text", () => {
    const text = "مرحبا Node.js والعالم 2026";
    assert.equal(splitLatin(text).map((p) => p.text).join(""), text);
});
