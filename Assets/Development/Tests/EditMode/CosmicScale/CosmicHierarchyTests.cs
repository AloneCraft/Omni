using System;
using System.Linq;
using NUnit.Framework;
using Omni.CosmicScale.Editor;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// CosmicHierarchy（入れ子の階層の Scene）の外から見える性質を固定します: 座標系（IAU の定義と向き）、階層（各段が上の段の子）、
    /// 軌道（月・地球・太陽の距離が公表値の範囲）、Logical の位置の合成（親 + 相対位置が厳密）、入れ子の見た目（子が親の境界の内側）、
    /// カメラの台本（決定的、天体の中へ入らない、レンズの場面で太陽がブラックホールの真後ろ）、文言（日英・英語は ASCII）。
    /// </summary>
    public sealed class CosmicHierarchyTests{
        private static readonly double J2026=CosmicOrbit.SecondsSinceJ2000(new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc));

        private static double AngleDegrees(CosmicVector a,CosmicVector b)=>Math.Acos(Math.Clamp(CosmicVector.Dot(a.Normalized,b.Normalized),-1,1))*180/Math.PI;

        [Test]
        public void FramesFollowPublishedDefinitions(){
            // 北銀極（赤道座標 α=192.85948°, δ=27.12825°）と銀河中心の方向（α≈266.405°, δ≈-28.936°）。
            CosmicMatrix3 equatorialFromGalactic=CosmicFrames.GalacticFromEquatorial.Transposed;
            Assert.That(AngleDegrees(equatorialFromGalactic.Transform(new CosmicVector(0,0,1)),CosmicFrames.Equatorial(192.85948,27.12825)),Is.LessThan(1e-4));
            Assert.That(AngleDegrees(equatorialFromGalactic.Transform(new CosmicVector(1,0,0)),CosmicFrames.Equatorial(266.40500,-28.93617)),Is.LessThan(1e-3));
            // 黄道と銀河面の傾き（約 60.2°）。
            CosmicVector eclipticNorth=CosmicFrames.WorldFromEcliptic.Transform(new CosmicVector(0,0,1));
            CosmicVector galacticNorth=CosmicFrames.WorldFromGalactic.Transform(new CosmicVector(0,0,1));
            Assert.That(AngleDegrees(eclipticNorth,galacticNorth),Is.EqualTo(60.19).Within(0.05));
            // 北超銀河極は銀河座標 (l=47.37°, b=+6.32°)。
            CosmicVector supergalacticNorth=CosmicFrames.WorldFromSupergalactic.Transform(new CosmicVector(0,0,1));
            Assert.That(AngleDegrees(supergalacticNorth,CosmicFrames.WorldFromGalactic.Transform(CosmicFrames.Galactic(47.37,6.32))),Is.LessThan(1e-6));
            // ワールドは左手系: 右手系の (e1, e2, e3) は成分の外積で e1 × e2 = -e3。鏡像にしていない。
            CosmicMatrix3 w=CosmicFrames.WorldFromGalactic;
            Assert.That((CosmicVector.Cross(w.C0,w.C1)+w.C2).Length,Is.LessThan(1e-12));
            Assert.That(AngleDegrees(galacticNorth,CosmicFrames.SkyGalacticNorth),Is.LessThan(1e-9));
        }

        [Test]
        public void EveryLevelIsAChildOfTheNextLevel(){
            Assert.That(CosmicHierarchyCatalog.All[0].ParentId,Is.Null);
            for(int i=0;i<CosmicHierarchyCatalog.Count;i++){
                int parent=CosmicHierarchyCatalog.ParentIndex(i);
                Assert.That(parent,Is.LessThan(i),CosmicHierarchyCatalog.All[i].Id);
            }
            string[] expected={"Moon","Earth","Sun","MilkyWay","LocalGroup","VirgoSC","Laniakea","PiscesCetus","ObservableUniverse"};
            for(int level=0;level<CosmicHierarchyCatalog.LevelCount;level++){
                int index=CosmicHierarchyCatalog.LevelNode(level);
                Assert.That(CosmicHierarchyCatalog.All[index].Id,Is.EqualTo(expected[level]));
                if(level+1<CosmicHierarchyCatalog.LevelCount){
                    Assert.That(CosmicHierarchyCatalog.All[index].ParentId,Is.EqualTo(expected[level+1]),"段 "+level+" の親");
                }
            }
            Assert.That(CosmicHierarchyModel.StateCount,Is.LessThanOrEqualTo(CosmicScaleDirector.MaxBodies));
            // 恒星の枠は型ごとに 1 つ（Classes の先頭が恒星の型）で、型ごとの見た目がある。
            Assert.That(CosmicFlybyModel.Classes.Take(CosmicFlybyModel.StarSlots).All(c=>c.Kind==CosmicFlybyKind.Star),Is.True);
            Assert.That(CosmicFlybyModel.Classes.Skip(CosmicFlybyModel.StarSlots).All(c=>c.Kind!=CosmicFlybyKind.Star),Is.True);
            foreach(CosmicFlybyClass star in CosmicFlybyModel.Classes.Take(CosmicFlybyModel.StarSlots)){
                Assert.That(CosmicHierarchySceneBuilder.FlybyStarLook(star.Id).Shader,Is.EqualTo(CosmicShaderKind.Star),star.Id);
                Assert.That(CosmicFlybyModel.StarDiskPixels(star,1e6),Is.LessThanOrEqualTo(CosmicFlybyModel.StarDiskMaxPixels));
                Assert.That(CosmicFlybyModel.StarDiskPixels(star,0),Is.EqualTo(CosmicFlybyModel.StarDiskMinPixels));
            }
        }

        [Test]
        public void OrbitsStayWithinPublishedDistances(){
            CosmicHierarchyModel model=CosmicHierarchyModel.Default;
            int moon=CosmicHierarchyCatalog.IndexOf("Moon"),earth=CosmicHierarchyCatalog.IndexOf("Earth"),sun=CosmicHierarchyCatalog.IndexOf("Sun");
            for(int day=0;day<400;day+=7){
                double t=J2026+day*86400.0;
                double moonDistance=model.LocalPosition(moon,t).Length/1000;
                Assert.That(moonDistance,Is.InRange(362000,407000),"月 "+day);
                double earthDistance=model.LocalPosition(earth,t).Length/CosmicOrbit.AstronomicalUnit;
                Assert.That(earthDistance,Is.InRange(0.983,1.017),"地球 "+day);
            }
            // 近日点（2026-01-03 頃）。
            double perihelion=model.LocalPosition(earth,CosmicOrbit.SecondsSinceJ2000(new DateTime(2026,1,3,17,0,0,DateTimeKind.Utc))).Length/CosmicOrbit.AstronomicalUnit;
            Assert.That(perihelion,Is.EqualTo(0.98330).Within(0.0003));
            // 太陽と いて座A* の距離は R0、円盤からの高さは z⊙。
            for(double t=J2026;t<J2026+3e15;t+=7e14){
                Assert.That(model.LocalPosition(sun,t).Length/CosmicHierarchyCatalog.GalacticCenterDistance,Is.EqualTo(1).Within(1e-6));
                Assert.That(CosmicVector.Dot(model.LocalPosition(sun,t),model.GalacticNormal)/CosmicHierarchyCatalog.SunHeight,Is.EqualTo(1).Within(1e-6));
            }
        }

        /// <summary>月の満ち欠けが実際の暦と合う（2026-01-03 10:03 UTC が満月、2026-01-18 19:52 UTC が新月）。平均要素なので許容は 10°。</summary>
        [Test]
        public void MoonPhaseMatchesTheCalendar(){
            CosmicHierarchyModel model=CosmicHierarchyModel.Default;
            int moon=CosmicHierarchyCatalog.IndexOf("Moon");
            double full=CosmicOrbit.SecondsSinceJ2000(new DateTime(2026,1,3,10,3,0,DateTimeKind.Utc));
            double newMoon=CosmicOrbit.SecondsSinceJ2000(new DateTime(2026,1,18,19,52,0,DateTimeKind.Utc));
            Assert.That(AngleDegrees(model.LocalPosition(moon,full),model.SunDirectionFromEarth(full)),Is.EqualTo(180).Within(10));
            Assert.That(AngleDegrees(model.LocalPosition(moon,newMoon),model.SunDirectionFromEarth(newMoon)),Is.EqualTo(0).Within(10));
        }

        [Test]
        public void WorldPositionIsExactlyParentPlusLocal(){
            CosmicHierarchyModel model=CosmicHierarchyModel.Default;
            var world=new L.Vector3[CosmicHierarchyCatalog.Count];
            foreach(double t in new[]{J2026,J2026+1e7,J2026+3e14}){
                model.WorldPositions(t,world);
                for(int i=0;i<world.Length;i++){
                    int parent=model.Parent(i);
                    L.Vector3 local=CosmicMath.Vector(model.LocalPosition(i,t));
                    L.Vector3 expected=parent<0?local:CosmicMath.Add(world[parent],local);
                    Assert.That(world[i],Is.EqualTo(expected),CosmicHierarchyCatalog.All[i].Id);
                    Assert.That(model.WorldPosition(i,t),Is.EqualTo(world[i]),CosmicHierarchyCatalog.All[i].Id);
                }
                // 観測可能な宇宙の中心は観測者（J2000 の太陽の位置）の近く。
                Assert.That(CosmicMath.Difference(world[CosmicHierarchyCatalog.IndexOf("Sun")],world[0]).Length,Is.LessThan(3e21));
            }
        }

        /// <summary>入れ子の見た目: 各段の中心が親の境界（殻・体積の外形）の内側にある。</summary>
        [Test]
        public void ChildrenLieInsideTheirParentsBoundary(){
            CosmicHierarchyModel model=CosmicHierarchyModel.Default;
            var world=new L.Vector3[CosmicHierarchyCatalog.Count];
            model.WorldPositions(J2026,world);
            CosmicVector At(string id)=>CosmicMath.Read(world[CosmicHierarchyCatalog.IndexOf(id)]);
            bool Inside(string child,int shell){
                CosmicShellPlacement s=model.Shell(shell);
                CosmicVector d=At(child)-At(s.NodeId);
                // 楕円体の軸の向き（物体の X, Y, Z）へ射影します。
                CosmicVector x=s.Rotation.Rotate(new CosmicVector(1,0,0)),y=s.Rotation.Rotate(new CosmicVector(0,1,0)),z=s.Rotation.Rotate(new CosmicVector(0,0,1));
                double a=CosmicVector.Dot(d,x)/s.Axes.X,b=CosmicVector.Dot(d,y)/s.Axes.Y,c=CosmicVector.Dot(d,z)/s.Axes.Z;
                return a*a+b*b+c*c<1;
            }
            Assert.That((At("Sun")-At("MilkyWay")).Length,Is.LessThan(CosmicHierarchyCatalog.Find("MilkyWay").Radius));
            Assert.That(Inside("MilkyWay",0),Is.True,"天の川 ⊂ 局所銀河群");
            Assert.That(Inside("M31",0),Is.True,"アンドロメダ ⊂ 局所銀河群");
            Assert.That(Inside("LocalGroup",1),Is.True,"局所銀河群 ⊂ おとめ座超銀河団");
            Assert.That(Inside("VirgoSC",2),Is.True,"おとめ座超銀河団 ⊂ ラニアケア");
            Assert.That(Inside("Laniakea",3),Is.True,"ラニアケア ⊂ 複合体");
            Assert.That((At("PiscesCetus")-At("ObservableUniverse")).Length,Is.LessThan(CosmicHierarchyCatalog.Find("ObservableUniverse").Radius));
        }

        [Test]
        public void LookRotationMatchesUnity(){
            var random=new System.Random(7);
            for(int i=0;i<20;i++){
                var f=new CosmicVector(random.NextDouble()-0.5,random.NextDouble()-0.5,random.NextDouble()-0.5);
                var u=new CosmicVector(random.NextDouble()-0.5,random.NextDouble()-0.5,random.NextDouble()-0.5);
                Quaternion expected=Quaternion.LookRotation(f.ToVector3(),u.ToVector3());
                Quaternion actual=CosmicHierarchyShot.Look(f,u).ToUnity();
                Assert.That(Quaternion.Angle(expected,actual),Is.LessThan(0.01f),i.ToString());
            }
        }

        [Test]
        public void ShotIsDeterministicAndStaysOutsideOpaqueBodies(){
            CosmicHierarchyModel model=CosmicHierarchyModel.Default;
            var a=new CosmicHierarchyState();var b=new CosmicHierarchyState();
            string[] opaque={"Moon","Earth","Sun"};
            for(double u=0;u<=CosmicHierarchyShot.MaxU+1e-9;u+=0.05){
                CosmicHierarchyShot.Evaluate(model,u,J2026,0,0,a);
                CosmicHierarchyShot.Evaluate(model,u,J2026,0,0,b);
                Assert.That(a.CameraPosition,Is.EqualTo(b.CameraPosition),"u="+u);
                foreach(string id in opaque){
                    int i=CosmicHierarchyCatalog.IndexOf(id);
                    double distance=CosmicMath.Difference(a.CameraPosition,a.World[i]).Length;
                    Assert.That(distance,Is.GreaterThan(CosmicHierarchyCatalog.All[i].Radius*1.05),id+" u="+u);
                }
                Assert.That(a.TimeRate,Is.GreaterThan(0));
            }
        }

        /// <summary>レンズの場面: カメラは いて座A* の太陽と反対側にあり、太陽はブラックホールの真後ろ（視線の中心）。カメラは境界の球の中。</summary>
        [Test]
        public void LensKeyPutsTheSunBehindTheBlackHole(){
            CosmicHierarchyModel model=CosmicHierarchyModel.Default;
            var state=new CosmicHierarchyState();
            CosmicHierarchyShot.Evaluate(model,CosmicHierarchyShot.LensFirstKey,J2026,0,0,state);
            int hole=CosmicHierarchyCatalog.IndexOf("SgrA"),sun=CosmicHierarchyCatalog.IndexOf("Sun");
            CosmicVector forward=state.CameraRotation.Rotate(new CosmicVector(0,0,1));
            Assert.That(AngleDegrees(forward,CosmicMath.Difference(state.World[sun],state.CameraPosition)),Is.LessThan(1e-4));
            Assert.That(AngleDegrees(forward,CosmicMath.Difference(state.World[hole],state.CameraPosition)),Is.LessThan(1e-6));
            double rs=CosmicHierarchyCatalog.All[hole].Radius;
            Assert.That(CosmicMath.Difference(state.CameraPosition,state.World[hole]).Length/rs,Is.EqualTo(CosmicHierarchyShot.LensCameraRs).Within(1e-6));
            Assert.That(CosmicHierarchyShot.LensCameraRs,Is.LessThan(CosmicHierarchySceneBuilder.LensBoundaryRs));
            Assert.That(state.LensActive,Is.True);
            CosmicHierarchyShot.Evaluate(model,1,J2026,0,0,state);
            Assert.That(state.LensActive,Is.False);
        }

        /// <summary>カタログ（BSC5・2MRS を変換したバイナリ）: 件数、シリウスの距離、おとめ座銀河団の方向の銀河の密集。</summary>
        [Test]
        public void CatalogsMatchKnownObjects(){
            var stars=CosmicHierarchyCatalogData.ReadStars(System.IO.File.ReadAllBytes(CosmicHierarchySceneBuilder.StarDataPath));
            var galaxies=CosmicHierarchyCatalogData.ReadGalaxies(System.IO.File.ReadAllBytes(CosmicHierarchySceneBuilder.GalaxyDataPath));
            Assert.That(stars.Length,Is.InRange(9000,9200));
            Assert.That(galaxies.Length,Is.EqualTo(43533));
            var sirius=stars.OrderBy(x=>x.V).First();
            Assert.That(sirius.V,Is.EqualTo(-1.46).Within(0.01));
            Assert.That(CosmicHierarchyCatalogData.Position(sirius).Length/CosmicHierarchyCatalog.LightYear,Is.EqualTo(8.6).Within(0.3));
            var points=CosmicHierarchyCatalogData.GalaxyPoints(galaxies);
            Assert.That(points.Count,Is.GreaterThan(43000));
            CosmicVector virgo=CosmicFrames.Heliocentric(187.70593,12.39112,16.5*CosmicHierarchyCatalog.Megaparsec);
            CosmicVector comparison=CosmicFrames.Heliocentric(10,-40,16.5*CosmicHierarchyCatalog.Megaparsec);
            int Near(CosmicVector center)=>points.Count(q=>(q.Position*CosmicHierarchyCatalogData.GalaxyCloudRadius-center).Length<3*CosmicHierarchyCatalog.Megaparsec);
            Assert.That(Near(virgo),Is.GreaterThan(30));
            Assert.That(Near(comparison),Is.LessThan(5));
            // 物体空間は float の頂点になるので、点群の半径を 1 とする単位で 2 を超えないこと（精度の目安）。
            Assert.That(points.Max(q=>q.Position.Length),Is.LessThan(2.0));
            Assert.That(CosmicHierarchyCatalogData.MilkyWayPoints(2000,7).Count,Is.EqualTo(2000));
            Assert.That(CosmicHierarchyCatalogData.WebPoints(500,11).All(q=>q.Position.Length<=1&&q.Position.Length*CosmicHierarchyCatalogData.WebCloudRadius>=CosmicHierarchyCatalogData.GalaxyCloudRadius*0.999),Is.True);
        }

        /// <summary>銀河以上の段の「中から見る」場面では、カメラがその段の構造の内側にいる（2026-10-03 のユーザー判断: 内側から外へ出る）。</summary>
        [Test]
        public void InsideKeysPutTheCameraInsideTheStructure(){
            CosmicHierarchyModel model=CosmicHierarchyModel.Default;
            var state=new CosmicHierarchyState();
            int checkedKeys=0;
            for(int k=0;k<CosmicHierarchyShot.Keys.Length;k++){
                CosmicHierarchyKey key=CosmicHierarchyShot.Keys[k];
                if(!key.CaptionId.StartsWith("hier.key.in",StringComparison.Ordinal)){continue;}
                CosmicHierarchyShot.Evaluate(model,k,J2026,0,0,state);
                int node=CosmicHierarchyCatalog.LevelNode(key.ParentLevel);
                double distance=CosmicMath.Difference(state.CameraPosition,state.World[node]).Length;
                Assert.That(distance,Is.LessThan(CosmicHierarchyCatalog.All[node].Radius),key.CaptionId);
                checkedKeys++;
            }
            Assert.That(checkedKeys,Is.GreaterThanOrEqualTo(5));
        }

        [Test]
        public void GalaxySelectionCorrectionAndThinningRandomAreBounded(){
            // 近くはほぼ補正なし、遠いほど増え、上限で止まる。
            Assert.That(CosmicHierarchyCatalogData.SelectionWeight(20e6),Is.InRange(1.0,1.1));
            double previous=0;
            foreach(double mpc in new[]{20,50,100,150,200,300,400}){
                double w=CosmicHierarchyCatalogData.SelectionWeight(mpc*1e6);
                Assert.That(w,Is.GreaterThanOrEqualTo(previous),mpc+" Mpc");
                previous=w;
            }
            Assert.That(CosmicHierarchyCatalogData.SelectionWeight(1e9),Is.EqualTo(CosmicHierarchyCatalogData.MaximumSelectionWeight));
            // 間引きの乱数は [0, 1) で決定的、偏りがない。
            double sum=0;
            for(int i=0;i<20000;i++){
                float r=CosmicHierarchyCatalogData.PointRandom(i);
                Assert.That(r,Is.GreaterThanOrEqualTo(0f).And.LessThan(1f));
                sum+=r;
            }
            Assert.That(sum/20000,Is.EqualTo(0.5).Within(0.01));
            Assert.That(CosmicHierarchyCatalogData.PointRandom(123),Is.EqualTo(CosmicHierarchyCatalogData.PointRandom(123)));
        }

        [Test]
        public void PlungeFollowsTheFreeFallGeodesic(){
            CosmicPlungeTrajectory trajectory=CosmicPlungeTrajectory.Default;
            double l=trajectory.AngularMomentum;
            Assert.That(l,Is.LessThan(2.0),"L < 2 Rs·c なら E = 1 の落下は必ず捕まる（周回して戻らない）");
            var samples=trajectory.Samples;
            for(int i=1;i<samples.Count;i++){
                CosmicPlungeSample a=samples[i-1],b=samples[i];
                double dt=b.Tau-a.Tau;
                Assert.That(dt,Is.GreaterThan(0));
                // E = 1: (dr/dτ)² = 1 − (1 − 1/r)(1 + L²/r²)、dφ/dτ = L / r²（区間の中点で比べる）。
                double r=0.5*(a.Radius+b.Radius);
                double radial=-Math.Sqrt(1-(1-1/r)*(1+l*l/(r*r)));
                Assert.That((b.Radius-a.Radius)/dt,Is.EqualTo(radial).Within(Math.Abs(radial)*0.03+1e-4),"r="+r);
                Assert.That((b.Phi-a.Phi)/dt,Is.EqualTo(l/(r*r)).Within(l/(r*r)*0.03+1e-4),"r="+r);
                // 雨粒の系に対する速さは光速未満。
                double speed=Math.Sqrt(b.BetaRadial*b.BetaRadial+b.BetaTangential*b.BetaTangential);
                Assert.That(speed,Is.LessThan(1.0),"r="+b.Radius);
            }
            Assert.That(trajectory.At(trajectory.HorizonTau).Radius,Is.EqualTo(1.0).Within(2e-3));
            // 地平面の内側の固有時（いて座A* の Rs/c = 約 42 秒）: NASA SVS 14576 の 12.8 秒と同じ桁。
            double insideSeconds=(trajectory.Duration-trajectory.HorizonTau)*CosmicHierarchyDirector.RsOverC;
            Assert.That(insideSeconds,Is.InRange(8.0,20.0));
            // L = 0 のカメラは雨粒の観測者そのもの（相対速度 0）。
            foreach(CosmicPlungeSample s in new CosmicPlungeTrajectory(0,50).Samples){
                Assert.That(Math.Abs(s.BetaRadial)+Math.Abs(s.BetaTangential),Is.LessThan(1e-9),"r="+s.Radius);
            }
            // 再生の速さ: 地平面の内側は実時間、外へ向かって単調に速くなる。
            Assert.That(CosmicPlungeTrajectory.PlaybackRate(0.5),Is.EqualTo(1.0));
            Assert.That(CosmicPlungeTrajectory.PlaybackRate(1.0001),Is.EqualTo(1.0).Within(1e-3));
            double rate=1;
            for(double radius=1;radius<=150;radius*=1.1){
                double next=CosmicPlungeTrajectory.PlaybackRate(radius);
                Assert.That(next,Is.GreaterThanOrEqualTo(rate-1e-12),"r="+radius);
                rate=next;
            }
        }

        [Test]
        public void PlungeShadowMatchesTheStaticObserverThroughAberration(){
            foreach(double r in new[]{3.0,5,10,50,150}){
                // 静止した観測者の影の縁（sinα = (√27/2)(1/r)√(1 − 1/r)）を、内向きに v = √(1/r) で落ちる雨粒の観測者へ光行差で移すと、
                // 衝突係数の式 r sinψ = b (1 − v cosψ) の解（シェーダーの式）に一致する。
                double alpha=CosmicPlungeOptics.StaticShadowAngle(r),v=Math.Sqrt(1/r);
                double expected=Math.Acos((Math.Cos(alpha)+v)/(1+v*Math.Cos(alpha)));
                Assert.That(CosmicPlungeOptics.RaindropShadowAngle(r),Is.EqualTo(expected).Within(1e-9),"r="+r);
            }
            // 速度 0 で中心を向いたカメラなら、影は半径 tanψ × (高さ / 2) / tan(画角 / 2) の円。
            double radius=10,tanHalf=Math.Tan(30*Math.PI/180);
            double psi=CosmicPlungeOptics.RaindropShadowAngle(radius);
            double area=CosmicPlungeOptics.ShadowAreaPixels(new CosmicVector(0,0,-radius),CosmicVector.Zero,new CosmicVector(1,0,0),new CosmicVector(0,1,0),new CosmicVector(0,0,1),tanHalf,1920,1080);
            double pixels=Math.Tan(psi)*540/tanHalf;
            Assert.That(area,Is.EqualTo(Math.PI*pixels*pixels).Within(Math.PI*pixels*pixels*1e-3));
        }

        [Test]
        public void FlybysAreNotablePlausibleAndConsistentWithCatalogs(){
            CosmicHierarchyModel model=CosmicHierarchyModel.Default;
            double time=CosmicOrbit.SecondsSinceJ2000(CosmicHierarchySceneBuilder.BuildEpoch);
            var path=CosmicFlybyModel.Path(model,time,out L.Vector3[] world);
            Assert.That(CosmicHierarchyModel.StateCount,Is.LessThanOrEqualTo(CosmicScaleDirector.MaxBodies));
            // 同じ種なら同じ、違う種なら違う（再生ごとに変わる）。
            var a=CosmicFlybyModel.Generate(model,path,world,7);
            var b=CosmicFlybyModel.Generate(model,path,world,7);
            var c=CosmicFlybyModel.Generate(model,path,world,8);
            Assert.That(b.Count,Is.EqualTo(a.Count));
            for(int i=0;i<a.Count;i++){Assert.That(b[i].U,Is.EqualTo(a[i].U));Assert.That(b[i].OffsetX,Is.EqualTo(a[i].OffsetX));}
            Assert.That(c.Count!=a.Count||c.Zip(a,(x,y)=>x.U!=y.U).Any(d=>d),Is.True);
            int sun=CosmicHierarchyCatalog.IndexOf("Sun");
            int outbound=0,galaxies=0;
            const int runs=20;
            for(int seed=0;seed<runs;seed++){
                foreach(CosmicFlybyEvent e in CosmicFlybyModel.Generate(model,path,world,100+seed)){
                    CosmicFlybyClass info=e.Info;
                    // 画面の端（視線から 45°）に来たとき、目に留まる距離の内側にある（最接近の距離は確率で引いた値）。
                    double range=CosmicFlybyModel.NotableRange(info.Kind,e.AbsoluteMagnitude,e.Diameter);
                    Assert.That(e.Closest*Math.Sqrt(2),Is.LessThanOrEqualTo(range*(1+1e-9)),info.Id);
                    if(info.Kind!=CosmicFlybyKind.Star){Assert.That(e.Closest,Is.GreaterThanOrEqualTo(0.75*e.Diameter*(1-1e-9)),info.Id);}
                    // 観測で分かっている範囲には置かない（エール輝星カタログ、2MRS、太陽の近くの星雲）。
                    double fromSun=CosmicMath.Difference(CosmicFlybyModel.WorldPosition(e,world),world[sun]).Length;
                    if(info.Kind==CosmicFlybyKind.Star){Assert.That(CosmicFlybyModel.Apparent(e.AbsoluteMagnitude,fromSun),Is.GreaterThan(CosmicFlybyModel.BrightStarCatalogLimit-1e-6),info.Id);}
                    if(info.Kind==CosmicFlybyKind.Nebula){Assert.That(fromSun,Is.GreaterThan(CosmicFlybyModel.NebulaKnownRadiusPc*CosmicHierarchyCatalog.Parsec*(1-1e-6)),info.Id);}
                    if(info.Kind==CosmicFlybyKind.Galaxy){galaxies++;Assert.That(CosmicFlybyModel.Apparent(e.AbsoluteMagnitude,fromSun),Is.GreaterThan(CosmicFlybyModel.GalaxySurveyLimitV-1e-6));}
                    Assert.That(e.U,Is.InRange(0.0,CosmicHierarchyShot.MaxU));
                    Assert.That(e.Window,Is.InRange(0.0,1.0));
                    if(e.U>2.5&&e.U<4.5){outbound++;}
                }
            }
            // 天の川の円盤から出る区間では、明るい恒星が「たまに」通る（試算: 1 回の再生で 0〜6 個、平均 2.3）。銀河はまれ（試算: 60 回で 0 個）。
            Assert.That(outbound/(double)runs,Is.InRange(0.5,20.0));
            Assert.That(galaxies,Is.LessThanOrEqualTo(5));
        }

        [Test]
        public void MilkyWayLightFollowsTheCloudModelAndTheStarMapKeepsTheBrightest(){
            double r0=CosmicHierarchyCatalog.GalacticCenterDistance/CosmicHierarchyCatalog.Kiloparsec;
            // 太陽の位置（天の川の座標系、X = 中心から太陽）の光度の密度は既定値。
            Assert.That(CosmicMilkyWayLight.Luminosity(r0,0,0),Is.EqualTo(CosmicMilkyWayLight.SolarDensity).Within(1e-12));
            var sun=new CosmicVector(r0,CosmicHierarchyCatalog.SunHeight/CosmicHierarchyCatalog.Kiloparsec,0);
            double center=CosmicMilkyWayLight.SurfaceBrightness(sun,new CosmicVector(-1,0,0));
            double anticenter=CosmicMilkyWayLight.SurfaceBrightness(sun,new CosmicVector(1,0,0));
            double pole=CosmicMilkyWayLight.SurfaceBrightness(sun,new CosmicVector(0,1,0));
            // 銀河面は銀極より明るく、中心の方向は反中心より明るい（帯が点群と同じ向きと形）。
            Assert.That(center,Is.GreaterThan(anticenter));
            Assert.That(anticenter,Is.GreaterThan(pole*1.5));
            // 天の川の外から外を見ると暗い。外へ出た重みは 0。
            Assert.That(CosmicMilkyWayLight.SurfaceBrightness(new CosmicVector(0,60,0),new CosmicVector(0,1,0)),Is.LessThan(1e-6));
            Assert.That(CosmicMilkyWayLight.InsideWeight(2),Is.EqualTo(0));
            Assert.That(CosmicMilkyWayLight.InsideWeight(0.5),Is.EqualTo(1));
            // 目の順応: 太陽の位置ではそのまま。いて座A* では空の平均が 10 倍以上明るいが、順応した見え方は太陽の位置の 3 倍以内に収まり、
            // それでも太陽の位置より明るく見える（空一面が明るい灰色になってブラックホールと星が埋もれた 2026-10-05 の撮影の対策）。
            double sunMean=CosmicMilkyWayLight.MeanSurfaceBrightness(sun),centerMean=CosmicMilkyWayLight.MeanSurfaceBrightness(new CosmicVector(0,0,0));
            Assert.That(CosmicMilkyWayLight.AdaptationGain(sunMean),Is.EqualTo(1));
            Assert.That(centerMean,Is.GreaterThan(sunMean*10));
            double seen=centerMean*CosmicMilkyWayLight.AdaptationGain(centerMean);
            Assert.That(seen,Is.GreaterThan(sunMean).And.LessThan(sunMean*3));
            // 立方体の面の座標は向きに戻る。
            var random=new System.Random(3);
            for(int i=0;i<1000;i++){
                CosmicVector d=new CosmicVector(random.NextDouble()*2-1,random.NextDouble()*2-1,random.NextDouble()*2-1).Normalized;
                int face=CosmicMilkyWayLight.CubeFace(d,out double u,out double v);
                Assert.That((CosmicMilkyWayLight.CubeDirection(face,u,v)-d).Length,Is.LessThan(1e-9));
            }
            // 同じセルに入った星は明るい方を残す。
            var x=new CosmicVector(1,0,0);
            CosmicMilkyWayLight.MapStar[] map=CosmicMilkyWayLight.BuildMap(new[]{(x,8.0,5000f),(x,3.0,9000f),(new CosmicVector(0,1,0),5.0,4000f)},out int stored,out int dropped);
            Assert.That(stored,Is.EqualTo(2));Assert.That(dropped,Is.EqualTo(1));
            Assert.That(map.Max(s=>s.Flux),Is.EqualTo((float)Math.Pow(10,-0.4*(3.0-CosmicMilkyWayLight.Reference))).Within(1e-3));
        }

        /// <summary>細かい一様な刻みの参照（塊のない平均の減光）。</summary>
        private static double FineMilkyWayLight(CosmicVector origin,CosmicVector direction){
            const int count=16000;
            double dl=CosmicMilkyWayLight.PathEnd/count,sum=0,optical=0;
            for(int i=0;i<count;i++){
                CosmicVector p=origin+direction*((i+0.5)*dl);
                double extinction=CosmicMilkyWayLight.Extinction(p.X,p.Y,p.Z)*dl;
                sum+=CosmicMilkyWayLight.Luminosity(p.X,p.Y,p.Z)*Math.Exp(-0.921*(optical+0.5*extinction))*dl*1000;
                optical+=extinction;
            }
            return sum;
        }

        [Test]
        public void MilkyWayLightIsResolvedAcrossTheThinDiskFromAnyHeight(){
            // 厚さ 0.3 kpc の円盤と 0.1 kpc の塵の層を幾何級数の粗い歩幅（数 kpc）で標本化すると、各歩の殻と円盤の交線が同心円の縞（モアレ）になった
            // （2026-10-05 の撮影。細かい刻みに対して 0.0〜3.2 倍）。円盤の層では歩幅を細かくして、どの高さから見ても細かい刻みの値に近い。
            double r0=CosmicHierarchyCatalog.GalacticCenterDistance/CosmicHierarchyCatalog.Kiloparsec;
            var random=new System.Random(12);
            foreach(CosmicVector origin in new[]{new CosmicVector(r0,1.84,0),new CosmicVector(r0,11,0),new CosmicVector(20,11,0),new CosmicVector(r0,15,0)}){
                int resolved=0;
                for(int k=0;k<60;k++){
                    // 円盤の中の点へ向かう視線（円盤を横切る）。
                    var target=new CosmicVector((random.NextDouble()*2-1)*15,(random.NextDouble()+random.NextDouble()-1)*0.4,(random.NextDouble()*2-1)*15);
                    CosmicVector direction=(target-origin).Normalized;
                    double actual=CosmicMilkyWayLight.SurfaceBrightness(origin,direction,out int steps);
                    Assert.That(steps,Is.LessThanOrEqualTo(CosmicMilkyWayLight.MaxSteps));
                    double fine=FineMilkyWayLight(origin,direction);
                    if(fine<1.0){continue;}
                    resolved++;
                    Assert.That(actual/fine,Is.EqualTo(1.0).Within(0.2),origin+" -> "+target);
                }
                Assert.That(resolved,Is.GreaterThan(30),origin.ToString());
            }
            // 真上 1.84 kpc から中心方向を見下ろす角度の掃引は、単調に変わる（明るさが振動しない）。
            var camera=new CosmicVector(r0,1.84,0);
            for(int degrees=5;degrees<=40;degrees++){
                double a=degrees*Math.PI/180;
                var direction=new CosmicVector(-Math.Cos(a),-Math.Sin(a),0);
                Assert.That(CosmicMilkyWayLight.SurfaceBrightness(camera,direction)/FineMilkyWayLight(camera,direction),Is.EqualTo(1.0).Within(0.12),degrees+" deg");
            }
            // 銀河面の中の視線でも歩数の上限を超えない。
            foreach(CosmicVector origin in new[]{new CosmicVector(0,0,0),new CosmicVector(r0,0.02,0),new CosmicVector(25,0,0)}){
                for(int k=0;k<100;k++){
                    CosmicVector direction=new CosmicVector(random.NextDouble()*2-1,(random.NextDouble()*2-1)*0.05,random.NextDouble()*2-1).Normalized;
                    CosmicMilkyWayLight.SurfaceBrightness(origin,direction,out int steps);
                    Assert.That(steps,Is.LessThanOrEqualTo(CosmicMilkyWayLight.MaxSteps));
                }
            }
        }

        [Test]
        public void MilkyWayStarsHaveARealisticMixOfTypesAndGalaxiesAndClustersAreDescribed(){
            // 天の川の点の型は BSC の明るい星の分布から引く: 青（O・B）、白（A）、黄（F・G）、橙（K）、赤（M）が揃い、バルジは古い巨星だけ。
            // 以前は色が 2 種類だけで、「赤色巨星・青・白・黄などの色」が無かった（2026-10-05 のユーザー要望）。
            var stars=CosmicHierarchyCatalogData.ReadStars(System.IO.File.ReadAllBytes(CosmicHierarchySceneBuilder.StarDataPath));
            var points=CosmicHierarchyCatalogData.MilkyWayPoints(40000,7,stars);
            var plain=CosmicHierarchyCatalogData.MilkyWayPoints(40000,7);
            double Fraction(double low,double high)=>points.Count(p=>p.TemperatureK>=low&&p.TemperatureK<high)/(double)points.Count;
            Assert.That(Fraction(10000,1e6),Is.InRange(0.2,0.6),"青");
            Assert.That(Fraction(7300,10000),Is.GreaterThan(0.05),"白");
            Assert.That(Fraction(5200,7300),Is.GreaterThan(0.01),"黄");
            Assert.That(Fraction(3700,5200),Is.InRange(0.2,0.6),"橙");
            Assert.That(Fraction(0,3700),Is.GreaterThan(0.03),"赤");
            int bulge=points.Count/6;
            Assert.That(points.Take(bulge).All(p=>p.TemperatureK<5200),Is.True,"バルジは古い巨星");
            // 点の位置は型を引いても変わらず（星の地図と点群が一致）、光の総量は以前の割り当てと 10% 以内。
            for(int i=0;i<points.Count;i+=997){Assert.That((points[i].Position-plain[i].Position).Length,Is.EqualTo(0));}
            double light=points.Sum(p=>Math.Pow(10,-0.4*p.AbsoluteMagnitude)),before=plain.Sum(p=>Math.Pow(10,-0.4*p.AbsoluteMagnitude));
            Assert.That(light/before,Is.EqualTo(1).Within(0.1));
            // 明るい星ほど少ない（光度関数）: 上位 1% と中央の差が 4 等以上。
            var magnitudes=points.Select(p=>(double)p.AbsoluteMagnitude).OrderBy(m=>m).ToArray();
            Assert.That(magnitudes[magnitudes.Length/2]-magnitudes[magnitudes.Length/100],Is.GreaterThan(4));
            // 色は温度の順（赤→白→青で青の成分が増える）。
            var red=CosmicHierarchyCatalogData.ColorOfBV(1.6f);var white=CosmicHierarchyCatalogData.ColorOfBV(0.0f);var blue=CosmicHierarchyCatalogData.ColorOfBV(-0.3f);
            Assert.That(red.b,Is.LessThan(white.b));Assert.That(white.b,Is.LessThanOrEqualTo(blue.b));Assert.That(red.r,Is.GreaterThanOrEqualTo(blue.r));
            // 銀河の直径の推定: 天の川と同じ明るさで 30 kpc、暗いほど小さく、範囲に収まる。
            Assert.That(CosmicHierarchyCatalogData.GalaxyDiameterKpc(-24,1),Is.EqualTo(30).Within(1e-9));
            Assert.That(CosmicHierarchyCatalogData.GalaxyDiameterKpc(-21,1),Is.LessThan(CosmicHierarchyCatalogData.GalaxyDiameterKpc(-24,1)));
            Assert.That(CosmicHierarchyCatalogData.GalaxyDiameterKpc(-30,0),Is.LessThanOrEqualTo(150));
            // 銀河団はすべてカタログにあり、銀河団の段の場面で光が付く。
            foreach(string id in CosmicHierarchyCatalog.ClusterIds){Assert.That(CosmicHierarchyCatalog.IndexOf(id),Is.GreaterThanOrEqualTo(0),id);}
            Assert.That(CosmicHierarchyModel.StateCount,Is.LessThanOrEqualTo(CosmicScaleDirector.MaxBodies));
        }

        [Test]
        public void EveryKeyHasCaptionsInBothLanguagesAndEnglishIsAscii(){
            foreach(CosmicHierarchyKey key in CosmicHierarchyShot.Keys){
                foreach(string suffix in new[]{".title",".body"}){
                    Assert.That(CosmicHierarchyStrings.Japanese(key.CaptionId+suffix),Is.Not.Empty,key.CaptionId);
                    Assert.That(CosmicHierarchyStrings.English(key.CaptionId+suffix),Is.Not.Empty,key.CaptionId);
                }
            }
            foreach(string id in CosmicHierarchyStrings.Ids){
                Assert.That(CosmicHierarchyStrings.English(id).All(c=>c<128),Is.True,id);
            }
            foreach(CosmicNode node in CosmicHierarchyCatalog.All){
                Assert.That(node.NameEn.All(c=>c<128),Is.True,node.Id);
                Assert.That(node.NameJa,Is.Not.Empty,node.Id);
                Assert.That(node.Source,Is.Not.Empty,node.Id);
            }
            CosmicLanguage previous=CosmicStrings.Language;
            try{
                CosmicStrings.Language=CosmicLanguage.English;
                Assert.That(CosmicHierarchyStrings.Rate(86400),Is.EqualTo("Time: 1 s = 1 day"));
                Assert.That(CosmicHierarchyStrings.Rate(12*86400),Is.EqualTo("Time: 1 s = 12 days"));
                Assert.That(CosmicHierarchyStrings.Rate(8e6*CosmicOrbit.JulianYearSeconds),Is.EqualTo("Time: 1 s = 8 million years"));
                CosmicStrings.Language=CosmicLanguage.Japanese;
                Assert.That(CosmicHierarchyStrings.Rate(8e6*CosmicOrbit.JulianYearSeconds),Is.EqualTo("時間: 1秒 = 800万年"));
            }finally{CosmicStrings.Language=previous;}
        }
    }
}
