using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualGeometry.Omni;

namespace Omni.VirtualObject.Tests{
    /// <summary>
    /// VirtualObjectLadder（VO 層の検証 Scene）の配置と判定の約束を確かめる: 画素基準の距離（視野角と画面の高さが変わっても同じ画素で切り替わる）、ヒステリシスの帯、
    /// 段の色の判定（撮影の色空間に左右されない色相）、プロシージャルな球の分割（1 回の予算、外向きの巻き順）、Fail Closed の確認用の表現。
    /// 描画と操作は Play の確認（<c>precision-check:vo</c>）と実入力で見る。
    /// </summary>
    public sealed class VirtualObjectLadderTests{
        private readonly List<UnityEngine.Object> created=new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown(){
            for(int i=this.created.Count-1;i>=0;i--){if(this.created[i]!=null){UnityEngine.Object.DestroyImmediate(this.created[i]);}}
            this.created.Clear();
        }

        // ---- 配置と画素 ----

        [Test]
        public void Stations_AreSpacedAlongXAndCenteredOnTheMiddleOne(){
            Assert.That(VirtualObjectLadderLayout.StationCount,Is.EqualTo(7));
            Assert.That(VirtualObjectLadderLayout.StationNames.Length,Is.EqualTo(VirtualObjectLadderLayout.StationCount));
            Assert.That(VirtualObjectLadderLayout.StationPosition(3).x,Is.EqualTo(0));
            for(int i=1;i<VirtualObjectLadderLayout.StationCount;i++){
                Assert.That(VirtualObjectLadderLayout.StationPosition(i).x-VirtualObjectLadderLayout.StationPosition(i-1).x,Is.EqualTo(VirtualObjectLadderLayout.Spacing));
                Assert.That(VirtualObjectLadderLayout.StationPosition(i).y,Is.EqualTo(0));
            }
            Assert.Throws<ArgumentOutOfRangeException>(()=>VirtualObjectLadderLayout.StationPosition(7));
            Assert.That(VirtualObjectLadderLayout.CameraPosition(2,30).z,Is.EqualTo(-30));
        }

        [Test]
        public void EnterPixels_AreAscendingAndTheBandsDoNotOverlap(){
            double[] enter=VirtualObjectLadderLayout.EnterPixels;
            Assert.That(enter.Length,Is.EqualTo(VirtualObjectLadderLayout.LevelCount-1));
            for(int i=1;i<enter.Length;i++){
                Assert.That(enter[i],Is.GreaterThan(enter[i-1]));
                // 隣り合う段の帯（enter ÷ H 〜 enter × H）が逆転しない: 段 i + 1 へ上がる画素が、段 i から下がる画素より大きい
                Assert.That(enter[i]*VirtualObjectLadderLayout.Hysteresis,Is.GreaterThan(enter[i-1]/VirtualObjectLadderLayout.Hysteresis));
            }
            // 上がる画素 ÷ 下がる画素 = H² > 1 = 帯がある
            Assert.That(VirtualObjectLadderLayout.Hysteresis,Is.GreaterThan(1));
        }

        [Test]
        public void EnterAndLeaveDistances_AreOrderedAndPixelBased(){
            foreach(double fov in new[]{50.0,30.0}){
                foreach(double height in new[]{720.0,1080.0,1440.0}){
                    double previous=double.PositiveInfinity;
                    for(int level=1;level<VirtualObjectLadderLayout.LevelCount;level++){
                        double enter=VirtualObjectLadderLayout.EnterDistance(level,fov,height);
                        double leave=VirtualObjectLadderLayout.LeaveDistance(level,fov,height);
                        Assert.That(enter,Is.LessThan(leave),"上がる距離は下がる距離より近い（帯がある）");
                        Assert.That(enter,Is.LessThan(previous),"高い段ほど近い");
                        previous=enter;
                        double pixels=VirtualObjectSelector.ProjectedPixels(VirtualObjectLadderLayout.Radius,enter,fov*Math.PI/180,height);
                        Assert.That(pixels,Is.EqualTo(VirtualObjectLadderLayout.EnterPixels[level-1]*VirtualObjectLadderLayout.Hysteresis).Within(1e-6),"画角 "+fov+"・高さ "+height+"・段 "+level+": 距離は違っても同じ画素で切り替わる");
                    }
                }
            }
        }

        [Test]
        public void TheCameraRangeCoversEveryLevel(){
            // 近い端で最上段、遠い端で最下段（段 0）になる。範囲が足りないと、段の遷移を通しで見られない
            foreach(double fov in new[]{50.0,30.0}){
                double near=VirtualObjectLadderLayout.NearestDistance,far=VirtualObjectLadderLayout.FarthestDistance;
                double nearPixels=VirtualObjectSelector.ProjectedPixels(VirtualObjectLadderLayout.Radius,near,fov*Math.PI/180,1080);
                double farPixels=VirtualObjectSelector.ProjectedPixels(VirtualObjectLadderLayout.Radius,far,fov*Math.PI/180,1080);
                Assert.That(VirtualObjectLadderLayout.IdealLevel(nearPixels),Is.EqualTo(VirtualObjectLadderLayout.LevelCount-1),"画角 "+fov+" の近い端");
                Assert.That(VirtualObjectLadderLayout.IdealLevel(farPixels),Is.EqualTo(0),"画角 "+fov+" の遠い端");
            }
        }

        [Test]
        public void IdealLevel_StepsAtEachEnterPixel(){
            Assert.That(VirtualObjectLadderLayout.IdealLevel(0),Is.EqualTo(0));
            Assert.That(VirtualObjectLadderLayout.IdealLevel(39.9),Is.EqualTo(0));
            Assert.That(VirtualObjectLadderLayout.IdealLevel(40),Is.EqualTo(1));
            Assert.That(VirtualObjectLadderLayout.IdealLevel(159.9),Is.EqualTo(1));
            Assert.That(VirtualObjectLadderLayout.IdealLevel(160),Is.EqualTo(2));
            Assert.That(VirtualObjectLadderLayout.IdealLevel(480),Is.EqualTo(3));
            Assert.That(VirtualObjectLadderLayout.IdealLevel(1e6),Is.EqualTo(3));
        }

        // ---- ヒステリシスの帯 ----

        [Test]
        public void JitterInsideTheBand_NeverMovesTheSelector_ButTheIdealLevelFlips(){
            var selector=new VirtualObjectSelector(VirtualObjectLadderLayout.EnterPixels,VirtualObjectLadderLayout.Hysteresis);
            double boundary=VirtualObjectLadderLayout.EnterPixels[0];
            var controller=new VirtualObjectController(selector,new IVirtualRepresentation[]{null,new Recorder(),new Recorder(),new Recorder()});
            int idealFlips=0,previousIdeal=-1;
            for(int i=0;i<600;i++){
                double pixels=boundary*(1+VirtualObjectLadderDemo.HysteresisAmplitude*Math.Sin(i*0.37));
                controller.Tick(pixels);
                int ideal=VirtualObjectLadderLayout.IdealLevel(pixels);
                if(previousIdeal>=0&&ideal!=previousIdeal){idealFlips++;}
                previousIdeal=ideal;
            }
            Assert.That(VirtualObjectLadderDemo.HysteresisAmplitude,Is.LessThan(VirtualObjectLadderLayout.Hysteresis-1),"振幅は帯（ヒステリシス − 1）より小さい");
            Assert.That(controller.Transitions,Is.EqualTo(0),"ヒステリシスがあれば段は行き来しない");
            Assert.That(idealFlips,Is.GreaterThan(10),"ヒステリシスが無ければ何度も行き来する（対照）");
        }

        [Test]
        public void RadiusForPixels_InvertsProjectedPixels(){
            foreach(double px in new[]{40.0,46.0,34.0}){
                foreach(double distance in new[]{3.0,20.0,85.0}){
                    double radius=VirtualObjectLadderLayout.RadiusForPixels(px,distance,50,1080);
                    double back=VirtualObjectSelector.ProjectedPixels(radius,distance,50*Math.PI/180,1080);
                    Assert.That(back,Is.EqualTo(px).Within(1e-6));
                }
            }
            Assert.That(VirtualObjectLadderLayout.RadiusForPixels(0,10,50,1080),Is.EqualTo(0));
            Assert.That(VirtualObjectLadderLayout.RadiusForPixels(40,0,50,1080),Is.EqualTo(0));
        }

        // ---- 段の色の判定 ----

        [Test]
        public void ClassifyLevel_FindsTheLevelColorInBothSrgbAndLinearEncoding(){
            for(int level=1;level<VirtualObjectLadderLayout.LevelCount;level++){
                Color32 srgb=VirtualObjectLadderLayout.LevelColors[level];
                Assert.That(VirtualObjectLadderLayout.ClassifyLevel(srgb),Is.EqualTo(level),"sRGB の段 "+level);
                Color linear=((Color)srgb).linear;
                Assert.That(VirtualObjectLadderLayout.ClassifyLevel((Color32)linear),Is.EqualTo(level),"線形の段 "+level);
                // 暗い側（照明が少し効いた場合）でも色相が残る
                Color32 darker=new Color32((byte)(srgb.r*0.6f),(byte)(srgb.g*0.6f),(byte)(srgb.b*0.6f),255);
                Assert.That(VirtualObjectLadderLayout.ClassifyLevel(darker),Is.EqualTo(level),"暗い段 "+level);
            }
        }

        [Test]
        public void ClassifyLevel_RejectsBackgroundsAndGraysAndOtherHues(){
            Assert.That(VirtualObjectLadderLayout.ClassifyLevel(new Color32(0,0,0,255)),Is.EqualTo(0));
            Assert.That(VirtualObjectLadderLayout.ClassifyLevel(new Color32(255,255,255,255)),Is.EqualTo(0));
            Assert.That(VirtualObjectLadderLayout.ClassifyLevel(new Color32(128,128,128,255)),Is.EqualTo(0));
            // 背景（暗い青）と VG の床の色（灰褐色）は段の色ではない
            Assert.That(VirtualObjectLadderLayout.ClassifyLevel(new Color32(1,1,3,255)),Is.EqualTo(0));
            Assert.That(VirtualObjectLadderLayout.ClassifyLevel(new Color32(107,105,102,255)),Is.EqualTo(0));
            Assert.That(VirtualObjectLadderLayout.ClassifyLevel(new Color32(255,0,0,255)),Is.EqualTo(0),"赤はどの段の色でもない");
            Assert.That(VirtualObjectLadderLayout.ClassifyLevel(new Color32(255,255,0,255)),Is.EqualTo(0),"黄はどの段の色でもない");
        }

        [Test]
        public void CountLevelsAndDominantLevel_ReadAnImage(){
            var pixels=new Color32[100];
            for(int i=0;i<100;i++){pixels[i]=new Color32(0,0,0,255);}
            for(int i=0;i<30;i++){pixels[i]=VirtualObjectLadderLayout.LevelColors[2];}
            for(int i=30;i<35;i++){pixels[i]=VirtualObjectLadderLayout.LevelColors[1];}
            int[] counts=VirtualObjectLadderLayout.CountLevels(pixels);
            Assert.That(counts,Is.EqualTo(new[]{65,5,30,0}));
            Assert.That(VirtualObjectLadderLayout.DominantLevel(counts,10),Is.EqualTo(2));
            Assert.That(VirtualObjectLadderLayout.DominantLevel(counts,40),Is.EqualTo(0),"最小の画素数に満たなければ 0");
            Assert.That(VirtualObjectLadderLayout.CountLevels(null),Is.EqualTo(new[]{0,0,0,0}));
        }

        // ---- 行の整形 ----

        [Test]
        public void FormatRow_ShowsPendingPreparationAndFailure(){
            string waiting=VirtualObjectLadderLayout.FormatRow("GameObject",250.4,2,2,1,false,3,null,1200,4096);
            StringAssert.Contains("GameObject",waiting);
            StringAssert.Contains("250px",waiting);
            StringAssert.Contains("準備待ち",waiting,"望む段が描く段より高く、準備が済んでいない");
            string ready=VirtualObjectLadderLayout.FormatRow("GameObject",250.4,2,2,1,true,3,null,1200,4096);
            StringAssert.Contains("上がる",ready);
            StringAssert.DoesNotContain("準備待ち",ready);
            string settled=VirtualObjectLadderLayout.FormatRow("GameObject",250.4,2,2,2,true,3,null,1200,4096);
            StringAssert.DoesNotContain("上がる",settled);
            StringAssert.Contains("失敗: 理由",VirtualObjectLadderLayout.FormatRow("Fail Closed",10,0,0,0,true,0,"理由",0,0));
        }

        // ---- プロシージャルな球 ----

        [Test]
        public void SphereMeshStepper_SplitsTheWorkIntoBudgetedStepsAndFinishesWithTheExpectedTriangles(){
            foreach((int lon,int lat) in new[]{(8,4),(24,12),(64,32)}){
                var stepper=new SphereMeshStepper(lon,lat,1f);
                var buffer=new ProceduralMeshBuffer();
                int steps=0;bool done=false;
                while(!done&&steps<1000){
                    int before=buffer.TriangleCount;
                    done=stepper.Step(buffer,VirtualObjectLadderDemo.ProceduralTrianglesPerPrepare);
                    Assert.That(buffer.TriangleCount-before,Is.LessThanOrEqualTo(VirtualObjectLadderDemo.ProceduralTrianglesPerPrepare),"1 回の予算を超えない");
                    steps++;
                }
                Assert.That(done,Is.True);
                Assert.That(buffer.TriangleCount,Is.EqualTo(stepper.TotalTriangles));
                Assert.That(VirtualObjectLadderDemo.ProceduralTrianglesPerPrepare,Is.GreaterThanOrEqualTo(stepper.TrianglesPerBand),"予算は 1 帯より大きい");
                if(lon==64){Assert.That(steps,Is.GreaterThan(10),"細かい球は何フレームにも分かれる");}
                foreach(int index in buffer.Indices){Assert.That(index,Is.InRange(0,buffer.Vertices.Count-1));}
                Assert.That(stepper.Step(buffer,0),Is.True,"終わった後に呼んでも何も足さない");
                Assert.That(buffer.TriangleCount,Is.EqualTo(stepper.TotalTriangles));
            }
        }

        [Test]
        public void SphereMeshStepper_BuildsAClosedSphereOfTheRequestedRadiusWithOutwardFaces(){
            var stepper=new SphereMeshStepper(24,12,2.5f);
            var buffer=new ProceduralMeshBuffer();
            while(!stepper.Step(buffer,1000)){}
            foreach(Vector3 v in buffer.Vertices){Assert.That(v.magnitude,Is.EqualTo(2.5f).Within(1e-4f));}
            // Unity が巻き順から求める法線（RecalculateNormals）が、球の外向きを向く
            var mesh=new Mesh();this.created.Add(mesh);
            mesh.SetVertices(buffer.Vertices);mesh.SetIndices(buffer.Indices,MeshTopology.Triangles,0);
            mesh.RecalculateNormals();
            Vector3[] normals=mesh.normals;
            int outward=0,total=0;
            for(int i=0;i<buffer.Vertices.Count;i++){
                // 極の頂点は退化した三角形を含み、法線が不安定なので除く
                if(Mathf.Abs(buffer.Vertices[i].y)>2.49f){continue;}
                total++;
                if(Vector3.Dot(normals[i],buffer.Vertices[i].normalized)>0.5f){outward++;}
            }
            Assert.That(outward,Is.EqualTo(total),"巻き順は外向き（Unity の表）");
        }

        [Test]
        public void ProceduralMeshRepresentation_BecomesReadyOverSeveralPreparesAndTheLimitFailsClosed(){
            var stepper=new SphereMeshStepper(64,32,1f);
            var ok=new ProceduralMeshRepresentation(stepper.Step,null,null,VirtualObjectLadderDemo.ProceduralTrianglesPerPrepare,stepper.TotalTriangles+VirtualObjectLadderDemo.ProceduralTrianglesPerPrepare,64L*1024*1024);
            int prepares=0;
            while(!ok.IsReady&&prepares<200){ok.Prepare();prepares++;}
            Assert.That(ok.IsReady,Is.True);
            Assert.That(prepares,Is.GreaterThan(8),"何回かの準備に分かれる");
            Assert.That(ok.TriangleCount,Is.EqualTo(stepper.TotalTriangles));
            ok.Release();
            var small=new ProceduralMeshRepresentation(new SphereMeshStepper(64,32,1f).Step,null,null,VirtualObjectLadderDemo.ProceduralTrianglesPerPrepare,500,64L*1024*1024);
            for(int i=0;i<50;i++){small.Prepare();}
            Assert.That(small.IsReady,Is.False);
            Assert.That(small.Failure,Is.Not.Null,"上限を超えたら準備できた状態にならず、理由が残る");
        }

        // ---- Fail Closed の確認用の表現と、遅れて生成する供給元 ----

        [Test]
        public void FlakyRepresentation_FailsShowOnlyWhileAsked_AndTheControllerKeepsTheCurrentLevel(){
            var flaky=new FlakyRepresentation(new Recorder());
            var selector=new VirtualObjectSelector(VirtualObjectLadderLayout.EnterPixels,VirtualObjectLadderLayout.Hysteresis);
            var controller=new VirtualObjectController(selector,new IVirtualRepresentation[]{null,new Recorder(),flaky,new Recorder()});
            controller.Tick(100);   // 段 1（理想は 1）
            Assert.That(controller.Level,Is.EqualTo(1));
            flaky.FailShow=true;
            controller.Tick(300);   // 段 2 を望む。Show が失敗する
            Assert.That(controller.Level,Is.EqualTo(1),"失敗中は今の段のまま");
            Assert.That(controller.LastFailure,Is.Not.Null);
            Assert.That(flaky.IsShown,Is.False);
            controller.Tick(300);
            Assert.That(controller.Level,Is.EqualTo(1));
            flaky.FailShow=false;
            controller.Tick(300);
            Assert.That(controller.Level,Is.EqualTo(2),"直れば上がる");
            Assert.That(controller.LastFailure,Is.Null);
            Assert.That(flaky.IsShown,Is.True);
        }

        [Test]
        public void DelayedGameObjectSource_ReturnsTheInstanceOnlyAfterTheDelay(){
            int delay=0;
            var source=new DelayedGameObjectSource(()=>this.NewObject("delayed"),()=>delay);
            Assert.That(source.TryTake(out GameObject none),Is.False,"Begin の前は何も返さない");
            source.Begin();
            Assert.That(source.TryTake(out GameObject first),Is.True,"遅れ 0 ならすぐ返す");
            Assert.That(first,Is.Not.Null);
            delay=5;
            source.Begin();
            Assert.That(source.TryTake(out GameObject waiting),Is.False,"遅れが残っている間は返さない（Edit Mode ではフレームが進まない）");
            Assert.That(waiting,Is.Null);
            source.Cancel();
            Assert.That(source.TryTake(out GameObject cancelled),Is.False);
        }

        private GameObject NewObject(string name){
            var made=new GameObject(name);
            this.created.Add(made);
            return made;
        }

        /// <summary>準備と Show を数えるだけの表現。</summary>
        private sealed class Recorder:IVirtualRepresentation{
            private bool ready,shown;
            public bool IsReady=>this.ready;
            public bool IsShown=>this.shown;
            public int TriangleCount=>0;
            public long ByteCount=>0;
            public void Prepare(){this.ready=true;}
            public void Show(){if(!this.ready){throw new InvalidOperationException();}this.shown=true;}
            public void Hide(){this.shown=false;}
        }
    }
}
