using System.Runtime.InteropServices;

namespace Omni.Asteria{
    /// <summary>Web（WebGL）の Player のブラウザ側の部品への入口（Plugins/WebGL/AsteriaWeb.jslib）。Web 以外では何もしない。</summary>
    public static class AsteriaWebBridge{
#if UNITY_WEBGL&&!UNITY_EDITOR
        [DllImport("__Internal")]private static extern void AsteriaWebSetCredit(string text);
#endif
        /// <summary>声のクレジットを、ページの右上の文字（ブラウザのフォント）として出す。空なら消す。</summary>
        public static void SetCredit(string text){
#if UNITY_WEBGL&&!UNITY_EDITOR
            AsteriaWebSetCredit(text??string.Empty);
#endif
        }
    }
}
