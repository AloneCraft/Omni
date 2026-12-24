using System;
using System.Collections.Generic;
using System.Linq;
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
    /// 接続します。参照は、URPの全体設定の資産に保存された項目を、公開の<see cref="SerializedObject"/>で読み書きします。
    /// 保存の形が変わった場合はFail Closedします（Unity／URPの版の一致は求めません）。
    /// 生成物（<c>Assets/Radial</c>）は追跡しないため、無い環境ではURP原本のまま使い、対数への切替で生成して接続します。
    /// 接続後に生成物が失われても、起動時と切替の前にURP原本へ戻します（自己修復）。
    /// </summary>
    /// <remarks>
    /// SSAO featureは、最初に読んだshaderを保存しない項目に持ち続け、共有resourceを替えても読み直しません。その項目は
    /// 公開されていないので、featureが描画に使う隠しMaterialのshaderを替えます。どのMaterialがどのfeatureの物かは、
    /// 公開の<c>Dispose</c>と<c>Create</c>の前後で増えたMaterialから分かります。featureが作り直されるとshaderが元へ戻るため、
    /// 描画器の実体が変わったとき、Materialが破棄されたとき、featureが編集されたとき、Projectが変わったときに揃え直します。
    /// </remarks>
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
            return TryReadSharedShader(out Shader current, out _) &&
                current != null && AssetDatabase.GetAssetPath(current) == GeneratedShaderPath;
        }

        private const string ResourceTypeName =
            "UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusionCoreResources";
        private const string FieldName = "m_RasterizationShader";
        // このEditorの起動中に接続または復元したか。featureが古いshaderを持つのは、その後だけです。
        private const string TouchedKey = "Omni.Ssao.SharedShaderChanged";

        private static readonly Dictionary<ScreenSpaceAmbientOcclusion, Material[]> s_FeatureMaterials = new();
        private static readonly List<ScriptableRenderer> s_Renderers = new();
        private static ScreenSpaceAmbientOcclusion s_VerificationFeature;
        private static string s_PropertyPath;
        private static bool s_BindingDirty = true;
        private static bool s_WatchMaterials;

        static OmniSsaoResourceAdapter()
        {
            EditorApplication.delayCall += () =>
            {
                TryHealMissingGenerated(out _);
                SynchronizeInstalledFeatures();
            };
            EditorApplication.projectChanged += ForgetFeatureMaterials;
            RenderPipelineManager.activeRenderPipelineTypeChanged += MarkBindingDirty;
            RenderPipelineManager.beginContextRendering += (_, _) => SynchronizeInstalledFeatures();
            Undo.undoRedoPerformed += ForgetFeatureMaterials;
            ObjectChangeEvents.changesPublished += (ref ObjectChangeEventStream stream) =>
            {
                for (int i = 0; i < stream.length; i++)
                {
                    // featureの項目を変えると、URPは古いMaterialを残したままCreateだけを呼ぶ。
                    if (stream.GetEventType(i) != ObjectChangeKind.ChangeAssetObjectProperties) continue;
                    ForgetFeatureMaterials();
                    return;
                }
            };
        }

        private static void ForgetFeatureMaterials()
        {
            s_FeatureMaterials.Clear();
            MarkBindingDirty();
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
            if (!s_BindingDirty && !s_WatchMaterials) return;
            // 描画器は、この後の描画で作られるとfeatureを作り直す。先に作ってから揃える。
            ForgetMaterialsOfNewRenderers(create: true);
            if (!s_BindingDirty && !HasDestroyedMaterial()) return;
            // 接続していなければ、設定が変わるまで調べ直さない。
            s_BindingDirty = false;
            s_WatchMaterials = false;
            if (!TryReadSharedShader(out Shader expected, out _)) return;
            // 未導入のプロジェクトや、別所有者のresourceへ自動インストールしない。
            string path = AssetDatabase.GetAssetPath(expected);
            if (path != GeneratedShaderPath && (path != SourceShaderPath || !SessionState.GetBool(TouchedKey, false)))
                return;
            s_WatchMaterials = true;
            foreach (ScreenSpaceAmbientOcclusion feature in Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>())
            {
                if (!EditorUtility.IsPersistent(feature) || feature == s_VerificationFeature) continue;
                if (!TrySynchronizeFeature(feature, expected, out string error))
                    Debug.LogError("[Omni SSAO] " + error, feature);
            }
        }

        /// <summary>描画器が作られると、URPは古いMaterialを残したままfeatureを作り直すことがあります。</summary>
        private static void ForgetMaterialsOfNewRenderers(bool create)
        {
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline) return;
            bool changed = false;
            for (int i = 0; i < pipeline.rendererDataList.Length; i++)
            {
                if (pipeline.rendererDataList[i] == null) continue;
                ScriptableRenderer renderer = create ? pipeline.GetRenderer(i)
                    : i < pipeline.renderers.Length ? pipeline.renderers[i] : null;
                changed |= renderer != null && !s_Renderers.Contains(renderer);
            }
            if (!changed) return;

            s_Renderers.Clear();
            foreach (ScriptableRenderer renderer in pipeline.renderers)
                if (renderer != null) s_Renderers.Add(renderer);
            ForgetFeatureMaterials();
        }

        private static bool HasDestroyedMaterial()
        {
            foreach (KeyValuePair<ScreenSpaceAmbientOcclusion, Material[]> pair in s_FeatureMaterials)
            {
                foreach (Material material in pair.Value)
                    if (material == null) return true;
            }
            return false;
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
            if (!TryReadSharedShader(out Shader current, out _) || current != null)
                return false;
            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            if (source == null || !TryWriteSharedShader(source, out _))
                return false;
            message = "The Omni SSAO shader was missing (Assets/Radial is not tracked); restored the URP SSAO shader.";
            Debug.LogWarning("[Omni SSAO] " + message);
            return true;
        }

        /// <summary>URPの全体設定に、SSAO shaderの保存項目が想定どおりの形であるかを確かめます。</summary>
        internal static bool TryValidateContract(out string error)
        {
            if (!TryFindSharedShader(out SerializedObject settings, out _, out error)) return false;
            settings.Dispose();
            return true;
        }

        internal static bool TryInstall(out string error)
        {
            if (!TryValidateContract(out error))
                return false;

            TryHealMissingGenerated(out _);
            return TryPrepareGeneratedShader(out Shader product, out error) && TryConnect(product, out error);
        }

        private static bool TryConnect(Shader product, out string error)
        {
            if (!TryReadSharedShader(out Shader current, out error)) return false;
            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            if (current != source && current != product)
            {
                error =
                    "URP SSAO resource was customized by another owner; Omni did not " +
                    $"overwrite it. Current={AssetDatabase.GetAssetPath(current)}.";
                return false;
            }

            return TryWriteSharedShader(product, out error) && TryValidateInstalled(out error);
        }

        /// <summary>確認画面用に、共有SSAОの参照を自動設定できる所有状態かだけを調べます。</summary>
        internal static bool CanInstallFromCurrentResource(out string error)
        {
            if (!TryReadSharedShader(out Shader current, out error))
                return false;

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
            if (!TryReadSharedShader(out Shader current, out _)) return null;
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
            if (!TryReadSharedShader(out Shader shared, out error))
                return false;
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

            if (!TryGetFeatureMaterials(feature, out Material[] materials, out error))
                return false;
            Shader previous = materials[0].shader;
            s_VerificationFeature = feature;
            if (!TrySynchronizeFeature(feature, product, out error))
            {
                RestoreIfOwned();
                return false;
            }
            restore = RestoreIfOwned;
            return true;

            void RestoreIfOwned()
            {
                s_VerificationFeature = null;
                if (feature == null || IsConnectedToGenerated())
                    return;
                if (!TrySynchronizeFeature(feature, previous, out string restoreError))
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
        /// 揃っていなければ理由の種類を返します（shaderは替えません。まだ見ていない feature は、Material を知るために作り直します）。
        /// </summary>
        internal static InstallProblem DiagnoseInstalled(out string error, UniversalRendererData renderer = null)
        {
            if (!TryReadSharedShader(out Shader actual, out error))
                return InstallProblem.Unavailable;

            Shader expected = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
            if (expected == null || ShaderUtil.ShaderHasError(expected) ||
                actual != expected)
            {
                error =
                    "Omni SSAO resource is not connected. " +
                    $"Expected={GeneratedShaderPath}, " +
                    $"Actual={AssetDatabase.GetAssetPath(actual)}.";
                return InstallProblem.NotConnected;
            }

            ForgetMaterialsOfNewRenderers(create: false);
            var features = renderer == null
                ? Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>()
                : renderer.rendererFeatures.OfType<ScreenSpaceAmbientOcclusion>();
            foreach (ScreenSpaceAmbientOcclusion feature in features)
            {
                if ((renderer == null && !EditorUtility.IsPersistent(feature)) || !feature.isActive) continue;
                if (!TryGetFeatureMaterials(feature, out Material[] materials, out _) ||
                    materials.Any(material => material.shader != expected))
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
            if (!TryReadSharedShader(out Shader current, out error))
                return false;

            Shader source = AssetDatabase.LoadAssetAtPath<Shader>(SourceShaderPath);
            Shader product = AssetDatabase.LoadAssetAtPath<Shader>(GeneratedShaderPath);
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
            if (!TryWriteSharedShader(source, out error)) return false;
            foreach (ScreenSpaceAmbientOcclusion feature in Resources.FindObjectsOfTypeAll<ScreenSpaceAmbientOcclusion>())
            {
                if (EditorUtility.IsPersistent(feature) &&
                    !TrySynchronizeFeature(feature, source, out error)) return false;
            }
            error = string.Empty;
            return true;
        }

        /// <summary>featureが描画に使うMaterialのshaderを揃えます。設定と有効状態は変えません。</summary>
        internal static bool TrySynchronizeFeature(ScreenSpaceAmbientOcclusion feature, Shader expected, out string error)
        {
            if (feature == null || expected == null)
            {
                error = "SSAO feature or expected shader is missing.";
                return false;
            }
            if (!IsOwnedShader(expected))
            {
                error = "SSAO feature shader belongs to another owner; cache was not replaced.";
                return false;
            }
            if (!TryGetFeatureMaterials(feature, out Material[] materials, out error)) return false;
            foreach (Material material in materials)
            {
                if (!IsOwnedShader(material.shader))
                {
                    error = "SSAO feature shader belongs to another owner; cache was not replaced.";
                    return false;
                }
            }
            foreach (Material material in materials)
                if (material.shader != expected) material.shader = expected;
            return true;
        }

        private static bool IsOwnedShader(Shader shader)
        {
            string path = AssetDatabase.GetAssetPath(shader);
            return path == SourceShaderPath || path == GeneratedShaderPath;
        }

        /// <summary>featureが描画に使う隠しMaterialを返します。知らないfeatureは作り直し、増えたMaterialを控えます。</summary>
        private static bool TryGetFeatureMaterials(
            ScreenSpaceAmbientOcclusion feature, out Material[] materials, out string error)
        {
            error = string.Empty;
            if (s_FeatureMaterials.TryGetValue(feature, out materials) && materials.All(material => material != null))
                return true;

            foreach (ScreenSpaceAmbientOcclusion destroyed in s_FeatureMaterials.Keys.Where(key => key == null).ToArray())
                s_FeatureMaterials.Remove(destroyed);
            feature.Dispose();
            var before = new HashSet<Material>(Resources.FindObjectsOfTypeAll<Material>());
            feature.Create();
            materials = Resources.FindObjectsOfTypeAll<Material>()
                .Where(material => material.hideFlags == HideFlags.HideAndDontSave && !before.Contains(material))
                .ToArray();
            if (materials.Length == 0)
            {
                s_FeatureMaterials.Remove(feature);
                error = "SSAO pass did not bind the requested shader.";
                return false;
            }
            s_FeatureMaterials[feature] = materials;
            return true;
        }

        private static bool TryReadSharedShader(out Shader shader, out string error)
        {
            shader = null;
            if (!TryFindSharedShader(out SerializedObject settings, out SerializedProperty property, out error))
                return false;
            using (settings) shader = property.objectReferenceValue as Shader;
            return true;
        }

        private static bool TryWriteSharedShader(Shader shader, out string error)
        {
            if (!TryFindSharedShader(out SerializedObject settings, out SerializedProperty property, out error))
                return false;
            using (settings)
            {
                property.objectReferenceValue = shader;
                settings.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(settings.targetObject);
                AssetDatabase.SaveAssetIfDirty(settings.targetObject);
            }
            SessionState.SetBool(TouchedKey, true);
            MarkBindingDirty();
            SynchronizeInstalledFeatures();
            return true;
        }

        private static bool TryFindSharedShader(
            out SerializedObject settings, out SerializedProperty property, out string error)
        {
            settings = null;
            property = null;
            RenderPipelineGlobalSettings asset =
                GraphicsSettings.GetSettingsForRenderPipeline(typeof(UniversalRenderPipeline));
            if (asset == null)
            {
                error = "ScreenSpaceAmbientOcclusionCoreResources is unavailable in GraphicsSettings.";
                return false;
            }

            settings = new SerializedObject(asset);
            property = s_PropertyPath == null ? null : settings.FindProperty(s_PropertyPath);
            if (!IsSharedShader(settings, property))
            {
                property = null;
                SerializedProperty iterator = settings.GetIterator();
                while (iterator.Next(true))
                {
                    if (iterator.propertyType != SerializedPropertyType.ManagedReference || !IsResourceType(iterator))
                        continue;
                    property = iterator.FindPropertyRelative(FieldName);
                    break;
                }
            }

            if (!IsSharedShader(settings, property))
            {
                error = OmniL10n.Tr(
                    "The SSAO resource contract of rule {0} changed at {1}/{2}.",
                    OmniConversionRuleRegistry.UrpRuleId, ResourceTypeName, FieldName);
                settings.Dispose();
                settings = null;
                property = null;
                return false;
            }

            s_PropertyPath = property.propertyPath;
            error = string.Empty;
            return true;
        }

        private static bool IsSharedShader(SerializedObject settings, SerializedProperty property)
        {
            if (property == null || property.propertyType != SerializedPropertyType.ObjectReference ||
                property.type != "PPtr<$Shader>" && property.type != "PPtr<Shader>") return false;
            string path = property.propertyPath;
            return IsResourceType(settings.FindProperty(path.Substring(0, path.LastIndexOf('.'))));
        }

        private static bool IsResourceType(SerializedProperty reference) =>
            reference != null && reference.propertyType == SerializedPropertyType.ManagedReference &&
            reference.managedReferenceFullTypename.EndsWith(" " + ResourceTypeName, StringComparison.Ordinal);
    }
}
