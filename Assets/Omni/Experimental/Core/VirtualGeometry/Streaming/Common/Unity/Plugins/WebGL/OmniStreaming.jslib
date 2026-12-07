// ブラウザ上の persistentDataPath(IndexedDB を背にしたファイルシステム)を保存する。書き込んだ内容は、これを呼ばないとページを閉じるまで保存されない。
// 保存は同時に 1 本だけ走らせる(実行中に呼ばれたら、終わった直後にもう 1 回だけ走らせる)。重ねて呼ぶと「N FS.syncfs operations in flight at once」の警告が出て、
// Moon の WebGPU 実機で保存が不完全になった疑いの実行があった(DevelopmentDocs/Plans/MoonDesign.md)。
mergeInto(LibraryManager.library, {
    OmniStreaming_SyncFileSystem: function () {
        if (typeof FS === 'undefined' || typeof FS.syncfs !== 'function') {
            return;
        }
        var state = Module.omniStreamingSync || (Module.omniStreamingSync = { busy: false, again: false });
        if (state.busy) {
            state.again = true;
            return;
        }
        var run = function () {
            state.busy = true;
            state.again = false;
            FS.syncfs(false, function (error) {
                state.busy = false;
                if (error) {
                    console.warn('[OmniStreaming] FS.syncfs failed: ' + error);
                }
                if (state.again) {
                    run();
                }
            });
        };
        run();
    },

    // 背面のタブ用の「ポンプ」。ブラウザは隠れたタブの requestAnimationFrame とタイマーを約 1 秒に 1 回へ絞るので、Unity のフレームが 1 fps になり、
    // 取得の完了の検出と次の要求の発行も 1 秒に 1 回に落ちる。Web Worker のタイマーは絞られないので、そこから intervalMs ごとにメッセージを送り、
    // メインスレッドで、タブが隠れているときだけ Module.SendMessage(objectName, methodName) で C# を呼ぶ(前面のときは Update が進めるので何もしない)。
    OmniStreaming_BackgroundPumpStart: function (objectNamePtr, methodNamePtr, intervalMs) {
        var objectName = UTF8ToString(objectNamePtr);
        var methodName = UTF8ToString(methodNamePtr);
        var state = Module.omniStreamingPump || (Module.omniStreamingPump = { worker: null, url: null, posted: 0 });
        if (state.worker) {
            return;
        }
        try {
            var source = 'setInterval(function(){postMessage(0)},' + (intervalMs | 0) + ');';
            state.url = URL.createObjectURL(new Blob([source], { type: 'text/javascript' }));
            state.worker = new Worker(state.url);
            state.worker.onmessage = function () {
                if (!document.hidden) {
                    return;
                }
                state.posted++;
                try {
                    Module.SendMessage(objectName, methodName);
                } catch (error) {
                    console.warn('[OmniStreaming] background pump SendMessage failed: ' + error);
                }
            };
        } catch (error) {
            console.warn('[OmniStreaming] background pump is unavailable: ' + error);
            state.worker = null;
        }
    },

    OmniStreaming_BackgroundPumpStop: function () {
        var state = Module.omniStreamingPump;
        if (!state || !state.worker) {
            return;
        }
        state.worker.terminate();
        state.worker = null;
        if (state.url) {
            URL.revokeObjectURL(state.url);
            state.url = null;
        }
    }
});
