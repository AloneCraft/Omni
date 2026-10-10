using System;
using Omni.Lighting;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.BatchRendering
{
    /// <summary>
    /// 表示RootへLight Probe空間の明示契約を一貫して構成するEditor authoring境界です。
    /// 自動保存やBRG rebuildの直接要求は行わず、Space自身の変更通知へ委ねます。
    /// </summary>
    public static class OmniLightProbeSpaceAuthoring
    {
        /// <summary>
        /// RequirementとSpaceを同じGameObjectへ配置し、baked rootを同期します。
        /// </summary>
        /// <param name="displayRoot">物理ベイク空間と表示空間を対応付けるRootです。</param>
        /// <param name="expectedBakedSpaceRoot">
        /// Probeを焼いた空間のRootです。Unityワールド原点で焼いた場合はnullです。
        /// </param>
        /// <param name="recordUndo">確認付きEditor操作ではtrue、生成器ではfalseです。</param>
        /// <param name="changed">Sceneへ保存すべき変更を行った場合にtrueです。</param>
        /// <param name="reason">失敗理由です。成功時は空文字列です。</param>
        public static bool TryEnsureContract(
            GameObject displayRoot,
            Transform expectedBakedSpaceRoot,
            bool recordUndo,
            out bool changed,
            out string reason)
        {
            changed = false;
            reason = string.Empty;
            if (displayRoot == null)
            {
                reason = "Light Probe空間を構成する表示Rootがnullです。";
                return false;
            }

            Scene scene = displayRoot.scene;
            if (EditorUtility.IsPersistent(displayRoot) ||
                !scene.IsValid() ||
                !scene.isLoaded ||
                EditorSceneManager.IsPreviewScene(scene))
            {
                reason = "Light Probe空間はロード済みの通常Scene Rootだけに構成できます。";
                return false;
            }

            if (expectedBakedSpaceRoot != null &&
                (!expectedBakedSpaceRoot.gameObject.scene.IsValid() ||
                 expectedBakedSpaceRoot.gameObject.scene != scene))
            {
                reason = "expectedBakedSpaceRootは表示Rootと同じSceneに属する必要があります。";
                return false;
            }

            if (!CanMapFiniteRoot(displayRoot.transform, expectedBakedSpaceRoot))
            {
                reason = "表示Rootを有限なLight Probeベイク空間へ変換できません。";
                return false;
            }

            try
            {
                OmniLightProbeSpace space =
                    displayRoot.GetComponent<OmniLightProbeSpace>();
                if (space == null)
                {
                    space = recordUndo
                        ? Undo.AddComponent<OmniLightProbeSpace>(displayRoot)
                        : displayRoot.AddComponent<OmniLightProbeSpace>();
                    changed = true;
                }

                OmniLightProbeSpaceRequirement requirement =
                    displayRoot.GetComponent<OmniLightProbeSpaceRequirement>();
                if (requirement == null)
                {
                    requirement = recordUndo
                        ? Undo.AddComponent<OmniLightProbeSpaceRequirement>(displayRoot)
                        : displayRoot.AddComponent<OmniLightProbeSpaceRequirement>();
                    changed = true;
                }

                bool configurationChanged =
                    space.BakedSpaceRoot != expectedBakedSpaceRoot ||
                    requirement.ExpectedBakedSpaceRoot != expectedBakedSpaceRoot;
                if (configurationChanged && recordUndo)
                {
                    Undo.RecordObject(space, "Configure Omni Light Probe Space");
                    Undo.RecordObject(
                        requirement,
                        "Configure Omni Light Probe Space Requirement");
                }

                space.Configure(expectedBakedSpaceRoot);
                requirement.Configure(expectedBakedSpaceRoot);
                changed |= configurationChanged;
                if (changed)
                {
                    EditorUtility.SetDirty(space);
                    EditorUtility.SetDirty(requirement);
                    EditorSceneManager.MarkSceneDirty(scene);
                }
                return true;
            }
            catch (Exception exception)
            {
                reason = "Light Probe空間の構成に失敗しました: " + exception.Message;
                return false;
            }
        }

        private static bool CanMapFiniteRoot(
            Transform displayRoot,
            Transform expectedBakedSpaceRoot)
        {
            Vector3 local = displayRoot.InverseTransformPoint(displayRoot.position);
            Vector3 mapped = expectedBakedSpaceRoot != null
                ? expectedBakedSpaceRoot.TransformPoint(local)
                : local;
            return IsFinite(local) && IsFinite(mapped);
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) &&
            float.IsFinite(value.y) &&
            float.IsFinite(value.z);
    }
}
