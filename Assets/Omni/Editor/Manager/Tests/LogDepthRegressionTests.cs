using System;
using System.Collections.Generic;
using System.Reflection;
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
        public void OrdinaryTransformInspector_DelegatesToInstalledUnityEditor()
        {
            var target=Target("Rotation"); var editor=UnityEditor.Editor.CreateEditor(target.transform);
            try
            {
                Assert.That(editor,Is.TypeOf<Omni.Logical.TransformReadOnlyEditor>());
                var native=typeof(Omni.Logical.TransformReadOnlyEditor).GetField("m_NativeEditor",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(editor);
                Assert.That(native,Is.Not.Null);
                Assert.That(native.GetType().FullName,Is.EqualTo("UnityEditor.TransformInspector"));
            }
            finally {Object.DestroyImmediate(editor);}
        }
        [TestCase("LitForwardPass.hlsl")]
        [TestCase("DepthOnlyPass.hlsl")]
        [TestCase("LitDepthNormalsPass.hlsl")]
        public void GeneratedPasses_UseSameFragmentDepthAndRewriteIsIdempotent(string file)
        {
            string path="Packages/com.unity.render-pipelines.universal/Shaders/"+file;
            var result=HlslSidecarMaterializer.MaterializeRadialLighting(path,new UnityShaderFileSystem());
            Assert.That(result.Failed,Is.False,result.FailureReason);
            StringAssert.Contains("out float outputDepth : SV_Depth",result.Text);
            StringAssert.Contains("ScaleSpaceRadialResolveFragmentDepth(input.omniDepthPositionOS",result.Text);
            Assert.That(HlslRadialDepthRewrite.Apply(result.Text,path).Text,Is.EqualTo(result.Text));
        }
    }
}
