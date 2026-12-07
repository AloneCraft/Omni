using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 発着台の昇降台（AsteriaElevatorModel と AsteriaLandmarkModel.HeroTowers の発着台。DevelopmentDocs/Plans/AsteriaNightStreet.md「決定案」のエレベーター）の形の契約:
    /// 発着台の中心に開口があり、台がその中を通れる。柱 4 本が地面から発着台の下面まで立ち、柱の頭は発着台の板に隠れる。台の上の高さは発着台の上面にそろう。
    /// </summary>
    public sealed class AsteriaElevatorTests{
        private AsteriaWorld world;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
        }

        /// <summary>上向きの三角形のうち、高さ y の面で (x, z) を覆うものがあるか。</summary>
        private static bool Covered(Vector3[] v,int[] t,float y,float x,float z){
            for(int i=0;i<t.Length;i+=3){
                Vector3 a=v[t[i]],b=v[t[i+1]],c=v[t[i+2]];
                if(Mathf.Abs(a.y-y)>0.01f||Mathf.Abs(b.y-y)>0.01f||Mathf.Abs(c.y-y)>0.01f){continue;}
                float d1=(x-b.x)*(a.z-b.z)-(a.x-b.x)*(z-b.z),d2=(x-c.x)*(b.z-c.z)-(b.x-c.x)*(z-c.z),d3=(x-a.x)*(c.z-a.z)-(c.x-a.x)*(z-a.z);
                bool neg=d1<0||d2<0||d3<0,pos=d1>0||d2>0||d3>0;
                if(!(neg&&pos)){return true;}
            }
            return false;
        }

        /// <summary>発着台の上面は中心の開口（7.1 m 角）を除いて覆われ、開口の中は空いている。開口は台より広く、柱の内側の面より狭い。</summary>
        [Test]
        public void PadHasAnOpeningForThePlatform(){
            float padAlt=(float)this.world.Node("lander","landingPad").Number("altitude");
            float py=AsteriaLandmarkModel.PadNorthOffset(this.world);
            Mesh mesh=AsteriaLandmarkModel.HeroTowers(this.world).Build("ElevatorPadTest",0);
            try{
                Vector3[] v=mesh.vertices;int[] t=mesh.triangles;
                float half=AsteriaElevatorModel.OpeningSize/2;
                Assert.That(Covered(v,t,padAlt,0,py),Is.False,"中心は開いている");
                Assert.That(Covered(v,t,padAlt,half-0.05f,py+half-0.05f),Is.False,"開口の角の内側は開いている");
                Assert.That(Covered(v,t,padAlt,half+0.05f,py),Is.True,"開口の縁の外は板");
                Assert.That(Covered(v,t,padAlt,0,py+10),Is.True,"中心から 10 m は板");
                Assert.That(Covered(v,t,padAlt-AsteriaElevatorModel.PadThickness,0,py+10),Is.True,"下面も板");
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
            Assert.That(AsteriaElevatorModel.OpeningSize,Is.GreaterThan(AsteriaElevatorModel.PlatformSize),"台が開口を通れる");
            Assert.That(AsteriaElevatorModel.OpeningSize-AsteriaElevatorModel.PlatformSize,Is.LessThanOrEqualTo(0.1f+1e-5f),"台の周りの隙間は 5 cm 以下");
            Assert.That(AsteriaElevatorModel.PillarOffset-AsteriaElevatorModel.PillarSize/2,Is.GreaterThan(AsteriaElevatorModel.OpeningSize/2),"柱の頭は板の下に隠れる");
            Assert.That(AsteriaElevatorModel.PillarOffset-AsteriaElevatorModel.PillarSize/2,Is.GreaterThan(AsteriaElevatorModel.PlatformSize/2),"台は柱の間を通れる");
        }

        /// <summary>柱 4 本（x・s = ±4 m）が地面（y = 0）から発着台の下面（900 − 4 m）まで立つ。</summary>
        [Test]
        public void PillarsRunFromTheGroundToThePadUnderside(){
            float padAlt=(float)this.world.Node("lander","landingPad").Number("altitude");
            float py=AsteriaLandmarkModel.PadNorthOffset(this.world);
            Mesh mesh=AsteriaLandmarkModel.HeroTowers(this.world).Build("ElevatorPillarTest",0);
            try{
                Vector3[] v=mesh.vertices;
                foreach(int sx in new[]{-1,1}){
                    foreach(int ss in new[]{-1,1}){
                        float cx=sx*AsteriaElevatorModel.PillarOffset,cz=py+ss*AsteriaElevatorModel.PillarOffset,h=AsteriaElevatorModel.PillarSize/2+1e-3f;
                        float low=float.MaxValue,high=float.MinValue;
                        foreach(Vector3 p in v){
                            if(Mathf.Abs(p.x-cx)<=h&&Mathf.Abs(p.z-cz)<=h){low=Mathf.Min(low,p.y);high=Mathf.Max(high,p.y);}
                        }
                        Assert.That(low,Is.EqualTo(0).Within(1e-3),"柱 ("+sx+","+ss+") の根元");
                        Assert.That(high,Is.EqualTo(padAlt-AsteriaElevatorModel.PadThickness).Within(1e-2),"柱 ("+sx+","+ss+") の頭");
                    }
                }
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
            AsteriaWalkBox[] feet=AsteriaElevatorModel.PillarFootprints();
            Assert.That(feet.Length,Is.EqualTo(4));
            foreach(AsteriaWalkBox b in feet){Assert.That(b.MaxX-b.MinX,Is.EqualTo(AsteriaElevatorModel.PillarSize).Within(1e-6));}
        }

        /// <summary>
        /// 柱は名所の塔の照らし上げ（頂点の UV2.y = −1 の印）を受けない。受けると夜に足元から白く明るく写り、D2 の降下で通りの上を白い太い線が斜めに伸びた。
        /// 柱の頂点の UV2.y は 0（照らさない・暗くしない）、同じ kit の塔の頂点は −1（照らす）のまま。
        /// </summary>
        [Test]
        public void PillarsAreNotFloodlitLikeTheTower(){
            float padAlt=(float)this.world.Node("lander","landingPad").Number("altitude");
            float py=AsteriaLandmarkModel.PadNorthOffset(this.world);
            Mesh mesh=AsteriaLandmarkModel.HeroTowers(this.world).Build("ElevatorPillarFloodTest",0);
            try{
                Vector3[] v=mesh.vertices;
                var extras=new System.Collections.Generic.List<Vector4>();
                mesh.GetUVs(2,extras);
                Assert.That(extras.Count,Is.EqualTo(v.Length));
                float top=padAlt-AsteriaElevatorModel.PadThickness;
                int pillarVertices=0,floodedOthers=0;
                for(int i=0;i<v.Length;i++){
                    bool pillar=Mathf.Abs(Mathf.Abs(v[i].x)-AsteriaElevatorModel.PillarOffset)<=AsteriaElevatorModel.PillarSize/2+1e-3f
                        &&Mathf.Abs(Mathf.Abs(v[i].z-py)-AsteriaElevatorModel.PillarOffset)<=AsteriaElevatorModel.PillarSize/2+1e-3f&&v[i].y<top-1f;
                    if(pillar){pillarVertices++;Assert.That(extras[i].y,Is.EqualTo(0f),"柱の頂点 "+i+" は照らさない");}
                    else if(extras[i].y==-1f){floodedOthers++;}
                }
                Assert.That(pillarVertices,Is.GreaterThanOrEqualTo(4*24),"柱 4 本の頂点（箱 1 つ 24 頂点）");
                Assert.That(floodedOthers,Is.GreaterThan(0),"塔は照らし上げのまま");
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>台の上の高さ: 発着台の上面（地表の丸みで 226² / 2R 下がる）から原点 O の Site の高さを引いた値（約 899.95 m）。目の高さから台の高さへの写像は両端で止まる。</summary>
        [Test]
        public void PlatformHeightsMatchThePadTopAndTheFloor(){
            AsteriaStreetFrame frame=AsteriaWalkTests.RealFrame(this.world,out _);
            double padAlt=this.world.Node("lander","landingPad").Number("altitude");
            double top=AsteriaElevatorModel.TopHeight(padAlt,frame.SiteZ,this.world.PlanetRadius,frame.SiteY);
            Assert.That(top,Is.EqualTo(padAlt-AsteriaStreetFrame.FloorLift).Within(1e-3));
            Mesh mesh=AsteriaLandmarkModel.HeroTowers(this.world).Build("ElevatorTopTest",this.world.PlanetRadius);
            try{
                // 開口の縁のすぐ外の上面の頂点の高さ（Site の局所）が、台の上の高さ + 原点 O の高さと一致する
                float best=float.MaxValue,y=0;
                foreach(Vector3 p in mesh.vertices){
                    float d=Mathf.Abs(p.x-AsteriaElevatorModel.OpeningSize/2)+Mathf.Abs(p.z-(float)frame.SiteZ);
                    if(d<best&&p.y>padAlt-1){best=d;y=p.y;}
                }
                Assert.That(best,Is.LessThan(0.01f));
                Assert.That(y,Is.EqualTo(top+frame.SiteY).Within(2e-3),"台の上面は発着台の上面と同じ高さ");
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
            Assert.That(AsteriaElevatorModel.PlatformHeightForEye(top+10,top),Is.EqualTo(top));
            Assert.That(AsteriaElevatorModel.PlatformHeightForEye(450+1.7,top),Is.EqualTo(450).Within(1e-9));
            Assert.That(AsteriaElevatorModel.PlatformHeightForEye(1.7,top),Is.EqualTo(AsteriaElevatorModel.BottomClearance));
        }
    }
}
