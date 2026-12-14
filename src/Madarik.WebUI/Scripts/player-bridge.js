// Reads the real playback state of the classroom video. The CSP allows no external scripts, so instead of loading the
// YouTube IFrame API or Vimeo's player.js this speaks their postMessage protocols directly (the same messages those
// libraries send):
//   YouTube (embed URL carries enablejsapi=1&origin=...): we post {event:"listening"}, the player answers with
//     infoDelivery messages ({currentTime, playerState}); commands are {event:"command", func, args}.
//   Vimeo: we post {method:"addEventListener", value:"timeupdate"|"play"|"pause"|"ended"}; the player answers with
//     {event:"timeupdate", data:{seconds}}; commands are {method:"setCurrentTime"|"play", value}.
// Only messages from the iframe's own window and the expected origin are read.
//
// "played" counts natural forward progress only: a step between two time updates counts when the player is playing,
// the tab is visible and the step is small (0 < d <= MAX_STEP). Seeking, paused tabs and background tabs add nothing.

const YOUTUBE_ORIGINS = ["https://www.youtube-nocookie.com", "https://www.youtube.com"];
const VIMEO_ORIGIN = "https://player.vimeo.com";
const MAX_STEP = 3; // seconds of video between two updates (covers 2x speed and update jitter)
const HANDSHAKE_MS = 1000;
const HANDSHAKE_TRIES = 20;

export function createPlayerBridge(iframe) {
    const kind = iframe?.dataset.player;
    if (kind !== "youtube" && kind !== "vimeo") return null;

    const state = { ready: false, playing: false, time: null, played: 0, duration: null };
    const listeners = new Set();
    const target = () => iframe.contentWindow;

    const post = (msg) => {
        const origin = kind === "vimeo" ? VIMEO_ORIGIN : new URL(iframe.src).origin;
        try { target()?.postMessage(JSON.stringify(msg), origin); } catch { /* iframe navigating */ }
    };

    const onTime = (t) => {
        if (typeof t !== "number" || !Number.isFinite(t)) return;
        if (state.playing && state.time !== null && !document.hidden) {
            const d = t - state.time;
            if (d > 0 && d <= MAX_STEP) state.played += d;
        }
        state.time = t;
        listeners.forEach((fn) => fn(state));
    };

    const parse = (data) => {
        if (typeof data !== "string") return data && typeof data === "object" ? data : null;
        try { return JSON.parse(data); } catch { return null; }
    };

    window.addEventListener("message", (e) => {
        if (e.source !== target()) return;
        const ok = kind === "vimeo" ? e.origin === VIMEO_ORIGIN : YOUTUBE_ORIGINS.includes(e.origin);
        if (!ok) return;
        const msg = parse(e.data);
        if (!msg) return;

        if (kind === "youtube") {
            if (msg.event === "onReady" || msg.event === "initialDelivery") state.ready = true;
            if (msg.event === "onStateChange" && typeof msg.info === "number") state.playing = msg.info === 1;
            if (msg.event === "infoDelivery" || msg.event === "initialDelivery") {
                state.ready = true;
                if (typeof msg.info?.playerState === "number") state.playing = msg.info.playerState === 1;
                if (typeof msg.info?.duration === "number" && msg.info.duration > 0) state.duration = msg.info.duration;
                if (msg.info && "currentTime" in msg.info) onTime(msg.info.currentTime);
            }
            return;
        }

        switch (msg.event) {
            case "ready":
                if (!state.ready) subscribeVimeo();
                state.ready = true;
                break;
            case "play":
            case "playing":
                state.ready = true;
                state.playing = true;
                break;
            case "pause":
            case "ended":
                state.playing = false;
                break;
            case "seeked":
                state.time = typeof msg.data?.seconds === "number" ? msg.data.seconds : state.time;
                break;
            case "timeupdate":
                state.ready = true;
                if (typeof msg.data?.duration === "number" && msg.data.duration > 0) state.duration = msg.data.duration;
                onTime(msg.data?.seconds);
                break;
        }
    });

    const subscribeVimeo = () => {
        ["play", "pause", "ended", "seeked", "timeupdate"].forEach((value) => post({ method: "addEventListener", value }));
    };

    // The player may load before or after this runs: keep knocking until it answers.
    let tries = 0;
    const knock = () => {
        if (state.ready || tries++ >= HANDSHAKE_TRIES) return;
        if (kind === "youtube") post({ event: "listening", id: iframe.id, channel: "widget" });
        else subscribeVimeo();
        setTimeout(knock, HANDSHAKE_MS);
    };
    iframe.addEventListener("load", () => { state.ready = false; state.time = null; tries = 0; knock(); });
    knock();

    return {
        state,
        onUpdate: (fn) => listeners.add(fn),
        /** Seconds played since the last call to take(); the remainder stays for the next beat. */
        take() {
            const whole = Math.floor(state.played);
            state.played -= whole;
            return whole;
        },
        giveBack(seconds) { state.played += seconds; },
        /** Seek without reloading the iframe. Returns false when the player has not answered yet. */
        seek(seconds) {
            if (!state.ready) return false;
            state.time = seconds;
            if (kind === "youtube") {
                post({ event: "command", func: "seekTo", args: [seconds, true], id: iframe.id, channel: "widget" });
                post({ event: "command", func: "playVideo", args: [], id: iframe.id, channel: "widget" });
            } else {
                post({ method: "setCurrentTime", value: seconds });
                post({ method: "play" });
            }
            return true;
        }
    };
}
