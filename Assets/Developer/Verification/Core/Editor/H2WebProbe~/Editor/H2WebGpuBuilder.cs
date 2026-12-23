using System;
using System.IO;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Omni.Verification.Editor
{
    public static class H2WebGpuBuilder
    {
        static void PrepareBrg(H2WebLargeWorld world)
        {
            var sidecar=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Radial/BRG/Shaders/8d940fafb1a6b824a8cf668743f6b92f_BRG.shader");
            if (!sidecar) throw new InvalidOperationException("Missing generated BRG Lit");
            var entries=new List<RadialBrgMaterialManifestEntry>();
            // Product scene registration also enumerates inactive meshes. Only
            // the measured pair has material bindings in this development scene.
            var parent=GameObject.Find("PrecisionProbe").transform;
            var red=parent.Find("Red_5e4_1e-6").GetComponent<MeshRenderer>();
            var blue=parent.Find("Blue_5e4_1e-6").GetComponent<MeshRenderer>();
            foreach (var root in world.gameObject.scene.GetRootGameObjects())
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                if (r!=red && r!=blue && !r.TryGetComponent<RadialSceneBatchRendererExclusion>(out _))
                    r.gameObject.AddComponent<RadialSceneBatchRendererExclusion>();
            world.brgSources=new Material[4];
            for (int i=0;i<4;i++)
            {
                string plate=i%2==0 ? "Red_5e4_1e-6" : "Blue_5e4_1e-6";
                var input=GameObject.Find("PrecisionProbe/"+plate).GetComponent<MeshRenderer>().sharedMaterial;
                var source=new Material(input) { shader=world.lit, name="WebBrgLit"+i };
                source.renderQueue=i==0 || i==3 ? 2000 : 2010;
                var batch=new Material(sidecar) { name="WebBrgSidecar"+i };
                batch.CopyPropertiesFromMaterial(source);
                batch.enableInstancing=true;
                batch.renderQueue=source.renderQueue;
                world.brgSources[i]=source;
                var entry=new RadialBrgMaterialManifestEntry();
                entry.Initialize(source,batch,"WebProbe"+i);
                entries.Add(entry);
            }
            world.gameObject.AddComponent<RadialBrgSceneManifest>().InitializeForBuild(entries);
        }

        public static void Build()
        {
            if (!File.Exists("Assets/H2WebProbe.shader") ||
                EditorUserBuildSettings.activeBuildTarget != BuildTarget.WebGL)
                throw new InvalidOperationException("Use the isolated WebProbe project with -buildTarget WebGL.");
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { GraphicsDeviceType.WebGPU });
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.decompressionFallback = false;
            PlayerSettings.runInBackground = true;
            UnityEditor.WebGL.UserBuildSettings.codeOptimization = UnityEditor.WebGL.WasmCodeOptimization.BuildTimes;
            bool large = Array.IndexOf(Environment.GetCommandLineArgs(), "-webLargeWorld") >= 0;
            var scene = large ? EditorSceneManager.OpenScene("Assets/Developer/H2Probe/LargeWorld.unity")
                              : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var probe = new GameObject("H2 WebGPU").AddComponent<H2WebProbe>();
            var previous = GraphicsSettings.defaultRenderPipeline;
            try
            {
                if (large)
                {
                    var world = probe.gameObject.AddComponent<H2WebLargeWorld>();
                    world.eye = GameObject.Find("Main Camera").GetComponent<Camera>();
                    world.eye.enabled = false;
                    var args=Environment.GetCommandLineArgs();
                    int phase=Array.IndexOf(args,"-webPhase");
                    int reach=Array.IndexOf(args,"-webReach");
                    world.timing=Array.IndexOf(args,"-webTiming")>=0;
                    world.reverseTiming=world.timing && Array.IndexOf(args,"-webReverse")>=0;
                    if (world.timing && (phase>=0 || reach>=0))
                        throw new ArgumentException("Use -webTiming separately");
                    if (reach>=0)
                    {
                        world.reachGroup=args[reach+1];
                        if (phase>=0 || (world.reachGroup!="standard" && world.reachGroup!="h2"))
                            throw new ArgumentException("Specify -webReach standard or h2 separately");
                    }
                    if (phase>=0)
                    {
                        world.phaseMode=args[phase+1];
                        if (Array.IndexOf(DepthPhaseGrid.Modes,world.phaseMode)<0)
                            throw new ArgumentException("Invalid phase mode");
                    }
                    world.lit = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Radial/Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader");
                    if (!world.lit) throw new InvalidOperationException("Missing converted URP Lit");
                    if (Array.IndexOf(args,"-webBrg")>=0) PrepareBrg(world);
                    const string rendererPath = "Assets/H2WebRenderer.asset";
                    var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
                    if (!data)
                    {
                        data = ScriptableObject.CreateInstance<UniversalRendererData>();
                        AssetDatabase.CreateAsset(data, rendererPath);
                    }
                    data.renderingMode = RenderingMode.ForwardPlus;
                    data.depthPrimingMode = DepthPrimingMode.Disabled;
                    world.rendererData = data;
                    const string pipelinePath = "Assets/H2WebPipeline.asset";
                    var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelinePath);
                    if (!pipeline)
                    {
                        pipeline = UniversalRenderPipelineAsset.Create(data);
                        AssetDatabase.CreateAsset(pipeline,pipelinePath);
                    }
                    GraphicsSettings.defaultRenderPipeline = pipeline;
                    AssetDatabase.SaveAssets();
                }
                probe.shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/H2WebProbe.shader");
                const string path = "Assets/H2WebProbe.unity";
                if (!probe.shader || !EditorSceneManager.SaveScene(scene, path))
                    throw new InvalidOperationException("Cannot prepare H2 probe.");
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { path }, locationPathName = large ? "Build/WebLarge" : "Build/WebGPU",
                    target = BuildTarget.WebGL, targetGroup = BuildTargetGroup.WebGL,
                    options = BuildOptions.Development
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException(report.summary.result.ToString());
            }
            finally { if (large) GraphicsSettings.defaultRenderPipeline = previous; }
        }
    }
}
