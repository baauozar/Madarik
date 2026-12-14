// The lounge's message list, kept by message id (pure: tested in Scripts/tests/lounge-history.test.mjs).
// Each join sends the recent history. The group is joined before the history is read, so a live message can arrive
// before the history that already contains it, or just after the history was read: merging by id keeps exactly one copy
// of each and loses neither.

const time = (msg) => String(msg?.sentAtUtc ?? "");
const byTime = (a, b) => (time(a) < time(b) ? -1 : time(a) > time(b) ? 1 : String(a.id) < String(b.id) ? -1 : String(a.id) > String(b.id) ? 1 : 0);

/** The list after a history payload: the history, plus shown messages it does not hold that are not older than it. */
export const mergeHistory = (shown, history) => {
    const items = Array.isArray(history) ? history.filter((m) => m?.id) : [];
    const ids = new Set(items.map((m) => m.id));
    const oldest = items.length ? time(items.reduce((a, b) => (byTime(a, b) <= 0 ? a : b))) : "";
    const kept = shown.filter((m) => !ids.has(m.id) && time(m) >= oldest);
    return [...items, ...kept].sort(byTime);
};

/** The list after a live message, or null when that message is already shown. */
export const addLive = (shown, msg) => (!msg?.id || shown.some((m) => m.id === msg.id) ? null : [...shown, msg].sort(byTime));
