using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Editor.Manager
{
    // The URP sample copies device depth into a color texture for visualization.
    // Identify the authored script and shader assets so other custom copy passes retain their contract.
    internal static class OmniDepthBlitFeatureAdapter
    {
        private const string FeatureScript = "33cc082f71c590946a88691cac2dfa25";
        private const string UrpCopy = "d6dae50ee9e1bfa4db75f19f99355220";
        private const string PhysicalCopy = "49e681be855046dc9ed021d68acda600";

        internal static void SetRadial(bool enabled)
        {
            string path = AssetDatabase.GUIDToAssetPath(FeatureScript);
            if (string.IsNullOrEmpty(path))
                return;
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
            var featureType = script != null ? script.GetClass() : null;
            if (featureType == null)
                return;

            Shader original = LoadShader(UrpCopy);
            Shader physical = LoadShader(PhysicalCopy);
            if (original == null || physical == null)
                throw new System.InvalidOperationException("DepthBlit requires the URP and Omni copy depth shaders.");

            foreach (string guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[] { "Assets" }))
            {
                var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data == null) continue;
                foreach (var feature in data.rendererFeatures)
                {
                    if (feature == null || feature.GetType() != featureType) continue;
                    var serialized = new SerializedObject(feature);
                    var field = serialized.FindProperty("copyDepthShader");
                    if (field == null || field.objectReferenceValue != (enabled ? original : physical)) continue;
                    field.objectReferenceValue = enabled ? physical : original;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    feature.Dispose();
                    feature.Create();
                    EditorUtility.SetDirty(feature);
                    AssetDatabase.SaveAssetIfDirty(feature);
                }
            }
        }

        private static Shader LoadShader(string guid) =>
            AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
    }
}
