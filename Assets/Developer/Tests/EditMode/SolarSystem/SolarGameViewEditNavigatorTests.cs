using System;
using System.Reflection;
using System.Collections.Generic;
using NUnit.Framework;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using L=Omni.Logical;

namespace Omni.SolarSystem.Tests{
    /// <summary>編集用Game Viewの選択と、太陽からの起動・比較復元を検証する。</summary>
    public sealed class SolarGameViewEditNavigatorTests{
        private sealed class SingleTargetCatalog:IExplorationCatalog{
            private readonly ExplorationTarget target;
            internal SingleTargetCatalog(ExplorationTarget target){this.target=target;}
            public IEnumerable<ExplorationTarget> All=>new[]{target};
            public ExplorationTarget Get(ExplorationTargetId id)=>target;
            public IEnumerable<ExplorationTarget> Search(string query,int limit)=>new[]{target};
        }
        private sealed class OrbitBodies:SolarSystemCameraController.IBodyState{
            public L.Vector3 Position(SolarBody body)=>SolarSystemMath.Vector(1000000,2000000,3000000);
            public double Radius(SolarBody body)=>100000;
        }
        [TestCase(-1,0,0,1,0,0,1)]
        [TestCase(1,0,0,1,0,0,1)]
        [TestCase(0,1,0,1,0,0,0)]
        public void EditingSelectionPrefersTheIlluminatedHemisphere(double x,double y,double z,double sx,double sy,double sz,double expectedDot){
            var type=typeof(SolarCatalogNavigator).Assembly.GetType("Omni.SolarSystem.Exploration.Ui.SolarGameViewEditNavigator",true);
            var method=type.GetMethod("PreferSunlitHemisphere",BindingFlags.Static|BindingFlags.NonPublic);
            var sun=new Double3(sx,sy,sz);var result=(Double3)method.Invoke(null,new object[]{new Double3(x,y,z),sun});
            Assert.That(Double3.Dot(result,sun),Is.EqualTo(expectedDot).Within(1e-9));
            Assert.That(result.Length,Is.EqualTo(1).Within(1e-9));
        }
        [TestCase(20,0)]
        [TestCase(-20,0)]
        [TestCase(0,20)]
        [TestCase(0,-20)]
        public void EditDragUsesTheSameOrbitDirectionAsRuntime(float x,float y){
            var bodies=new OrbitBodies();var position=SolarSystemMath.Vector(1000000,2000000,2000000);
            var rotation=Quaternion.LookRotation(Vector3.forward,Vector3.up);
            var runtime=new SolarSystemCameraController();runtime.Place(position,rotation);runtime.FollowFromCurrent(SolarBody.Earth,bodies);runtime.Orbit(new Vector2(x,-y),bodies);
            var type=typeof(SolarCatalogNavigator).Assembly.GetType("Omni.SolarSystem.Exploration.Ui.SolarGameViewEditNavigator",true);
            var method=type.GetMethod("EvaluateOrbit",BindingFlags.Static|BindingFlags.NonPublic);
            var edit=(SolarMotionPose)method.Invoke(null,new object[]{position,rotation,SolarBody.Earth,bodies,new Vector2(x,y)});
            Assert.That(SolarSystemMath.Difference(edit.Position,runtime.Position).Length,Is.LessThan(.001));
            Assert.That(Quaternion.Angle(edit.Rotation,runtime.Rotation),Is.LessThan(.001f));
        }
        [Test]
        public void StartupCameraFramesSunAtThreeRadii(){
            var sun=SolarSystemMath.Vector(1200000000000,-1000000000,2000000000);
            var method=typeof(SolarSystemDirector).GetMethod("InitialSunCameraPosition",BindingFlags.Static|BindingFlags.NonPublic);
            var camera=(L.Vector3)method.Invoke(null,new object[]{sun});
            var offset=SolarSystemMath.Difference(camera,sun);
            Assert.That(offset.X,Is.EqualTo(0).Within(.001));Assert.That(offset.Y,Is.EqualTo(0).Within(.001));
            Assert.That(offset.Z,Is.EqualTo(-3*SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X).Within(.001));
        }
        [Test]
        public void EditingSelectionFramesBodyWithoutChangingSavedStartupTarget(){
            var scene=EditorSceneManager.NewPreviewScene();
            try{
                var root=new GameObject("edit navigation fixture");SceneManager.MoveGameObjectToScene(root,scene);
                // 子のLogical姿勢を作る前に祖先を整え、編集時の確認ダイアログを出さない。
                root.AddComponent<L.Transform>();
                var director=root.AddComponent<SolarSystemDirector>();
                var cameraObject=new GameObject("camera");cameraObject.transform.SetParent(root.transform);
                var pose=cameraObject.AddComponent<L.Transform>();var camera=cameraObject.AddComponent<Camera>();
                var sunObject=new GameObject("sun");sunObject.transform.SetParent(root.transform);
                var sun=sunObject.AddComponent<SolarSystemBody>();sun.Configure(SolarBody.Sun);
                sun.Pose.LocalPosition=SolarSystemMath.Vector(1000000000,0,0);
                pose.LocalPosition=SolarSystemMath.Vector(1000000000,0,-10000000000);
                director.Configure(new SolarSystemBody[SolarBodies.Count],pose,camera);
                var before=sun.Pose.LocalPosition;
                var type=typeof(SolarCatalogNavigator).Assembly.GetType("Omni.SolarSystem.Exploration.Ui.SolarGameViewEditNavigator",true);
                var navigator=(IExplorationNavigator)Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{director},null);
                var target=new ExplorationTarget(SolarExplorationCatalog.IdOf(SolarBody.Sun),default,"Sun","",ExplorationTargetKind.Star,1,false,SurfaceEvidence.None,"test",(int)SolarBody.Sun);
                navigator.Select(target);
                var saved=new SerializedObject(director);
                Assert.That(saved.FindProperty("m_HasAuthoredStartTarget").boolValue,Is.False);
                Assert.That(saved.FindProperty("m_StartTarget").intValue,Is.EqualTo((int)SolarBody.Sun));
                Assert.That(sun.Pose.LocalPosition,Is.EqualTo(before));
                Assert.That(SolarSystemMath.Difference(pose.LocalPosition,before).Length,Is.EqualTo(SolarSystemEphemeris.RadiiMeters(SolarBody.Sun).X*3).Within(1));
                var authoredPosition=pose.LocalPosition;var authoredRotation=pose.LocalRotation;
                using(var session=new ExplorationSession(new SingleTargetCatalog(target),navigator)){
                    type.GetMethod("BindSession",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(navigator,new object[]{session});
                    Assert.That(session.Current,Is.Null);
                    Assert.That(pose.LocalPosition,Is.EqualTo(authoredPosition));
                    Assert.That(pose.LocalRotation,Is.EqualTo(authoredRotation));
                }
                ((IDisposable)navigator).Dispose();
            }finally{EditorSceneManager.ClosePreviewScene(scene);}
        }
        [Test]
        public void ComparePreviewRestoresCameraAndBodiesBeforeSave(){
            var scene=EditorSceneManager.NewPreviewScene();
            try{
                var root=new GameObject("compare fixture");SceneManager.MoveGameObjectToScene(root,scene);root.AddComponent<L.Transform>();
                var director=root.AddComponent<SolarSystemDirector>();var cameraObject=new GameObject("camera");cameraObject.transform.SetParent(root.transform);
                var shading=root.AddComponent<SolarSystemShading>();shading.Configure(director);
                var pose=cameraObject.AddComponent<L.Transform>();var camera=cameraObject.AddComponent<Camera>();
                pose.LocalPosition=SolarSystemMath.Vector(123456789,987654321,-314159265);pose.LocalRotation=SolarSystemMath.Rotation(Quaternion.Euler(11,22,33));
                var position=pose.LocalPosition;var rotation=pose.LocalRotation;var bodies=new SolarSystemBody[SolarBodies.Count];var bodyPositions=new L.Vector3[SolarBodies.Count];
                foreach(var body in SolarBodies.All){var go=new GameObject(body.ToString());go.transform.SetParent(root.transform);var item=go.AddComponent<SolarSystemBody>();item.Configure(body);item.Pose.LocalPosition=SolarSystemMath.Vector((int)body*1234567,1000,2000);bodies[(int)body]=item;bodyPositions[(int)body]=item.Pose.LocalPosition;}
                director.Configure(bodies,pose,camera);
                var type=typeof(SolarCatalogNavigator).Assembly.GetType("Omni.SolarSystem.Exploration.Ui.SolarGameViewEditNavigator",true);
                var nav=Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{director},null);
                try{
                    var cycle=type.GetMethod("CycleCompare",BindingFlags.Instance|BindingFlags.NonPublic);
                    cycle.Invoke(nav,null);Assert.That(pose.LocalPosition,Is.Not.EqualTo(position));
                    shading.Apply();var world=shading.Data.SunWorld[(int)SolarBody.Mars];var uniform=SolarSystemShading.CompareLightDirection.Normalized;
                    Assert.That(world.x,Is.EqualTo(uniform.X).Within(1e-6));Assert.That(world.y,Is.EqualTo(uniform.Y).Within(1e-6));Assert.That(world.z,Is.EqualTo(uniform.Z).Within(1e-6));
                    cycle.Invoke(nav,null);type.GetMethod("OnSceneSaving",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(nav,new object[]{scene,""});
                    Assert.That(pose.LocalPosition,Is.EqualTo(position));Assert.That(pose.LocalRotation,Is.EqualTo(rotation));
                    shading.Apply();world=shading.Data.SunWorld[(int)SolarBody.Mars];
                    Assert.That(Vector3.Distance(new Vector3(world.x,world.y,world.z),new Vector3((float)uniform.X,(float)uniform.Y,(float)uniform.Z)),Is.GreaterThan(.01f));
                    foreach(var body in SolarBodies.All)Assert.That(bodies[(int)body].Pose.LocalPosition,Is.EqualTo(bodyPositions[(int)body]));
                    cycle.Invoke(nav,null);
                    type.GetMethod("OnPlayModeChanged",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(nav,new object[]{PlayModeStateChange.ExitingEditMode});
                    Assert.That(pose.LocalPosition,Is.EqualTo(position));Assert.That(pose.LocalRotation,Is.EqualTo(rotation));
                    foreach(var body in SolarBodies.All)Assert.That(bodies[(int)body].Pose.LocalPosition,Is.EqualTo(bodyPositions[(int)body]));
                    cycle.Invoke(nav,null);
                    var undonePosition=SolarSystemMath.Vector(2468,1357,-9876);pose.LocalPosition=undonePosition;
                    type.GetMethod("OnUndoCompare",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(nav,null);
                    Assert.That(pose.LocalPosition,Is.EqualTo(undonePosition));Assert.That(pose.LocalRotation,Is.EqualTo(rotation));
                    foreach(var body in SolarBodies.All)Assert.That(bodies[(int)body].Pose.LocalPosition,Is.EqualTo(bodyPositions[(int)body]));
                    var table=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Omni/Demos/SolarSystem/Data/MinorBodies.bytes");
                    Assert.That(table,Is.Not.Null);
                    var catalog=SolarExplorationCatalog.Create(table.bytes);
                    type.GetMethod("BindCatalog",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(nav,new object[]{catalog});
                    ExplorationTarget minor=null;L.Vector3 center=default;
                    foreach(var candidate in catalog.All){
                        if(candidate.MinorRow<0||candidate.LegacyBody>=0)continue;
                        if(SolarMinorPositionResolver.TryPosition(catalog,candidate,SolarTime.UtcToTtSeconds(SolarSystemShading.EditEpochUtc),b=>bodies[(int)b].Pose.LocalPosition,out center)){minor=candidate;break;}
                    }
                    Assert.That(minor,Is.Not.Null);
                    var navigator=(IExplorationNavigator)nav;
                    Assert.That(navigator.CanBegin(minor,ExplorationAction.Frame),Is.True);
                    navigator.Select(minor);
                    Assert.That(SolarSystemMath.Difference(pose.LocalPosition,center).Length,Is.EqualTo(Math.Max(minor.RadiusMeters*4,SolarMinorNavigation.MinimumDistance(minor.RadiusMeters))).Within(.01));
                }finally{((IDisposable)nav).Dispose();}
            }finally{EditorSceneManager.ClosePreviewScene(scene);}
        }
    }
}
