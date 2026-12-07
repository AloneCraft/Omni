mergeInto(LibraryManager.library, {
  OmniRenderingRegressionPublishArtifact: function (namePointer, contentPointer) {
    const name = UTF8ToString(namePointer);
    const base64Content = UTF8ToString(contentPointer);
    globalThis.omniRenderingRegressionArtifacts =
      globalThis.omniRenderingRegressionArtifacts || {};
    globalThis.omniRenderingRegressionArtifacts[name] = base64Content;
    globalThis.dispatchEvent(new CustomEvent('omni-rendering-regression-artifact', {
      detail: { name: name, base64Content: base64Content }
    }));
    console.log('[OmniRenderingRegressionArtifact] ' + name +
      ' bytes=' + Math.floor(base64Content.length * 0.75));
  }
});
