using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// ガス惑星の表面の画像を shader の global として渡します（CosmicGasGiantMap.hlsl）。体積の 3 次元密度と同じく、材質ではなく global にするのは、
    /// BRG の材質（sidecar）に材質の変更が届かないためと、WebGPU のビルドで参照を 1 か所（<see cref="CosmicGasGiantMapSet"/>）だけ外せば済むためです。
    /// 画像が無い（資産が無い・参照が外れている・<see cref="Enabled"/> が false）天体の混ぜる量は 0 で、従来の手続きの描き方のままです。
    /// </summary>
    public static class CosmicGasGiantMaps{
        private static readonly int JupiterId=Shader.PropertyToID("_CosmicGasMapJupiter");
        private static readonly int NeptuneId=Shader.PropertyToID("_CosmicGasMapNeptune");
        private static readonly int MixId=Shader.PropertyToID("_CosmicGasMapMix");
        private static CosmicGasGiantMapSet s_Set;

        /// <summary>false にすると、画像があっても手続きだけで描きます（Windows で手続きの見た目と見比べる自動化の切り替え。cosmic-gasmaps=0 でも同じ）。</summary>
        public static bool Enabled{get;set;}=true;

        /// <summary>使う画像の資産（Director が渡す）。null で画像なし。</summary>
        public static void Use(CosmicGasGiantMapSet set){s_Set=set;Write();}

        /// <summary>画像が無い状態にして shader の global を書きます（Director を無効にしたとき。ほかの Scene の見た目に残さない）。</summary>
        public static void Clear(){s_Set=null;Write();}

        /// <summary>木星・海王星の画像を使うか（x = 木星、y = 海王星。1 = 画像が土台、0 = 手続きだけ）。</summary>
        public static Vector4 Mix{get{
            Texture2D jupiter=s_Set!=null&&Enabled?s_Set.Jupiter:null,neptune=s_Set!=null&&Enabled?s_Set.Neptune:null;
            return new Vector4(jupiter!=null?1f:0f,neptune!=null?1f:0f,0f,0f);
        }}

        /// <summary>shader の global を書きます（毎フレーム呼んでも安い。画像が無いときも、WebGPU が何かの texture を結べるよう白を結ぶ）。</summary>
        public static void Write(){
            Texture2D jupiter=s_Set!=null&&Enabled?s_Set.Jupiter:null,neptune=s_Set!=null&&Enabled?s_Set.Neptune:null;
            Shader.SetGlobalTexture(JupiterId,jupiter!=null?jupiter:Texture2D.whiteTexture);
            Shader.SetGlobalTexture(NeptuneId,neptune!=null?neptune:Texture2D.whiteTexture);
            Shader.SetGlobalVector(MixId,Mix);
        }
    }
}
