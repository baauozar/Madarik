// Live course lounge (classroom chat) over SignalR. Its own esbuild entry so SignalR only loads on the classroom page.
// Everything it needs comes from data-* attributes on [data-lounge] (already localized by the server), and every message
// is built with createElement/textContent: no inline script, no innerHTML.
import { buildHub, isRefusal, startWithRetry } from "./hub-connection.js";
import { setBidiText } from "./bidi-text.js";
import { HubErrors, Refusals, hubErrorCode, refusalCode } from "./hub-errors.js";
import { addLive, mergeHistory } from "./lounge-history.js";

function initLounge(root) {
    const courseId = root.dataset.courseId;
    const box = root.querySelector("[data-lounge-box]");
    const emptyHint = root.querySelector("[data-lounge-empty]");
    // Screen readers hear new live messages only, not the history redrawn on every join.
    const announcer = root.querySelector("[data-lounge-announce]");
    const form = root.querySelector("[data-lounge-form]");
    const input = form?.querySelector("input");
    const dot = root.querySelector("[data-lounge-dot]");
    const statusText = root.querySelector("[data-lounge-status]");
    if (!courseId || !box || !form || !input) return;

    const isRtl = document.documentElement.dir === "rtl";
    // Page language, Western digits, Gregorian calendar (the browser locale could print Arabic-Indic digits).
    const timeFormat = new Intl.DateTimeFormat(isRtl ? "ar-u-nu-latn-ca-gregory" : "en", { hour: "2-digit", minute: "2-digit" });

    const setStatus = (state, label) => {
        if (dot) dot.className = `dot dot--${state}`;
        if (statusText && label) statusText.textContent = label;
    };

    const el = (tag, className, text) => {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined) node.textContent = text;
        return node;
    };

    const messageNode = (msg) => {

        const who = el("div");
        // User text in either language: dir="auto" lets each name and message pick its own direction.
        const name = el("strong");
        setBidiText(name, msg.senderName ?? "");
        name.dir = "auto";
        who.append(name);
        if (msg.isInstructor) who.append(" ", el("span", "lounge__tag", root.dataset.labelInstructor || ""));

        const sent = msg.sentAtUtc ? new Date(msg.sentAtUtc) : null;
        const time = el("span", "num", sent && !isNaN(sent.getTime()) ? timeFormat.format(sent) : (msg.sentAt || ""));

        const meta = el("div", "lounge__meta");
        meta.append(who, time);

        const wrapper = el("div", "lounge__msg");
        wrapper.dataset.id = msg.id;
        // A moderator hid it: the text is gone (the server sends it empty); say so instead of leaving a hole.
        const hidden = Boolean(msg.isHiddenByModerator);
        const text = el("p", hidden ? "lounge__hidden muted" : "");
        setBidiText(text, hidden ? (root.dataset.labelHidden || "") : (msg.messageText ?? ""));
        text.dir = "auto";
        wrapper.append(meta, text);
        // Report only another person's message that is still visible. A live message does not say whose it is, so the
        // button waits for the next history load (isMine === false), and is never shown on your own message.
        if (msg.isMine === false && !hidden && root.dataset.labelReport && document.getElementById("reportDialog")) {
            const report = el("button", "icon-btn lounge__report");
            report.type = "button";
            report.dataset.reportOpen = "";
            report.dataset.reportTarget = "LoungeMessage";
            report.dataset.reportId = msg.id;
            report.setAttribute("aria-label", root.dataset.labelReport);
            report.title = root.dataset.labelReport;
            const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
            svg.setAttribute("class", "ic ic--sm");
            svg.setAttribute("aria-hidden", "true");
            const use = document.createElementNS("http://www.w3.org/2000/svg", "use");
            use.setAttribute("href", "/img/icons.svg#flag");
            svg.append(use);
            report.append(svg);
            meta.append(report);
        }
        return wrapper;
    };

    let shown = [];
    const render = () => {
        box.querySelectorAll(".lounge__msg").forEach((node) => node.remove());
        shown.forEach((msg) => box.appendChild(messageNode(msg)));
        if (emptyHint) emptyHint.hidden = shown.length > 0;
        box.scrollTop = box.scrollHeight;
    };

    // Localized by the server in _UiStrings; the lounge's own data-label-* attributes are the fallback.
    let ui = {};
    try { ui = JSON.parse(document.getElementById("uiStrings")?.dataset.connection || "{}"); } catch { ui = {}; }
    const label = {
        connecting: ui.connecting || root.dataset.labelConnecting,
        connected: ui.connected || root.dataset.labelConnected,
        offline: ui.offline || root.dataset.labelOffline,
        error: ui.error || root.dataset.labelError || ui.offline || root.dataset.labelOffline,
        slowDown: root.dataset.labelSlowDown,
        messageLength: root.dataset.labelMessageLength
    };

    // The hub refused this account for good: no more retries. The server-rendered notice for that reason (no enrolment;
    // or a staff account without two-factor, with a separate link to the security page) replaces the status line, and
    // the form is disabled.
    const showRefused = (reason) => {
        const statusLine = root.querySelector("[data-lounge-status-line]");
        const notice = root.querySelector(reason === Refusals.notEnrolled ? "[data-lounge-refused-enrolment]" : "[data-lounge-refused]");
        if (statusLine) statusLine.hidden = true;
        if (notice) notice.hidden = false;
        form.querySelectorAll("input, button").forEach((control) => { control.disabled = true; });
    };
    // Browser offline and server/connection error look different to the student, and both keep retrying.
    const showFailure = (kind, reason) => {
        if (kind === "refused") showRefused(reason);
        else setStatus("bad", kind === "offline" ? label.offline : label.error);
    };

    const connection = buildHub("/hubs/coursechat");

    // Every join (first start and each reconnect) sends the whole recent history: merged by id with what is shown, so a
    // network blip neither repeats old messages nor drops one that arrived while the history was on its way.
    connection.on("LoadCourseChatHistory", (history) => {
        shown = mergeHistory(shown, history);
        render();
    });
    connection.on("ReceiveCourseMessage", (msg) => {
        const next = addLive(shown, msg);
        if (!next) return;
        shown = next;
        render();
        if (announcer) announcer.textContent = `${msg.senderName ?? ""}: ${msg.messageText ?? ""}`;
    });
    // A moderator hid a message: every open lounge replaces its text at once.
    connection.on("CourseChatMessageHidden", (messageId) => {
        const target = shown.find((m) => String(m.id) === String(messageId));
        if (!target) return;
        target.isHiddenByModerator = true;
        target.messageText = "";
        render();
    });
    // Account locked or deleted: stop reconnecting and let the next page load sign the user out.
    let stopRetrying = () => { };
    const refuse = (error) => { stopRetrying(); connection.stop().catch(() => { }); showRefused(refusalCode(error)); };
    connection.on("SessionEnded", () => { stopRetrying(); connection.stop().finally(() => window.location.reload()); });

    const join = () => connection.invoke("JoinCourseGroup", courseId);
    connection.onreconnecting(() => setStatus("wait", label.connecting));
    // A new connection is not in the course group yet: without rejoining, messages silently stop arriving.
    connection.onreconnected(async () => {
        try {
            await join();
        } catch (error) {
            if (isRefusal(error)) refuse(error);
            else connection.stop().catch(() => { }); // onclose runs the normal retry
            return;
        }
        setStatus("ok", label.connected);
    });

    setStatus("wait", label.connecting);
    stopRetrying = startWithRetry(connection, {
        onFailed: showFailure,
        onStarted: async () => {
            await join();
            setStatus("ok", label.connected);
        }
    });

    form.addEventListener("submit", async (e) => {
        e.preventDefault();
        const text = input.value.trim();
        if (!text) return;
        try {
            await connection.invoke("SendMessageToCourse", courseId, text);
            input.value = "";
        } catch (error) {
            if (isRefusal(error)) { refuse(error); return; }
            // The connection is fine and the hub said why (too fast, too long): say so, keep the text, and go back to
            // "connected". Only a real connection problem shows the error state.
            const code = hubErrorCode(error);
            if (connection.state === "Connected" && (code === HubErrors.slowDown || code === HubErrors.messageLength)) {
                setStatus("wait", code === HubErrors.slowDown ? label.slowDown : label.messageLength);
                window.setTimeout(() => { if (connection.state === "Connected") setStatus("ok", label.connected); }, 2500);
                return;
            }
            showFailure(navigator.onLine === false ? "offline" : "error");
        }
    });
}

// The lounge sits behind a tab: it is built in idle time after `load`, in a task of its own, so the connection set-up never
// lands in the classroom's first tasks (the player and the notes come first).
const whenIdle = window.requestIdleCallback ?? ((fn) => setTimeout(fn, 300));
const start = () => whenIdle(() => document.querySelectorAll("[data-lounge]").forEach(initLounge), { timeout: 3000 });
if (document.readyState === "complete") start(); else window.addEventListener("load", start, { once: true });
