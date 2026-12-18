// Run in the ID Center tab. Only this projection may leave the page.
async (section, requestId, gameKey, query) => {
    "use strict";
    if (location.origin !== "https://account.yostar.co.jp") return;
    const controller = new AbortController();
    const timeout = setTimeout(() => controller.abort(), 15000);
    const send = data => window.chrome.webview.postMessage(requestId + JSON.stringify(data));
    const clean = (v, limit) => typeof v === "string" || typeof v === "number"
        ? String(v).replace(/[\u0000-\u001f\u007f\u202a-\u202e\u2066-\u2069]/g, "").trim().slice(0, limit) : "";
    const text = v => clean(v, 96);
    const ident = v => clean(v, 128);
    const apiHeaders = post => post
        ? { lang: "ja", Accept: "application/json, text/plain, */*", "Content-Type": "application/json" }
        : { lang: "ja", Accept: "application/json, text/plain, */*" };
    const guestCodes = new Set([401, 403, 100401, 100403, 400214, 100131, 100141]);
    async function request(path, options, allowNullData) {
        const opts = options || {};
        const response = await fetch(path, {
            method: opts.method || "GET",
            headers: opts.headers || apiHeaders(false),
            body: opts.body,
            mode: "same-origin",
            credentials: "same-origin",
            cache: "no-store",
            redirect: "error",
            signal: opts.signal || controller.signal
        });
        if (response.status === 401 || response.status === 403) throw "guest";
        if (!response.ok) throw "network";
        const body = await response.json();
        if (body && guestCodes.has(body.code)) throw "guest";
        if (!body || body.code !== 0 || (!allowNullData && body.data == null))
            throw path === "/api/user/detail" ? "guest" : "unavailable";
        return body.data;
    }
    // Both lists can contain titles outside the launcher and may use different orders.
    function current(rows) {
        if (!Array.isArray(rows)) throw "unavailable";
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
            id: ident(d.id), deviceId: ident(d.deviceId),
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
        const out = { name: text(row.charName), pool: text(row.poolName), stars: stars ? Number(stars[1]) : 0, time };
        const charId = ident(row.charId);
        if (charId) out.charId = charId;
        const poolId = ident(row.poolId);
        if (poolId) out.poolId = poolId;
        const rawType = text(row.type);
        if (rawType) out.type = rawType;
        if (Number.isSafeInteger(row.at) && row.at > 0) out.at = row.at;
        return out;
    }
    async function gachaTypes() {
        if (gameKey !== "ark") throw "unavailable";
        const menu = await request("/api/game/gacha-types?key=ark");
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
            const data = await request("/api/game/gachas?" + params);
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
    async function deleteDevice() {
        const id = query ? ident(query.id) : "";
        const deviceId = query ? ident(query.deviceId) : "";
        if (!gameKey || !id || !deviceId) throw "unavailable";
        await request("/api/device/delete", {
            method: "POST", headers: apiHeaders(true),
            body: JSON.stringify({ id, deviceId })
        }, true);
        return { ok: true };
    }
    async function reissueTransfer() {
        const pid = query ? ident(query.pid) : "";
        const uid = query ? ident(query.uid) : "";
        if (!gameKey || !pid || !uid) throw "unavailable";
        const generated = await request("/api/transcode/gen", {
            method: "POST", headers: apiHeaders(true),
            body: JSON.stringify({ uid, pid })
        }, false);
        const freshCode = ident(generated && generated.transCode);
        if (!freshCode) throw "unavailable";
        let resolvedUid = uid;
        let resolvedCode = freshCode;
        // Follow the ID Center's post-gen detail refresh, keeping freshCode if the follow-up fails.
        const sub = new AbortController();
        const subTimer = setTimeout(() => sub.abort(), 5000);
        try {
            const detail = await request("/api/transcode/detail?" + new URLSearchParams({ pid }), {
                signal: sub.signal
            });
            if (detail && (!detail.key || detail.key === gameKey) && (!detail.pid || detail.pid === pid)) {
                const info = detail.userInfo || {};
                if (ident(info.uid4)) resolvedUid = ident(info.uid4);
                if (ident(info.transCode)) resolvedCode = ident(info.transCode);
            }
        } catch (ignored) {
            // Preserve the freshly issued transfer code already returned by /api/transcode/gen.
        } finally {
            clearTimeout(subTimer);
        }
        return { ok: true, game: { key: gameKey, pid, sdkUid: resolvedUid, transCode: resolvedCode, active: true } };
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
        if (section === "DeleteDevice") {
            send(await deleteDevice());
            return;
        }
        if (section === "ReissueTransfer") {
            send(await reissueTransfer());
            return;
        }
        const detail = await request("/api/user/detail");
        if (!detail.yostar) throw "guest";
        const profile = { nickname: text(detail.yostar.nickname) };
        if (section !== "Identity") {
            const entry = current(await request("/api/user/game-list"));
            const game = profile.game = entry ? player(entry) : null;
            if (game && game.uid && section === "Devices") {
                const row = current(await request("/api/device"));
                game.active = !!row && row.isActive === true;
                if (game.active) {
                    game.pid = ident(row.pid);
                    const devices = row.deviceList;
                    if (!Array.isArray(devices)) throw "unavailable";
                    game.deviceCount = devices.length;
                    game.devices = devices.slice(0, 256).map(device).sort((a,b) => b.last - a.last);
                }
            }
            if (game && game.uid && section === "Transfers") {
                const row = current(await request("/api/transcode"));
                game.active = !!row && row.isActive === true;
                if (game.active) {
                    const pid = ident(row.pid);
                    if (!pid) throw "unavailable";
                    const info = await request("/api/transcode/detail?" + new URLSearchParams({ pid }));
                    if (!info || (info.key && info.key !== gameKey) || (info.pid && info.pid !== pid))
                        throw "unavailable";
                    if (info.isActive === false) {
                        game.active = false;
                    } else {
                        const detailUser = info.userInfo || {};
                        const listUser = row.userInfo || {};
                        game.pid = pid;
                        game.sdkUid = ident(detailUser.uid4) || ident(listUser.uid4);
                        game.transCode = ident(detailUser.transCode);
                    }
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
