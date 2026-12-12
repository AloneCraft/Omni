using System;
using System.Linq;
using System.Reflection;
using Omni.Converter.Guarantees;
using Omni.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Build
{
    /// <summary>
    /// URPのSSAO core resourceを、Omniが利用者の環境に生成したRadial/Standard両対応shaderへ
    /// 接続します。内部APIの型、field/property形状が変わった場合はFail Closedします（Unity／URPの版の一致は求めません）。
    /// 生成物（<c>Assets/Radial</c>）は追跡しないため、無い環境ではURP原本のまま使い、対数への切替で生成して接続します。
    /// 接続後に生成物が失われても、起動時と切替の前にURP原本へ戻します（自己修復）。
    /// </summary>
    [InitializeOnLoad]
    internal static class OmniSsaoResourceAdapter
    {
        internal const string SourceShaderPath =
            "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ScreenSpaceAmbientOcclusion.shader";

        private static System.Func<string> s_Generator;
        // このドメインで現在の変換器で作り直したか。生成に成功したときだけ立てます。
        private static bool s_Regenerated;

        /// <summary>SSAO shaderの生成器を登録します（Managerが登録。Editor assemblyはManagerを参照しません）。</summary>
        internal static void RegisterGenerator(System.Func<string> generator) => s_Generator = generator;

        /// <summary>テストが、ドメインに1回の作り直しの記録を消します。</summary>
        internal static void ResetRegenerationForTests() => s_Regenerated = false;

        /// <summary>このドメインで、現在の変換器による作り直し（と判定の記録）に成功したかです。</summary>
        internal static bool RegeneratedInThisDomain => s_Regenerated;

        /// <summary>
        /// 共有resourceが、利用者の環境に生成したSSAO shaderを指しているかを返します（生成も保存もしません）。
        /// 指していれば、その生成物は対数の描画とPlayer Buildで使われます。
        /// </summary>
        internal static bool IsConnectedToGenerated()
        {
            if (!TryGetResources(out object resources, out _))
                return false;
            Shader current = s_Field.GetValue(resources) as Shader;
            return current != null && AssetDatabase.GetAssetPath(current) == GeneratedShaderPath;
        }

        private const string ResourceTypeName =
            "UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusionCoreResources";
        private const string FieldName = "m_RasterizationShader";
        private const string PropertyName = "RasterizationShader";

        private static Type s_Type;
        private static FieldInfo s_Field;
        private static PropertyInfo s_Property;
        private static MethodInfo s_Getter;
        private static FieldInfo s_FeatureShader;
        private static FieldInfo s_FeaturePass;
        private static FieldInfo s_PassMaterial;
        private static bool s_BindingDirty = true;

        static OmniSsaoResourceAdapter()
        {
            EditorApplication.delayCall += () =>
            {
                TryHealMissingGenerated(out _);
                SynchronizeInstalledFeatures();
            };
            EditorApplication.projectChanged += MarkBindingDirty;
            RenderPipelineManager.activeRenderPipelineTypeChanged += MarkBindingDirty;
            RenderPipelineManager.beginContextRendering += (_, _) => SynchronizeInstalledFeatures();
        }

        private static void MarkBindingDirty() => s_BindingDirty = true;

        /// <summary>
        /// プロジェクトの全RendererDataを読み込んで保持し、SSAO featureのshader cacheを共有resourceへ今すぐ揃えます
        /// （ビルドの準備から呼びます）。通常の同期は描画の直前に行うため、描画の起きない背面のEditorやbatchmodeでは
        /// featureが古いshaderを持ち続けます。また、同期の後に初めて読み込まれたfeatureはcacheが空のままです。どちらも
        /// ビルドの検査（<see cref="OmniForwardRenderingPathValidator"/>）が「SSAO runtime shader cache is stale」で止まります。
        /// </summary>
        internal static void SynchronizeLoadedFeatures()
        {
            // 検査は読み込み済みの全featureを見るので、同期の後に読み込まれ直して未同期のものが出ないよう、参照を持ち続ける。
            s_HeldRenderers.Clear();
            foreach (string guid in AssetDatabase.FindAssets("t:UniversalRendererData"))
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data != null) s_HeldRenderers.Add(data);
            }
            MarkBindingDirty();
            if (!EditorApplication.isCompiling)
                SynchronizeDirtyFeatures();
        }

        private static readonly System.Collections.Generic.List<UniversalRendererData> s_HeldRenderers = new();

        private static void SynchronizeInstalledFeatures()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;
            SynchronizeDirtyFeatures();
        }

        private static void SynchronizeDirtyFeatures()
        {
            if (!s_BindingDirty) return;
            if (!TryGetResources(out object resources, out _)) return;
            Shader expected = s_Field.GetValue(resources) as Shader;
            // 未導入のプロジェクトや、別所有者のresourceへ自動インストールしない。
            if (expected == null || AssetDatabase.GetAssetPath(expected) != GeneratedShaderPath)
                return;
            s_BindingDirty = false;
            foreach (ScreenSpaceAmbientOcclusion feature in Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>())
            {
                if (!EditorUtility.IsPersistent(feature)) continue;
                if (!TrySynchronizeFeature(feature, expected, out string error))
                    Debug.LogError("[Omni SSAO] " + error, feature);
            }
        }

        /// <summary>利用者の環境に生成したSSAO shaderの資産パスです。</summary>
        internal static string GeneratedShaderPath =>
            Omni.Converter.RadialMaterialConverter.GetOmniOutputPath(SourceShaderPath);

        /// <summary>
        /// 共有resourceが、失われた生成物を指している（参照が解決できない）ときだけ、URP原本へ戻します。
        /// 他の所有者が設定した値は上書きしません。
        /// </summary>
        internal static bool TryHealMissingGenerated(out string message)
        {
            message = string.Empty;
            if (!TryGetResources(out object resources, out _))
                return false;
            if (s_Field.GetValue(resources) is Shader current && current != null)
                return false;
            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            if (source == null)
                return false;
            s_Property.SetValue(resources, source);
            SaveAndReinitialize();
            message = "The Omni SSAO shader was missing (Assets/Radial is not tracked); restored the URP SSAO shader.";
            Debug.LogWarning("[Omni SSAO] " + message);
            return true;
        }

        internal static bool TryValidateContract(out string error)
        {
            s_Type ??= typeof(UniversalRenderPipelineAsset).Assembly.GetType(
                ResourceTypeName, false);
            if (s_Type == null)
            {
                error = ResourceTypeName + " is unavailable.";
                return false;
            }

            s_Field ??= s_Type.GetField(
                FieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            s_Property ??= s_Type.GetProperty(
                PropertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (s_Field == null || s_Field.FieldType != typeof(Shader) ||
                s_Property == null || s_Property.PropertyType != typeof(Shader) ||
                s_Property.SetMethod == null)
            {
                error = OmniL10n.Tr(
                    "The SSAO resource contract of rule {0} changed at {1}/{2}.",
                    OmniConversionRuleRegistry.UrpRuleId, FieldName, PropertyName);
                return false;
            }

            s_FeatureShader ??= typeof(ScreenSpaceAmbientOcclusion).GetField(
                FieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            s_FeaturePass ??= typeof(ScreenSpaceAmbientOcclusion).GetField(
                "m_AAOPass", BindingFlags.Instance | BindingFlags.NonPublic);
            s_PassMaterial ??= s_FeaturePass?.FieldType.GetField(
                "m_Material", BindingFlags.Instance | BindingFlags.NonPublic);
            if (s_FeatureShader?.FieldType != typeof(Shader) ||
                s_PassMaterial?.FieldType != typeof(Material))
            {
                error = OmniL10n.Tr(
                    "The SSAO feature/pass cache contract of rule {0} changed.",
                    OmniConversionRuleRegistry.UrpRuleId);
                return false;
            }

            if (s_Getter == null)
            {
                MethodInfo definition = typeof(GraphicsSettings).GetMethods(
                        BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(method =>
                        method.Name == "TryGetRenderPipelineSettings" &&
                        method.IsGenericMethodDefinition &&
                        method.GetGenericArguments().Length == 1 &&
                        method.GetParameters().Length == 1);
                if (definition == null)
                {
                    error =
                        "GraphicsSettings.TryGetRenderPipelineSettings<T> is unavailable.";
                    return false;
                }
                s_Getter = definition.MakeGenericMethod(s_Type);
            }

            error = string.Empty;
            return true;
        }

        internal static bool TryInstall(out string error)
        {
            if (!TryGetResources(out object resources, out error))
                return false;

            TryHealMissingGenerated(out _);
            if (!TryPrepareGeneratedShader(out Shader product, out error))
                return false;

            return TryConnect(resources, product, out error);
        }

        private static bool TryConnect(object resources, Shader product, out string error)
        {
            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            Shader current = (Shader)s_Field.GetValue(resources);
            if (current != source && current != product)
            {
                error =
                    "URP SSAO resource was customized by another owner; Omni did not " +
                    $"overwrite it. Current={AssetDatabase.GetAssetPath(current)}.";
                return false;
            }

            s_Property.SetValue(resources, product);
            SaveAndReinitialize();
            return TryValidateInstalled(out error);
        }

        /// <summary>確認画面用に、共有SSAОの参照を自動設定できる所有状態かだけを調べます。</summary>
        internal static bool CanInstallFromCurrentResource(out string error)
        {
            if (!TryGetResources(out object resources, out error))
                return false;

            Shader current = (Shader)s_Field.GetValue(resources);
            string path = AssetDatabase.GetAssetPath(current);
            if (string.IsNullOrEmpty(path) || path == SourceShaderPath || path == GeneratedShaderPath)
            {
                error = string.Empty;
                return true;
            }

            error = OmniL10n.Tr("A custom Shader is assigned: {0}", path);
            return false;
        }

        internal static Shader ReadCustomOverride()
        {
            if (!TryGetResources(out object resources, out _)) return null;
            var current = (Shader)s_Field.GetValue(resources);
            string path = AssetDatabase.GetAssetPath(current);
            return !string.IsNullOrEmpty(path) && path != SourceShaderPath && path != GeneratedShaderPath
                ? current : null;
        }

        private static bool TryPrepareGeneratedShader(out Shader product, out string error)
        {
            product = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
            // 生成物があっても、ドメインに1回は現在の変換器で作り直して判定を記録します（どの変換器で作ったかが分からない
            // 古い生成物を、そのまま接続しないため）。生成に失敗したら古い生成物は使いません。
            if (product == null || !s_Regenerated)
            {
                if (!TryRegenerate(out error))
                    return false;
            }

            return TryLoadPreparedShader(out product, out error);
        }

        private static bool TryLoadPreparedShader(out Shader product, out string error)
        {
            product = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
            if (product == null || ShaderUtil.ShaderHasError(product))
            {
                error = "Omni SSAO shader is missing or invalid: " + GeneratedShaderPath;
                return false;
            }

            error = string.Empty;
            return true;
        }

        /// <summary>照明検証用に Feature 内の Shader と Pass だけを差し替え、元に戻す操作を返します。</summary>
        internal static bool TryBindVerificationFeature(
            ScreenSpaceAmbientOcclusion feature, out Action restore, out string error)
        {
            restore = null;
            if (!TryGetResources(out object resources, out error))
                return false;
            Shader shared = s_Field.GetValue(resources) as Shader;
            if (shared != null && AssetDatabase.GetAssetPath(shared) == GeneratedShaderPath)
                return true;

            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            if (source == null || shared != source)
            {
                error = "The shared SSAO resource is unavailable or is owned by another shader.";
                return false;
            }
            if (!TryPrepareGeneratedShader(out Shader product, out error))
                return false;

            Shader previous = s_FeatureShader.GetValue(feature) as Shader;
            if (!TrySynchronizeFeature(feature, product, out error))
            {
                RestoreIfOwned();
                return false;
            }
            restore = RestoreIfOwned;
            return true;

            void RestoreIfOwned()
            {
                if (feature == null || s_FeatureShader.GetValue(feature) as Shader != product ||
                    IsConnectedToGenerated())
                {
                    return;
                }
                if (!TrySynchronizeFeature(feature, previous != null ? previous : source, out string restoreError))
                    Debug.LogError("[Omni SSAO] " + restoreError, feature);
            }
        }

        /// <summary>
        /// 共有resourceへ接続済みの生成物を、このドメインでまだ作り直していなければ、今の変換器（判定を記録する門）で作り直します。
        /// 接続も保存もしません（同じパス・同じGUIDへ書くので接続はそのまま有効です）。接続していないときは何もしません。
        /// 作り直しに失敗したら、古い生成物を外してfalseを返します（前のドメインの変換器の出力を使い続けないため）。
        /// </summary>
        internal static bool TryRegenerateConnected(out string error)
        {
            error = string.Empty;
            if (s_Regenerated || !IsConnectedToGenerated())
                return true;
            return TryRegenerate(out error);
        }

        // 現在の変換器で作り直します。成功したときだけ、このドメインで作り直した印を立てます。
        private static bool TryRegenerate(out string error)
        {
            if (s_Generator == null)
            {
                error = OmniL10n.Tr("The Omni SSAO shader generator is not registered.");
                DisconnectStaleGenerated();
                return false;
            }

            if (string.IsNullOrEmpty(s_Generator()))
            {
                error = OmniL10n.Tr(
                    "Omni SSAO shader generation failed under rule {0}; see [OmniShaderGen] in the Console. " +
                    "The previously generated shader is not used.",
                    OmniConversionRuleRegistry.UrpRuleId);
                // 前のドメインで接続した古い生成物が共有resourceに残っていると、失敗しても描画とPlayer Buildで使われ続けます。
                DisconnectStaleGenerated();
                return false;
            }

            s_Regenerated = true;
            error = string.Empty;
            return true;
        }

        /// <summary>
        /// 作り直しに失敗したとき、共有resourceが前に接続した生成物を指していれば、URP原本へ戻します（Fail Closed）。
        /// 他の所有者が設定した値は変えません。戻した後は対数のPlayer Buildを
        /// <see cref="OmniForwardRenderingPathValidator"/>が止めます。
        /// </summary>
        private static void DisconnectStaleGenerated()
        {
            if (!IsConnectedToGenerated())
                return;
            if (TryRestore(out string restoreError))
            {
                Debug.LogWarning(
                    "[Omni SSAO] The Omni SSAO shader could not be regenerated with the current converter; " +
                    "restored the URP SSAO shader instead of keeping the previously generated one.");
            }
            else
            {
                Debug.LogWarning("[Omni SSAO] Could not disconnect the previously generated SSAO shader: " + restoreError);
            }
        }

        internal static bool TryValidateInstalled(out string error) =>
            DiagnoseInstalled(out error) == InstallProblem.None;

        /// <summary><see cref="DiagnoseInstalled"/> が見つけた、SSAO が使えない理由の種類です（直し方が違うので分けます）。</summary>
        internal enum InstallProblem
        {
            None,
            /// <summary>URP の SSAO resource の内部の形が変わった、または resource を読めない。</summary>
            Unavailable,
            /// <summary>共有 resource が Omni の SSAO shader を指していない（未接続、生成物が無い、Shader のエラー）。</summary>
            NotConnected,
            /// <summary>
            /// 接続済みだが、読み込み済みの SSAO Renderer feature が保存しないフィールドに別の shader を持ったまま
            /// （描画の直前の同期か <see cref="SynchronizeLoadedFeatures"/> で揃う）。
            /// </summary>
            StaleFeatureCache,
        }

        /// <summary>
        /// 共有 resource が Omni の SSAO shader を指し、指定された Renderer
        /// （指定がなければ読み込み済み）の有効な feature の cache もそれに揃っているかを調べ、
        /// 揃っていなければ理由の種類を返します（変更はしません）。
        /// </summary>
        internal static InstallProblem DiagnoseInstalled(out string error, UniversalRendererData renderer = null)
        {
            if (!TryGetResources(out object resources, out error))
                return InstallProblem.Unavailable;

            Shader expected = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
            Shader actual = (Shader)s_Field.GetValue(resources);
            if (expected == null || ShaderUtil.ShaderHasError(expected) ||
                actual != expected)
            {
                error =
                    "Omni SSAO resource is not connected. " +
                    $"Expected={GeneratedShaderPath}, " +
                    $"Actual={AssetDatabase.GetAssetPath(actual)}.";
                return InstallProblem.NotConnected;
            }

            var features = renderer == null
                ? Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>()
                : renderer.rendererFeatures.OfType<ScreenSpaceAmbientOcclusion>();
            foreach (ScreenSpaceAmbientOcclusion feature in features)
            {
                if ((renderer == null && !EditorUtility.IsPersistent(feature)) || !feature.isActive) continue;
                object pass = s_FeaturePass.GetValue(feature);
                Material material = pass == null ? null : s_PassMaterial.GetValue(pass) as Material;
                if (s_FeatureShader.GetValue(feature) as Shader != expected ||
                    (pass != null && (material == null || material.shader != expected)))
                {
                    error = "SSAO runtime shader cache is stale: " + AssetDatabase.GetAssetPath(feature);
                    return InstallProblem.StaleFeatureCache;
                }
            }

            error = string.Empty;
            return InstallProblem.None;
        }

        /// <summary>
        /// シーン処理時に再読み込みされた Renderer の非永続キャッシュを、接続済みの共有シェーダーへ揃えます。
        /// 共有リソースの設定や生成物は変更しません。
        /// </summary>
        internal static InstallProblem PrepareRendererForBuild(UniversalRendererData renderer, out string error)
        {
            InstallProblem problem = DiagnoseInstalled(out error, renderer);
            if (problem != InstallProblem.StaleFeatureCache)
                return problem;

            Shader expected = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
            foreach (ScreenSpaceAmbientOcclusion feature in renderer.rendererFeatures.OfType<ScreenSpaceAmbientOcclusion>())
            {
                if (feature.isActive && !TrySynchronizeFeature(feature, expected, out error))
                    return InstallProblem.StaleFeatureCache;
            }

            return DiagnoseInstalled(out error, renderer);
        }

        internal static bool TryRestore(out string error)
        {
            if (!TryGetResources(out object resources, out error))
                return false;

            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            Shader product = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
            Shader current = (Shader)s_Field.GetValue(resources);
            if (current != product && current != source)
            {
                error =
                    "URP SSAO resource changed after Omni connected it; restore did not " +
                    "overwrite the current value.";
                return false;
            }

            if (source == null)
            {
                error = "Standard URP SSAO shader is missing: " + SourceShaderPath;
                return false;
            }
            s_Property.SetValue(resources, source);
            SaveAndReinitialize();
            foreach (ScreenSpaceAmbientOcclusion feature in Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>())
            {
                if (EditorUtility.IsPersistent(feature) &&
                    !TrySynchronizeFeature(feature, source, out error)) return false;
            }
            error = string.Empty;
            return true;
        }

        /// <summary>共有resourceとFeature内部のshader/Materialを揃え、設定と有効状態は保持する。</summary>
        internal static bool TrySynchronizeFeature(ScreenSpaceAmbientOcclusion feature, Shader expected, out string error)
        {
            if (!TryValidateContract(out error)) return false;
            if (feature == null || expected == null)
            {
                error = "SSAO feature or expected shader is missing.";
                return false;
            }
            Shader current = s_FeatureShader.GetValue(feature) as Shader;
            string currentPath = AssetDatabase.GetAssetPath(current);
            string expectedPath = AssetDatabase.GetAssetPath(expected);
            if ((expectedPath != SourceShaderPath && expectedPath != GeneratedShaderPath) ||
                (current != null && currentPath != SourceShaderPath && currentPath != GeneratedShaderPath))
            {
                error = "SSAO feature shader belongs to another owner; cache was not replaced.";
                return false;
            }
            object pass = s_FeaturePass.GetValue(feature);
            Material material = pass == null ? null : s_PassMaterial.GetValue(pass) as Material;
            if (current == expected && material != null && material.shader == expected)
            {
                error = string.Empty;
                return true;
            }
            // URP Create()はshaderが非nullなら共有resourceを再取得しない。
            // Rendererを破棄するだけではこのFeatureの非serialized cacheが残る。
            feature.Dispose();
            s_FeatureShader.SetValue(feature, expected);
            feature.Create();
            pass = s_FeaturePass.GetValue(feature);
            material = pass == null ? null : s_PassMaterial.GetValue(pass) as Material;
            if (material == null || material.shader != expected)
            {
                error = "SSAO pass did not bind the requested shader.";
                return false;
            }
            error = string.Empty;
            return true;
        }

        private static bool TryGetResources(out object resources, out string error)
        {
            resources = null;
            if (!TryValidateContract(out error))
                return false;
            object[] arguments = { null };
            try
            {
                bool found = (bool)s_Getter.Invoke(null, arguments);
                resources = arguments[0];
                if (!found || resources == null)
                {
                    error =
                        "ScreenSpaceAmbientOcclusionCoreResources is unavailable in " +
                        "GraphicsSettings.";
                    return false;
                }
                return true;
            }
            catch (Exception exception)
            {
                error = "Could not query SSAO core resources: " +
                    (exception.InnerException ?? exception).Message;
                return false;
            }
        }

        private static void SaveAndReinitialize()
        {
            RenderPipelineGlobalSettings settings =
                GraphicsSettings.GetSettingsForRenderPipeline(
                    typeof(UniversalRenderPipeline));
            if (settings != null)
            {
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssetIfDirty(settings);
            }
            MarkBindingDirty();
            SynchronizeInstalledFeatures();
        }
    }
}
