mergeInto(LibraryManager.library, {
  // SolarSystemPlayerAcceptanceの証跡(report.json、PNG、complete.json)をブラウザ側へ渡します(Tools/Invoke-SolarSystemBrowser.mjsが回収)。
  SolarSystemPublishArtifact: function (namePointer, contentPointer) {
    const name = UTF8ToString(namePointer);
    const base64Content = UTF8ToString(contentPointer);
    globalThis.solarSystemArtifacts = globalThis.solarSystemArtifacts || {};
    globalThis.solarSystemArtifacts[name] = base64Content;
    console.log('[SolarSystem受入] 証跡 ' + name + ' ' + Math.floor(base64Content.length * 0.75) + 'バイト');
  }
});
