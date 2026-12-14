// The notices bell in the public header. The page carries an empty slot only; for a signed-in user the bell
// (the same markup as the dashboard top bar) comes from /account/notices/bell after load.
export async function initPublicBell() {
    const slot = document.querySelector("[data-bell-slot]");
    if (!slot) return;
    try {
        const culture = new URLSearchParams(location.search).get("culture");
        const res = await fetch(`/account/notices/bell${culture ? `?culture=${encodeURIComponent(culture)}` : ""}`, { credentials: "same-origin" });
        if (!res.ok) return; // no bell is better than a broken one
        slot.innerHTML = await res.text(); // server-rendered by the NoticeBell view component
    } catch { /* offline: the header simply has no bell */ }
}
