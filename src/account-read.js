// Run in the ID Center tab. Only this projection may leave the page.
async (section, requestId, gameKey) => {
    "use strict";
    if (location.origin !== "https://account.yostar.co.jp") return;
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 10000);
    const send = data => window.chrome.webview.postMessage(requestId + JSON.stringify(data));
    const text = v => typeof v === "string" || typeof v === "number"
        ? String(v).replace(/[\u0000-\u001f\u007f\u202a-\u202e\u2066-\u2069]/g, "").trim().slice(0, 96) : "";
    async function read(path) {
        const response = await fetch(path, {
            method: "GET", mode: "same-origin", credentials: "same-origin",
            cache: "no-store", redirect: "error", signal: controller.signal
        });
        if (response.status === 401 || response.status === 403) throw "guest";
        if (!response.ok) throw "network";
        const body = await response.json();
        if (!body || body.code !== 0 || body.data == null)
            throw path === "/api/user/detail" ? "guest" : "unavailable";
        return body.data;
    }
    // Both lists can contain titles outside the launcher and may use different orders.
    function current(rows) {
        const matches = rows.filter(row => row && row.key === gameKey);
        if (matches.length > 1) throw "unavailable";
        return matches[0];
    }
    function player(item) {
        const p = item.playerInfo || {};
        return {
            key: text(item.key), uid: text(p.uid), name: text(p.nickname), level: text(p.level),
            server: text(p.serverName), level3: text(p.level3), level4: text(p.level4)
        };
    }
    function device(d) {
        return {
            type: text(d.deviceType), model: text(d.deviceModel),
            last: Number.isSafeInteger(d.lastLoginAt) && d.lastLoginAt > 0 && d.lastLoginAt < 253402214400
                ? d.lastLoginAt : 0
        };
    }
    try {
        const detail = await read("/api/user/detail");
        if (!detail.yostar) throw "guest";
        const profile = { nickname: text(detail.yostar.nickname) };
        if (section !== "Identity") {
            const entry = current(await read("/api/user/game-list"));
            const game = profile.game = entry ? player(entry) : null;
            if (game && game.uid && (section === "Devices" || section === "Transfers")) {
                const row = current(await read(section === "Devices" ? "/api/device" : "/api/transcode"));
                game.active = !!row && row.isActive === true;
                if (game.active && section === "Devices") {
                    const devices = row.deviceList;
                    if (!Array.isArray(devices)) throw "unavailable";
                    game.deviceCount = devices.length;
                    game.devices = devices.slice(0, 256).map(device).sort((a,b) => b.last - a.last);
                }
            }
        }
        send(profile);
    } catch (error) {
        send({ error: error === "guest" ? "guest" : "unavailable" });
    } finally {
        clearTimeout(timeout);
    }
}
