using System.Linq;
using NUnit.Framework;
using Omni.BatchRendering;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Terminal transition screen ownership rules for Scene BRG.</summary>
    [TestFixture]
    public sealed class TerminalScreenPrefabSceneBrgTests
    {
        private const string PrefabPath =
            "Assets/Scenes/Terminal/Art/Props/Prefabs/TerminalScreen_Prefab.prefab";

        /// <summary>
        /// ScreenController creates and updates a runtime material instance. The renderer must
        /// stay on the native Radial route instead of blocking the complete Scene BRG backend.
        /// </summary>
        [Test]
        public void ScreenControllerRenderer_HasSceneBrgExclusion()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                MeshRenderer[] controlledRenderers = root
                    .GetComponentsInChildren<MeshRenderer>(true)
                    .Where(renderer =>
                        renderer.GetComponent("ScreenController") != null)
                    .ToArray();

                Assert.That(controlledRenderers, Has.Length.EqualTo(1), PrefabPath);
                Assert.That(
                    controlledRenderers[0].GetComponent<RadialSceneBatchRendererExclusion>(),
                    Is.Not.Null,
                    "A runtime Screen_Graph material instance cannot be a Scene BRG resident.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
