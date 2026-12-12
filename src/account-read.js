// Run in the ID Center tab. Only this projection may leave the page.
async (section, requestId) => {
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
            const rows = await read("/api/user/game-list");
            profile.games = rows.slice(0, 64).map(player).filter(g => g.key);
            if (section === "Devices" || section === "Transfers") {
                const list = await read(section === "Devices" ? "/api/device" : "/api/transcode");
                const byKey = new Map(profile.games.map(game => [game.key, game]));
                profile.games = list.slice(0, 64).map(row => {
                    const key = text(row.key);
                    const game = byKey.get(key) || {key};
                    game.active = row.isActive === true;
                    if (section === "Devices") {
                        const devices = Array.isArray(row.deviceList) ? row.deviceList : [];
                        game.devices = devices.slice(0, 256).map(device).sort((a,b) => b.last - a.last);
                    }
                    return game;
                }).filter(g => g.key);
            }
        }
        send(profile);
    } catch (error) {
        send({ error: error === "guest" ? "guest" : "unavailable" });
    } finally {
        clearTimeout(timeout);
    }
}
