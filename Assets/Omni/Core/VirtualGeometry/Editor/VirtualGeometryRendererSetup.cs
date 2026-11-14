using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace VirtualizedGeometry.Editor{
    /// <summary>URP の Renderer に、Virtual Geometry の専用描画(<see cref="VirtualGeometryRenderFeature"/>)を追加する。</summary>
    public static class VirtualGeometryRendererSetup{
        /// <summary>Renderer に feature が無ければ追加し、depth copy の shader を設定する。</summary>
        public static VirtualGeometryRenderFeature EnsureFeature(UniversalRendererData data){
            VirtualGeometryRenderFeature feature=FindFeature(data);
            if(feature==null){
                feature=ScriptableObject.CreateInstance<VirtualGeometryRenderFeature>();feature.name="Virtual Geometry";
                data.rendererFeatures.Add(feature);AssetDatabase.AddObjectToAsset(feature,data);
            }
            var fields=new SerializedObject(feature);
            fields.FindProperty("depthCopyShader").objectReferenceValue=Shader.Find("Hidden/Universal Render Pipeline/CopyDepth");
            fields.ApplyModifiedPropertiesWithoutUndo();feature.Create();EditorUtility.SetDirty(feature);EditorUtility.SetDirty(data);
            return feature;
        }

        private static VirtualGeometryRenderFeature FindFeature(UniversalRendererData data){
            foreach(ScriptableRendererFeature existing in data.rendererFeatures){if(existing is VirtualGeometryRenderFeature found){return found;}}
            return null;
        }
    }
}
