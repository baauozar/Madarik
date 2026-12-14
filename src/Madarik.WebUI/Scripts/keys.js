// The typed Latin letter first, so Dvorak, Colemak and Workman get the letter on the key (on Dvorak the key that types
// "x" sits at KeyB: Ctrl+X must cut, not turn into Bold). A non-Latin layout types no Latin letter (Arabic: the key
// labelled T types "ف"), so it falls back to the physical key (e.code "KeyT"), else the shortcuts never fired.
// Keys without a letter code fall back to e.key.
export const shortcutKey = (e) => {
    const typed = String(e?.key ?? "").toLowerCase();
    if (/^[a-z]$/.test(typed)) return typed;
    return typeof e?.code === "string" && /^Key[A-Z]$/.test(e.code) ? e.code.slice(3).toLowerCase() : typed;
};
