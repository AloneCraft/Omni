mergeInto(LibraryManager.library, {
  // EarthToMoon2PlayerAcceptanceの証跡(report.json、PNG、complete.json)をブラウザ側へ渡します。
  EarthToMoon2PublishArtifact: function (namePointer, contentPointer) {
    const name = UTF8ToString(namePointer);
    const base64Content = UTF8ToString(contentPointer);
    globalThis.earthToMoon2Artifacts = globalThis.earthToMoon2Artifacts || {};
    globalThis.earthToMoon2Artifacts[name] = base64Content;
    console.log('[EarthToMoon2受入] 証跡 ' + name + ' ' + Math.floor(base64Content.length * 0.75) + 'バイト');
  }
});
