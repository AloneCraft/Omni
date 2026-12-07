// StreamingSpike の WebGL 側ブリッジ。結果は window.__spike に積み、console にも "[SPIKE] " 付きで出す。
mergeInto(LibraryManager.library, {
    Spike_Post: function (ptr) {
        var s = UTF8ToString(ptr);
        window.__spike = window.__spike || [];
        try { window.__spike.push(JSON.parse(s)); } catch (e) { window.__spike.push({ raw: s }); }
        console.log("[SPIKE] " + s);
    },

    // FS.syncfs(false, cb) を始める。状態は Spike_SyncFsState（0=実行中 1=成功 2=失敗）と Spike_SyncFsMs で読む。
    Spike_SyncFsStart: function () {
        window.__spikeSync = { state: 0, ms: 0, err: "" };
        var t0 = performance.now();
        try {
            if (typeof FS === "undefined" || typeof FS.syncfs !== "function") {
                window.__spikeSync.state = 2; window.__spikeSync.err = "FS.syncfs unavailable (typeof FS=" + (typeof FS) + ")";
                return;
            }
            FS.syncfs(false, function (err) {
                window.__spikeSync.ms = performance.now() - t0;
                if (err) { window.__spikeSync.state = 2; window.__spikeSync.err = String(err); }
                else { window.__spikeSync.state = 1; }
            });
        } catch (e) {
            window.__spikeSync.state = 2; window.__spikeSync.err = String(e);
        }
    },
    Spike_SyncFsState: function () { return window.__spikeSync ? window.__spikeSync.state : 2; },
    Spike_SyncFsMs: function () { return window.__spikeSync ? window.__spikeSync.ms : -1; },
    Spike_SyncFsError: function () {
        var s = window.__spikeSync ? window.__spikeSync.err : "";
        var len = lengthBytesUTF8(s) + 1; var buf = _malloc(len); stringToUTF8(s, buf, len); return buf;
    },

    // 環境の事実（UA・crossOriginIsolated・FS の有無・永続化の見積り）を JSON で返す。
    Spike_Env: function () {
        var o = {
            ua: navigator.userAgent,
            hc: navigator.hardwareConcurrency,
            coi: (typeof crossOriginIsolated !== "undefined") ? crossOriginIsolated : null,
            secure: (typeof isSecureContext !== "undefined") ? isSecureContext : null,
            fsType: typeof FS,
            fsSyncfs: (typeof FS !== "undefined") ? typeof FS.syncfs : "n/a",
            webgpu: (typeof navigator.gpu !== "undefined"),
            href: location.href
        };
        var s = JSON.stringify(o);
        var len = lengthBytesUTF8(s) + 1; var buf = _malloc(len); stringToUTF8(s, buf, len); return buf;
    },

    // 指定した部分文字列を URL に含む PerformanceResourceTiming を JSON で返す（transferSize が 0 ならキャッシュ、または同一オリジンでない）。
    Spike_ResourceInfo: function (ptr) {
        var needle = UTF8ToString(ptr);
        var list = performance.getEntriesByType("resource").filter(function (e) { return e.name.indexOf(needle) >= 0; }).map(function (e) {
            return { name: e.name.length > 160 ? e.name.slice(0, 160) : e.name, start: Math.round(e.startTime), dur: Math.round(e.duration * 10) / 10,
                     transfer: e.transferSize, enc: e.encodedBodySize, dec: e.decodedBodySize, proto: e.nextHopProtocol, init: e.initiatorType };
        });
        var s = JSON.stringify(list);
        var len = lengthBytesUTF8(s) + 1; var buf = _malloc(len); stringToUTF8(s, buf, len); return buf;
    },

    // 非同期の navigator.storage.estimate()。結果は Spike_StorageEstimateGet が JSON で返す（未完了なら空）。
    Spike_StorageEstimateStart: function () {
        window.__spikeStorage = "";
        try {
            navigator.storage.estimate().then(function (e) {
                var p = (navigator.storage.persisted) ? navigator.storage.persisted() : Promise.resolve(null);
                p.then(function (persisted) { window.__spikeStorage = JSON.stringify({ usage: e.usage, quota: e.quota, persisted: persisted }); });
            }).catch(function (err) { window.__spikeStorage = JSON.stringify({ error: String(err) }); });
        } catch (e) { window.__spikeStorage = JSON.stringify({ error: String(e) }); }
    },
    Spike_StorageEstimateGet: function () {
        var s = window.__spikeStorage || "";
        var len = lengthBytesUTF8(s) + 1; var buf = _malloc(len); stringToUTF8(s, buf, len); return buf;
    },

    // IDBFS 側（IndexedDB）に実際に入っているキー（パス）を数える。FS.syncfs 前後の差を見るための事実取得。非同期、結果は Spike_IdbListGet。
    Spike_IdbListStart: function () {
        window.__spikeIdb = "";
        try {
            var req = indexedDB.databases ? indexedDB.databases() : Promise.resolve([]);
            req.then(function (dbs) {
                var names = dbs.map(function (d) { return d.name; });
                var out = { dbs: names, entries: {} };
                var pending = names.length;
                if (pending === 0) { window.__spikeIdb = JSON.stringify(out); return; }
                names.forEach(function (n) {
                    var open = indexedDB.open(n);
                    open.onerror = function () { out.entries[n] = "open error"; if (--pending === 0) window.__spikeIdb = JSON.stringify(out); };
                    open.onsuccess = function () {
                        var db = open.result;
                        try {
                            var stores = Array.prototype.slice.call(db.objectStoreNames);
                            if (stores.length === 0) { out.entries[n] = []; db.close(); if (--pending === 0) window.__spikeIdb = JSON.stringify(out); return; }
                            var tx = db.transaction(stores[0], "readonly");
                            var r = tx.objectStore(stores[0]).getAllKeys();
                            r.onsuccess = function () { out.entries[n] = r.result.filter(function (k) { return String(k).indexOf("spike") >= 0; }).map(String); db.close(); if (--pending === 0) window.__spikeIdb = JSON.stringify(out); };
                            r.onerror = function () { out.entries[n] = "getAllKeys error"; db.close(); if (--pending === 0) window.__spikeIdb = JSON.stringify(out); };
                        } catch (e) { out.entries[n] = String(e); db.close(); if (--pending === 0) window.__spikeIdb = JSON.stringify(out); }
                    };
                });
            });
        } catch (e) { window.__spikeIdb = JSON.stringify({ error: String(e) }); }
    },
    Spike_IdbListGet: function () {
        var s = window.__spikeIdb || "";
        var len = lengthBytesUTF8(s) + 1; var buf = _malloc(len); stringToUTF8(s, buf, len); return buf;
    }
});
