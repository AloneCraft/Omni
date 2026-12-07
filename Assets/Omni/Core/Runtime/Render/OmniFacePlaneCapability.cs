using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Omni
{
    /// <summary>
    /// 交点方式(面と視線の交点。三角形の 3 頂点の値を画素で読む)を、この環境で使えるかと、使えない理由を返します。
    /// <para>
    /// 生成シェーダーは交点方式の SubShader を先に置き、使えない環境では Unity が自動で次の SubShader(奥行き対数補間)を選びます。
    /// 奥行き対数補間では、とても長い三角形を視点の近くで見ると、奥行きが崩れることがあります(D05)。
    /// 自動で切り替わるので目では分かりにくく、理由を Console(1 回だけ)と検証 Scene の画面に出します。
    /// 視点の近くの被覆の欠け(D06)は、どの環境でも <see cref="OmniNearPatch"/>(CPU)が補います。
    /// 2026-11-14 までは Geometry Shader も使っていたが、OmniNearPatch に置き換えて外した
    /// (DevelopmentDocs/refactoring-designs/20261114-0400-cpu-near-patch-long-triangles.md)。
    /// </para>
    /// </summary>
    public static class OmniFacePlaneCapability
    {
        private static bool s_Logged;

        /// <summary>この環境で交点方式を使えるなら true。</summary>
        public static bool Supported => IsSupported(SystemInfo.graphicsDeviceType, SystemInfo.supportsGeometryShaders);

        /// <summary>
        /// 交点方式は DXC の barycentrics(Direct3D 12・Vulkan)を使います。WebGPU・Metal・OpenGL ES などでは使えません。
        /// <paramref name="geometryShaders"/> は以前の版との互換のために残しています(今は見ません)。
        /// </summary>
        public static bool IsSupported(GraphicsDeviceType api, bool geometryShaders) =>
            api == GraphicsDeviceType.Direct3D12 || api == GraphicsDeviceType.Vulkan;

        /// <summary>使えない理由(使えるなら空)。<paramref name="geometryShaders"/> は互換のために残しています(今は見ません)。</summary>
        public static string Reason(GraphicsDeviceType api, bool geometryShaders, bool japanese)
        {
            if (IsSupported(api, geometryShaders)) return string.Empty;
            return japanese
                ? $"この環境({api})には三角形の 3 頂点の値を画素で読む機能(barycentrics)が無いので、Omni の交点方式(面と視線の交点)は使わず、奥行き対数補間で描きます。" +
                  "とても長い三角形(巨大に拡大した物)を視点の近くで見ると、奥行きが崩れることがあります。"
                : $"This environment ({api}) has no per-vertex attribute reads (barycentrics), so Omni draws with logarithmic depth interpolation instead of the face-plane method. " +
                  "Very long triangles (hugely scaled objects) seen up close can have broken depth.";
        }

        /// <summary>今の環境で使えない理由(使えるなら空)。</summary>
        public static string CurrentReason(bool japanese) =>
            Reason(SystemInfo.graphicsDeviceType, SystemInfo.supportsGeometryShaders, japanese);

        private static bool s_SubShaderLogged;

        /// <summary>交点方式の SubShader に付けた目印のタグ(変換器 <c>HlslRadialFacePlaneRewrite</c> が付ける)。</summary>
        public const string FacePlaneTagName = "OmniRadialDepth";
        public const string FacePlaneTagValue = "FacePlane";

        /// <summary>
        /// 材質で実際に選ばれている SubShader が交点方式なら true。Unity の <see cref="Material.GetTag(string, bool)"/> は、
        /// この環境で動く SubShader のタグを返すので、どちらが選ばれたかを直接確かめられます。
        /// </summary>
        public static bool UsesFacePlaneSubShader(Material material) =>
            material != null && material.GetTag(FacePlaneTagName, false) == FacePlaneTagValue;

        /// <summary>交点方式の SubShader を持つ、変換済みの URP のシェーダー(変換器が必ず交点方式の SubShader を足すもの)。</summary>
        private static readonly string[] s_FacePlaneShaderNames =
        {
            "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Lit",
            "Omni/Radial/com.unity.render-pipelines.universal/Shaders/SimpleLit",
            "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Unlit",
            "Omni/Radial/com.unity.render-pipelines.universal/Shaders/BakedLit",
        };

        /// <summary>
        /// 交点方式の SubShader を持つ変換済みの URP のシェーダー(Player に入っているもの)で、実際に選ばれた SubShader
        /// (交点方式か奥行き対数補間か)を Console に 1 回だけ出します。手書きのシェーダーは交点方式の SubShader を持たないので使いません。
        /// 自動の切り替えを、WebGPU などの Player でも直接確かめるためのものです。
        /// </summary>
        internal static void LogActiveSubShaderOnce()
        {
            if (s_SubShaderLogged) return;
            s_SubShaderLogged = true;
            foreach (string name in s_FacePlaneShaderNames)
            {
                Shader shader = Shader.Find(name);
                if (shader == null) continue;
                var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                bool facePlane = UsesFacePlaneSubShader(material);
                Object.DestroyImmediate(material);
                Debug.Log($"[Omni] 選ばれた SubShader: {(facePlane ? "交点方式(面と視線の交点)" : "奥行き対数補間")} / " +
                    $"Active SubShader: {(facePlane ? "face plane" : "logarithmic depth interpolation")} " +
                    $"(api={SystemInfo.graphicsDeviceType}, geometryShaders={SystemInfo.supportsGeometryShaders}, shader={name})");
                return;
            }
            Debug.Log("[Omni] 交点方式の SubShader を持つ変換済みの URP のシェーダーが、この Player に入っていません(判定できません)。 / " +
                "No converted URP shader with the face-plane SubShader is included in this player (cannot tell).");
        }

        /// <summary>使えない環境なら、理由を Console に 1 回だけ出します(対数描画の Camera が有効になったとき)。</summary>
        internal static void LogOnceIfUnsupported()
        {
            if (s_Logged || Supported) return;
            s_Logged = true;
            Debug.Log("[Omni] " + CurrentReason(true) + "\n" + CurrentReason(false));
        }
    }
}
