using System;
using System.Collections.Generic;
using System.Text;
using Omni.Converter;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Development.DotsRadial.Editor
{
    /// <summary>サンプルの17 MaterialのShaderの状態です。</summary>
    public enum DotsRadialSampleShaderState
    {
        /// <summary>カタログかMaterialが無く、判定できません。</summary>
        Missing,
        /// <summary>すべて標準URPのShaderです（保存する状態）。</summary>
        Standard,
        /// <summary>すべてRadial版のShaderです。</summary>
        Radial,
        /// <summary>標準とRadialが混ざっています。</summary>
        Mixed,
    }

    /// <summary>
    /// DOTSサンプルを標準URPのMaterialからRadial版へ変換し、標準へ戻します。
    /// </summary>
    /// <remarks>
    /// Omni 0.1の対数への切替（Omni Manager）はDOTS／Entities Graphicsを対象にせず、
    /// サンプルのSceneを読み込んでいる間は拒否します（<c>OmniDotsRadialGuard</c>）。このサンプルは研究展示のため、
    /// 専用の操作で、サンプルが所有する17 MaterialのShaderだけを製品と同じShader変換（利用者の環境での生成）で
    /// Radial版へ差し替えます。Sceneは書き換えません。サンプルは標準の状態で保存し、変換は学ぶための手順として残します。
    /// </remarks>
    [InitializeOnLoad]
    public static class DotsRadialSampleConversion
    {
        private const string ConvertMenu = "Window/Omni Development/DOTS Radial/Convert Sample to Radial";
        private const string RevertMenu = "Window/Omni Development/DOTS Radial/Revert Sample to Standard";
        private const string LabelVisibleProperty = "_RadialGlobal_LabelVisible";

        private static string s_DismissedScenes = string.Empty;
        private static DotsRadialSampleShaderState s_CachedState = DotsRadialSampleShaderState.Missing;
        private static double s_CachedAt = double.NegativeInfinity;

        static DotsRadialSampleConversion()
        {
            // 製品の対数への切替がサンプルのMaterialを別の生成物へ取り込まないよう、サンプルが所有します。
            RadialMaterialConverter.RegisterExternalAssetOwnership(IsSampleAsset);
            SceneView.duringSceneGui -= OnSceneGui;
            SceneView.duringSceneGui += OnSceneGui;
        }

        /// <summary>サンプルのフォルダ配下のassetかを返します。</summary>
        public static bool IsSampleAsset(string assetPath)
        {
            return !string.IsNullOrEmpty(assetPath) &&
                assetPath.StartsWith(DotsRadialSampleBuilder.Root + "/", StringComparison.OrdinalIgnoreCase);
        }

        [MenuItem(ConvertMenu)]
        private static void ConvertMenuItem()
        {
            Debug.Log("[DOTS Radial] " + ConvertToRadial());
        }

        [MenuItem(ConvertMenu, true)]
        private static bool ValidateConvertMenuItem()
        {
            return !Application.isPlaying && GetState() != DotsRadialSampleShaderState.Radial;
        }

        [MenuItem(RevertMenu)]
        private static void RevertMenuItem()
        {
            Debug.Log("[DOTS Radial] " + RevertToStandard());
        }

        [MenuItem(RevertMenu, true)]
        private static bool ValidateRevertMenuItem()
        {
            return !Application.isPlaying && GetState() != DotsRadialSampleShaderState.Standard;
        }

        /// <summary>17 MaterialのShaderの状態を返します。</summary>
        public static DotsRadialSampleShaderState GetState()
        {
            DotsRadialCatalogAsset catalog = LoadCatalog();
            if (catalog == null || catalog.Entries.Count != DotsRadialShaderDefinitions.All.Count)
            {
                return DotsRadialSampleShaderState.Missing;
            }

            int radial = 0;
            int standard = 0;
            foreach (DotsRadialCatalogAsset.Entry entry in catalog.Entries)
            {
                if (entry == null || entry.Material == null || entry.Material.shader == null)
                {
                    return DotsRadialSampleShaderState.Missing;
                }

                if (entry.UsesRadialShader)
                {
                    radial++;
                }
                else if (entry.IsExpectedShader(entry.Material.shader))
                {
                    standard++;
                }
                else
                {
                    return DotsRadialSampleShaderState.Missing;
                }
            }

            if (radial == catalog.Entries.Count)
            {
                return DotsRadialSampleShaderState.Radial;
            }

            return standard == catalog.Entries.Count
                ? DotsRadialSampleShaderState.Standard
                : DotsRadialSampleShaderState.Mixed;
        }

        /// <summary>
        /// 17 MaterialをRadial版のShaderへ切り替えます。先に17件すべてのRadial版を解決し、
        /// 1件でも用意できなければ何も書き換えずに失敗します。
        /// </summary>
        public static string ConvertToRadial()
        {
            RefuseWhilePlaying();
            DotsRadialCatalogAsset catalog = RequireCatalog();
            IReadOnlyList<DotsRadialShaderDefinition> definitions = DotsRadialShaderDefinitions.All;
            var targets = new Shader[definitions.Count];
            var failures = new StringBuilder();
            int generated = 0;
            for (int index = 0; index < definitions.Count; index++)
            {
                DotsRadialShaderDefinition definition = definitions[index];
                Shader source = AssetDatabase.LoadAssetAtPath<Shader>(definition.SourceAssetPath);
                if (source == null)
                {
                    failures.AppendLine(definition.Id + ": URP source shader is missing: " + definition.SourceAssetPath);
                    continue;
                }

                if (!RadialMaterialPreparationService.TryResolveRadialShader(
                        source, true, out Shader radial, out bool changed, out string reason))
                {
                    failures.AppendLine(definition.Id + ": " + reason);
                    continue;
                }

                if (!string.Equals(radial.name, definition.ShaderName, StringComparison.Ordinal))
                {
                    failures.AppendLine(definition.Id + ": converted shader name " + radial.name +
                                        " differs from " + definition.ShaderName);
                    continue;
                }

                if (changed)
                {
                    generated++;
                }

                targets[index] = radial;
            }

            if (failures.Length > 0)
            {
                throw new InvalidOperationException(
                    "DOTS Radial sample conversion failed; no Material was changed.\n" + failures);
            }

            int switched = Assign(catalog, targets, radial: true);
            return "Converted DOTS Radial sample to Radial: switched=" + switched +
                   ", generatedShaders=" + generated + ", state=" + GetState() + ".";
        }

        /// <summary>17 Materialを標準URPのShaderへ戻します（サンプルを保存する状態）。</summary>
        public static string RevertToStandard()
        {
            RefuseWhilePlaying();
            DotsRadialCatalogAsset catalog = RequireCatalog();
            IReadOnlyList<DotsRadialShaderDefinition> definitions = DotsRadialShaderDefinitions.All;
            var targets = new Shader[definitions.Count];
            for (int index = 0; index < definitions.Count; index++)
            {
                Shader source = AssetDatabase.LoadAssetAtPath<Shader>(definitions[index].SourceAssetPath);
                if (source == null)
                {
                    throw new InvalidOperationException(
                        "URP source shader is missing: " + definitions[index].SourceAssetPath);
                }

                targets[index] = source;
            }

            int switched = Assign(catalog, targets, radial: false);
            return "Reverted DOTS Radial sample to standard URP: switched=" + switched +
                   ", state=" + GetState() + ".";
        }

        private static int Assign(DotsRadialCatalogAsset catalog, Shader[] targets, bool radial)
        {
            int switched = 0;
            for (int index = 0; index < targets.Length; index++)
            {
                Material material = catalog.Entries[index].Material;
                if (material == null)
                {
                    throw new InvalidOperationException(
                        "DOTS Radial catalog material is missing at " + index + ".");
                }

                if (material.shader == targets[index])
                {
                    continue;
                }

                material.shader = targets[index];
                if (radial && material.HasProperty(LabelVisibleProperty))
                {
                    material.SetFloat(LabelVisibleProperty, 1f);
                }

                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
                switched++;
            }

            s_CachedAt = double.NegativeInfinity;
            // Entities GraphicsのRenderMeshArrayと明示描画を新しいShaderで作り直します。
            DotsRadialEditorWorldLifetime.RestartLoadedOwners();
            SceneView.RepaintAll();
            return switched;
        }

        private static DotsRadialCatalogAsset LoadCatalog()
        {
            return AssetDatabase.LoadAssetAtPath<DotsRadialCatalogAsset>(DotsRadialSampleBuilder.CatalogPath);
        }

        private static DotsRadialCatalogAsset RequireCatalog()
        {
            DotsRadialCatalogAsset catalog = LoadCatalog();
            if (catalog == null || catalog.Entries.Count != DotsRadialShaderDefinitions.All.Count)
            {
                throw new InvalidOperationException("Build the DOTS Radial sample before converting it.");
            }

            return catalog;
        }

        private static void RefuseWhilePlaying()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Exit Play Mode before converting the DOTS Radial sample.");
            }
        }

        private static DotsRadialSampleShaderState GetStateCached()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now - s_CachedAt > 2.0)
            {
                s_CachedState = GetState();
                s_CachedAt = now;
            }

            return s_CachedState;
        }

        private static bool IsSampleSceneLoaded(out string key)
        {
            bool loaded = false;
            var paths = new List<string>();
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene scene = SceneManager.GetSceneAt(index);
                paths.Add(scene.path);
                loaded |= scene.isLoaded &&
                    (scene.path == DotsRadialSampleBuilder.ThreeDimensionalScenePath ||
                     scene.path == DotsRadialSampleBuilder.ComparisonScenePath);
            }

            key = string.Join("|", paths);
            return loaded;
        }

        /// <summary>
        /// サンプルのSceneを開いている間、Scene Viewの左下に変換の案内を出します。標準のときは
        /// 変換の手順と「Radialに変換」、Radialのときは「標準に戻す」を示します（チュートリアルの案内）。
        /// </summary>
        private static void OnSceneGui(SceneView view)
        {
            if (Application.isPlaying || !IsSampleSceneLoaded(out string scenes) || scenes == s_DismissedScenes)
            {
                return;
            }

            DotsRadialSampleShaderState state = GetStateCached();
            string message = state switch
            {
                DotsRadialSampleShaderState.Standard =>
                    "このDOTSサンプルは標準URPのMaterialで保存されています。遠くの展示は標準の描画では見えません。\n" +
                    "「Radialに変換」を押すと、17種のMaterialをOmniのShader変換で対数（Radial）版に切り替えます" +
                    "（メニュー: " + ConvertMenu + "）。\n" +
                    "Omni Managerの対数への切替はDOTSを対象にしないため、このサンプル専用の操作です。",
                DotsRadialSampleShaderState.Radial =>
                    "このDOTSサンプルは対数（Radial）版のMaterialで表示しています。保存する前に「標準に戻す」で" +
                    "標準URPへ戻してください（メニュー: " + RevertMenu + "）。",
                DotsRadialSampleShaderState.Mixed =>
                    "このDOTSサンプルのMaterialは標準とRadialが混ざっています。「Radialに変換」か「標準に戻す」で揃えてください。",
                _ =>
                    "このDOTSサンプルの生成資産が見つかりません。Window/Omni Development/DOTS Radial/Build Sampleで作り直してください。",
            };

            Handles.BeginGUI();
            float width = Mathf.Min(420f, view.position.width - 20f);
            var style = new GUIStyle(EditorStyles.wordWrappedLabel);
            float textHeight = style.CalcHeight(new GUIContent(message), width - 16f);
            float height = textHeight + 52f;
            var area = new Rect(10f, view.position.height - height - 32f, width, height);
            GUILayout.BeginArea(area, EditorStyles.helpBox);
            GUILayout.Label(message, style);
            using (new GUILayout.HorizontalScope())
            {
                if (state != DotsRadialSampleShaderState.Missing)
                {
                    if (state != DotsRadialSampleShaderState.Radial && GUILayout.Button("Radialに変換"))
                    {
                        RunFromGui(ConvertToRadial);
                    }

                    if (state != DotsRadialSampleShaderState.Standard && GUILayout.Button("標準に戻す"))
                    {
                        RunFromGui(RevertToStandard);
                    }
                }

                if (GUILayout.Button("閉じる", GUILayout.Width(80f)))
                {
                    s_DismissedScenes = scenes;
                }
            }

            GUILayout.EndArea();
            Handles.EndGUI();
        }

        private static void RunFromGui(Func<string> action)
        {
            // IMGUIの描画中にShaderの生成とAsset保存を走らせないよう、次のEditor更新へ回します。
            EditorApplication.delayCall += () =>
            {
                try
                {
                    Debug.Log("[DOTS Radial] " + action());
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            };
        }
    }
}
