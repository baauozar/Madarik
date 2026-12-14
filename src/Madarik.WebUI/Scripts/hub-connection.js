// Shared SignalR resilience for realtime.js and lounge.js: automatic reconnect with backoff after a drop,
// a retrying first start (withAutomaticReconnect alone never retries a failed first connect),
// and one place that tells "browser offline" apart from "server or connection error".
// The server can also refuse for good: 403 at negotiate, or the hub error "staff-2fa-required" (a staff account without
// two-factor, see StaffTwoFactorHubFilter). Retrying cannot fix either, so both stop the connection.
import * as signalR from "@microsoft/signalr";
import { refusalCode } from "./hub-errors.js";

export const steps = [0, 2000, 5000, 10000, 20000, 30000];
// Backing off to 30 s with a little jitter so many tabs do not hit the server together.
export const delayFor = (attempt) => {
    const base = steps[Math.min(attempt, steps.length - 1)];
    return base === 0 ? 0 : base + Math.floor(Math.random() * 1000);
};
// The backoff starts again from zero only after the connection has stayed up this long, so a connection that opens
// and drops at once climbs the steps instead of hammering the server.
const stableAfterMs = 30000;

const statusOf = (error, code) =>
    error?.statusCode === code || new RegExp(`Status code '${code}'`).test(String(error?.message ?? ""));

// The server answers 401 to a hub request whose session was ended (account locked or deleted, role removed).
// The negotiate error keeps the status only in its message.
const unauthorized = (error) => statusOf(error, 401);

/** True when the server refused this account for good (403 at negotiate, or the staff two-factor hub error). */
// "not-enrolled" is permanent too (enrolment removed or refunded): retrying every 30 s could never succeed.
export const isRefusal = (error) => refusalCode(error) !== null;

// One reload per tab for a 401: the page request signs out and shows the reason. If the page still loads signed in
// (another server has not heard of the cutoff yet), a second 401 stops the live connection instead of reloading again.
// The flag is cleared after a successful start.
const reloadFlag = "madarik:hub-401-reload";
const store = () => { try { return window.sessionStorage; } catch { return null; } };
/** Reloads and returns true on the first 401; returns false on the second one in a row. */
const reloadOnceForUnauthorized = () => {
    try {
        const s = store();
        if (s?.getItem(reloadFlag)) return false;
        s?.setItem(reloadFlag, "1");
    } catch {
        // Storage refused (quota, privacy mode): reload anyway, as before.
    }
    window.location.reload();
    return true;
};
const clearReloadFlag = () => { try { store()?.removeItem(reloadFlag); } catch { /* nothing to clear */ } };

// Per-connection state shared by the automatic reconnect (buildHub) and the start loop (startWithRetry).
const states = new WeakMap();

export const buildHub = (url) => {
    const state = { attempt: 0, stopped: false };
    const connection = new signalR.HubConnectionBuilder()
        .withUrl(url)
        // null stops reconnecting: onclose then tries one start, which reloads the page on 401 and stops on a refusal.
        .withAutomaticReconnect({
            nextRetryDelayInMilliseconds: (ctx) =>
                state.stopped || unauthorized(ctx.retryReason) || isRefusal(ctx.retryReason) ? null : delayFor(state.attempt++)
        })
        .build();
    states.set(connection, state);
    return connection;
};

/** "offline" when the browser reports no network, otherwise "error" (server down, hub rejected, timeout). */
export const failureKind = () => (navigator.onLine === false ? "offline" : "error");

/**
 * Starts the connection and keeps trying until it connects, the connection is stopped by the page, or the server
 * ended the session or refused the account. onFailed(kind, reason) runs after every failed attempt, with kind "offline",
 * "error" or "refused" (no more retries; reason is the refusalCode); onStarted() after success. Returns a function that stops for good.
 */
export const startWithRetry = (connection, { onFailed, onStarted } = {}) => {
    const state = states.get(connection);
    // Only connections made by buildHub carry the shared backoff state; failing loudly beats a TypeError later.
    if (!state) throw new Error("startWithRetry needs a connection created by buildHub");
    let timer = 0;
    let stableTimer = 0;

    const markUnstable = () => window.clearTimeout(stableTimer);
    const markStarted = () => {
        markUnstable();
        stableTimer = window.setTimeout(() => { state.attempt = 0; }, stableAfterMs);
    };
    const onOnline = () => {
        if (state.stopped) return;
        state.attempt = 0;
        tryStart();
    };
    const onOffline = () => {
        if (!state.stopped && connection.state !== signalR.HubConnectionState.Connected) onFailed?.("offline");
    };
    const stop = () => {
        state.stopped = true;
        window.removeEventListener("online", onOnline);
        window.removeEventListener("offline", onOffline);
        window.clearTimeout(timer);
        markUnstable();
    };
    let refusal = null;
    const refuse = async (error) => {
        refusal = refusalCode(error);
        stop();
        try { await connection.stop(); } catch { /* already closed */ }
        onFailed?.("refused", refusal);
    };
    const retryLater = () => {
        onFailed?.(failureKind());
        timer = window.setTimeout(tryStart, delayFor(state.attempt++));
    };

    async function tryStart() {
        window.clearTimeout(timer);
        if (state.stopped || connection.state !== signalR.HubConnectionState.Disconnected) return;
        try {
            await connection.start();
        } catch (error) {
            if (isRefusal(error)) {
                await refuse(error);
                return;
            }
            if (unauthorized(error)) {
                // Session ended: the page request signs out and shows the reason, instead of retrying forever.
                stop();
                if (!reloadOnceForUnauthorized()) onFailed?.(failureKind());
                return;
            }
            retryLater();
            return;
        }
        clearReloadFlag();
        markStarted();
        try {
            await onStarted?.();
        } catch (error) {
            if (isRefusal(error)) {
                await refuse(error);
                return;
            }
            // Connected but the follow-up call (joining the group) failed: drop it so onclose runs the normal retry.
            await connection.stop();
        }
    }

    connection.onreconnecting(markUnstable);
    connection.onreconnected(markStarted);
    // Connection closed after the automatic reconnect gave up (or the first start dropped): begin again.
    connection.onclose(() => {
        markUnstable();
        if (state.stopped) return;
        retryLater();
    });
    // Coming back online should not wait for the next backoff step.
    window.addEventListener("online", onOnline);
    window.addEventListener("offline", onOffline);

    tryStart();
    return stop;
};
