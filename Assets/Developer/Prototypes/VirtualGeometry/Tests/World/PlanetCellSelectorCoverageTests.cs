using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// 選んだ Cell の集合が、視錐台の中の球面を隙間なく覆うこと(不変条件)。
    /// 目標の画素数を下げる(TargetPixels 1〜4)・pool が小さい(選択の上限が効く)・生成が追いつかない(子が揃わない)のどれでも、
    /// 描かない Cell(黒い穴)を作らず、足りない分は粗い親を描き続ける。
    /// 月(R=1737.4 km)を目の高さ 1.7 m・ピッチ 8°・1280×720 で見る(Moon デモの stand8 と同じ視点)。
    /// </summary>
    public sealed class PlanetCellSelectorCoverageTests{
        private const float Radius=1737400f;
        private const float Height=11000f;
        private const float ProjectionScale=691.6f;
        private const int Width=1280,ScreenHeight=720;

        /// <summary>生成済みの Cell を、制御できる集合で表す(既定は全て生成済み)。bounds は頂点から求めた値のように、Cell を囲む小さな球。</summary>
        private sealed class Residency:IPlanetCellResidency{
            public Func<PlanetCellKey,bool> Ready=key=>true;
            public PlanetCellSelector Selector;
            public int Requests;
            public bool IsReady(in PlanetCellKey key){return this.Ready(key);}
            public void Request(in PlanetCellKey key,float priority){this.Requests++;}
            public void Touch(in PlanetCellKey key){}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
                // 一辺 64 quad の Cell の半対角 + skirt + 球面のたわみ。中心は原点(Cell の中心の地表)。
                float side=this.Selector.QuadArc(key.Level)*PlanetLayerSource.CellQuads;
                offset=default;
                radius=side*0.75f+this.Selector.SkirtDepth(key.Level);
                return true;
            }
        }

        private readonly struct Camera{
            public readonly Vector3 Forward,Right,Up;
            public readonly Plane[] Planes;
            public readonly double Altitude;
            public Camera(float altitude,float pitchDegrees,float yawDegrees,float verticalFov){
                this.Altitude=altitude;
                Quaternion rotation=Quaternion.Euler(pitchDegrees,yawDegrees,0f);
                this.Forward=rotation*Vector3.forward;this.Right=rotation*Vector3.right;this.Up=rotation*Vector3.up;
                Matrix4x4 projection=Matrix4x4.Perspective(verticalFov,(float)Width/ScreenHeight,0.03f,1e8f);
                Matrix4x4 worldToCamera=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(rotation));
                this.Planes=GeometryUtility.CalculateFrustumPlanes(projection*worldToCamera);
            }
        }

        // カメラは惑星のローカル座標の (0,R+altitude,0)。cull 空間はカメラを原点にした、惑星のローカル座標と同じ向きの空間。
        private static PlanetSelectionView View(in Camera camera,PlanetCellSelector selector){
            Assert.That(LogicalVector3.TryFromFloat3(new Vector3(0,0,0),out LogicalVector3 zero),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(Radius,out LogicalScalar radius),Is.True);
            Assert.That(LogicalScalar.TryFromFloat((float)camera.Altitude,out LogicalScalar altitude),Is.True);
            Assert.That(LogicalScalar.TryAdd(in radius,in altitude,out LogicalScalar y),Is.True);
            var local=new LogicalVector3(zero.X,y,zero.Z);
            float scale=(float)ProjectionScale;
            return new PlanetSelectionView(in local,in radius,Matrix4x4.identity,Vector3.zero,1f,camera.Planes,scale,0.03f,false,true);
        }

        private sealed class Result{
            public List<PlanetCellKey> Selected;
            public int Samples,Misses,Deepest;
            public double WorstPixels;
        }

        private static Result Run(float targetPixels,int budget,Func<PlanetCellKey,bool> ready,float altitude,float pitch,float yaw=0f,int maximumLevel=30){
            var selector=new PlanetCellSelector(Radius,Height,PlanetLayerSource.CellQuads,maximumLevel,2f){TargetPixels=targetPixels,Hysteresis=0.1f,MaximumSelectedCells=budget};
            var residency=new Residency{Selector=selector};
            if(ready!=null){residency.Ready=ready;}
            float verticalFov=2f*Mathf.Atan(ScreenHeight*0.5f/ProjectionScale)*Mathf.Rad2Deg;
            var camera=new Camera(altitude,pitch,yaw,verticalFov);
            PlanetSelectionView view=View(in camera,selector);
            var selected=new List<PlanetCellKey>();
            // 同じ視点を数 frame 続ける(前の frame の細分化の履歴を使う)。
            HashSet<PlanetCellKey> history=new HashSet<PlanetCellKey>(),scratch=new HashSet<PlanetCellKey>();
            for(int frame=0;frame<3;frame++){
                selector.Select(in view,residency,history,selected,scratch);
                (history,scratch)=(scratch,history);
            }
            var set=new HashSet<PlanetCellKey>(selected);
            var result=new Result{Selected=selected};
            foreach(PlanetCellKey key in selected){result.Deepest=Math.Max(result.Deepest,key.Level);}
            double tanHalfH=Width*0.5/ProjectionScale,tanHalfV=ScreenHeight*0.5/ProjectionScale;
            int leafLevel=Math.Min(maximumLevel,40);
            for(int j=0;j<90;j++){
                for(int i=0;i<160;i++){
                    double nx=((i+0.5)/160.0*2.0-1.0)*tanHalfH,ny=((j+0.5)/90.0*2.0-1.0)*tanHalfV;
                    Vector3 direction=(camera.Forward+camera.Right*(float)nx+camera.Up*(float)ny).normalized;
                    if(!HitSphere(direction,camera.Altitude,out double hx,out double hy,out double hz)){continue;}
                    result.Samples++;
                    PlanetCellKey leaf=PlanetCellLocator.KeyAt(hx,hy,hz,leafLevel);
                    PlanetCellKey cover=leaf;bool found=set.Contains(cover);
                    while(!found&&cover.Level>0){cover=cover.Parent();found=set.Contains(cover);}
                    if(!found){result.Misses++;}
                }
            }
            return result;
        }

        // カメラ (0,R+altitude,0) からの視線 direction(惑星のローカル座標と同じ向き)と、半径 R の球の交点の単位方向。
        private static bool HitSphere(Vector3 direction,double altitude,out double hx,out double hy,out double hz){
            double r=Radius;
            double oy=r+altitude;
            double dx=direction.x,dy=direction.y,dz=direction.z;
            // |o + t d|² = R²、o=(0,oy,0)、|d|=1: t² + 2 oy dy t + oy² − R² = 0 の小さい方の解。
            double b=oy*dy;
            double c=oy*oy-r*r;
            double discriminant=b*b-c;
            hx=hy=hz=0;
            if(discriminant<0){return false;}
            double t=-b-Math.Sqrt(discriminant);
            if(t<0){return false;}
            double px=t*dx,py=oy+t*dy,pz=t*dz;
            double length=Math.Sqrt(px*px+py*py+pz*pz);
            hx=px/length;hy=py/length;hz=pz/length;
            return true;
        }

        private static string Describe(string name,Result result){
            return name+": selected="+result.Selected.Count+" deepest=L"+result.Deepest+" samples="+result.Samples+" misses="+result.Misses+" ("+(100.0*result.Misses/Math.Max(1,result.Samples)).ToString("0.00")+"%)";
        }

        private static readonly (string name,float altitude,float pitch)[] Poses={("stand8",1.7f,8f),("cm5",0.05f,8f),("look60",1.7f,60f),("crouch15",1.0f,15f)};

        public static IEnumerable<TestCaseData> Targets(){
            foreach(float pixels in new[]{4f,3f,2f,1f,0.75f}){
                foreach(var pose in Poses){
                    yield return new TestCaseData(pixels,pose.altitude,pose.pitch).SetName("Coverage_"+pose.name+"_px"+pixels.ToString("0.##").Replace('.','_'));
                }
            }
        }

        public static IEnumerable<TestCaseData> Budgets(){
            foreach(int budget in new[]{187,614,1800}){
                foreach(float pixels in new[]{4f,2f,0.75f}){
                    foreach(var pose in Poses){
                        yield return new TestCaseData(pixels,budget,pose.altitude,pose.pitch).SetName("CoverageBudget"+budget+"_"+pose.name+"_px"+pixels.ToString("0.##").Replace('.','_'));
                    }
                }
            }
        }

        // 選ぶ Cell の数の上限(pool の 0.2 倍。WebGPU の 935 で 187、3072 で 614)に達しても、足りない分は粗い親を描き続け、穴を作らない。
        [TestCaseSource(nameof(Budgets))]
        public void WhenTheBudgetIsReached_CoarserParentsStayAndNoHoleOpens(float pixels,int budget,float altitude,float pitch){
            Result result=Run(pixels,budget,null,altitude,pitch);
            TestContext.WriteLine(Describe("budget="+budget,result));
            Assert.That(result.Misses,Is.EqualTo(0),Describe("budget="+budget,result));
            // 描画の容量(PlanetCellDrawBudget)は、選びうる Cell の最大数から決める。選択がそれを超えないこと。
            Assert.That(result.Selected.Count,Is.LessThanOrEqualTo(PlanetCellDrawBudget.MaximumSelectableCells(budget)),Describe("budget="+budget,result));
        }

        public static IEnumerable<TestCaseData> Lagging(){
            foreach(int deepest in new[]{12,18,22}){
                foreach(float pixels in new[]{4f,2f,0.75f}){
                    foreach(var pose in Poses){
                        yield return new TestCaseData(pixels,deepest,pose.altitude,pose.pitch).SetName("CoverageReady"+deepest+"_"+pose.name+"_px"+pixels.ToString("0.##").Replace('.','_'));
                    }
                }
            }
        }

        // 生成が追いつかず、ある階層より細かい Cell が(まだ)作れないとき、その上の階層の Cell を描き続け、穴を作らない。
        [TestCaseSource(nameof(Lagging))]
        public void WhenFinerCellsAreNotReady_TheirParentsAreDrawnInstead(float pixels,int deepestReady,float altitude,float pitch){
            Result result=Run(pixels,0,key=>key.Level<=deepestReady,altitude,pitch);
            TestContext.WriteLine(Describe("ready<=L"+deepestReady,result));
            Assert.That(result.Misses,Is.EqualTo(0),Describe("ready<=L"+deepestReady,result));
        }

        [TestCaseSource(nameof(Targets))]
        public void TheSelection_CoversTheVisibleSphere_WithoutAHole(float pixels,float altitude,float pitch){
            Result result=Run(pixels,0,null,altitude,pitch);
            TestContext.WriteLine(Describe("unlimited",result));
            Assert.That(result.Samples,Is.GreaterThan(1000),"前提: 地面が画面に写る");
            Assert.That(result.Misses,Is.EqualTo(0),Describe("unlimited",result));
        }
    }
}
