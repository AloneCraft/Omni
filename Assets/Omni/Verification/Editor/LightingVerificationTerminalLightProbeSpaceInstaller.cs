using System;
using System.Linq;
using Omni.Editor.BatchRendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Verification.Editor
{
    public static partial class LightingVerificationSceneBuilder
    {
        /// <summary>
        /// TerminalSceneの移動Rootへ、原点に焼かれたLight Probe空間との明示対応を配線します。
        /// </summary>
        public static string InstallTerminalLightProbeSpace()
        {
            Scene scene = SceneManager.GetSceneByPath(TerminalScenePath);
            if (!scene.IsValid() || !scene.isLoaded)
                throw new InvalidOperationException("TerminalScene must be loaded.");
            if (scene.isDirty)
                throw new InvalidOperationException(
                    "TerminalScene has unsaved changes; Light Probe space installation was not started.");

            GameObject root = scene.GetRootGameObjects().Single(item => item.name == "Root");
            if (!OmniLightProbeSpaceAuthoring.TryEnsureContract(
                    root,
                    null,
                    false,
                    out bool changed,
                    out string reason))
            {
                throw new InvalidOperationException(reason);
            }

            if (changed && !EditorSceneManager.SaveScene(scene))
                throw new InvalidOperationException("TerminalScene Light Probe space could not be saved.");
            return $"Terminal Light Probe space {(changed ? "installed" : "verified")}; " +
                $"displayRoot={root.transform.position:R}; bakedRoot=UnityWorldOrigin";
        }
    }
}
