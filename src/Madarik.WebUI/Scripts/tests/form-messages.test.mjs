// Runs with `node --test` (part of npm run verify). Every validity state gets a page-language message.
import test from "node:test";
import assert from "node:assert/strict";
import { messageFor } from "../forms.js";

const page = {
    required: "مطلوب", email: "بريد", url: "رابط", minlength: "أدنى {0}", maxlength: "أقصى {0}",
    rangeMin: "أقل قيمة {0}", rangeMax: "أعلى قيمة {0}", invalid: "تحقّق",
};
const control = (state, extra = {}) => ({
    validity: { [state]: true }, dataset: {}, validationMessage: "Browser English", min: "1", max: "600", minLength: 8, maxLength: 120, ...extra,
});

test("range states use the page's language and the control's limits", () => {
    assert.equal(messageFor(control("rangeUnderflow"), page), "أقل قيمة 1");
    assert.equal(messageFor(control("rangeOverflow"), page), "أعلى قيمة 600");
});

test("length states fill in the limit", () => {
    assert.equal(messageFor(control("tooShort"), page), "أدنى 8");
    assert.equal(messageFor(control("tooLong"), page), "أقصى 120");
});

test("letters in a number field and step errors get the generic page message", () => {
    assert.equal(messageFor(control("badInput"), page), "تحقّق");
    assert.equal(messageFor(control("stepMismatch"), page), "تحقّق");
    assert.equal(messageFor(control("patternMismatch"), page), "تحقّق");
});

test("a bad link asks for a link, a bad email for an email", () => {
    assert.equal(messageFor(control("typeMismatch", { type: "url" }), page), "رابط");
    assert.equal(messageFor(control("typeMismatch", { type: "email" }), page), "بريد");
    assert.equal(messageFor(control("typeMismatch", { type: "url", dataset: { msgUrl: "أدخل رابطاً" } }), page), "أدخل رابطاً");
});

test("a message on the control wins", () => {
    assert.equal(messageFor(control("valueMissing", { dataset: { msgRequired: "اقبل الشروط" } }), page), "اقبل الشروط");
});

test("without page strings the browser message is the last resort", () => {
    assert.equal(messageFor(control("badInput"), {}), "Browser English");
});
