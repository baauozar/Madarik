// Picks the form of a counted noun: 1, 2, 3 to 10, otherwise "many" (so 0, 11, 100 and 111 take "many", 103 takes "few").
// Same rule as Helpers/ArabicPlural.cs: change both together (this test and the C# one both read Scripts/tests/plural-cases.json).
export const pluralForm = (n) => {
    const m = Math.abs(n) % 100;
    return n === 1 ? "one" : n === 2 ? "two" : (m >= 3 && m <= 10) ? "few" : "many";
};
