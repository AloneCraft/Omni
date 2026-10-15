using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 都市の屋根の詳細（AsteriaCityDetailKit・AsteriaCityModel.BuildTileDetail）が、決定論で、屋根の上に収まり、
    /// 三角形の向きが法線と合い、区画の大きさの予算に収まることと、区画を作る高さの条件（IsNearAltitude）がヒステリシスを持つことを確かめます。
    /// </summary>
    public sealed class AsteriaCityDetailTests{
        private static Vector3[] Roof(float size,float y){
            float h=size*0.5f;
            return new[]{new Vector3(-h,y,-h),new Vector3(h,y,-h),new Vector3(h,y,h),new Vector3(-h,y,h)};
        }

        private static (Vector3[] vertices,int[] triangles,Vector3[] normals) Build(Vector3[] top,long seed,float height,Func<Vector3,bool> covered,out int equipment){
            var kit=new AsteriaMeshKit();
            equipment=AsteriaCityDetailKit.Roof(kit,top,seed,height,covered);
            Mesh mesh=kit.Build("test",0);
            try{return (mesh.vertices,mesh.triangles,mesh.normals);}
            finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        [Test]
        public void RoofDetailStaysOnTheRoofAndCarriesPlausibleCounts(){
            Vector3[] top=Roof(30,100);
            var (vertices,triangles,_)=Build(top,12345,60,null,out int equipment);
            Assert.That(equipment,Is.EqualTo(Mathf.Clamp(Mathf.FloorToInt(900f/AsteriaCityDetailKit.AreaPerEquipment),0,AsteriaCityDetailKit.MaximumEquipment)));
            Assert.That(vertices.Length,Is.GreaterThan(100));
            Assert.That(triangles.Length/3,Is.LessThan(2000),"屋根 1 枚の三角形の予算");
            float edge=15+AsteriaCityDetailKit.CorniceOut+1e-3f;
            foreach(Vector3 v in vertices){
                Assert.That(Mathf.Abs(v.x),Is.LessThanOrEqualTo(edge));
                Assert.That(Mathf.Abs(v.z),Is.LessThanOrEqualTo(edge));
                Assert.That(v.y,Is.GreaterThanOrEqualTo(100-AsteriaCityDetailKit.CorniceDrop-AsteriaCityDetailKit.CorniceHeight-1e-3f),"庇は屋根の少し下まで");
                Assert.That(v.y,Is.LessThanOrEqualTo(100+AsteriaCityDetailKit.EquipmentHeightMax+1e-3f),"高さ 60 m の建物にマストは無い");
            }
        }

        [Test]
        public void SameSeedGivesTheSameShapeAndDifferentSeedsDiffer(){
            Vector3[] top=Roof(40,50);
            var a=Build(top,7,50,null,out _);
            var b=Build(top,7,50,null,out _);
            Assert.That(b.vertices,Is.EqualTo(a.vertices));
            Assert.That(b.triangles,Is.EqualTo(a.triangles));
            var c=Build(top,8,50,null,out _);
            Assert.That(c.vertices,Is.Not.EqualTo(a.vertices),"鍵が違えば設備の位置が違う");
        }

        /// <summary>covered が全て true（屋根が別の高い箱に覆われている）なら、設備もマストも置かない。パラペットと庇は縁なので残る。</summary>
        [Test]
        public void CoveredRoofHasNoEquipmentOrMast(){
            Vector3[] top=Roof(40,200);
            var (vertices,_,_)=Build(top,99,200,_=>true,out int equipment);
            Assert.That(equipment,Is.EqualTo(0));
            foreach(Vector3 v in vertices){Assert.That(v.y,Is.LessThanOrEqualTo(200+AsteriaCityDetailKit.ParapetHeight+1e-3f),"設備もマストもない");}
            Assert.That(vertices.Length,Is.GreaterThan(0),"パラペットと庇は縁にある");
        }

        [Test]
        public void TallBuildingsMayCarryAMast(){
            Vector3[] top=Roof(30,300);
            int withMast=0;
            for(long seed=0;seed<40;seed++){
                var (vertices,_,_)=Build(top,seed,300,null,out _);
                float max=float.MinValue;
                foreach(Vector3 v in vertices){max=Mathf.Max(max,v.y);}
                if(max>300+AsteriaCityDetailKit.EquipmentHeightMax+0.5f){withMast++;}
                Assert.That(max,Is.LessThanOrEqualTo(300+AsteriaCityDetailKit.MastHeightMax+1e-3f));
            }
            Assert.That(withMast,Is.InRange(5,35),"約半分の建物にマストがある");
        }

        /// <summary>
        /// 縁のすぐ外が同じ高さの別の箱の中（棟の継ぎ目）なら、そこにはパラペットも庇も作らない。
        /// 一辺だけが接する 40 m の屋根（+X 側の辺の外が別の箱）では、+X 側の縁に壁ができない（頂点が x = +20 の付近（角の手前の |z| < 18）の高さ 0.5 m 以上に無い。角では隣の辺のパラペットが残る）。
        /// </summary>
        [Test]
        public void AbuttingEdgesGetNoParapet(){
            Vector3[] top=Roof(40,100);
            // 縁（x = 20）のすぐ外（x が 20 より大きい）にある点は、別の同じ高さの箱の中
            Func<Vector3,bool> neighbor=p=>p.x>20f&&Mathf.Abs(p.z)<=20f;
            int Open=EdgeTriangles(top,null);
            int Shared=EdgeTriangles(top,neighbor);
            Assert.That(Open,Is.GreaterThan(0),"接していなければ +X 側の縁にパラペットがある");
            Assert.That(Shared,Is.EqualTo(0),"接している縁にはパラペットが無い");
        }

        /// <summary>+X 側の縁（x が 19.5 より大きく、縁の中ほど |z| &lt; 10）の屋根の上（高さ 100.5 より上）にある三角形の数。角の隣の辺のパラペットは数えない。</summary>
        private static int EdgeTriangles(Vector3[] top,Func<Vector3,bool> abutting){
            var kit=new AsteriaMeshKit();
            AsteriaCityDetailKit.Roof(kit,top,3,60,null,abutting);
            Mesh mesh=kit.Build("test",0);
            try{
                Vector3[] v=mesh.vertices;int[] idx=mesh.triangles;
                int n=0;
                for(int i=0;i<idx.Length;i+=3){
                    Vector3 c=(v[idx[i]]+v[idx[i+1]]+v[idx[i+2]])/3f;
                    if(c.x>19.5f&&Mathf.Abs(c.z)<10f&&c.y>100.5f){n++;}
                }
                return n;
            }finally{UnityEngine.Object.DestroyImmediate(mesh);}
        }

        /// <summary>設備は屋根の縁のパラペットの内側（厚さ 0.4 m）に食い込まない: 余白が、設備の半分の最大 + パラペットの厚さ以上。</summary>
        [Test]
        public void EquipmentMarginKeepsClearOfTheParapet(){
            Assert.That(AsteriaCityDetailKit.EquipmentMargin,Is.GreaterThanOrEqualTo(AsteriaCityDetailKit.EquipmentHalfMax+AsteriaCityDetailKit.ParapetThickness));
        }

        [Test]
        public void TinyRoofsGetNothing(){
            var (vertices,_,_)=Build(Roof(1.0f,10),1,10,null,out int equipment);
            Assert.That(vertices.Length,Is.EqualTo(0));
            Assert.That(equipment,Is.EqualTo(0));
        }

        /// <summary>面積があり、表の向きが頂点の法線と合う。</summary>
        [Test]
        public void TrianglesAreNonDegenerateAndFaceTheirNormals(){
            var (v,idx,n)=Build(Roof(36,120),5,150,null,out _);
            int degenerate=0,inverted=0;
            for(int i=0;i<idx.Length;i+=3){
                Vector3 a=v[idx[i]],b=v[idx[i+1]],c=v[idx[i+2]];
                Vector3 face=Vector3.Cross(b-a,c-a);
                if(face.sqrMagnitude<1e-8f){degenerate++;continue;}
                if(Vector3.Dot(face,n[idx[i]]+n[idx[i+1]]+n[idx[i+2]])<=0){inverted++;}
            }
            Assert.That(degenerate,Is.EqualTo(0));
            Assert.That(inverted,Is.EqualTo(0));
        }

        [Test]
        public void RoofRejectsBadArguments(){
            Assert.Throws<ArgumentNullException>(()=>AsteriaCityDetailKit.Roof(null,Roof(10,0),1,10,null));
            Assert.Throws<ArgumentException>(()=>AsteriaCityDetailKit.Roof(new AsteriaMeshKit(),new Vector3[3],1,10,null));
        }

        /// <summary>
        /// 区画を作る高さの条件: 作る側は上限（30 km × 視野の倍率）まで、いったん作ったあとは上限の 1.1 倍まで保つ。境の付近で上下しても、作り直しを繰り返さない。
        /// </summary>
        [Test]
        public void NearAltitudeGateHasHysteresis(){
            const double limit=30000;
            Assert.That(AsteriaCity.IsNearAltitude(false,limit,limit),Is.True,"上限ちょうどは作る");
            Assert.That(AsteriaCity.IsNearAltitude(false,limit+1,limit),Is.False);
            Assert.That(AsteriaCity.IsNearAltitude(true,limit*AsteriaCity.ReleaseAltitudeFactor-1,limit),Is.True,"作ったあとは 1.1 倍まで保つ");
            Assert.That(AsteriaCity.IsNearAltitude(true,limit*AsteriaCity.ReleaseAltitudeFactor+1,limit),Is.False);
            // 境の付近を上下しても、状態は 1 回しか変わらない
            bool near=true;int changes=0;
            for(int i=0;i<2000;i++){
                double altitude=limit*(1.0+0.08*Math.Sin(i*0.37));
                bool next=AsteriaCity.IsNearAltitude(near,altitude,limit);
                if(next!=near){changes++;near=next;}
            }
            Assert.That(changes,Is.EqualTo(0),"1.08 倍までの上下では片付けない");
            // 上限と 1.1 倍の間（1.01〜1.09 倍）の上下: 作った状態は保たれ、作っていない状態は作らないまま（境で行き来しない）
            foreach(bool start in new[]{true,false}){
                near=start;changes=0;
                for(int i=0;i<2000;i++){
                    double altitude=limit*(1.05+0.04*Math.Sin(i*0.37));
                    bool next=AsteriaCity.IsNearAltitude(near,altitude,limit);
                    if(next!=near){changes++;near=next;}
                }
                Assert.That(changes,Is.EqualTo(0),"開始が "+start+" のとき、帯の中の上下で状態は変わらない");
            }
        }

        /// <summary>
        /// 名所の塔のある区画の詳細: 空でなく、三角形が予算（区画 1 つで 12 万）に収まり、頂点は基本の区画の範囲（高さのマスト分と庇の分だけ広げた）の中にあり、
        /// 同じ区画は同じメッシュになる（決定論）。
        /// </summary>
        [Test]
        public void HeroTileDetailIsDeterministicAndWithinTheBaseTile(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            var layout=new AsteriaLayout(world);
            AsteriaNode demo=world.Node("city","plan","demo");
            double[] center=demo.Numbers("center");
            double size=demo.Number("size")+2*demo.Number("margin");
            var model=new AsteriaCityModel(world,new AsteriaHeightSource(world,layout),new CityPoint(center[0],center[1]),size);
            Assert.That(model.TryNearestBuildingTile(model.Environment.Hero.X,model.Environment.Hero.Y,AsteriaCity.DetailMinimumBuildings,out int ix,out int iy),Is.True,"建物の多い区画がある");
            Mesh detail=model.BuildTileDetail(ix,iy,out _).Build("detail",0);
            Mesh again=model.BuildTileDetail(ix,iy,out _).Build("detail2",0);
            Mesh baseMesh=model.BuildTile(ix,iy,out _).Build("base",0);
            try{
                Assert.That(detail.vertexCount,Is.GreaterThan(1000),"名所の塔の区画には建物がある");
                int triangles=(int)(detail.GetIndexCount(0)/3);
                TestContext.WriteLine($"都市の詳細: 頂点 {detail.vertexCount}、三角形 {triangles}（基本の区画は頂点 {baseMesh.vertexCount}、三角形 {baseMesh.GetIndexCount(0)/3}）");
                Assert.That(triangles,Is.LessThan(120000),"区画 1 つの三角形の予算");
                Assert.That(again.vertices,Is.EqualTo(detail.vertices),"決定論");
                Bounds baseBounds=baseMesh.bounds,detailBounds=detail.bounds;
                float margin=AsteriaCityDetailKit.CorniceOut+AsteriaCityDetailKit.MastHeightMax+AsteriaCityDetailKit.ParapetHeight;
                Assert.That(detailBounds.min.x,Is.GreaterThanOrEqualTo(baseBounds.min.x-margin));
                Assert.That(detailBounds.max.x,Is.LessThanOrEqualTo(baseBounds.max.x+margin));
                Assert.That(detailBounds.min.z,Is.GreaterThanOrEqualTo(baseBounds.min.z-margin));
                Assert.That(detailBounds.max.z,Is.LessThanOrEqualTo(baseBounds.max.z+margin));
                Assert.That(detailBounds.max.y,Is.LessThanOrEqualTo(baseBounds.max.y+margin),"計画の高さより、マストと縁の分しか高くならない");
                Assert.That(detailBounds.min.y,Is.GreaterThan(baseBounds.min.y),"地面の下へは出ない");
            }finally{
                UnityEngine.Object.DestroyImmediate(detail);
                UnityEngine.Object.DestroyImmediate(again);
                UnityEngine.Object.DestroyImmediate(baseMesh);
            }
        }
    }
}
