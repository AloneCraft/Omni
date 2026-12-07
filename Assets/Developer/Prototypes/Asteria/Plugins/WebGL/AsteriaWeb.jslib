// Asteria の Web 版のブラウザ側の部品。声のクレジット（VOICEVOX:日本語の話者名）は、Unity の既定のフォントでは描けない（日本語のフォントを同梱しない方針）ので、
// ブラウザの文字（OS の日本語フォント）で、Unity の表示領域の右上に重ねて出す。全画面にしたときも見えるよう、全画面にする要素（テンプレートの
// fullscreenElementID、無ければキャンバスの親）の中へ置く。
mergeInto(LibraryManager.library, {
  AsteriaWebSetCredit: function (textPointer) {
    var text = UTF8ToString(textPointer);
    var host = (Module.fullscreenElementID && document.getElementById(Module.fullscreenElementID)) ||
               (Module.canvas && Module.canvas.parentElement) || document.body;
    var element = document.getElementById('asteria-credit');
    if (!element) {
      element = document.createElement('div');
      element.id = 'asteria-credit';
    }
    element.style.cssText = 'position:' + (host === document.body ? 'fixed' : 'absolute') +
      ';top:12px;right:20px;z-index:10;pointer-events:none;font:15px "Yu Gothic UI","Meiryo UI","Noto Sans CJK JP",sans-serif;' +
      'color:rgba(178,242,191,0.9);text-shadow:0 0 3px #000,0 0 3px #000,0 0 3px #000;text-align:right;white-space:nowrap;';
    if (element.parentElement !== host) { host.appendChild(element); }
    element.textContent = text;
    element.style.display = text.length > 0 ? 'block' : 'none';
  }
});
