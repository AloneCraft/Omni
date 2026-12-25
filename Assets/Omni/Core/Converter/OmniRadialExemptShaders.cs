using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Converter{
    /// <summary>
    /// Radialへ変換しないと決めた標準URP Shaderの一覧です(2026-09-30の判断)。
    /// URPの2D Shader(Sprite／Mesh2D／Sprite Mask)はフォークを持たず、カタログにも登録しません。
    /// カタログは「標準→Radial」の対なので、Radial側が空の登録は未登録扱いになり、診断表示とPlayer Buildの中止を招くためです。
    /// 名前やタグでの推測はせず、パッケージ内の正確なパスか、Unityが配るGUIDだけで判定します。
    /// 実行時の扱いは変わりません。<c>Omni.Logical.Transform</c>の下にある間はRadialのカメラで安全側に非表示になり、外にあれば標準描画です。
    /// モバイル向けのTextMesh Pro Shaderの派生（Overlay・Maskingなど）も対象外です。Omni 0.1.xはモバイルを対象にしないためです。
    /// 既定の文字が使う<c>TextMeshPro/Mobile/Distance Field</c>は対象で、<see cref="OmniTextMeshProText"/>が対数用の文字のShaderへ替えます。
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

        // 利用者が部品を取り込む場所は決まっていないので、Unityが配るGUIDで見分けます。
        private static readonly string[] s_MobileTextMeshProGuids={
            "1e3b057af24249748ff873be7fafee47", // TextMeshPro/Mobile/Bitmap
            "bc1ede39bf3643ee8e493720e4259791", // TextMeshPro/Mobile/Distance Field - Masking
            "be389b6e27c32d940ba245b0920e390b", // TextMeshPro/Mobile/Distance Field - Masking（以前の版のファイル）
            "a02a7d8c237544f1962732b55a9aebf1", // TextMeshPro/Mobile/Distance Field Overlay
            "7df6f6a9272aa7247a16ea44c631fba6", // TextMeshPro/Mobile/Distance Field Overlay（以前の版のファイル）
            "2f52e8cb070aaf94289b130df84e2882", // TextMeshPro/Mobile/Distance Field SSD - SpaceWarp
            "2ae3f84ba70f31a448850bf95ca45125", // TextMeshPro/Mobile/Distance Field - SpaceWarp
            "0178fcb869bafef4690d177d31d17db8", // TextMeshPro/Mobile/Distance Field - 2 Pass
            "85187c2149c549c5b33f0cdb02836b17", // TextMeshPro/Mobile/Distance Field (Surface)
        };

        /// <summary>変換対象にしない標準URP Shaderのアセットパスです。</summary>
        public static IReadOnlyList<string> Paths=>s_Paths;

        /// <summary>変換対象にしない、モバイル向けTextMesh Pro ShaderのGUIDです。</summary>
        public static IReadOnlyList<string> MobileTextMeshProGuids=>s_MobileTextMeshProGuids;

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

            return shaderPath.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)&&
                Array.IndexOf(s_MobileTextMeshProGuids,AssetDatabase.AssetPathToGUID(shaderPath))>=0;
        }
    }
}
