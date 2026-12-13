// Run in the ID Center tab. Only this projection may leave the page.
async (section, requestId, gameKey, query) => {
    "use strict";
    if (location.origin !== "https://account.yostar.co.jp") return;
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 10000);
    const send = data => window.chrome.webview.postMessage(requestId + JSON.stringify(data));
    const text = v => typeof v === "string" || typeof v === "number"
        ? String(v).replace(/[\u0000-\u001f\u007f\u202a-\u202e\u2066-\u2069]/g, "").trim().slice(0, 96) : "";
    // The Japanese ID Center specifies the locale on both gacha requests.
    const gachaHeaders = { lang: "ja", Accept: "application/json, text/plain, */*" };
    async function read(path, headers) {
        const response = await fetch(path, {
            method: "GET", headers, mode: "same-origin", credentials: "same-origin",
            cache: "no-store", redirect: "error", signal: controller.signal
        });
        if (response.status === 401 || response.status === 403) throw "guest";
        if (!response.ok) throw "network";
        const body = await response.json();
        if (body && (body.code === 401 || body.code === 403)) throw "guest";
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
    function draw(row, type) {
        if (!row || (row.typeName && row.typeName !== type) || !text(row.charName)) throw "unavailable";
        const stars = /^([1-6])(?:星|★)?$/.exec(text(row.star));
        let time = text(row.atStr);
        // The ID Center displays JST even on a machine in another time zone.
        if (!/^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}$/.test(time)) {
            if (!Number.isSafeInteger(row.at) || row.at <= 0) throw "unavailable";
            time = new Date(row.at + 9 * 3600000).toISOString().slice(0,19).replace("T"," ");
        }
        return { name: text(row.charName), pool: text(row.poolName), stars: stars ? Number(stars[1]) : 0, time };
    }
    async function gachaTypes() {
        if (gameKey !== "ark") throw "unavailable";
        const menu = await read("/api/game/gacha-types?key=ark", gachaHeaders);
        if (!Array.isArray(menu.types)) throw "unavailable";
        const types = menu.types.map(text);
        if (types.some(t => !t) || new Set(types).size !== types.length) throw "unavailable";
        return {types, defaultIndex: Number.isInteger(menu.default) ? menu.default : 0};
    }
    async function gacha() {
        if (gameKey !== "ark" || !query || !text(query.type) || !Number.isInteger(query.index) || query.index < 1)
            throw "unavailable";
        const type = text(query.type);
        let index = query.index;
        // Pool names are the API keys. The menu default is zero-based, pages start at 1.
        const size = 10;
        async function page(i) {
            const params = new URLSearchParams({key:"ark", index:i, size, type});
            const data = await read("/api/game/gachas?" + params, gachaHeaders);
            if (!Array.isArray(data.rows) || data.rows.length > size || !Number.isInteger(data.count) ||
                data.count < 0 || data.count > 2147483647) throw "unavailable";
            return data;
        }
        let data = await page(index);
        const last = Math.max(1, Math.ceil(data.count / size));
        if (index > last) {
            index = last;
            if (data.count) data = await page(index);
        }
        if (data.rows.length !== Math.min(size, data.count - (index - 1) * size)) throw "unavailable";
        return {type, index, count:data.count, rows:data.rows.map(row => draw(row, type))};
    }
    try {
        if (section === "GachaTypes") {
            send({menu: await gachaTypes()});
            return;
        }
        if (section === "Gacha") {
            send({gacha: await gacha()});
            return;
        }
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
