using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.CosmicScale{
    /// <summary>
    /// 宇宙デモ 3 つ（CosmicScale・CosmicHierarchy・CosmicEvents）の HUD の文字の縁取り。黒い太めの縁と、少しずらした黒い影を付けます。
    /// 明るい星雲・銀河・ジェットの上で文字が埋もれて読めなかった（2026-10-06 のユーザー指摘「文字に黒のフチをつけて。3つの宇宙デモ全てそれにして」）。
    /// 以前は暗い緑で幅 0.28 の縁だけだった。
    /// </summary>
    public static class CosmicHudText{
        /// <summary>縁の太さ（TextCore の距離場の単位）と色、影のずれ（画素）とぼかし（画素）と色。</summary>
        public const float OutlineWidth=0.42f,ShadowOffset=2f,ShadowBlur=3f;
        public static readonly Color OutlineColor=Color.black;
        public static readonly Color ShadowColor=new Color(0f,0f,0f,0.85f);

        /// <summary>文字に黒い縁と影を付けます。</summary>
        public static void Outline(Label label){
            label.style.unityTextOutlineWidth=OutlineWidth;
            label.style.unityTextOutlineColor=OutlineColor;
            label.style.textShadow=new TextShadow{offset=new Vector2(ShadowOffset,ShadowOffset),blurRadius=ShadowBlur,color=ShadowColor};
        }
    }
}
