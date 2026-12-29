using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Core;
using Omni.Editor.Manager.Hlsl;
using Omni.Editor.Overlay;
using Omni.Editor.SceneViewNavigation;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using static Omni.Editor.Overlay.OmniSelfCenteredRadialGpuPicker;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>選択循環・平面パン・標準回転Inspectorの回帰を検証します。</summary>
    public sealed class LogDepthRegressionTests
    {
        private readonly List<GameObject> m_Objects = new();
        private GameObject Target(string name)
        {
            var value = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            m_Objects.Add(value); return value;
        }
        [TearDown] public void Cleanup() { foreach (var value in m_Objects) Object.DestroyImmediate(value); m_Objects.Clear(); }

        [Test]
        public void ClickCycle_VisitsOccludedObjectsAndWraps()
        {
            var stack = new[] { Target("A"), Target("B"), Target("C") };
            var cursor = new OmniPickCycle.Cursor(); GameObject active = null;
            for (int i = 0; i < 7; i++)
            {
                PickResult result = cursor.Resolve((exclude,pixel) => Pick(stack,exclude), active, _ => null);
                Assert.That(result.Hit, Is.SameAs(stack[i%3])); active = result.Hit;
            }
        }
        [Test]
        public void ClickCycle_PrefixChangeRestartsAndGpuFailureDoesNotAdvance()
        {
            var a=Target("A"); var b=Target("B"); var c=Target("C"); var d=Target("D");
            var stack=new[] {a,b,c}; var cursor=new OmniPickCycle.Cursor();
            Assert.That(cursor.Resolve((e,p)=>Pick(stack,e),null,_=>null).Hit,Is.SameAs(a));
            Assert.That(cursor.Resolve((e,p)=>Pick(stack,e),a,_=>null).Hit,Is.SameAs(b));
            var failed=cursor.Resolve((e,p)=>new PickResult(PickStatus.NotReady,null,PickFailureStage.Snapshot,0,0,0),b,_=>null);
            Assert.That(failed.Status,Is.EqualTo(PickStatus.NotReady));
            Assert.That(cursor.Resolve((e,p)=>Pick(stack,e),b,_=>null).Hit,Is.SameAs(c));
            stack=new[] {a,d,c};
            Assert.That(cursor.Resolve((e,p)=>Pick(stack,e),c,_=>null).Hit,Is.SameAs(a));
        }
        [Test]
        public void ClickCycle_SelectionBasePrecedesFrontAndIsNotDuplicated()
        {
            var root=Target("Base"); var a=Target("A"); var b=Target("B");
            var stack=new[] {a,root,b}; var expected=new[] {root,a,b,root};
            var cursor=new OmniPickCycle.Cursor(); GameObject active=null;
            foreach(var value in expected)
            {
                var result=cursor.Resolve((e,p)=>Pick(stack,e),active,_=>root);
                Assert.That(result.Hit,Is.SameAs(value)); active=result.Hit;
            }
        }
        [Test]
        public void ClickCycle_UsesChosenPixelForEveryOccludedLayerAndRestartsOnExternalSelection()
        {
            var a=Target("A"); var b=Target("B"); var external=Target("Hierarchy selection");
            var cursor=new OmniPickCycle.Cursor(); var stack=new[] {a,b};
            PickResult Sample(ISet<GameObject> excluded,int pixel)
            {
                Assert.That(pixel,Is.EqualTo(excluded.Count==0?-1:24));
                return Pick(stack,excluded);
            }
            Assert.That(cursor.Resolve(Sample,null,_=>null).Hit,Is.SameAs(a));
            Assert.That(cursor.Resolve(Sample,a,_=>null).Hit,Is.SameAs(b));
            Assert.That(cursor.Resolve(Sample,external,_=>null).Hit,Is.SameAs(a));
        }
        [Test]
        public void ClickCycle_RejectsRepeatedGpuIdWithoutAdvancing()
        {
            var a=Target("A");var b=Target("B");var cursor=new OmniPickCycle.Cursor();var stack=new[]{a,b};
            Assert.That(cursor.Resolve((e,p)=>Pick(stack,e),null,_=>null).Hit,Is.SameAs(a));
            int calls=0;
            var failed=cursor.Resolve((e,p)=>{calls++;return Pick(stack,new HashSet<GameObject>());},a,_=>null);
            Assert.That(failed.Status,Is.EqualTo(PickStatus.RenderError));
            Assert.That(calls,Is.EqualTo(2));
            Assert.That(cursor.Resolve((e,p)=>Pick(stack,e),a,_=>null).Hit,Is.SameAs(b));
        }
        [Test]
        public void OrdinaryChildRotation_ChangesBasisAndUndoRestoresIt()
        {
            var root=Target("Logical root");root.AddComponent<Omni.Logical.Transform>();
            var child=Target("Ordinary child");child.transform.SetParent(root.transform,false);
            Assert.That(Omni.Logical.RenderPose.TryResolve(child.transform,out var before),Is.True);
            Undo.RecordObject(child.transform,"Log depth rotation verification");
            child.transform.localRotation=Quaternion.Euler(0,63,0);
            Undo.FlushUndoRecordObjects();
            Assert.That(Omni.Logical.RenderPose.TryResolve(child.transform,out var after),Is.True);
            Assert.That(after.Basis,Is.Not.EqualTo(before.Basis));
            Assert.That(after.Position,Is.EqualTo(before.Position));
            Undo.PerformUndo();
            Assert.That(Omni.Logical.RenderPose.TryResolve(child.transform,out var restored),Is.True);
            Assert.That(restored.Basis,Is.EqualTo(before.Basis));
            Undo.ClearUndo(child.transform);
        }
        private static PickResult Pick(GameObject[] stack,ISet<GameObject> excluded)
        {
            foreach(var value in stack) if(!excluded.Contains(value))
                return new(PickStatus.Hit,value,PickFailureStage.None,stack.Length,1,1,24);
            return new(PickStatus.Miss,null,PickFailureStage.None,0,0,0);
        }
        [TestCase(0f,0f)] [TestCase(23f,67f)] [TestCase(89f,180f)]
        public void Pan_RemovesForwardMotionWithoutReducingPrecision(float pitch,float yaw)
        {
            Assert.That(Omni.Logical.Position3.TryFromFloat3(new float3(100,200,300),out var start),Is.True);
            Assert.That(Omni.Logical.Position3.TryFromFloat3(new float3(125,180,390),out var candidate),Is.True);
            Vector3 forward=Quaternion.Euler(pitch,yaw,0)*Vector3.forward;
            Assert.That(OmniNavigationMath.TryConstrainPanToPlane(start,candidate,forward,out var result),Is.True);
            Assert.That(Omni.Logical.Position3.TryDifference(result,start,out var delta),Is.True);
            Assert.That(delta.TryToFloat3(out var value),Is.True);
            Assert.That(math.abs(math.dot(value,new float3(forward.x,forward.y,forward.z))),Is.LessThan(0.00002f));
        }
        [Test]
        public void TransformInspector_EditsOnlyTouchedRotationAxis()
        {
            var a=Target("RotationA").transform; var b=Target("RotationB").transform;
            var editor=UnityEditor.Editor.CreateEditor(new Object[]{a,b});
            try {Assert.That(editor,Is.TypeOf<Omni.Logical.TransformReadOnlyEditor>());} finally {Object.DestroyImmediate(editor);}
            TransformUtils.SetInspectorRotation(a,new Vector3(10,20,30)); TransformUtils.SetInspectorRotation(b,new Vector3(40,50,60));
            Omni.Logical.TransformReadOnlyEditor.SetRotationAxis(new Object[]{a,b},1,450f);
            Assert.That(TransformUtils.GetInspectorRotation(a),Is.EqualTo(new Vector3(10,450,30)));
            Assert.That(TransformUtils.GetInspectorRotation(b),Is.EqualTo(new Vector3(40,450,60)));
            Assert.That(Quaternion.Angle(a.localRotation,Quaternion.Euler(10,90,30)),Is.LessThan(0.01f));
            Undo.ClearUndo(a); Undo.ClearUndo(b);
        }
        [Test]
        public void TransformInspector_ProportionalScaleSurvivesTypingThroughZero()
        {
            var a=Target("Scale").transform; var targets=new Object[]{a}; var reference=new[]{new Vector3(1,2,4)};
            Omni.Logical.TransformReadOnlyEditor.SetProportionalScale(targets,reference,0,0f);
            Assert.That(a.localScale,Is.EqualTo(Vector3.zero));
            Omni.Logical.TransformReadOnlyEditor.SetProportionalScale(targets,reference,0,0.5f);
            Assert.That(a.localScale,Is.EqualTo(new Vector3(0.5f,1,2)));
            Omni.Logical.TransformReadOnlyEditor.SetProportionalScale(targets,new[]{new Vector3(0,2,4)},0,3f);
            Assert.That(a.localScale,Is.EqualTo(new Vector3(3,2,4)));
            Undo.ClearUndo(a);
        }
        /// <summary>クリックで選ぶ親が、動いているUnityの標準のクリックと同じになることを、版ごとに比べます。</summary>
        [Test]
        public void PickSelectionBase_MatchesInstalledUnity()
        {
            var unity=typeof(HandleUtility).GetMethod("FindSelectionBaseForPicking",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public,null,new[]{typeof(Transform)},null);
            Assert.That(unity,Is.Not.Null);
            const string folder="Assets/OmniPickBaseTest";
            AssetDatabase.CreateFolder("Assets","OmniPickBaseTest");
            GameObject root=null; int bases=0;
            try
            {
                GameObject Child(string name,Transform parent) {var value=new GameObject(name); value.transform.SetParent(parent,false); return value;}
                var innerSource=new GameObject("Inner"); Child("InnerLeaf",Child("InnerMid",innerSource.transform).transform);
                var inner=PrefabUtility.SaveAsPrefabAsset(innerSource,folder+"/Inner.prefab"); Object.DestroyImmediate(innerSource);
                var outerSource=new GameObject("Outer"); Child("OuterLeaf",outerSource.transform);
                ((GameObject)PrefabUtility.InstantiatePrefab(inner)).transform.SetParent(Child("OuterMid",outerSource.transform).transform,false);
                var outer=PrefabUtility.SaveAsPrefabAsset(outerSource,folder+"/Outer.prefab"); Object.DestroyImmediate(outerSource);
                root=new GameObject("PickRoot"); Child("PlainLeaf",Child("Plain",root.transform).transform);
                var marked=Child("Marked",root.transform); marked.AddComponent<PickBaseMarker>();
                Child("MarkedLeaf",marked.transform); ((GameObject)PrefabUtility.InstantiatePrefab(outer)).transform.SetParent(marked.transform,false);
                var instance=(GameObject)PrefabUtility.InstantiatePrefab(outer); instance.transform.SetParent(root.transform,false);
                ((GameObject)PrefabUtility.InstantiatePrefab(inner)).transform.SetParent(instance.transform,false);
                Child("AddedLeaf",instance.transform);
                PrefabUtility.InstantiatePrefab(outer,root.transform);
                var all=root.GetComponentsInChildren<Transform>(true);
                void Compare(string state)
                {
                    foreach(var item in all)
                    {
                        var expected=(GameObject)unity.Invoke(null,new object[]{item});
                        if(expected!=null) bases++;
                        Assert.That(OmniPickCycle.ResolveBase(item.gameObject),Is.EqualTo(expected),state+": "+item.name);
                    }
                }
                Compare("通常");
                Assert.That(bases,Is.GreaterThan(0));
                foreach(var item in all)
                {
                    SceneVisibilityManager.instance.DisablePicking(item.gameObject,false);
                    Compare(item.name+" を選択不可");
                    SceneVisibilityManager.instance.EnablePicking(item.gameObject,false);
                }
                Assert.That(OmniPickCycle.ResolveBase(null),Is.Null);
            }
            finally
            {
                if(root!=null) Object.DestroyImmediate(root);
                AssetDatabase.DeleteAsset(folder);
            }
        }
        [SelectionBase] private sealed class PickBaseMarker : MonoBehaviour { }
        [TestCase("LitForwardPass.hlsl")]
        [TestCase("DepthOnlyPass.hlsl")]
        [TestCase("LitDepthNormalsPass.hlsl")]
        [TestCase("BakedLitDepthNormalsPass.hlsl")]
        [TestCase("SimpleLitDepthNormalsPass.hlsl")]
        [TestCase("UnlitDepthNormalsPass.hlsl")]
        [TestCase("DepthNormalsPass.hlsl")]
        public void GeneratedPasses_UseSameFragmentDepthAndRewriteIsIdempotent(string file)
        {
            string path="Packages/com.unity.render-pipelines.universal/Shaders/"+file;
            var result=HlslSidecarMaterializer.MaterializeRadialLighting(path,new UnityShaderFileSystem());
            Assert.That(result.Failed,Is.False,result.FailureReason);
            StringAssert.Contains("out float outputDepth : SV_Depth",result.Text);
            StringAssert.Contains("OmniRadialResolveFragmentDepth(input.omniDepthPositionOS",result.Text);
            Assert.That(HlslRadialDepthRewrite.Apply(result.Text,path).Text,Is.EqualTo(result.Text));
        }

        /// <summary>
        /// Particleの深度・選択Passも、ForwardとおなじくRadialの頂点フックを通るGetVertexPositionInputsでラスタ位置を作ります。
        /// GetParticleVertexPositionInputsはフックより前に定義されるため、残るとDepth PrimingのZTest Equalで色が落ちます。
        /// </summary>
        [TestCase("ParticlesDepthOnlyPass.hlsl","GetVertexPositionInputs(input.vertex.xyz)")]
        [TestCase("ParticlesDepthNormalsPass.hlsl","GetVertexPositionInputs(input.vertex.xyz)")]
        [TestCase("ParticlesEditorPass.hlsl","GetVertexPositionInputs(input.positionOS.xyz)")]
        public void GeneratedParticlePasses_UseHookedVertexPosition(string file,string expectedCall)
        {
            string path="Packages/com.unity.render-pipelines.universal/Shaders/Particles/"+file;
            var result=HlslSidecarMaterializer.MaterializeRadialLighting(path,new UnityShaderFileSystem());
            Assert.That(result.Failed,Is.False,result.FailureReason);
            StringAssert.DoesNotContain("GetParticleVertexPositionInputs(",result.Text);
            StringAssert.Contains(expectedCall,result.Text);
        }

        /// <summary>TerrainLitのDepthNormals Passも、ForwardとDepthOnlyと同じRadial深度を書きます。</summary>
        [Test]
        public void GeneratedTerrainDepthNormals_UsesFragmentDepth()
        {
            string path="Packages/com.unity.render-pipelines.universal/Shaders/Terrain/TerrainLitDepthNormalsPass.hlsl";
            var fileSystem = new UnityShaderFileSystem();
            string source = fileSystem.ReadAllText(path);
            var result=HlslSidecarMaterializer.MaterializeRadialLighting(path,fileSystem);
            Assert.That(result.Failed,Is.False,result.FailureReason);
            StringAssert.Contains(", out float outputDepth : SV_Depth",result.Text);
            StringAssert.Contains("o.omniDepthPositionOS = OmniRadialInvariantDepthPosition(v.positionOS.xyz);",result.Text);
            StringAssert.Contains("outputDepth = OmniRadialResolveFragmentDepth(\n        IN.omniDepthPositionOS, IN.clipPos.z);",result.Text);
            foreach (string uv in new[] { "uvMainAndLM", "uvSplat01", "uvSplat23" })
            {
                StringAssert.Contains("o." + uv + " *= o.omniDepthPositionOS.w;", result.Text);
                StringAssert.Contains("IN." + uv + " /= max(IN.omniDepthPositionOS.w, 1.0e-30f);", result.Text);
            }
            string sourceNormal = source.Contains("half3 normalWS = IN.normal.xyz;") ? "IN.normal.xyz" : "IN.normal";
            StringAssert.Contains(
                $"half3 normalWS = OmniTerrainPatchBaseNormal(IN.uvMainAndLM.xy, {sourceNormal});", result.Text);
        }

        /// <summary>
        /// Depth Priming（Forced）では、深度prepass（DepthOnly／DepthNormals系）の深度に色PassをZTest Equalで合わせます。
        /// 製造済みの製品Shaderで、色PassのfragmentがSV_Depthを書くなら、深度を書くPassのfragmentもSV_Depthを書くことを確かめます
        /// （BakedLit・SimpleLit・Unlit・TerrainのDepthNormalsが元のURPのままで、Radial時に色が落ちていた回帰）。
        /// </summary>
        [Test]
        public void ProductShaders_DepthPrepassesWriteFragmentDepthWhenForwardDoes()
        {
            OmniSrpShaderBatchGenerator.GenerateAll();
            string root=Omni.Converter.OmniGeneratedAssetPaths.PackagesRoot+"/com.unity.render-pipelines.universal/Shaders";
            var violations=new List<string>();
            int checkedPasses=0;
            foreach(string shaderPath in Directory.GetFiles(root,"*.shader",SearchOption.AllDirectories))
            {
                string text=File.ReadAllText(shaderPath);
                var passes=SplitPasses(text).ToArray();
                bool forwardWritesDepth=passes.Any(pass=>IsColorPass(pass.LightMode)&&pass.FragmentWritesDepth);
                if(!forwardWritesDepth)
                {
                    continue;
                }
                foreach(var pass in passes.Where(pass=>IsDepthPrepass(pass.LightMode)))
                {
                    checkedPasses++;
                    if(!pass.FragmentWritesDepth)
                    {
                        violations.Add(shaderPath.Replace('\\','/')+" "+pass.LightMode+" ("+pass.Fragment+")");
                    }
                }
            }
            Assert.That(checkedPasses,Is.GreaterThan(0));
            Assert.That(violations,Is.Empty,string.Join("\n",violations));
        }

        private readonly struct ShaderPass
        {
            internal ShaderPass(string lightMode,string fragment,bool fragmentWritesDepth)
            {
                LightMode=lightMode;
                Fragment=fragment;
                FragmentWritesDepth=fragmentWritesDepth;
            }

            internal string LightMode { get; }
            internal string Fragment { get; }
            internal bool FragmentWritesDepth { get; }
        }

        private static bool IsColorPass(string lightMode)
        {
            return lightMode=="UniversalForward"||lightMode=="UniversalForwardOnly"||lightMode=="SRPDefaultUnlit";
        }

        private static bool IsDepthPrepass(string lightMode)
        {
            return lightMode=="DepthOnly"||lightMode=="DepthNormals"||lightMode=="DepthNormalsOnly";
        }

        private static IEnumerable<ShaderPass> SplitPasses(string shaderText)
        {
            string[] blocks=Regex.Split(shaderText,@"\bPass\s*\{");
            for(int index=1;index<blocks.Length;index++)
            {
                string block=blocks[index];
                Match lightMode=Regex.Match(block,@"""LightMode""\s*=\s*""([^""]+)""");
                Match fragment=Regex.Match(block,@"#pragma\s+fragment\s+(\w+)");
                if(!fragment.Success)
                {
                    continue;
                }
                // LightModeタグの無いPassは、URPではSRPDefaultUnlitとして描かれます（UnlitのForwardなど）。
                string mode="SRPDefaultUnlit";
                if(lightMode.Success)
                {
                    mode=lightMode.Groups[1].Value;
                }
                string name=fragment.Groups[1].Value;
                var sources=new List<string>{ block };
                foreach(Match include in Regex.Matches(block,@"#include(?:_with_pragmas)?\s+""([^""]+)"""))
                {
                    CollectAssetIncludes(include.Groups[1].Value,sources,new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                }
                bool writesDepth=sources.Any(source=>FragmentSignatureWritesDepth(source,name));
                yield return new ShaderPass(mode,name,writesDepth);
            }
        }

        private static void CollectAssetIncludes(string path,List<string> sources,HashSet<string> visited)
        {
            // Omniが書き換えるHLSLはAssets配下の複製です。Packages配下の元HLSLは深度契約を持たないため、読む必要がありません。
            if(!path.StartsWith("Assets/",StringComparison.Ordinal)||!visited.Add(path)||!File.Exists(path))
            {
                return;
            }
            string text=File.ReadAllText(path);
            sources.Add(text);
            foreach(Match include in Regex.Matches(text,@"#include(?:_with_pragmas)?\s+""([^""]+)"""))
            {
                CollectAssetIncludes(include.Groups[1].Value,sources,visited);
            }
        }

        private static bool FragmentSignatureWritesDepth(string source,string fragment)
        {
            foreach(Match signature in Regex.Matches(source,@"\b"+Regex.Escape(fragment)+@"\s*\(([^)]*)\)"))
            {
                if(signature.Groups[1].Value.Contains("SV_Depth"))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
