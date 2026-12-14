// The classroom's pure rules (no DOM), so node --test can check them. classroom.js wires them to the page.

/** The note and question time fields show mm:ss (h:mm:ss from an hour on). */
export const clock = (sec) => {
    const two = (n) => String(n).padStart(2, "0");
    return sec >= 3600 ? `${Math.floor(sec / 3600)}:${two(Math.floor(sec % 3600 / 60))}:${two(sec % 60)}` : `${two(Math.floor(sec / 60))}:${two(sec % 60)}`;
};

/** "mm:ss" (seconds 00-59), "h:mm:ss" or plain seconds; anything else is null. Mirrors VideoTimestamp.ToSeconds on the server. */
export const toSeconds = (text) => {
    const h = /^\s*(\d{1,2}):(\d{2}):(\d{2})\s*$/.exec(text || ""); // 1:11:12, the clock from an hour on
    if (h) return +h[2] > 59 || +h[3] > 59 ? null : +h[1] * 3600 + +h[2] * 60 + +h[3];
    const m = /^\s*(?:(\d{1,3}):)?(\d{1,5})\s*$/.exec(text || "");
    if (!m) return null;
    const s = parseInt(m[2], 10);
    if (m[1] && s > 59) return null;
    return (m[1] ? parseInt(m[1], 10) * 60 : 0) + s;
};

/** Arabic-Indic and Persian digits become 0-9 (the site shows Western digits). */
export const westernDigits = (t) => t.replace(/[\u0660-\u0669\u06F0-\u06F9]/g, (d) => String(d.charCodeAt(0) & 0xF));

/**
 * Seconds that must be watched (80%). The lesson's typed duration can be longer than the video (a rounded-up minute, a typo):
 * the player's own length then sets it, never more than one minute below the typed duration. Same rule as
 * CompleteLectureCommandHandler.EffectiveDurationSeconds. Without a reported length the stored requirement stays.
 */
export const requiredSeconds = (storedDuration, reportedSeconds, storedRequired) => {
    if (!storedDuration || !reportedSeconds) return storedRequired;
    const effective = Math.min(storedDuration, Math.max(Math.floor(reportedSeconds), storedDuration - 60));
    return Math.ceil(effective * 0.8);
};

/** Watched = what the server has on record + what a heartbeat is carrying + what the player counted since. */
export const watchedSeconds = (playedTotal, inFlight, playerPlayed) => playedTotal + inFlight + Math.floor(playerPlayed || 0);

/** The percentage on the watch bar, 0 to 100. */
export const watchPercent = (watched, required) => Math.min(100, Math.floor((watched * 100) / required));

/** The "mark complete" button is locked until the bar is full. */
export const isLocked = (pct) => pct < 100;
