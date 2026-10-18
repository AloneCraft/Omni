using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.VFX;
using VirtualGeometry.World;

namespace Omni.VirtualObject.Tests{
    /// <summary>
    /// VO の表現（GameObject・VFX・プロシージャルメッシュ・Script・VG の地形）が、<see cref="IVirtualRepresentation"/> の契約を守ることを確かめる:
    /// 準備の前は IsReady が false で Show は例外、Show / Hide は冪等、準備待ちの間は今の表現を保つ、Show の失敗は Fail Closed、上下の遷移。
    /// 表現ごとの固有の動作（Deactivate と Destroy、上限の超過、開始のコールバックの例外、Cell の常駐）も見る。
    /// </summary>
    public sealed class RepresentationContractTests{
        private readonly List<UnityEngine.Object> created=new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown(){
            // 後に作った物から壊す(camera が targetTexture を持つまま RenderTexture を壊さない)。
            for(int i=this.created.Count-1;i>=0;i--){if(this.created[i]!=null){UnityEngine.Object.DestroyImmediate(this.created[i]);}}
            this.created.Clear();
        }

        private GameObject NewObject(string name){
            var made=new GameObject(name);
            this.created.Add(made);
            return made;
        }

        private static VirtualObjectSelector TwoLevels()=>new(new[]{10.0},1.25);

        // ---- GameObject ----

        [Test]
        public void GameObject_PreparesInactiveThenShowsAndHides(){
            var representation=new GameObjectRepresentation(new DelegateGameObjectSource(()=>this.NewObject("instance")));
            Assert.That(representation.IsReady,Is.False);
            Assert.Throws<InvalidOperationException>(()=>representation.Show(),"準備の前の Show は例外（Fail Closed）");
            representation.Prepare();
            Assert.That(representation.IsReady,Is.True);
            Assert.That(representation.Instance.activeSelf,Is.False,"準備できても Show までは非アクティブ");
            representation.Show();
            Assert.That(representation.IsShown,Is.True);
            Assert.That(representation.Instance.activeSelf,Is.True);
            representation.Show();
            representation.Hide();
            Assert.That(representation.IsShown,Is.False);
            Assert.That(representation.Instance.activeSelf,Is.False,"Deactivate は持ち続ける");
            representation.Hide();
        }

        [Test]
        public void GameObject_DestroyModeReleasesTheInstanceAndPreparesAgain(){
            int made=0;
            var representation=new GameObjectRepresentation(new DelegateGameObjectSource(()=>{made++;return this.NewObject("instance"+made);}),VirtualHideMode.Destroy,triangleCount:120,byteCount:4096);
            representation.Prepare();
            GameObject first=representation.Instance;
            Assert.That(representation.ByteCount,Is.EqualTo(4096));
            representation.Show();
            representation.Hide();
            Assert.That(first==null,Is.True,"Hide で破棄される");
            Assert.That(representation.IsReady,Is.False,"破棄後は準備し直し");
            Assert.That(representation.ByteCount,Is.EqualTo(0));
            representation.Prepare();
            Assert.That(representation.IsReady,Is.True);
            Assert.That(made,Is.EqualTo(2));
        }

        [Test]
        public void GameObject_WaitsForAnUnfinishedSourceAndTheControllerKeepsTheCurrentLevel(){
            var source=new ManualSource(this);
            var representation=new GameObjectRepresentation(source);
            var controller=new VirtualObjectController(TwoLevels(),new IVirtualRepresentation[]{null,representation});
            controller.Tick(1);
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(0),"生成が終わるまで上がらない");
            Assert.That(source.BeginCalls,Is.GreaterThanOrEqualTo(1));
            source.Finish();
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(1));
            Assert.That(representation.Instance.activeSelf,Is.True);
            controller.Tick(1);
            Assert.That(controller.Level,Is.EqualTo(0));
            Assert.That(representation.Instance.activeSelf,Is.False);
        }

        [Test]
        public void GameObject_ReleaseCancelsThePendingSourceAndDestroysTheInstance(){
            var source=new ManualSource(this);
            var representation=new GameObjectRepresentation(source);
            representation.Prepare();
            representation.Release();
            Assert.That(source.CancelCalls,Is.EqualTo(1));
            source.Finish();
            representation.Prepare();
            GameObject instance=representation.Instance;
            representation.Release();
            Assert.That(instance==null,Is.True);
            Assert.That(representation.IsReady,Is.False);
        }

        private sealed class ManualSource:IGameObjectSource{
            private readonly RepresentationContractTests owner;
            private bool finished;
            public int BeginCalls,CancelCalls;
            public ManualSource(RepresentationContractTests owner){this.owner=owner;}
            public void Finish(){this.finished=true;}
            public void Begin(){this.BeginCalls++;}
            public bool TryTake(out GameObject instance){
                instance=null;
                if(!this.finished){return false;}
                this.finished=false;
                instance=this.owner.NewObject("manual");
                return true;
            }
            public void Cancel(){this.CancelCalls++;}
        }

        // ---- VFX ----

        [Test]
        public void Vfx_PreparesADisabledHostAndPlaysOnShow(){
            var parent=this.NewObject("parent");
            bool configured=false;
            var representation=new VfxRepresentation(null,parent.transform,effect=>configured=effect!=null,byteCount:2048);
            Assert.That(representation.IsReady,Is.False);
            Assert.Throws<InvalidOperationException>(()=>representation.Show());
            representation.Prepare();
            Assert.That(representation.IsReady,Is.True);
            Assert.That(configured,Is.True,"作った直後に configure が呼ばれる");
            Assert.That(representation.Effect.gameObject.activeSelf,Is.False);
            Assert.That(representation.Effect.transform.parent,Is.EqualTo(parent.transform));
            representation.Show();
            Assert.That(representation.IsShown,Is.True);
            Assert.That(representation.Effect.gameObject.activeSelf,Is.True);
            representation.Hide();
            Assert.That(representation.Effect.gameObject.activeSelf,Is.False);
            Assert.That(representation.ByteCount,Is.EqualTo(2048));
            representation.Release();
            Assert.That(representation.IsReady,Is.False);
        }

        // ---- プロシージャルメッシュ ----

        // 1 回に budget 個まで、四角形の帯を足す。triangles 個になったら完了。
        private static ProceduralMeshStep Strip(int triangles){
            return (buffer,budget)=>{
                int have=buffer.TriangleCount;
                int add=Math.Min(budget,triangles-have);
                for(int i=0;i<add;i++){
                    int baseIndex=buffer.Vertices.Count;
                    float x=have+i;
                    buffer.Vertices.Add(new Vector3(x,0,0));buffer.Vertices.Add(new Vector3(x,1,0));buffer.Vertices.Add(new Vector3(x+1,0,0));
                    buffer.Indices.Add(baseIndex);buffer.Indices.Add(baseIndex+1);buffer.Indices.Add(baseIndex+2);
                }
                return buffer.TriangleCount>=triangles;
            };
        }

        [Test]
        public void ProceduralMesh_BuildsInBudgetedChunksThenCreatesAnInactiveMesh(){
            var representation=new ProceduralMeshRepresentation(Strip(10),null,null,trianglesPerPrepare:4,maxTriangles:100,maxBytes:100000);
            representation.Prepare();representation.Prepare();
            Assert.That(representation.IsReady,Is.False,"4 + 4 = 8 個では未完了");
            Assert.That(representation.TriangleCount,Is.EqualTo(0));
            representation.Prepare();
            Assert.That(representation.IsReady,Is.True);
            Assert.That(representation.TriangleCount,Is.EqualTo(10));
            Assert.That(representation.Mesh.triangles.Length,Is.EqualTo(30));
            Assert.That(representation.Host.activeSelf,Is.False);
            this.created.Add(representation.Host);this.created.Add(representation.Mesh);
            representation.Show();
            Assert.That(representation.Host.activeSelf,Is.True);
            representation.Hide();
            Assert.That(representation.Host.activeSelf,Is.False);
            representation.Release();
            Assert.That(representation.IsReady,Is.False);
        }

        [Test]
        public void ProceduralMesh_FailsClosedWhenTheBuilderExceedsTheStepBudget(){
            var representation=new ProceduralMeshRepresentation(Strip(10),null,null,trianglesPerPrepare:2,maxTriangles:100,maxBytes:100000);
            // 予算 2 のところへ 5 個足すビルダー
            var greedy=new ProceduralMeshRepresentation((buffer,budget)=>Strip(10)(buffer,5),null,null,trianglesPerPrepare:2,maxTriangles:100,maxBytes:100000);
            greedy.Prepare();
            Assert.That(greedy.Failure,Is.Not.Null);
            Assert.That(greedy.IsReady,Is.False);
            greedy.Prepare();
            Assert.That(greedy.IsReady,Is.False,"失敗の後は ResetFailure までやり直さない");
            Assert.Throws<InvalidOperationException>(()=>greedy.Show());
            Assert.That(representation.Failure,Is.Null);
        }

        [Test]
        public void ProceduralMesh_FailsClosedWhenTheTotalLimitsAreExceeded(){
            var triangleLimit=new ProceduralMeshRepresentation(Strip(10),null,null,trianglesPerPrepare:4,maxTriangles:6,maxBytes:100000);
            triangleLimit.Prepare();triangleLimit.Prepare();
            Assert.That(triangleLimit.Failure,Does.Contain("三角形の上限"));
            Assert.That(triangleLimit.ByteCount,Is.EqualTo(0),"失敗で材料を捨てる");
            var byteLimit=new ProceduralMeshRepresentation(Strip(10),null,null,trianglesPerPrepare:4,maxTriangles:100,maxBytes:200);
            byteLimit.Prepare();
            Assert.That(byteLimit.Failure,Does.Contain("バイトの上限"));
            byteLimit.ResetFailure();
            Assert.That(byteLimit.Failure,Is.Null);
        }

        [Test]
        public void ProceduralMesh_RejectsBrokenOutput(){
            var empty=new ProceduralMeshRepresentation((buffer,budget)=>true,null,null,trianglesPerPrepare:4,maxTriangles:10,maxBytes:1000);
            empty.Prepare();
            Assert.That(empty.Failure,Is.Not.Null,"三角形の無いメッシュは作らない");
            var outOfRange=new ProceduralMeshRepresentation((buffer,budget)=>{
                buffer.Vertices.Add(Vector3.zero);buffer.Indices.Add(0);buffer.Indices.Add(1);buffer.Indices.Add(2);return true;
            },null,null,trianglesPerPrepare:4,maxTriangles:10,maxBytes:1000);
            outOfRange.Prepare();
            Assert.That(outOfRange.Failure,Does.Contain("範囲外"));
            var throws=new ProceduralMeshRepresentation((buffer,budget)=>throw new InvalidOperationException("boom"),null,null,trianglesPerPrepare:4,maxTriangles:10,maxBytes:1000);
            throws.Prepare();
            Assert.That(throws.Failure,Does.Contain("boom"));
        }

        [Test]
        public void ProceduralMesh_ControllerWaitsForTheMeshAndDescendsCleanly(){
            var representation=new ProceduralMeshRepresentation(Strip(6),null,null,trianglesPerPrepare:2,maxTriangles:100,maxBytes:100000);
            var controller=new VirtualObjectController(TwoLevels(),new IVirtualRepresentation[]{null,representation});
            controller.Tick(1);
            controller.Tick(100);controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(0),"未完成の間は上がらない");
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(1));
            Assert.That(controller.ShownTriangleCount,Is.EqualTo(6));
            this.created.Add(representation.Host);this.created.Add(representation.Mesh);
            controller.Tick(1);
            Assert.That(controller.Level,Is.EqualTo(0));
            Assert.That(representation.Host.activeSelf,Is.False);
        }

        // ---- Script ----

        [Test]
        public void Script_EnablesOnShowAndDisablesOnHide(){
            var behaviour=this.NewObject("script").AddComponent<Light>();
            behaviour.enabled=true;
            int started=0,stopped=0;
            var representation=new ScriptRepresentation(behaviour,_=>started++,_=>stopped++);
            Assert.That(behaviour.enabled,Is.False,"構築で無効にする（Show まで動かさない）");
            Assert.That(representation.IsReady,Is.True);
            representation.Show();
            Assert.That(behaviour.enabled,Is.True);
            Assert.That(started,Is.EqualTo(1));
            representation.Hide();representation.Hide();
            Assert.That(behaviour.enabled,Is.False);
            Assert.That(stopped,Is.EqualTo(1),"Hide は冪等で、停止のコールバックは 1 回");
        }

        [Test]
        public void Script_FactoryCreatesADisabledBehaviourOnPrepare(){
            var host=this.NewObject("host");
            var representation=new ScriptRepresentation(()=>host.AddComponent<Light>());
            Assert.That(representation.IsReady,Is.False);
            Assert.Throws<InvalidOperationException>(()=>representation.Show());
            representation.Prepare();
            Assert.That(representation.IsReady,Is.True);
            Assert.That(representation.Behaviour.enabled,Is.False);
        }

        [Test]
        public void Script_StartFailureRollsBackAndTheControllerKeepsTheCurrentLevel(){
            var behaviour=this.NewObject("script").AddComponent<Light>();
            bool fail=true;
            var representation=new ScriptRepresentation(behaviour,_=>{if(fail){throw new InvalidOperationException("start failed");}});
            var controller=new VirtualObjectController(TwoLevels(),new IVirtualRepresentation[]{null,representation});
            controller.Tick(1);
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(0));
            Assert.That(controller.LastFailure,Is.Not.Null);
            Assert.That(behaviour.enabled,Is.False,"失敗した有効化は取り消す");
            Assert.That(representation.IsShown,Is.False);
            fail=false;
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(1));
            Assert.That(behaviour.enabled,Is.True);
            Assert.That(controller.LastFailure,Is.Null);
        }

        // ---- VG の地形（R1） ----

        private sealed class FakeResidency:IPlanetCellResidency{
            public readonly HashSet<PlanetCellKey> Resident=new HashSet<PlanetCellKey>();
            public readonly List<PlanetCellKey> Requested=new List<PlanetCellKey>();
            public readonly List<PlanetCellKey> Touched=new List<PlanetCellKey>();
            public bool IsReady(in PlanetCellKey key)=>this.Resident.Contains(key);
            public void Request(in PlanetCellKey key,float priority){this.Requested.Add(key);}
            public void Touch(in PlanetCellKey key){this.Touched.Add(key);}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){offset=Vector3.zero;radius=0;return false;}
        }

        private static PlanetCellKey Root(int face)=>PlanetCellKey.Root(face);

        [Test]
        public void VgCell_IsReadyOnlyWhenEveryRequiredCellIsResident(){
            var residency=new FakeResidency();
            PlanetCellKey a=Root(0),b=Root(1);
            var keys=new List<PlanetCellKey>{a,b};
            var representation=new VgCellRepresentation(residency,()=>keys,priority:3f);
            Assert.That(representation.IsReady,Is.False);
            Assert.That(representation.MissingCellCount,Is.EqualTo(2));
            representation.Prepare();
            Assert.That(residency.Requested,Is.EquivalentTo(new[]{a,b}),"欠けた Cell を要求する");
            residency.Resident.Add(a);
            Assert.That(representation.IsReady,Is.False);
            Assert.Throws<InvalidOperationException>(()=>representation.Show());
            residency.Requested.Clear();
            representation.Prepare();
            Assert.That(residency.Requested,Is.EquivalentTo(new[]{b}),"常駐した Cell は要求しない");
            residency.Resident.Add(b);
            Assert.That(representation.IsReady,Is.True);
            Assert.That(representation.TriangleCount,Is.EqualTo(2*VgCellRepresentation.DefaultTrianglesPerCell));
            Assert.That(representation.ByteCount,Is.EqualTo(0),"資源は VG が持つ");
        }

        [Test]
        public void VgCell_ShowTouchesAndOnFrameKeepsCellsWhileShown(){
            var residency=new FakeResidency();
            PlanetCellKey a=Root(2);
            residency.Resident.Add(a);
            var representation=new VgCellRepresentation(residency,()=>new[]{a});
            representation.OnFrame();
            Assert.That(residency.Touched,Is.Empty,"描いていない間は Touch しない");
            representation.Show();
            Assert.That(representation.IsShown,Is.True);
            Assert.That(residency.Touched,Has.Count.EqualTo(1));
            representation.OnFrame();
            Assert.That(residency.Touched,Has.Count.EqualTo(2));
            residency.Resident.Clear();
            representation.OnFrame();
            Assert.That(residency.Requested,Has.Count.EqualTo(1),"退避された Cell は要求し直す");
            representation.Hide();
            residency.Touched.Clear();
            representation.OnFrame();
            Assert.That(residency.Touched,Is.Empty);
        }

        [Test]
        public void VgCell_NoRequiredCellsIsAlwaysReadyAndTheControllerCanDriveIt(){
            var residency=new FakeResidency();
            var empty=new VgCellRepresentation(residency,()=>new PlanetCellKey[0]);
            Assert.That(empty.IsReady,Is.True);
            PlanetCellKey a=Root(3);
            var keys=new List<PlanetCellKey>{a};
            var terrain=new VgCellRepresentation(residency,()=>keys);
            var controller=new VirtualObjectController(TwoLevels(),new IVirtualRepresentation[]{null,terrain});
            controller.Tick(1);
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(0),"Cell が常駐するまで R1 へ上がらない");
            Assert.That(residency.Requested,Has.Count.GreaterThanOrEqualTo(1));
            residency.Resident.Add(a);
            controller.Tick(100);
            Assert.That(controller.Level,Is.EqualTo(1));
            Assert.That(terrain.IsShown,Is.True);
            controller.Tick(1);
            Assert.That(terrain.IsShown,Is.False);
        }

        // ---- 組み立て（VirtualObjectBehaviour） ----

        [Test]
        public void Behaviour_TickPicksTheStageFromTheProjectedPixelsOfTheLogicalDistance(){
            RenderTexture target=new RenderTexture(64,1080,16);
            this.created.Add(target);
            GameObject cameraObject=this.NewObject("camera");
            Camera camera=cameraObject.AddComponent<Camera>();
            camera.targetTexture=target;camera.fieldOfView=60f;
            GameObject subject=this.NewObject("subject");
            subject.transform.position=new Vector3(0,0,1000);
            var behaviour=subject.AddComponent<VirtualObjectBehaviour>();
            behaviour.ViewCamera=camera;behaviour.RadiusMeters=1;
            var script=this.NewObject("script").AddComponent<Light>();
            var near=new ScriptRepresentation(script);
            behaviour.SetLevels(new VirtualObjectSelector(new[]{20.0}),new IVirtualRepresentation[]{null,near});
            Assert.That(behaviour.Tick(),Is.True);
            double expectedFar=VirtualObjectSelector.ProjectedPixels(1,1000,60*Math.PI/180,1080);
            Assert.That(behaviour.LastPixels,Is.EqualTo(expectedFar).Within(1e-6));
            Assert.That(behaviour.Controller.Level,Is.EqualTo(0),"1000 m の半径 1 m は小さい");
            subject.transform.position=new Vector3(0,0,20);
            Assert.That(behaviour.Tick(),Is.True);
            Assert.That(behaviour.LastPixels,Is.GreaterThan(20));
            Assert.That(behaviour.Controller.Level,Is.EqualTo(1));
            Assert.That(script.enabled,Is.True);
            behaviour.SetLevels(new VirtualObjectSelector(new[]{20.0}),new IVirtualRepresentation[]{null,null});
        }

        [Test]
        public void Behaviour_TryDistanceIsExactInFixedPoint(){
            Assert.That(Omni.Logical.Position3.TryFromFloat3(new Unity.Mathematics.float3(3,0,0),out Omni.Logical.Position3 a),Is.True);
            Assert.That(Omni.Logical.Position3.TryFromFloat3(new Unity.Mathematics.float3(0,4,0),out Omni.Logical.Position3 b),Is.True);
            Assert.That(VirtualObjectBehaviour.TryDistance(in a,in b,out double meters),Is.True);
            Assert.That(meters,Is.EqualTo(5).Within(1e-9));
        }

        [Test]
        public void Behaviour_InspectorStagesReportMissingAssets(){
            GameObject subject=this.NewObject("subject");
            var behaviour=subject.AddComponent<VirtualObjectBehaviour>();
            behaviour.Stages=new[]{
                new VirtualObjectBehaviour.Stage{kind=VirtualObjectBehaviour.StageKind.None},
                new VirtualObjectBehaviour.Stage{enterPixels=10,kind=VirtualObjectBehaviour.StageKind.GameObject},
            };
            Assert.That(behaviour.Tick(),Is.False);
            Assert.That(behaviour.Failure,Does.Contain("Prefab"));
            Assert.That(behaviour.Controller,Is.Null,"組み立てに失敗したら何も描かない");
        }
    }
}
