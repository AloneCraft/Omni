mergeInto(LibraryManager.library, {
  H2TimingNow: function() { return performance.now(); },
  H2TimingBatch: function(key) { globalThis.h2Time.batch(UTF8ToString(key)); },
  H2TimingFrame: function(i) { globalThis.h2Time.frame(i); },
  H2TimingFlush: function() { return globalThis.h2Time.flush(); }
});
