using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Build
{
    /// <summary>
    /// Forward+ しか使わない開発用の Player ビルド（EarthToMoon2、SolarSystem のデモ）の間だけ、ビルドに入る URP 資産の
    /// Forward の Renderer を Forward+ に切り替えます。URP は資産の Renderer に1つでも Forward があると、Lit 系の
    /// ForwardLit に Forward 用の組合せ（<c>_CLUSTER_LIGHT_LOOP</c> なし）を残すので、Forward+ だけなら約 4分の1 になります。
    /// ビルドする Scene のカメラが Forward の Renderer を使っていたら、見た目が変わるので切り替えずに止めます。
    /// 製品と回帰 Player は Forward と Forward+ の両方を対象にするので使いません。Dispose で元の設定へ戻して保存します。
    /// </summary>
    public sealed class OmniForwardPlusOnlyBuildScope : IDisposable
    {
        private readonly List<KeyValuePair<UniversalRendererData, int>> m_Switched =
            new List<KeyValuePair<UniversalRendererData, int>>();
        private bool m_Disposed;

        private OmniForwardPlusOnlyBuildScope()
        {
        }

        /// <summary>
        /// 測定用。false の間は <see cref="Begin(BuildTarget, IEnumerable{string})"/> が何も切り替えず、Forward の Renderer のまま
        /// ビルドします（切り替えた場合との Shader variant 数・サイズの比較に使います）。既定は true です。
        /// </summary>
        public static bool Enabled { get; set; } = true;

        /// <summary>切り替えた Renderer の名前。</summary>
        public IReadOnlyList<string> SwitchedRendererNames
        {
            get
            {
                var names = new List<string>();
                foreach (KeyValuePair<UniversalRendererData, int> pair in this.m_Switched)
                {
                    names.Add(pair.Key != null ? pair.Key.name : "<destroyed>");
                }

                return names;
            }
        }

        /// <summary>
        /// ビルド先の品質レベルが参照する URP 資産の Forward の Renderer を、ビルドの間だけ Forward+ にします。
        /// 品質レベルを絞るときは、絞ったあとに呼びます。
        /// </summary>
        public static OmniForwardPlusOnlyBuildScope Begin(BuildTarget target, IEnumerable<string> scenePaths)
        {
            if (!Enabled)
            {
                return new OmniForwardPlusOnlyBuildScope();
            }

            List<UniversalRenderPipelineAsset> assets = BuildTargetAssets(target);
            return Begin(assets, RenderersUsedByCameras(scenePaths, assets));
        }

        /// <summary>
        /// 指定した URP 資産の Forward の Renderer を Forward+ にします。<paramref name="usedByCameras"/> に Forward の Renderer が
        /// あれば、見た目が変わるので何も変えずに例外にします。
        /// </summary>
        internal static OmniForwardPlusOnlyBuildScope Begin(
            IReadOnlyList<UniversalRenderPipelineAsset> assets,
            ICollection<ScriptableRendererData> usedByCameras)
        {
            var forward = new List<UniversalRendererData>();
            foreach (UniversalRenderPipelineAsset asset in assets)
            {
                if (asset == null)
                {
                    continue;
                }

                foreach (ScriptableRendererData data in asset.rendererDataList)
                {
                    if (data is UniversalRendererData universal &&
                        universal.renderingMode == RenderingMode.Forward &&
                        !forward.Contains(universal))
                    {
                        forward.Add(universal);
                    }
                }
            }

            foreach (UniversalRendererData data in forward)
            {
                if (usedByCameras != null && usedByCameras.Contains(data))
                {
                    throw new InvalidOperationException(
                        "ビルドする Scene のカメラが Forward の Renderer '" + data.name + "' を使っているので、" +
                        "Forward+ だけのビルドにできません（見た目が変わるため）。");
                }
            }

            var scope = new OmniForwardPlusOnlyBuildScope();
            try
            {
                foreach (UniversalRendererData data in forward)
                {
                    var serialized = new SerializedObject(data);
                    SerializedProperty mode = serialized.FindProperty("m_RenderingMode");
                    if (mode == null)
                    {
                        throw new InvalidOperationException(
                            "URP の Renderer に m_RenderingMode がありません（URP の版で変わった可能性）: " + data.name);
                    }

                    int original = mode.intValue;
                    mode.intValue = (int)RenderingMode.ForwardPlus;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    scope.m_Switched.Add(new KeyValuePair<UniversalRendererData, int>(data, original));
                }
            }
            catch
            {
                scope.Dispose();
                throw;
            }

            if (scope.m_Switched.Count > 0)
            {
                Debug.Log("[Omni] Forward+ だけのビルドにするため、ビルドの間だけ Forward+ にした Renderer: " +
                    string.Join(", ", scope.SwitchedRendererNames));
            }

            return scope;
        }

        /// <summary>切り替えた Renderer を元の方式へ戻し、ファイルへ保存し直します。</summary>
        public void Dispose()
        {
            if (this.m_Disposed)
            {
                return;
            }

            this.m_Disposed = true;
            foreach (KeyValuePair<UniversalRendererData, int> pair in this.m_Switched)
            {
                if (pair.Key == null)
                {
                    continue;
                }

                var serialized = new SerializedObject(pair.Key);
                serialized.FindProperty("m_RenderingMode").intValue = pair.Value;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                if (EditorUtility.IsPersistent(pair.Key))
                {
                    // ビルドは開始時に変更済みの資産を保存するので、戻した値も保存してファイルを元に戻す。
                    EditorUtility.SetDirty(pair.Key);
                    AssetDatabase.SaveAssetIfDirty(pair.Key);
                }
            }
        }

        private static List<UniversalRenderPipelineAsset> BuildTargetAssets(BuildTarget target)
        {
            NamedBuildTarget named = NamedBuildTarget.FromBuildTargetGroup(BuildPipeline.GetBuildTargetGroup(target));
            QualitySettings.GetRenderPipelineAssetsForPlatform(
                named.TargetName, out HashSet<UniversalRenderPipelineAsset> assets, out bool allOverridden);
            var result = new List<UniversalRenderPipelineAsset>(assets);
            if ((result.Count == 0 || !allOverridden) &&
                GraphicsSettings.defaultRenderPipeline is UniversalRenderPipelineAsset defaultAsset)
            {
                result.Add(defaultAsset);
            }

            return result;
        }

        /// <summary>Scene のカメラが使う Renderer（どの URP 資産で解決しても当たりうるものすべて）。</summary>
        private static HashSet<ScriptableRendererData> RenderersUsedByCameras(
            IEnumerable<string> scenePaths,
            List<UniversalRenderPipelineAsset> assets)
        {
            var result = new HashSet<ScriptableRendererData>();
            foreach (string path in scenePaths)
            {
                Scene preview = EditorSceneManager.OpenPreviewScene(path);
                try
                {
                    foreach (GameObject root in preview.GetRootGameObjects())
                    {
                        foreach (Camera camera in root.GetComponentsInChildren<Camera>(true))
                        {
                            UniversalAdditionalCameraData additional = camera.GetComponent<UniversalAdditionalCameraData>();
                            int index = -1;
                            if (additional != null)
                            {
                                SerializedProperty property = new SerializedObject(additional).FindProperty("m_RendererIndex");
                                index = property?.intValue ?? -1;
                            }

                            foreach (UniversalRenderPipelineAsset asset in assets)
                            {
                                ReadOnlySpan<ScriptableRendererData> list = asset.rendererDataList;
                                int resolved = index;
                                if (resolved < 0 || resolved >= list.Length)
                                {
                                    SerializedProperty defaultIndex =
                                        new SerializedObject(asset).FindProperty("m_DefaultRendererIndex");
                                    resolved = defaultIndex?.intValue ?? 0;
                                }

                                if (resolved >= 0 && resolved < list.Length && list[resolved] != null)
                                {
                                    result.Add(list[resolved]);
                                }
                            }
                        }
                    }
                }
                finally
                {
                    EditorSceneManager.ClosePreviewScene(preview);
                }
            }

            return result;
        }
    }
}
