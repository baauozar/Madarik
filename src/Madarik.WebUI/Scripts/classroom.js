// Classroom behaviour (the CSP allows no inline script). The server data rides on #classroomRoot:
//   data-enrollment-id, data-lecture-id, data-resume (seconds). Nothing is evaluated; the markup works without this file.
//   - timestamp buttons ([data-seek-seconds]) fill the note / question / complete fields and restart the video there
//   - theater mode (button #toggleTheaterModeBtn, key T) hides the side column; key N focuses the quick note field.
//     The letter keys can be switched off with #toggleShortcutsBtn (WCAG 2.1.4); the choice is kept in localStorage.
//   - watch evidence read from the player itself (player-bridge.js): every 30s, when the tab is hidden and before the
//     "complete" form is sent, the seconds actually played and the current position go to the heartbeat endpoint.
//     The server caps played seconds by the real time between beats, so an open tab with a paused video adds nothing.

import { createPlayerBridge } from "./player-bridge.js";
import { shortcutKey } from "./keys.js";
import { embedUrl } from "./embed-url.js";
import { withTransition } from "./view-transition.js";
import { clock, toSeconds, westernDigits, requiredSeconds, watchedSeconds as sumWatched, watchPercent, isLocked } from "./classroom-logic.js";

const HEARTBEAT_MS = 30000;
const MAX_SECONDS = 14400;

export function initClassroom() {
    const root = document.querySelector("[data-classroom]");
    if (!root) return;

    const iframe = document.getElementById("classroomVideoIframe");
    const noteInput = document.getElementById("noteTimestampInput");
    const quickNote = document.getElementById("quickNoteContentInput");
    const questionInput = document.getElementById("questionTimestampInput");
    [noteInput, questionInput].forEach((el) => {
        if (!el) return;
        // The message is in the page language (data-time-invalid), not the browser's.
        const check = () => el.setCustomValidity(toSeconds(el.value) === null ? (el.dataset.timeInvalid || "") : "");
        el.addEventListener("input", () => {
            const fixed = westernDigits(el.value);
            if (fixed !== el.value) el.value = fixed;
            check();
        });
        el.form?.addEventListener("submit", () => {
            const sec = toSeconds(el.value);
            if (sec !== null) el.value = String(Math.min(14400, sec));
        });
    });
    const completeInput = document.getElementById("completeWatchedInput");
    const durationInput = document.getElementById("completeDurationInput");
    const layout = document.getElementById("classroomLayout");
    const theaterBtn = document.getElementById("toggleTheaterModeBtn");
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)");

    const player = createPlayerBridge(iframe);

    // ---------- Syllabus: bring the current lesson into view inside the side column (the page itself does not move) ----------
    const aside = document.getElementById("classroomSyllabusAside");
    const current = aside?.querySelector('.lesson[aria-current="page"]');
    if (aside && current) {
        const a = aside.getBoundingClientRect();
        const c = current.getBoundingClientRect();
        if (c.top < a.top || c.bottom > a.bottom) aside.scrollTop += c.top - a.top - (aside.clientHeight - c.height) / 2;
    }
    // After "complete" the next lesson opens: its row is marked for two seconds so the eye finds where it landed.
    const doneKey = "mdk-next-lesson";
    try {
        if (sessionStorage.getItem(doneKey) === root.dataset.lectureId && current) {
            current.dataset.landed = "1";
            setTimeout(() => { delete current.dataset.landed; }, 2000);
        }
        sessionStorage.removeItem(doneKey);
    } catch { /* private mode */ }
    document.getElementById("completeButton")?.form?.addEventListener("submit", (e) => {
        const next = e.target.querySelector('input[name="nextLectureId"]')?.value;
        try { if (!e.defaultPrevented && next) sessionStorage.setItem(doneKey, next); } catch { /* private mode */ }
    });

    // ---------- Theater mode ----------
    // The player and the side column get view-transition names (set from here: the CSP allows CSSOM, not style blocks), so
    // the switch cross-fades; reduced motion or no support switches at once.
    const flip = () => {
        const on = layout.classList.toggle("classroom--theater");
        theaterBtn?.setAttribute("aria-pressed", String(on));
    };
    const toggleTheater = () => {
        if (!layout) return;
        if (!document.startViewTransition || reduced.matches) { flip(); return; }
        const playerPanel = layout.querySelector(".classroom__main > .panel");
        const sideColumn = layout.querySelector(".classroom__aside");
        if (playerPanel) playerPanel.style.viewTransitionName = "cr-player";
        if (sideColumn) sideColumn.style.viewTransitionName = "cr-aside";
        withTransition(flip);
    };
    theaterBtn?.addEventListener("click", toggleTheater);

    // ---------- Shortcuts: T = theater, N = quick note (can be turned off) ----------
    const shortcutsBtn = document.getElementById("toggleShortcutsBtn");
    const storage = {
        get: () => { try { return localStorage.getItem("mdk-shortcuts"); } catch { return null; } },
        set: (v) => { try { localStorage.setItem("mdk-shortcuts", v); } catch { /* private mode */ } }
    };
    let shortcutsOn = storage.get() !== "off";
    shortcutsBtn?.setAttribute("aria-pressed", String(shortcutsOn));
    shortcutsBtn?.addEventListener("click", () => {
        shortcutsOn = !shortcutsOn;
        shortcutsBtn.setAttribute("aria-pressed", String(shortcutsOn));
        storage.set(shortcutsOn ? "on" : "off");
    });

    document.addEventListener("keydown", (e) => {
        if (!shortcutsOn) return;
        const tag = (document.activeElement?.tagName || "").toLowerCase();
        if (["input", "textarea", "select"].includes(tag) || e.ctrlKey || e.metaKey || e.altKey) return;
        const key = shortcutKey(e);
        if (key === "t") {
            e.preventDefault();
            toggleTheater();
        } else if (key === "n" && quickNote) {
            e.preventDefault();
            // The note field lives in the notes tab: select it (synchronously), then focus.
            document.querySelector("[data-tabs]")?.dispatchEvent(new CustomEvent("tabs:select", { detail: { tab: "notes" } }));
            quickNote.focus();
            quickNote.scrollIntoView({ behavior: reduced.matches ? "auto" : "smooth", block: "center" });
        }
    });
    // The shortcuts above are listening from here on (this script loads after first paint; tests wait for the flag).
    root.dataset.ready = "true";

    // ---------- Timestamp seek ----------
    document.addEventListener("click", (e) => {
        const btn = e.target.closest("[data-seek-seconds]");
        if (!btn) return;
        const sec = parseInt(btn.getAttribute("data-seek-seconds") || "0", 10) || 0;
        [noteInput, questionInput].forEach((el) => { if (el) el.value = clock(sec); });
        if (!iframe) return;
        if (!player?.seek(sec)) {
            const base = embedUrl(iframe.getAttribute("data-base-src"));
            if (!base) return;
            iframe.src = iframe.dataset.player === "vimeo"
                ? `${base}${base.includes("?") ? "&" : "?"}autoplay=1#t=${sec}s`
                : `${base}${base.includes("?") ? "&" : "?"}start=${sec}&autoplay=1`;
        }
        iframe.scrollIntoView({ behavior: reduced.matches ? "auto" : "smooth", block: "center" });
    });

    // ---------- Watch evidence (live bar) ----------
    const evidence = document.getElementById("watchEvidence");
    const storedRequired = parseInt(evidence?.dataset.required || "0", 10) || 0;
    const storedDuration = parseInt(evidence?.dataset.duration || "0", 10) || 0;
    // The lesson's typed duration can be longer than the video (a rounded-up minute, a typo): the player's own length
    // then sets the 80%, never below half the typed duration (the same rule as CompleteLectureCommandHandler).
    let required = storedRequired;
    const useReportedDuration = (seconds) => { required = requiredSeconds(storedDuration, seconds, required); };
    // Watched seconds = what the server has on record + what a heartbeat is carrying right now + what the player counted
    // since. The seconds in flight used to drop out of the sum until the server answered: an update in that gap pulled
    // the bar back (100% -> 88%) and locked the button, and when the video had ended or was paused no later update came
    // to fix it, so a student who watched it all could not finish the lesson.
    let playedTotal = parseInt(evidence?.dataset.played || "0", 10) || 0;
    let inFlight = 0;
    const watchedSeconds = () => sumWatched(playedTotal, inFlight, player?.state.played);
    const showEvidence = () => {
        if (!evidence || required <= 0) return;
        const pct = watchPercent(watchedSeconds(), required);
        const label = evidence.querySelector("[data-watch-pct]");
        if (label) label.textContent = `${pct}%`;
        evidence.querySelector("[role=progressbar]")?.setAttribute("aria-valuenow", String(pct));
        evidence.querySelector(".bar > i")?.style.setProperty("--p", String(pct / 100));
        setGate(pct);
    };

    // The "mark complete" button stays aria-disabled until the evidence bar is full (the server keeps the 80% rule). A click while
    // it is locked sends nothing and moves focus to the hint that says why.
    const completeButton = document.getElementById("completeButton");
    const completeHint = document.getElementById("completeHint");
    // Once open it stays open: watched seconds only grow, and the server still checks the 80% itself. A button that
    // locked again after a heartbeat answer moved (the hint came back) and took the next click away.
    let unlocked = false;
    const setGate = (pct) => {
        if (!completeButton || !evidence || unlocked) return;
        const locked = isLocked(pct);
        unlocked = !locked;
        if (locked) completeButton.setAttribute("aria-disabled", "true"); else completeButton.removeAttribute("aria-disabled");
        // Look only: ghost while locked (the watch bar above explains why), primary with one small pop once it opens.
        completeButton.classList.toggle("btn--ghost", locked);
        completeButton.classList.toggle("btn--primary", !locked);
        if (!locked) completeButton.dataset.pop = "1";
        if (locked) completeButton.setAttribute("aria-describedby", "completeHint"); else completeButton.removeAttribute("aria-describedby");
        if (completeHint) completeHint.hidden = !locked;
    };
    completeButton?.form?.addEventListener("submit", (e) => {
        showEvidence(); // decide on the count as it is now, never on a state painted earlier
        if (completeButton.getAttribute("aria-disabled") !== "true") return;
        e.preventDefault();
        e.stopImmediatePropagation();
        if (completeHint) { completeHint.hidden = false; completeHint.focus(); }
    }, true);

    // The first click on "complete" after watching sometimes went to the YouTube frame above it (Chromium routed it by
    // a stale hit-test): while a mouse is on the lesson bar the frame takes no pointer events; it gets them back as
    // soon as it moves over the video again. Touch is left alone: a tap has no hover, so the class would eat the next tap on the video.
    const playerBox = iframe?.closest(".player");
    const bar = completeButton?.closest(".player__bar");
    if (playerBox && bar) {
        bar.addEventListener("pointerenter", (e) => { if (e.pointerType === "mouse") playerBox.classList.add("player--inert"); });
        playerBox.addEventListener("pointerenter", () => playerBox.classList.remove("player--inert"));
    }

    // ---------- Heartbeat ----------
    const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
    const enrollmentId = root.dataset.enrollmentId;
    const lectureId = root.dataset.lectureId;
    if (!player || !token || !enrollmentId || !lectureId) return;

    // The note / question time follows the video until the student edits it or starts writing the text.
    [noteInput, questionInput].forEach((el) => el?.addEventListener("input", () => { el.dataset.touched = "1"; }));
    const followsPlayer = (el) => {
        if (!el || el.dataset.touched === "1" || document.activeElement === el) return false;
        const text = el.form?.querySelector("textarea");
        return !text || text.value.trim() === "";
    };

    let lastSentPosition = -1;
    player.onUpdate((st) => {
        const pos = Math.min(MAX_SECONDS, Math.floor(st.time || 0));
        if (completeInput) completeInput.value = String(pos);
        if (st.duration) {
            if (durationInput) durationInput.value = String(Math.floor(st.duration));
            useReportedDuration(st.duration);
        }
        [noteInput, questionInput].forEach((el) => { if (followsPlayer(el)) el.value = clock(pos); });
        showEvidence();
    });

    const beat = (keepalive = false) => {
        const position = Math.min(MAX_SECONDS, Math.floor(player.state.time || 0));
        const played = player.take();
        if (played <= 0 && position === lastSentPosition) return Promise.resolve();
        const body = new URLSearchParams({
            enrollmentId,
            courseLectureId: lectureId,
            positionSeconds: String(position),
            playedSeconds: String(played)
        });
        inFlight += played;
        return fetch("/student/classroom/heartbeat", {
            method: "POST",
            keepalive,
            headers: { "Content-Type": "application/x-www-form-urlencoded", RequestVerificationToken: token },
            body: body.toString()
        }).then(async (res) => {
            if (!res.ok) throw new Error(String(res.status));
            inFlight -= played;
            // The server's own total (it caps by real time, so it can be a little less than the browser counted).
            const recorded = await res.json().then((d) => d?.played).catch(() => null);
            playedTotal = typeof recorded === "number" ? recorded : playedTotal + played;
            lastSentPosition = position;
        }).catch(() => {
            inFlight -= played;
            player.giveBack(played); /* offline or throttled: the next beat carries it */
        }).finally(showEvidence);
    };

    setInterval(() => { beat(); }, HEARTBEAT_MS);
    document.addEventListener("visibilitychange", () => { if (document.hidden) beat(true); });
    window.addEventListener("pagehide", () => { beat(true); });

    // What was watched since the last beat rides in the "complete" form itself; the server records it before it checks
    // the 80%. The form used to be held back while a heartbeat was sent and then re-sent with requestSubmit(): the
    // browser sometimes dropped that second submit, so the first click on "Complete" did nothing.
    const completeForm = completeInput?.form;
    const pendingInput = document.getElementById("completePendingPlayedInput");
    completeForm?.addEventListener("submit", (e) => {
        if (e.defaultPrevented || !pendingInput) return;
        // The seconds a heartbeat is still carrying go too: if that beat is lost the form still has them, and if it
        // lands first the server's real-time cap keeps them from counting twice.
        const played = player.take() + inFlight;
        pendingInput.value = String(Number(pendingInput.value || "0") + played);
    });
    // Back from the browser cache: the seconds already went with the earlier submit.
    window.addEventListener("pageshow", (e) => { if (e.persisted && pendingInput) pendingInput.value = "0"; });
}
