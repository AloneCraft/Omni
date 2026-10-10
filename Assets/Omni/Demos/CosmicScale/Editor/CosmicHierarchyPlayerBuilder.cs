using System;
using UnityEditor;
using UnityEngine;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicHierarchy の Windows（D3D12 単独）と WebGPU（単独）の Player を作ります。手順は CosmicScalePlayerBuilder と同じで、
    /// Scene と出力先だけを差し替えて呼びます（同じデモなので複製しない）。
    /// 出力は Build/CosmicHierarchy/Windows/CosmicHierarchy.exe と Build/CosmicHierarchy/WebGPU、内訳は build-report.json。
    /// 受入は出力した exe を -hierarchy-acceptance で起動します（CosmicHierarchyPlayerAcceptance）。
    /// </summary>
    public static class CosmicHierarchyPlayerBuilder{
        public const string WindowsOutput="Build/CosmicHierarchy/Windows/CosmicHierarchy.exe";
        public const string WebGpuOutput="Build/CosmicHierarchy/WebGPU";

        public static void BuildWindowsCommandLine(){Run(BuildWindows);}
        public static void BuildWebGpuCommandLine(){Run(BuildWebGpu);}

        public static string BuildWindows()=>WithScene(()=>{
            CosmicScalePlayerBuilder.WindowsOutputOverride=WindowsOutput;
            return CosmicScalePlayerBuilder.BuildWindows();
        });

        public static string BuildWebGpu()=>WithScene(()=>{
            CosmicScalePlayerBuilder.WebGpuOutputOverride=WebGpuOutput;
            return CosmicScalePlayerBuilder.BuildWebGpu();
        });

        private static string WithScene(Func<string> build){
            string scene=CosmicScalePlayerBuilder.ScenePathOverride;
            string windows=CosmicScalePlayerBuilder.WindowsOutputOverride,web=CosmicScalePlayerBuilder.WebGpuOutputOverride;
            CosmicScalePlayerBuilder.ScenePathOverride=CosmicHierarchySceneBuilder.ScenePath;
            try{return build();}
            finally{
                CosmicScalePlayerBuilder.ScenePathOverride=scene;
                CosmicScalePlayerBuilder.WindowsOutputOverride=windows;CosmicScalePlayerBuilder.WebGpuOutputOverride=web;
            }
        }

        private static void Run(Func<string> build){
            try{Debug.Log("[CosmicHierarchyビルド] "+build());EditorApplication.Exit(0);}
            catch(Exception e){Debug.LogError("[CosmicHierarchyビルド] 失敗しました: "+e);EditorApplication.Exit(1);}
        }
    }
}
