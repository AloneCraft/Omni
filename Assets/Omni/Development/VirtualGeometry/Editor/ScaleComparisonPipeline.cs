using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// 比較デモ専用の URP 資産(Renderer と Pipeline)を作り、Omni の「Scene を開いている間だけ URP 資産を差し替える」登録表
    /// (<c>OmniScenePipelineRequirements.asset</c>)へ、デモのフォルダーを登録する。
    /// VG の専用描画は、Forward / Forward+、Depth Priming 無効、MSAA なし、他の Renderer Feature なし、の Renderer でだけ動く(<see cref="VirtualGeometryRenderFeature"/>)。
    /// Omni の既定の Renderer(Depth Priming が Forced、Decal や SSAO の Feature がある)では動かないので、専用の資産を用意する。
    /// QualitySettings と GraphicsSettings は書き換えない(Scene を開いている間だけ、Omni が品質レベルの URP 資産をメモリ上で差し替える)。
    /// </summary>
    public static class ScaleComparisonPipeline{
        public const string RenderingFolder=ScaleComparisonSceneBuilder.Root+"/Rendering";
        public const string RendererPath=RenderingFolder+"/ScaleComparisonRenderer.asset";
        public const string PipelinePath=RenderingFolder+"/ScaleComparisonPipeline.asset";
        // Omni の登録表(Omni.ProjectMaintenance の internal な ScriptableObject)。型を参照せず、SerializedObject で読み書きする。
        private const string RegistryPath="Assets/Omni/Development/Tools/Editor/ProjectMaintenance/OmniScenePipelineRequirements.asset";

        /// <summary>Renderer と Pipeline の資産を作り(あれば設定を揃え)、登録表へ登録する。</summary>
        public static UniversalRenderPipelineAsset Ensure(){
            Directory.CreateDirectory(RenderingFolder);AssetDatabase.Refresh();
            UniversalRendererData renderer=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if(renderer==null){
                renderer=ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer,RendererPath);
            }
            renderer.renderingMode=RenderingMode.ForwardPlus;renderer.depthPrimingMode=DepthPrimingMode.Disabled;renderer.copyDepthMode=CopyDepthMode.AfterOpaques;
            VirtualGeometryRendererSetup.EnsureFeature(renderer);
            EditorUtility.SetDirty(renderer);
            UniversalRenderPipelineAsset pipeline=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if(pipeline==null){
                pipeline=UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline,PipelinePath);
            }
            pipeline.msaaSampleCount=1;pipeline.supportsHDR=false;pipeline.supportsCameraDepthTexture=true;pipeline.renderScale=1;
            EditorUtility.SetDirty(pipeline);
            AssetDatabase.SaveAssets();
            Register(pipeline);
            return pipeline;
        }

        // デモのフォルダーの Scene を開いている間、品質レベルの URP 資産を pipeline へ差し替える登録(同じフォルダーの登録があれば、資産だけ直す)。
        private static void Register(UniversalRenderPipelineAsset pipeline){
            Object registry=AssetDatabase.LoadMainAssetAtPath(RegistryPath);
            if(registry==null){throw new FileNotFoundException("Omni の URP 資産の登録表がありません: "+RegistryPath);}
            string folder=ScaleComparisonSceneBuilder.Root+"/";
            var serialized=new SerializedObject(registry);
            SerializedProperty entries=serialized.FindProperty("entries");
            SerializedProperty target=null;
            for(int i=0;i<entries.arraySize;i++){
                SerializedProperty entry=entries.GetArrayElementAtIndex(i);
                if(entry.FindPropertyRelative("sceneFolder").stringValue==folder){target=entry;break;}
            }
            if(target==null){
                entries.InsertArrayElementAtIndex(entries.arraySize);
                target=entries.GetArrayElementAtIndex(entries.arraySize-1);
                target.FindPropertyRelative("sceneFolder").stringValue=folder;
            }
            target.FindPropertyRelative("pipelineAsset").objectReferenceValue=pipeline;
            target.FindPropertyRelative("forwardPlusWhileLoaded").boolValue=false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(registry);AssetDatabase.SaveAssets();
        }
    }
}
