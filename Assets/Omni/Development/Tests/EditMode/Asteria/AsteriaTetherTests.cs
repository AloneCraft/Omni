using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// イシュアの索（AsteriaTetherModel）が、寸法表（moons[].tether、rings、lander）と設計書（DevelopmentDocs/Plans/AsteriaOrbitalMining.md §3.2・§7）の約束を守ることを確かめます。
    /// L1 は制限三体問題の釣り合いの式から、下端の速さは暦の差分から、離隔は脚本（仕様/Asteria/脚本.md B2〜B5）の経路を試験の側で組み立てて求めます。
    /// </summary>
    public sealed class AsteriaTetherTests{
        /// <summary>索と摺動子が、移民船の待機軌道と着陸艇の降下の経路から離れているべき距離（m）。</summary>
        private const double RequiredClearance=50000;
        /// <summary>脚本 B2「＋8時間」: 移民船が待機軌道で着陸艇を分離するまで待つ時間（s）。</summary>
        private const double WaitingSeconds=8*3600;
        /// <summary>脚本 B2〜B5 の物語の時刻: 分離から軌道都市の下（B2 の終わり）、高度 1,000 km（B3 の終わり）、着陸（現地時刻 14:00 → 16:00）（s）。</summary>
        private const double ToCitySeconds=2800,ToLowSeconds=4305,ToPadSeconds=7200;
        /// <summary>脚本 B2: 着陸艇は軌道都市の 5 km 下（惑星の側）を通る（m）。</summary>
        private const double BelowCity=5000;
        /// <summary>脚本 B3 の終わりの高度（m）。</summary>
        private const double LowAltitude=1000000;

        private AsteriaWorld world;
        private AsteriaTetherModel model;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.model=new AsteriaTetherModel(this.world);
        }

        /// <summary>寸法表の L1 は、惑星とイシュアの制限三体問題の L1（重力と回転の遠心力の釣り合い）と 1 km 以内で一致し、索の下端の半径はリング A の半径。</summary>
        [Test]
        public void TableL1AndRailMatchPhysicsAndRings(){
            AsteriaNode ishua=null;
            foreach(AsteriaNode moon in this.world.Root.Children("moons")){if(moon.Has("tether")){ishua=moon;}}
            Assert.That(ishua,Is.Not.Null);
            double m=ishua.Number("mass"),M=this.world.PlanetMass,a=ishua.Number("semiMajorAxis");
            double mu=m/(M+m);
            // 惑星を −mu、衛星を 1 − mu に置いた回転座標（長さの単位 a）で、(1 − mu)/(x + mu)² − mu/(1 − mu − x)² − x = 0 を二分法で解く
            double lo=0.5,hi=1-mu-1e-12;
            for(int k=0;k<200;k++){
                double x=(lo+hi)/2;
                double f=(1-mu)/((x+mu)*(x+mu))-mu/((1-mu-x)*(1-mu-x))-x;
                if(f>0){lo=x;}else{hi=x;}
            }
            double l1=((lo+hi)/2+mu)*a;
            Assert.That(this.model.L1Distance,Is.EqualTo(l1).Within(1000),"寸法表の l1FromPlanet");
            var rings=new AsteriaRingModel(this.world);
            Assert.That(rings.RailIndex,Is.GreaterThanOrEqualTo(0));
            Assert.That(rings.Rings[rings.RailIndex].Id,Is.EqualTo("A"),"索のレールはリング A");
            Assert.That(this.model.RailRadius,Is.EqualTo(rings.Rings[rings.RailIndex].Radius));
        }

        /// <summary>元期（t = 0）の衛星の位置は、Scene の衛星の置き方（AsteriaMoon.Position(0)）と同じ。</summary>
        [Test]
        public void MoonPositionAtEpochIsTheScenePlacement(){
            this.model.MoonPosition(0,out double x,out double y,out double z);
            this.model.Moon.Position(0,out double sx,out double sy,out double sz);
            Assert.That(x,Is.EqualTo(sx).Within(1e-6));
            Assert.That(y,Is.EqualTo(sy).Within(1e-6));
            Assert.That(z,Is.EqualTo(sz).Within(1e-6));
        }

        /// <summary>
        /// 下端は惑星と一緒に回る地面に対して、寸法表の sliderSpeed（674 m/s）で西へ滑る（暦の 10 分の差分で、軌道の 1 周の 8 か所）。
        /// 慣性系では索は衛星と一緒に回る: 1 公転の後、自転の分を足すと同じ角度へ戻る。
        /// </summary>
        [Test]
        public void FootSlidesWestAtTheTableSpeed(){
            double table=this.model.SliderSpeed;
            Assert.That(this.model.FootGroundSpeed,Is.EqualTo(table).Within(1.0),"自転と公転の周期から求めた速さ");
            const double dt=600;
            for(int k=0;k<8;k++){
                double t=this.model.Moon.PeriodSeconds*k/8;
                double a0=this.FootAngle(t),a1=this.FootAngle(t+dt);
                double delta=Math.IEEERemainder(a1-a0,360);
                Assert.That(delta,Is.LessThan(0),"西へ（東経が減る向き）");
                double speed=-delta*Math.PI/180*this.model.RailRadius/dt;
                Assert.That(speed,Is.EqualTo(table).Within(1.0),"t = "+t);
            }
            double period=this.model.Moon.PeriodSeconds;
            double turned=this.FootAngle(period)+360.0*period/this.model.RotationPeriod;
            Assert.That(Math.IEEERemainder(turned-this.FootAngle(0),360),Is.EqualTo(0).Within(1e-6),"1 公転で慣性系の同じ角度へ戻る");
        }

        /// <summary>
        /// 索は衛星の表面（錨）→ L1 → 下端と途切れずにつながり、下端はリング A の面の上で、トラスと軌道都市の外側の摺動子につながる（軌道の 1 周の 12 か所）。
        /// 補助の索は分かれ目からレールの面の上の摺動子へ届く。区間の幅は正で、下端の近くの区間の三角形は細かい（Radial の対数圧縮）。
        /// </summary>
        [Test]
        public void TetherRunsFromTheMoonThroughL1ToTheRail(){
            AsteriaRing rail=this.model.Rail;
            double outside=0.5*Math.Max(rail.Width,new AsteriaRingModel(this.world).CityWidth);
            for(int k=0;k<12;k++){
                double t=this.model.Moon.PeriodSeconds*k/12;
                this.model.MoonPosition(t,out double mx,out double my,out double mz);
                AsteriaTetherShape s=this.model.Shape(mx,my,mz);
                double moonDistance=Length(mx,my,mz);
                // L1 は衛星の向きの、惑星の中心から l1FromPlanet
                Assert.That(Length(s.L1X,s.L1Y,s.L1Z),Is.EqualTo(this.model.L1Distance).Within(1e-3));
                Assert.That(Dot(s.L1X,s.L1Y,s.L1Z,mx,my,mz)/(this.model.L1Distance*moonDistance),Is.EqualTo(1).Within(1e-12));
                // 錨は衛星の中（表面から 10 km 以内）
                double anchorDepth=this.model.Moon.Radius-Length(s.AnchorX-mx,s.AnchorY-my,s.AnchorZ-mz);
                Assert.That(anchorDepth,Is.InRange(0.0,10000.0),"錨は衛星の表面の少し中");
                // 下端はレールの面の上、トラスと軌道都市の外側 40 km 以内
                Assert.That(rail.PlaneSine(s.FootX,s.FootY,s.FootZ),Is.EqualTo(0).Within(1e-3),"下端はリング A の面の上");
                double footRadius=Length(s.FootX,s.FootY,s.FootZ);
                Assert.That(footRadius-rail.Radius,Is.InRange(outside,40000.0),"下端はリング A の摺動子の外面");
                Assert.That(Math.IEEERemainder(rail.AngleOf(s.FootX,s.FootY,s.FootZ)-rail.AngleOf(mx,my,mz),360),Is.EqualTo(0).Within(1e-9),"下端は衛星の真下の角度");
                // 主索（Main）は下端から L1 まで、続く Anchor は L1 から錨まで、途切れない
                var main=new List<AsteriaTetherPiece>();
                var anchor=new List<AsteriaTetherPiece>();
                var bridles=new List<AsteriaTetherPiece>();
                foreach(AsteriaTetherPiece p in s.Pieces){
                    Assert.That(p.StartWidth,Is.GreaterThan(0));Assert.That(p.EndWidth,Is.GreaterThan(0));
                    if(p.Part==AsteriaTetherPart.Main){main.Add(p);}
                    else if(p.Part==AsteriaTetherPart.Anchor){anchor.Add(p);}
                    else{bridles.Add(p);}
                    // 中心から 3 万 km 以内の三角形の辺は 5 km 以下
                    if(Math.Min(Length(p.StartX,p.StartY,p.StartZ),Length(p.EndX,p.EndY,p.EndZ))<AsteriaTetherModel.FineRadius-1){
                        Assert.That(p.Length/p.Along,Is.LessThanOrEqualTo(AsteriaTetherModel.FineEdge+1e-6));
                    }
                }
                AssertChain(main,s.FootX,s.FootY,s.FootZ,s.L1X,s.L1Y,s.L1Z,"主索");
                AssertChain(anchor,s.L1X,s.L1Y,s.L1Z,s.AnchorX,s.AnchorY,s.AnchorZ,"L1 より上");
                // 補助の索は 2 本で、どちらも分かれ目（主索の上）から、レールの面の上の摺動子の外面まで途切れない
                Assert.That(PointSegmentDistance(new[]{s.JunctionX,s.JunctionY,s.JunctionZ},new[]{s.FootX,s.FootY,s.FootZ},new[]{s.L1X,s.L1Y,s.L1Z}),Is.LessThan(1e-3),"分かれ目は主索の上");
                int split=bridles.FindIndex(1,p=>Length(p.StartX-s.JunctionX,p.StartY-s.JunctionY,p.StartZ-s.JunctionZ)<1e-3);
                Assert.That(split,Is.GreaterThan(0),"補助の索は 2 本");
                for(int b=0;b<2;b++){
                    double bx=s.BridleFeet[b,0],by=s.BridleFeet[b,1],bz=s.BridleFeet[b,2];
                    AssertChain(b==0?bridles.GetRange(0,split):bridles.GetRange(split,bridles.Count-split),s.JunctionX,s.JunctionY,s.JunctionZ,bx,by,bz,"補助の索 "+b);
                    Assert.That(rail.PlaneSine(bx,by,bz),Is.EqualTo(0).Within(1e-3),"補助の索の下端はレールの面の上");
                    Assert.That(Length(bx,by,bz)-rail.Radius,Is.InRange(outside,40000.0),"補助の索の下端は摺動子の外面");
                }
            }
        }

        /// <summary>扇は L1 がレールの面から離れるほど開き、面を横切るとき閉じる（昇交点で最小、最も北で最大）。</summary>
        [Test]
        public void FanOpensWithTheMoonLatitude(){
            double quarter=this.model.Moon.PeriodSeconds/4;
            double node=this.FanAt(-this.model.Moon.PhaseAtEpochDeg/360*this.model.Moon.PeriodSeconds);
            double north=this.FanAt(-this.model.Moon.PhaseAtEpochDeg/360*this.model.Moon.PeriodSeconds+quarter);
            Assert.That(node,Is.EqualTo(AsteriaTetherModel.FanMinDeg).Within(0.05),"昇交点では閉じる");
            Assert.That(north,Is.EqualTo(AsteriaTetherModel.FanMaxDeg).Within(0.05),"最も北では開く");
        }

        /// <summary>同じ寸法表から作った 2 つのモデルは、同じ衛星の位置で同じ形（区間・摺動子）を返す。</summary>
        [Test]
        public void ShapeIsDeterministic(){
            var other=new AsteriaTetherModel(AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath)));
            this.model.MoonPosition(123456,out double x,out double y,out double z);
            AsteriaTetherShape a=this.model.Shape(x,y,z),b=other.Shape(x,y,z);
            Assert.That(b.Pieces.Count,Is.EqualTo(a.Pieces.Count));
            for(int i=0;i<a.Pieces.Count;i++){
                AsteriaTetherPiece p=a.Pieces[i],q=b.Pieces[i];
                Assert.That(q.StartX==p.StartX&&q.StartY==p.StartY&&q.StartZ==p.StartZ&&q.EndX==p.EndX&&q.EndY==p.EndY&&q.EndZ==p.EndZ&&
                    q.StartWidth==p.StartWidth&&q.EndWidth==p.EndWidth&&q.UvStart==p.UvStart&&q.Along==p.Along,Is.True,"区間 "+i);
            }
            Assert.That(b.Sliders.Count,Is.EqualTo(a.Sliders.Count));
            for(int i=0;i<a.Sliders.Count;i++){
                Assert.That(b.Sliders[i].AngleDeg,Is.EqualTo(a.Sliders[i].AngleDeg));
                Assert.That(b.Sliders[i].Frame.X,Is.EqualTo(a.Sliders[i].Frame.X));
                Assert.That(b.Sliders[i].Length,Is.EqualTo(a.Sliders[i].Length));
            }
        }

        /// <summary>摺動子はレールの面の上で、内面がトラスと軌道都市の外面より外にある（閃光で大きくなっても）。下端・補助・予備の数と、予備の間隔。</summary>
        [Test]
        public void SlidersRideOutsideTheRail(){
            AsteriaRing rail=this.model.Rail;
            double outside=0.5*Math.Max(rail.Width,new AsteriaRingModel(this.world).CityWidth);
            for(int k=0;k<24;k++){
                this.model.MoonPosition(this.model.Moon.PeriodSeconds*k/24,out double x,out double y,out double z);
                AsteriaTetherShape s=this.model.Shape(x,y,z,false);
                int foot=0,bridle=0,spare=0;
                foreach(AsteriaSlider slider in s.Sliders){
                    AsteriaRingPiece f=slider.Frame;
                    Assert.That(rail.PlaneSine(f.X,f.Y,f.Z),Is.EqualTo(0).Within(1e-3));
                    double inner=Length(f.X,f.Y,f.Z)-0.5*slider.Depth-rail.Radius;
                    Assert.That(inner,Is.GreaterThanOrEqualTo(outside),"摺動子の内面はレールの外");
                    Assert.That(Math.IEEERemainder(rail.AngleOf(f.X,f.Y,f.Z)-slider.AngleDeg,360),Is.EqualTo(0).Within(1e-9));
                    switch(slider.Kind){
                        case AsteriaSliderKind.Foot:foot++;Assert.That(Math.IEEERemainder(slider.AngleDeg-s.FootAngleDeg,360),Is.EqualTo(0).Within(1e-9));break;
                        case AsteriaSliderKind.Bridle:bridle++;Assert.That(Math.Abs(Math.IEEERemainder(slider.AngleDeg-s.FootAngleDeg,360)),Is.EqualTo(s.FanHalfAngleDeg).Within(1e-9));break;
                        default:spare++;break;
                    }
                }
                Assert.That(foot,Is.EqualTo(1));Assert.That(bridle,Is.EqualTo(2));Assert.That(spare,Is.EqualTo(AsteriaTetherModel.SpareCount));
            }
            for(int k=0;k<AsteriaTetherModel.SpareCount;k++){
                Assert.That(this.model.SpareOffsetsDeg[k],Is.EqualTo(360.0*(k+1)/(AsteriaTetherModel.SpareCount+1)).Within(10.0),"予備の摺動子は下端から約 90° ごと");
            }
        }

        /// <summary>閃光はリング A の欠けた区間（摺動子が跳ぶ区間）の端で最大になり、端から離れると消える。</summary>
        [Test]
        public void FlashPeaksAtTheRailGapEdges(){
            int edges=0;
            foreach(AsteriaNode item in this.world.Node("rings").Children("items")){
                if(item.Text("id")!=this.model.Rail.Id){continue;}
                foreach(AsteriaNode gap in item.Children("gaps")){
                    foreach(double edge in new[]{gap.Number("startDeg"),gap.Number("startDeg")+gap.Number("lengthDeg")}){
                        edges++;
                        Assert.That(this.model.GapFlash(edge),Is.EqualTo(1).Within(1e-12),"端 "+edge);
                        double far=(3*AsteriaTetherModel.FlashSigma/this.model.RailRadius)*(180/Math.PI);
                        Assert.That(this.model.GapFlash(edge+far),Is.LessThan(0.001));
                        Assert.That(this.model.GapFlash(edge-far),Is.LessThan(0.001));
                    }
                    Assert.That(this.model.GapFlash(gap.Number("startDeg")+0.5*gap.Number("lengthDeg")),Is.LessThan(1e-6),"区間の中央");
                }
            }
            Assert.That(edges,Is.EqualTo(4),"リング A の欠けた区間の端は 4 つ");
        }

        /// <summary>
        /// 離隔の検査の検出力: 分離の時刻に索の下端が降下の経路の真上の軌道都市にある位相では、離隔が 50 km を下回る（衝突として検出する）。
        /// </summary>
        [Test]
        public void ClearanceCheckDetectsTheTetherOverTheDescent(){
            double cityAngle=this.DescentCityAngle();
            // 分離の時刻（t = 0）に下端がその軌道都市の角度にくる位相
            double best=0,bestError=double.MaxValue;
            for(double phase=0;phase<360;phase+=0.25){
                this.model.MoonPosition(0,out double x,out double y,out double z,phase-this.model.Moon.PhaseAtEpochDeg);
                double error=Math.Abs(Math.IEEERemainder(this.model.Rail.AngleOf(x,y,z)-cityAngle,360));
                if(error<bestError){bestError=error;best=phase;}
            }
            Assert.That(this.DescentClearance(best),Is.LessThan(RequiredClearance),"位相 "+best+"° は降下の経路と交わる");
        }

        /// <summary>
        /// 元期を着陸艇の分離の時刻とし、イシュアの元期の位相を 1° ごとに変えて、
        /// (1) 分離までの 8 時間、索が移民船の待機軌道（リング A の面の上、中心から lander.separationRadius の円）から 50 km 以上離れ、
        /// (2) 分離から着陸までの 2 時間、索と摺動子が降下の経路（分離の位置 → 名所の塔に最も近い軌道都市の 5 km 下 → 名所の塔の上 1,000 km → 発着台）のどこからも 50 km 以上離れる
        /// 位相を求めます。その位相が選べること（幅 20° 以上の範囲がある）と、推奨の範囲（RecommendedPhase）が全部条件を満たすことを確かめます。
        /// 結果の範囲は TestContext に書きます（M4 で寸法表 phaseAtEpochDeg を決める根拠）。
        /// </summary>
        [Test]
        public void AnIshuaPhaseKeepsTheTetherClearOfTheShipAndTheLander(){
            var ok=new bool[360];
            var log=new StringBuilder();
            for(int phase=0;phase<360;phase++){
                double waiting=this.WaitingClearance(phase),descent=this.DescentClearance(phase);
                ok[phase]=waiting>=RequiredClearance&&descent>=RequiredClearance;
                if(phase%5==0){log.AppendLine(FormattableString.Invariant($"phase {phase,3}° waiting {waiting/1000,8:F1} km descent {descent/1000,8:F1} km {(ok[phase]?"OK":"--")}"));}
            }
            int widest=0;
            var windows=new StringBuilder();
            for(int start=0;start<360;start++){
                if(!ok[start]||ok[(start+359)%360]){continue;}
                int length=0;
                while(length<360&&ok[(start+length)%360]){length++;}
                widest=Math.Max(widest,length);
                windows.Append(FormattableString.Invariant($"[{start}°, {(start+length-1)%360}°] "));
            }
            TestContext.WriteLine("離隔 50 km を満たす phaseAtEpochDeg（元期 = 分離の時刻）: "+windows+"\n"+log);
            Assert.That(widest,Is.GreaterThanOrEqualTo(20),"幅 20° 以上の位相の範囲がある: "+windows);
            for(double phase=RecommendedPhaseMin;phase<=RecommendedPhaseMax;phase+=0.5){
                Assert.That(this.WaitingClearance(phase),Is.GreaterThanOrEqualTo(RequiredClearance),"推奨の位相 "+phase+"° の待機軌道");
                Assert.That(this.DescentClearance(phase),Is.GreaterThanOrEqualTo(RequiredClearance),"推奨の位相 "+phase+"° の降下");
            }
        }

        /// <summary>推奨するイシュアの元期の位相の範囲（度。元期 = 着陸艇の分離の時刻のとき）。報告と M4 の判断用。</summary>
        private const double RecommendedPhaseMin=45,RecommendedPhaseMax=65;

        // ---- 離隔の計算（試験の側で経路を組み立てる） ----

        /// <summary>待機の 8 時間の、索（主索・L1 より上・補助の索）と摺動子の、待機軌道の円からの最小の離隔（m。索の断面の半対角と摺動子の外接球の半径を引く）。</summary>
        private double WaitingClearance(double phase){
            AsteriaRing rail=this.model.Rail;
            double radius=this.world.Node("lander").Number("separationRadius");
            double worst=double.MaxValue;
            for(double t=-WaitingSeconds;t<=1e-6;t+=600){
                AsteriaTetherShape s=this.ShapeAt(t,phase);
                foreach((double[] a,double[] b,bool main) in Lines(s)){
                    double best=double.MaxValue,bestU=0;
                    for(int i=0;i<=200;i++){
                        double u=i/200.0;
                        double d=CircleDistance(rail,radius,Lerp(a,b,u));
                        if(d<best){best=d;bestU=u;}
                    }
                    double lo=Math.Max(0,bestU-0.005),hi=Math.Min(1,bestU+0.005);
                    for(int k=0;k<60;k++){
                        double m1=lo+(hi-lo)/3,m2=hi-(hi-lo)/3;
                        if(CircleDistance(rail,radius,Lerp(a,b,m1))<CircleDistance(rail,radius,Lerp(a,b,m2))){hi=m2;}else{lo=m1;}
                    }
                    double[] p=Lerp(a,b,0.5*(lo+hi));
                    best=Math.Min(best,CircleDistance(rail,radius,p));
                    worst=Math.Min(worst,best-this.HalfDiagonal(main,p));
                }
                foreach(AsteriaSlider slider in s.Sliders){
                    worst=Math.Min(worst,CircleDistance(rail,radius,new[]{slider.Frame.X,slider.Frame.Y,slider.Frame.Z})-slider.BoundingRadius);
                }
            }
            // 600 秒の刻みの間の動き（索の面からの高さの変化）の分を引く
            return worst-1000;
        }

        /// <summary>分離から着陸までの、索と摺動子の、降下の経路（折れ線の全体）からの最小の離隔（m）。刻みの間に索が動く分を引きます。</summary>
        private double DescentClearance(double phase){
            List<double[]> path=this.DescentPath();
            const double step=10;
            double worst=double.MaxValue;
            for(double t=0;t<=ToPadSeconds+1e-6;t+=step){
                AsteriaTetherShape s=this.ShapeAt(t,phase);
                foreach((double[] a,double[] b,bool main) in Lines(s)){
                    for(int i=0;i+1<path.Count;i++){
                        double d=SegmentDistance(a,b,path[i],path[i+1],out double[] closest);
                        worst=Math.Min(worst,d-this.HalfDiagonal(main,closest));
                    }
                }
                foreach(AsteriaSlider slider in s.Sliders){
                    var c=new[]{slider.Frame.X,slider.Frame.Y,slider.Frame.Z};
                    for(int i=0;i+1<path.Count;i++){worst=Math.Min(worst,PointSegmentDistance(c,path[i],path[i+1])-slider.BoundingRadius);}
                }
            }
            // 刻みの間の動き: 経路の届く最も外（分離の半径）での、地面に対する索の回転の半分
            double motion=0.5*step*this.model.GroundAngularRate*this.world.Node("lander").Number("separationRadius");
            return worst-motion;
        }

        /// <summary>降下の経路（天体座標の折れ線）: 分離の位置（名所の塔に最も近い軌道都市の真上、半径 separationRadius）→ その軌道都市の 5 km 下 → 名所の塔の上 1,000 km → 発着台。</summary>
        private List<double[]> DescentPath(){
            AsteriaNode tower=this.world.Node("landmarks","heroTower");
            AsteriaNode pad=this.world.Node("lander","landingPad");
            double radius=this.world.PlanetRadius;
            AsteriaFrames.BodyFromLatLon(tower.Number("latitudeDeg"),tower.Number("longitudeDeg"),out double tx,out double ty,out double tz);
            double cityAngle=this.DescentCityAngle();
            double cityHalf=0.5*new AsteriaRingModel(this.world).CityWidth;
            AsteriaRing rail=this.model.Rail;
            AsteriaRingPiece separation=rail.Frame("Separation",cityAngle,this.world.Node("lander").Number("separationRadius"));
            AsteriaRingPiece below=rail.Frame("BelowCity",cityAngle,rail.Radius-cityHalf-BelowCity);
            double low=radius+LowAltitude,land=radius+pad.Number("altitude");
            return new List<double[]>{
                new[]{separation.X,separation.Y,separation.Z},
                new[]{below.X,below.Y,below.Z},
                new[]{tx*low,ty*low,tz*low},
                new[]{tx*land,ty*land,tz*land},
            };
        }

        /// <summary>名所の塔の真上に最も近い、リング A の軌道都市の角度（度）。</summary>
        private double DescentCityAngle(){
            AsteriaNode tower=this.world.Node("landmarks","heroTower");
            AsteriaFrames.BodyFromLatLon(tower.Number("latitudeDeg"),tower.Number("longitudeDeg"),out double tx,out double ty,out double tz);
            AsteriaRing rail=this.model.Rail;
            double towerAngle=rail.AngleOf(tx,ty,tz),best=0,bestError=double.MaxValue;
            Assert.That(rail.CityCount,Is.GreaterThan(0));
            for(int c=0;c<rail.CityCount;c++){
                rail.City(c,out double at,out _);
                double error=Math.Abs(Math.IEEERemainder(at-towerAngle,360));
                if(error<bestError){bestError=error;best=at;}
            }
            return best;
        }

        private AsteriaTetherShape ShapeAt(double t,double phase){
            this.model.MoonPosition(t,out double x,out double y,out double z,phase-this.model.Moon.PhaseAtEpochDeg);
            return this.model.Shape(x,y,z,false);
        }

        /// <summary>索の直線（主索、L1 より上、補助の索 2 本）。main は太さが主索の式に従うか。</summary>
        private static IEnumerable<(double[] A,double[] B,bool Main)> Lines(AsteriaTetherShape s){
            yield return (new[]{s.FootX,s.FootY,s.FootZ},new[]{s.L1X,s.L1Y,s.L1Z},true);
            yield return (new[]{s.L1X,s.L1Y,s.L1Z},new[]{s.AnchorX,s.AnchorY,s.AnchorZ},true);
            for(int k=0;k<2;k++){yield return (new[]{s.JunctionX,s.JunctionY,s.JunctionZ},new[]{s.BridleFeet[k,0],s.BridleFeet[k,1],s.BridleFeet[k,2]},false);}
        }

        /// <summary>索の断面の半対角（m）: 点 p での幅 / √2。</summary>
        private double HalfDiagonal(bool main,double[] p){
            double width=main?this.model.MainWidthAt(Length(p[0],p[1],p[2])):AsteriaTetherModel.BridleWidth;
            return width/Math.Sqrt(2);
        }

        private double FootAngle(double t){
            this.model.MoonPosition(t,out double x,out double y,out double z);
            return this.model.Shape(x,y,z,false).FootAngleDeg;
        }

        private double FanAt(double t){
            this.model.MoonPosition(t,out double x,out double y,out double z);
            return this.model.Shape(x,y,z,false).FanHalfAngleDeg;
        }

        private static void AssertChain(List<AsteriaTetherPiece> pieces,double sx,double sy,double sz,double ex,double ey,double ez,string label){
            Assert.That(pieces.Count,Is.GreaterThan(0),label);
            Assert.That(Length(pieces[0].StartX-sx,pieces[0].StartY-sy,pieces[0].StartZ-sz),Is.LessThan(1e-3),label+" の始まり");
            for(int i=0;i+1<pieces.Count;i++){
                AsteriaTetherPiece a=pieces[i],b=pieces[i+1];
                Assert.That(Length(b.StartX-a.EndX,b.StartY-a.EndY,b.StartZ-a.EndZ),Is.LessThan(1e-3),label+" の区間 "+i+" の継ぎ目");
            }
            AsteriaTetherPiece last=pieces[pieces.Count-1];
            Assert.That(Length(last.EndX-ex,last.EndY-ey,last.EndZ-ez),Is.LessThan(1e-3),label+" の終わり");
        }

        /// <summary>点からリングの面の上の円（中心は惑星の中心、半径 radius）までの距離（m）。</summary>
        private static double CircleDistance(AsteriaRing rail,double radius,double[] p){
            double z=rail.PlaneSine(p[0],p[1],p[2]);
            double rho=Math.Sqrt(Math.Max(0,p[0]*p[0]+p[1]*p[1]+p[2]*p[2]-z*z));
            return Math.Sqrt((rho-radius)*(rho-radius)+z*z);
        }

        private static double[] Lerp(double[] a,double[] b,double u)=>new[]{a[0]+(b[0]-a[0])*u,a[1]+(b[1]-a[1])*u,a[2]+(b[2]-a[2])*u};

        private static double PointSegmentDistance(double[] p,double[] a,double[] b){
            double dx=b[0]-a[0],dy=b[1]-a[1],dz=b[2]-a[2];
            double u=Math.Clamp(((p[0]-a[0])*dx+(p[1]-a[1])*dy+(p[2]-a[2])*dz)/(dx*dx+dy*dy+dz*dz),0,1);
            return Length(p[0]-a[0]-dx*u,p[1]-a[1]-dy*u,p[2]-a[2]-dz*u);
        }

        /// <summary>2 つの線分の最短距離（m）と、1 つめの線分の上の最も近い点。</summary>
        private static double SegmentDistance(double[] p1,double[] q1,double[] p2,double[] q2,out double[] closest){
            double[] d1={q1[0]-p1[0],q1[1]-p1[1],q1[2]-p1[2]},d2={q2[0]-p2[0],q2[1]-p2[1],q2[2]-p2[2]},r={p1[0]-p2[0],p1[1]-p2[1],p1[2]-p2[2]};
            double a=Dot(d1[0],d1[1],d1[2],d1[0],d1[1],d1[2]),e=Dot(d2[0],d2[1],d2[2],d2[0],d2[1],d2[2]),f=Dot(d2[0],d2[1],d2[2],r[0],r[1],r[2]);
            double c=Dot(d1[0],d1[1],d1[2],r[0],r[1],r[2]),b=Dot(d1[0],d1[1],d1[2],d2[0],d2[1],d2[2]);
            double denominator=a*e-b*b;
            double s=denominator>1e-12*a*e?Math.Clamp((b*f-c*e)/denominator,0,1):0;
            double t=(b*s+f)/e;
            if(t<0){t=0;s=Math.Clamp(-c/a,0,1);}
            else if(t>1){t=1;s=Math.Clamp((b-c)/a,0,1);}
            closest=new[]{p1[0]+d1[0]*s,p1[1]+d1[1]*s,p1[2]+d1[2]*s};
            return Length(closest[0]-(p2[0]+d2[0]*t),closest[1]-(p2[1]+d2[1]*t),closest[2]-(p2[2]+d2[2]*t));
        }

        private static double Length(double x,double y,double z)=>Math.Sqrt(x*x+y*y+z*z);
        private static double Dot(double ax,double ay,double az,double bx,double by,double bz)=>ax*bx+ay*by+az*bz;
    }
}
