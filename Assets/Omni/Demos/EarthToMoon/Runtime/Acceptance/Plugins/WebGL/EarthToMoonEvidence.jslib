mergeInto(LibraryManager.library, {
  // EarthToMoonPlayerAcceptanceの証跡(report.json、PNG、complete.json)をブラウザ側へ渡します。
  EarthToMoonPublishArtifact: function (namePointer, contentPointer) {
    const name = UTF8ToString(namePointer);
    const base64Content = UTF8ToString(contentPointer);
    globalThis.earthToMoonArtifacts = globalThis.earthToMoonArtifacts || {};
    globalThis.earthToMoonArtifacts[name] = base64Content;
    console.log('[EarthToMoon受入] 証跡 ' + name + ' ' + Math.floor(base64Content.length * 0.75) + 'バイト');
  }
});
