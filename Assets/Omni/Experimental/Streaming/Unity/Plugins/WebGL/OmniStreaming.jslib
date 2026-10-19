// ブラウザ上の persistentDataPath(IndexedDB を背にしたファイルシステム)を保存する。書き込んだ内容は、これを呼ばないとページを閉じるまで保存されない。
// 保存は同時に 1 本だけ走らせる(実行中に呼ばれたら、終わった直後にもう 1 回だけ走らせる)。重ねて呼ぶと「N FS.syncfs operations in flight at once」の警告が出て、
// Moon の WebGPU 実機で保存が不完全になった疑いの実行があった(Docs/Plans/MoonDesign.md)。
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
    }
});
