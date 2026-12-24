using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Build
{
    /// <summary>
    /// URP の ScreenSpaceShadows Renderer Feature を、Omni が利用者の環境に生成した Radial / Standard 両対応の Shader へ接続します。
    /// 元の Shader は深度バッファからワールド位置を復元して物理座標のシャドウマップを引きますが、Radial の深度は歪めた位置の深度なので、
    /// 接続しないと対数の描画で影が消えます。SSAO と違い、この Feature の Shader は共有 resource ではなく、Renderer の資産の中の
    /// Feature ごとの保存済み参照（<c>m_Shader</c>）です。Feature の型は公開されていないので、型名と保存された項目名で見分け、
    /// 形が違えば何も変えず Fail Closed します。生成物（<c>Assets/Radial</c>）は追跡しないため、無い環境では URP 原本のまま使い、
    /// 対数への切替で生成して接続します。別の所有者が設定した Shader は上書きしません。
    /// </summary>
    internal static class OmniScreenSpaceShadowsAdapter
    {
        internal const string SourceShaderPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ScreenSpaceShadows.shader";

        private const string FeatureTypeName = "UnityEngine.Rendering.Universal.ScreenSpaceShadows";
        private const string ShaderFieldName = "m_Shader";

        private static Func<string> s_Generator;
        private static readonly List<UniversalRendererData> s_HeldRenderers = new List<UniversalRendererData>();

        /// <summary>ScreenSpaceShadows Shader の生成器を登録します（Manager が登録。Editor assembly は Manager を参照しません）。</summary>
        internal static void RegisterGenerator(Func<string> generator)
        {
            s_Generator = generator;
        }

        /// <summary>利用者の環境に生成した ScreenSpaceShadows Shader の資産パスです。</summary>
        internal static string GeneratedShaderPath =>
            Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(SourceShaderPath);

        /// <summary>URP の ScreenSpaceShadows Feature を、公開の名前指定の作り方で作ります。型が無ければ null です。</summary>
        internal static ScriptableRendererFeature CreateFeature()
        {
            // 型が無いとき、CreateInstance は警告を出して null を返す。
            var feature = ScriptableObject.CreateInstance(FeatureTypeName) as ScriptableRendererFeature;
            return IsScreenSpaceShadows(feature) ? feature : null;
        }

        /// <summary>URP の ScreenSpaceShadows Feature の形（型名と、Shader を持つ <c>m_Shader</c> の項目）が、想定どおりかを確かめます。</summary>
        internal static bool TryValidateContract(out string error)
        {
            ScriptableRendererFeature feature = CreateFeature();
            if (feature == null)
            {
                error = "URP の ScreenSpaceShadows Feature の型が見つかりません（" + FeatureTypeName + "）。接続しません。";
                return false;
            }

            try
            {
                using var serialized = new SerializedObject(feature);
                SerializedProperty property = serialized.FindProperty(ShaderFieldName);
                if (property == null || property.propertyType != SerializedPropertyType.ObjectReference ||
                    property.type != "PPtr<$Shader>" && property.type != "PPtr<Shader>")
                {
                    error = "URP の ScreenSpaceShadows Feature に Shader 型の " + ShaderFieldName +
                        " が見つかりません。URP の形が変わったため、接続しません。";
                    return false;
                }
            }
            finally
            {
                feature.Dispose();
                UnityEngine.Object.DestroyImmediate(feature);
            }

            error = string.Empty;
            return true;
        }

        /// <summary>Feature が ScreenSpaceShadows かを、型名で判定します（型が internal のため）。</summary>
        internal static bool IsScreenSpaceShadows(ScriptableRendererFeature feature)
        {
            return feature != null && feature.GetType().FullName == FeatureTypeName;
        }

        /// <summary>Feature の保存済み Shader 参照です（無ければ null）。</summary>
        internal static Shader GetShader(ScriptableRendererFeature feature)
        {
            var serialized = new SerializedObject(feature);
            SerializedProperty property = serialized.FindProperty(ShaderFieldName);
            if (property == null)
            {
                return null;
            }

            return property.objectReferenceValue as Shader;
        }

        /// <summary>Feature が、生成した Radial 対応 Shader を指しているかです。</summary>
        internal static bool IsConnected(ScriptableRendererFeature feature)
        {
            Shader current = GetShader(feature);
            return current != null && AssetDatabase.GetAssetPath(current) == GeneratedShaderPath;
        }

        /// <summary>
        /// プロジェクトの全 RendererData を読み込んで保持し、その ScreenSpaceShadows Feature を返します。保持するのは、
        /// 検査（<see cref="OmniForwardRenderingPathValidator"/>）が読み込み済みの Feature を見るためです。
        /// </summary>
        internal static List<ScriptableRendererFeature> LoadAllFeatures()
        {
            s_HeldRenderers.Clear();
            foreach (string guid in AssetDatabase.FindAssets("t:UniversalRendererData"))
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data != null)
                {
                    s_HeldRenderers.Add(data);
                }
            }

            var features = new List<ScriptableRendererFeature>();
            foreach (UniversalRendererData data in s_HeldRenderers)
            {
                foreach (ScriptableRendererFeature feature in data.rendererFeatures)
                {
                    if (IsScreenSpaceShadows(feature))
                    {
                        features.Add(feature);
                    }
                }
            }

            return features;
        }

        /// <summary>1つでも、生成した Radial 対応 Shader へ接続した Feature があるかです（生成も保存もしません）。</summary>
        internal static bool IsAnyConnected()
        {
            foreach (ScriptableRendererFeature feature in LoadAllFeatures())
            {
                if (IsConnected(feature))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 全ての ScreenSpaceShadows Feature を、生成した Radial 対応 Shader へ接続します。接続する Feature が無ければ何もせず成功です。
        /// 別の所有者が設定した Shader（URP 原本でも生成物でもない）は上書きせず、失敗にします。
        /// </summary>
        internal static bool TryInstall(out string error)
        {
            if (!TryValidateContract(out error))
            {
                return false;
            }

            List<ScriptableRendererFeature> features = LoadAllFeatures();
            if (features.Count == 0)
            {
                error = string.Empty;
                return true;
            }

            if (s_Generator == null)
            {
                error = "ScreenSpaceShadows Shader の生成器が登録されていません。";
                return false;
            }

            string generatedPath = s_Generator();
            if (string.IsNullOrEmpty(generatedPath))
            {
                error = "ScreenSpaceShadows の Radial 対応 Shader を生成できませんでした（URP の形が変わった可能性があります）。";
                return false;
            }

            return TryConnect(features, generatedPath, out error);
        }

        private static bool TryConnect(List<ScriptableRendererFeature> features, string generatedPath, out string error)
        {
            var generated = AssetDatabase.LoadAssetAtPath<Shader>(generatedPath);
            var original = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            if (generated == null)
            {
                error = "生成した ScreenSpaceShadows Shader を読み込めません: " + generatedPath;
                return false;
            }

            // 先に全 Feature を調べ、別の所有者の Shader が1つでもあれば、何も書かずに失敗にします（一部だけ接続しない）。
            foreach (ScriptableRendererFeature feature in features)
            {
                Shader current = GetShader(feature);
                if (current != null && current != generated && current != original)
                {
                    error = "ScreenSpaceShadows の Shader が別の所有者に設定されているため、Omni は上書きしませんでした: " +
                        AssetDatabase.GetAssetPath(current);
                    return false;
                }
            }

            foreach (ScriptableRendererFeature feature in features)
            {
                if (GetShader(feature) != generated)
                {
                    SetShader(feature, generated);
                }
            }

            AssetDatabase.SaveAssets();
            error = string.Empty;
            return true;
        }

        /// <summary>生成した Shader へ接続している Feature を、URP 原本の Shader へ戻します。</summary>
        internal static bool TryRestore(out string error)
        {
            if (!TryValidateContract(out error))
            {
                return false;
            }

            var original = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            if (original == null)
            {
                error = "URP の ScreenSpaceShadows Shader を読み込めません: " + SourceShaderPath;
                return false;
            }

            foreach (ScriptableRendererFeature feature in LoadAllFeatures())
            {
                if (IsConnected(feature))
                {
                    SetShader(feature, original);
                }
            }

            AssetDatabase.SaveAssets();
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// 保存済みの参照を書き換え、Feature の中の Material の cache（古い Shader から作られている）を作り直します。
        /// </summary>
        private static void SetShader(ScriptableRendererFeature feature, Shader shader)
        {
            var serialized = new SerializedObject(feature);
            serialized.FindProperty(ShaderFieldName).objectReferenceValue = shader;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(feature);
            feature.Dispose();
            feature.Create();
        }
    }
}
