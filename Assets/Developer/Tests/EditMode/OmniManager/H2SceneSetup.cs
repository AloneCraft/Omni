using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.Manager.Tests
{
    // Change the loaded copy only. The original URP assets remain the standard reference.
    internal static class H2SceneSetup
    {
        internal static void Convert(Scene scene)
        {
            var lit = RadialTestShaders.Load("Shaders/Lit.shader");
            var copies = new Dictionary<Material, Material>();
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (!t.TryGetComponent<Omni.Logical.Transform>(out _))
                        Omni.Logical.Transform.AddTo(t.gameObject);
                foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mats = renderer.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        var source = mats[i];
                        if (!source || source.shader.name != "Universal Render Pipeline/Lit")
                            throw new InvalidOperationException($"Unexpected material on {renderer.name}: {source}");
                        if (!copies.TryGetValue(source, out var material))
                        {
                            material = new Material(source) { shader = lit, name = source.name,
                                hideFlags = HideFlags.DontSave, renderQueue = source.renderQueue };
                            copies.Add(source, material);
                        }
                        mats[i] = material;
                    }
                    renderer.sharedMaterials = mats;
                }
            }
            foreach (var root in scene.GetRootGameObjects())
                foreach (var camera in root.GetComponentsInChildren<Camera>(true))
                    if (!camera.TryGetComponent<RadialCamera>(out _))
                        camera.gameObject.AddComponent<RadialCamera>();

            void Cleanup(Scene closed)
            {
                if (closed != scene) return;
                SceneManager.sceneUnloaded -= Cleanup;
                foreach (var material in copies.Values)
                    if (material) UnityEngine.Object.DestroyImmediate(material);
            }
            SceneManager.sceneUnloaded += Cleanup;
        }
    }
}
