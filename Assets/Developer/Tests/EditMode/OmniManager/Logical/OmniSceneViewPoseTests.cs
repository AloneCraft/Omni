using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using NUnit.Framework;
using Omni;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

namespace Omni.Editor.Manager.Tests {
    /// <summary>公開 Scene View pose 境界の拒否・View 分離を検証します。</summary>
    public sealed class OmniSceneViewPoseTests {
        private sealed class SceneBefore {
            internal Scene Scene;
            internal bool Dirty;
            internal string SceneHash,MetaHash;
            internal string[] Logical;
        }
        private static string Hash(string path) {
            if(string.IsNullOrEmpty(path)||!File.Exists(path))return "Unavailable";
            using var stream=File.OpenRead(path);using var sha=SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream));
        }
        private static string[] LogicalRaw(Scene scene) => scene.GetRootGameObjects()
            .SelectMany(root=>root.GetComponentsInChildren<Omni.Logical.Transform>(true))
            .Select(value=>value.GetEntityId()+" "+EditorJsonUtility.ToJson(value)).ToArray();
        private static SceneBefore CaptureScene(Scene scene) => new SceneBefore {
            Scene=scene,Dirty=scene.isDirty,SceneHash=Hash(scene.path),MetaHash=Hash(scene.path+".meta"),Logical=LogicalRaw(scene)
        };
        [Test] public void DefaultAndNullTokensFailClosed() {
            Assert.That(OmniSceneViewPose.TryCapture(null,out _),Is.False);
            OmniSceneViewPose.Snapshot missing=default;
            var position=LogicalTestValues.Position("1e12","2","3");
            Assert.That(OmniSceneViewPose.TryMove(missing,position,Quaternion.identity),Is.False);
        }
        [UnityTest] public IEnumerator TwoViewsKeepIndependentRawEye() {
            Scene prior=SceneManager.GetActiveScene();
            Assert.That(prior.IsValid()&&prior.isLoaded,Is.True,"元 active Scene が必要です");
            var before=new List<SceneBefore>();
            for(int i=0;i<SceneManager.sceneCount;i++)before.Add(CaptureScene(SceneManager.GetSceneAt(i)));
            // active Scene を切り替えず、所有 fixture を破棄した後の既存状態を検証する。
            var priorRoots=prior.GetRootGameObjects().Select(root=>root.GetEntityId()).ToArray();
            var existing=new List<(SceneView view,bool captured,OmniSceneViewPose.Snapshot pose)>();
            foreach(SceneView view in SceneView.sceneViews){
                bool captured=OmniSceneViewPose.TryCapture(view,out var pose);
                existing.Add((view,captured,pose));
            }
            SceneView a=null,b=null;GameObject fixture=null;
            try {
                fixture=new GameObject("OmniSceneViewPoseTests Camera"){hideFlags=HideFlags.HideAndDontSave};
                // HideAndDontSave の fixture は Unity が隔離 scene に保持する。active Scene は切り替えない。
                var camera=fixture.AddComponent<Camera>();camera.enabled=false;fixture.AddComponent<RadialCamera>();
                a=ScriptableObject.CreateInstance<SceneView>();b=ScriptableObject.CreateInstance<SceneView>();
                foreach(var v in new[]{a,b}) { var state=OmniViewStateRegistry.GetOrCreate(v);state.OverlayHidden=false;state.WarpCameraOverride=camera;state.ExploreFromSceneView=true; }
                Assert.That(OmniSceneViewPose.TryCapture(a,out var originalA),Is.True);
                Assert.That(OmniSceneViewPose.TryCapture(b,out var originalB),Is.True);
                var far=LogicalTestValues.Position("1e12","25","-9");
                Assert.That(OmniSceneViewPose.TryMove(originalA,far,originalA.Rotation),Is.True);
                Assert.That(OmniSceneViewPose.TryCapture(a,out var ownedA),Is.True);
                Assert.That(ownedA.Eye.Equals(far),Is.True);
                Assert.That(OmniSceneViewPose.TryCapture(b,out var currentB),Is.True);
                Assert.That(currentB.Eye.Equals(originalB.Eye)&&currentB.Rotation.Equals(originalB.Rotation),Is.True);
                Object.DestroyImmediate(a);a=null;Object.DestroyImmediate(b);b=null;
                Object.DestroyImmediate(fixture);fixture=null;
                // 遅延 reset/recovery が既存 View に影響しないことも観測する。
                for(int update=0;update<12;update++)yield return null;
            } finally {
                if(a!=null)Object.DestroyImmediate(a);if(b!=null)Object.DestroyImmediate(b);if(fixture!=null)Object.DestroyImmediate(fixture);
                Assert.That(SceneManager.GetActiveScene(),Is.EqualTo(prior));
                Assert.That(prior.GetRootGameObjects().Select(root=>root.GetEntityId()).ToArray(),Is.EqualTo(priorRoots),"既存 root が変わったか所有 fixture が残っています");
                Assert.That(SceneManager.sceneCount,Is.EqualTo(before.Count));
                foreach(var state in before){
                    Assert.That(state.Scene.IsValid()&&state.Scene.isLoaded,Is.True,"元Sceneが失われました");
                    Assert.That(state.Scene.isDirty,Is.EqualTo(state.Dirty),"元Sceneのdirtyが変わりました");
                    Assert.That(Hash(state.Scene.path),Is.EqualTo(state.SceneHash),"元Sceneのbytesが変わりました");
                    Assert.That(Hash(state.Scene.path+".meta"),Is.EqualTo(state.MetaHash),"元Scene metaが変わりました");
                    Assert.That(LogicalRaw(state.Scene),Is.EqualTo(state.Logical),"元SceneのLogical値が変わりました");
                }
                foreach(var item in existing){
                    Assert.That(item.view,Is.Not.Null,"既存 View が失われました");
                    bool captured=OmniSceneViewPose.TryCapture(item.view,out var current);
                    Assert.That(captured,Is.EqualTo(item.captured),"既存 View の取得可否が変わりました");
                    if(captured)Assert.That(current.Eye.Equals(item.pose.Eye)&&current.Rotation.Equals(item.pose.Rotation),Is.True,"既存 View の姿勢が変わりました");
                }
            }
        }
    }
}
