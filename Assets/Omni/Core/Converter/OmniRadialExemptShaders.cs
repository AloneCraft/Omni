using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter{
    /// <summary>
    /// Radialへ変換しないと決めた標準URP Shaderの一覧です(2026-09-30の判断)。
    /// URPの2D Shader(Sprite／Mesh2D／Sprite Mask)はフォークを持たず、カタログにも登録しません。
    /// カタログは「標準→Radial」の対なので、Radial側が空の登録は未登録扱いになり、診断表示とPlayer Buildの中止を招くためです。
    /// 名前やタグでの推測はせず、パッケージ内の正確なパスだけで判定します。
    /// 実行時の扱いは変わりません。<c>Omni.Logical.Transform</c>の下にある間はRadialのカメラで安全側に非表示になり、外にあれば標準描画です。
    /// モバイル向けのTextMesh Pro Shader（<c>TextMeshPro/Mobile/*</c>とその派生）も対象外です。Omni 0.1.xはモバイルを
    /// 対象にしないためで、デスクトップ向けにはURP用のShader Graph（TMP_SDF-URP Lit/Unlit）を変換します。
    /// </summary>
    public static class OmniRadialExemptShaders{
        private static readonly string[] s_Paths={
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/Sprite-Lit-Default.shader",
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/Sprite-Unlit-Default.shader",
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/Mesh2D-Lit-Default.shader",
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/Mesh2D-Unlit-Default.shader",
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/Sprite-Mask.shader",
            // VFX の 2D の Sprite 出力用の Graph（Shader Graph の一般化で、URP 同梱の Graph も一般の経路へ進むため明示します）。
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/VFXSpriteLit.shadergraph",
            "Packages/com.unity.render-pipelines.universal/Shaders/2D/VFXSpriteUnlit.shadergraph",
        };

        private static readonly string[] s_MobileTextMeshProPaths={
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_Bitmap-Mobile.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile Masking.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile Overlay.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile SSD SpaceWarp.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile SSD.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile SpaceWarp.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile-2-Pass.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile-Masking.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile-Overlay.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile-SSD.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Mobile.shader",
            "Assets/SharedAssets/TextMeshPro/Shaders/TMP_SDF-Surface-Mobile.shader",
        };

        /// <summary>変換対象にしない標準URP Shaderのアセットパスです。</summary>
        public static IReadOnlyList<string> Paths=>s_Paths;

        /// <summary>変換対象にしない、モバイル向けTextMesh Pro Shaderのアセットパスです。</summary>
        public static IReadOnlyList<string> MobileTextMeshProPaths=>s_MobileTextMeshProPaths;

        /// <summary>Shaderの実参照が、変換対象にしない標準URP Shaderならtrueを返します。</summary>
        public static bool IsExempt(Shader shader){
            if(shader==null){
                return false;
            }

            return IsExemptPath(AssetDatabase.GetAssetPath(shader));
        }

        /// <summary>Shaderのアセットパスが、変換対象にしない標準URP Shaderならtrueを返します。</summary>
        public static bool IsExemptPath(string shaderPath){
            if(string.IsNullOrEmpty(shaderPath)){
                return false;
            }

            for(int index=0;index<s_Paths.Length;index++){
                if(string.Equals(s_Paths[index],shaderPath,StringComparison.Ordinal)){
                    return true;
                }
            }

            for(int index=0;index<s_MobileTextMeshProPaths.Length;index++){
                if(string.Equals(s_MobileTextMeshProPaths[index],shaderPath,StringComparison.Ordinal)){
                    return true;
                }
            }

            return false;
        }
    }
}
