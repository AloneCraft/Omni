using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    /// <summary>
    /// 比較の列を持たない検証Scene（Vfx/Modules、Shaders/Graphs、Isolation など）を、Playで対数描画（Radial）にしたときに、
    /// VFX以外の全RendererとTerrainをRadial版のMaterialへ差し替え、標準描画へ戻したときに元（URP）へ戻します。
    /// </summary>
    /// <remarks>
    /// 保存するSceneは元（URP）のMaterialだけを参照します。URPのMaterialはRadialでは描かれない（Fail Closed）ので、
    /// 差し替えないと対数描画の検証Sceneは何も映りません。比較Sceneは<see cref="RadialComparisonPlayAndBuild"/>が扱います。
    /// 対象はPlayだけです。Edit Modeの撮影はModuleのビルダーと検証が自分で差し替えます。
    /// </remarks>
    [InitializeOnLoad]
    internal static class RadialVerificationPlaySwap
    {
        private static readonly Dictionary<Scene, RadialComparisonScope> s_Scopes =
            new Dictionary<Scene, RadialComparisonScope>();

        static RadialVerificationPlaySwap()
        {
            OmniVerificationSceneControls.RadialEnabledChanged -= OnRadialEnabledChanged;
            OmniVerificationSceneControls.RadialEnabledChanged += OnRadialEnabledChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        /// <summary>Playで差し替えているSceneの数です。</summary>
        internal static int ScopeCount => s_Scopes.Count;

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredPlayMode)
            {
                for (int index = 0; index < SceneManager.sceneCount; index++)
                {
                    ApplyIfRadialOn(SceneManager.GetSceneAt(index));
                }
            }
            else if (change == PlayModeStateChange.ExitingPlayMode)
            {
                // PlayのSceneは捨てられるので、元へ戻す必要は無い。参照だけ手放す。
                s_Scopes.Clear();
            }
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (EditorApplication.isPlaying)
            {
                ApplyIfRadialOn(scene);
            }
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            s_Scopes.Remove(scene);
        }

        private static void OnRadialEnabledChanged(OmniVerificationSceneControls controls)
        {
            if (!Application.isPlaying || controls == null)
            {
                return;
            }

            Scene scene = controls.gameObject.scene;
            if (!IsTarget(scene))
            {
                return;
            }

            if (controls.RadialEnabled)
            {
                Apply(scene);
            }
            else if (s_Scopes.TryGetValue(scene, out RadialComparisonScope scope))
            {
                s_Scopes.Remove(scene);
                scope.Dispose();
            }
        }

        private static void ApplyIfRadialOn(Scene scene)
        {
            if (!IsTarget(scene))
            {
                return;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (OmniVerificationSceneControls controls in
                         root.GetComponentsInChildren<OmniVerificationSceneControls>(true))
                {
                    if (controls.RadialEnabled)
                    {
                        Apply(scene);
                        return;
                    }
                }
            }
        }

        private static bool IsTarget(Scene scene)
        {
            return scene.IsValid() && scene.isLoaded && !RadialComparisonAssets.IsComparisonScene(scene) &&
                HasVerificationControls(scene);
        }

        private static bool HasVerificationControls(Scene scene)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.GetComponentInChildren<OmniVerificationSceneControls>(true) != null)
                {
                    return true;
                }
            }

            return false;
        }

        private static void Apply(Scene scene)
        {
            if (s_Scopes.ContainsKey(scene))
            {
                return;
            }

            try
            {
                s_Scopes.Add(scene, RadialComparisonScope.ApplyAll(scene, out List<string> skipped));
                if (skipped.Count > 0)
                {
                    Debug.LogWarning("[Omni] Radial版を用意できないMaterialはURPのまま残しました（Radialでは描かれません）: " +
                        scene.path + "\n" + string.Join("\n", skipped));
                }
            }
            catch (Exception exception)
            {
                Debug.LogError("[Omni] 検証Sceneの対数描画用Materialへの差し替えに失敗しました: " + scene.path +
                    ". " + exception.Message);
            }
        }
    }
}
