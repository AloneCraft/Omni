using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 夜の通りの自由歩行（AsteriaFreeCameraModel の歩行の状態と AsteriaWalkArea。DevelopmentDocs/Plans/AsteriaNightStreet.md「決定案」の自由歩行の入力と範囲）の契約。
    /// 通りの枠は実際の名所の塔の Site（惑星の半径 6.5e6 m の位置、寸法表の値）から作る。
    /// </summary>
    public sealed class AsteriaWalkTests{
        private const double Deg=Math.PI/180;
        private AsteriaWorld world;
        private AsteriaStreetFrame frame;
        private double ground;

        [SetUp]
        public void Load(){
            this.world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            this.frame=RealFrame(this.world,out this.ground);
        }

        /// <summary>AsteriaLandmarks.Site と同じ式の名所の塔の Site から、通りの枠を作る。</summary>
        internal static AsteriaStreetFrame RealFrame(AsteriaWorld world,out double ground){
            var layout=new AsteriaLayout(world);
            var height=new AsteriaHeightSource(world,layout);
            AsteriaNode ht=world.Node("landmarks","heroTower");
            double latitude=ht.Number("latitudeDeg"),longitude=ht.Number("longitudeDeg");
            AsteriaFrames.BodyFromLatLon(latitude,longitude,out double ux,out double uy,out double uz);
            ground=height.SampleHeightMeters(ux,uy,uz);
            double lat=latitude*Deg,lon=longitude*Deg;
            var north=new Vector3((float)(-Math.Sin(lat)*Math.Sin(lon)),(float)(-Math.Sin(lat)*Math.Cos(lon)),(float)Math.Cos(lat));
            var up=new Vector3((float)ux,(float)uy,(float)uz);
            double r=world.PlanetRadius+ground;
            return AsteriaStreetFrame.FromSite(ux*r,uy*r,uz*r,Quaternion.LookRotation(north,up),ground,world.PlanetRadius,AsteriaLandmarkModel.PadNorthOffset(world));
        }

        private AsteriaFreeCameraModel Model(){
            double g=this.ground;
            return new AsteriaFreeCameraModel(this.world.PlanetRadius,AsteriaLayout.CentralCityRadius,(x,y,z)=>g,(x,y,z)=>0);
        }

        /// <summary>壁・端・昇降台の柱だけの範囲（壁際の設備を除く。範囲と柱の試験の前提を設備の配置に依らせない）。</summary>
        private AsteriaWalkArea PillarsOnly()=>new(this.frame,AsteriaElevatorModel.PillarFootprints());

        private AsteriaFreeCameraModel Walker(double x,double s,double yawDeg,double pitchDeg=0,AsteriaWalkArea area=null){
            AsteriaFreeCameraModel m=this.Model();
            m.EnterWalk(area??this.PillarsOnly(),x,s,yawDeg*Deg,pitchDeg*Deg);
            return m;
        }

        private static readonly Vector3 Forward=new(0,0,1);

        /// <summary>枠: 原点は発着台の中心の真下（Site の北 226 m）の床で、軸は正規直交。往復で値が戻る（惑星の半径の位置で µm 以下）。</summary>
        [Test]
        public void FrameIsOrthonormalAndRoundTrips(){
            AsteriaStreetFrame f=this.frame;
            Assert.That(f.SiteZ,Is.EqualTo(AsteriaLandmarkModel.PadNorthOffset(this.world)).Within(1e-6));
            Assert.That(f.SiteY,Is.EqualTo(AsteriaStreetFrame.FloorLift-0.0039).Within(2e-4),"床の上面は O で地面 + 0.05 m（球面の落ち込み 3.9 mm を引く）");
            double Dot(double ax,double ay,double az,double bx,double by,double bz)=>ax*bx+ay*by+az*bz;
            Assert.That(Dot(f.EastX,f.EastY,f.EastZ,f.EastX,f.EastY,f.EastZ),Is.EqualTo(1).Within(1e-6));
            Assert.That(Dot(f.UpX,f.UpY,f.UpZ,f.UpX,f.UpY,f.UpZ),Is.EqualTo(1).Within(1e-6));
            Assert.That(Dot(f.EastX,f.EastY,f.EastZ,f.NorthX,f.NorthY,f.NorthZ),Is.EqualTo(0).Within(1e-6));
            Assert.That(Dot(f.UpX,f.UpY,f.UpZ,f.NorthX,f.NorthY,f.NorthZ),Is.EqualTo(0).Within(1e-6));
            f.ToBody(-7.25,1.7,123.456,out double bx,out double by,out double bz);
            Assert.That(Math.Sqrt(bx*bx+by*by+bz*bz),Is.GreaterThan(6.4e6),"惑星の半径の位置");
            f.ToLocal(bx,by,bz,out double x,out double y,out double s);
            Assert.That(x,Is.EqualTo(-7.25).Within(1e-6));Assert.That(y,Is.EqualTo(1.7).Within(1e-6));Assert.That(s,Is.EqualTo(123.456).Within(1e-6));
        }

        /// <summary>壁へ 5.2 m/s（1.3 m/s × Shift 4）で 10 秒押しても |x| ≤ 12.0 m。斜めに押せば壁に沿って滑る（北へは進む）。</summary>
        [Test]
        public void PushingIntoTheWallForTenSecondsStaysWithinTwelveMetres(){
            foreach(double yaw in new[]{90.0,-90.0,60.0,-120.0}){
                AsteriaFreeCameraModel m=this.Walker(0,100,yaw);
                double s0=m.WalkS;
                for(int i=0;i<600;i++){
                    m.Step(1.0/60,Forward,Vector2.zero,AsteriaFreeCamera.BoostFactor);
                    Assert.That(Math.Abs(m.WalkX),Is.LessThanOrEqualTo(AsteriaWalkArea.HalfWidth),"方位 "+yaw+"° の "+i+" 歩");
                }
                Assert.That(Math.Abs(m.WalkX),Is.EqualTo(AsteriaWalkArea.HalfWidth).Within(1e-12),"壁の手前で止まる（方位 "+yaw+"°）");
                if(Math.Abs(Math.Abs(yaw)-90)>1){
                    // 斜め: 北（または南）の成分 5.2 × cos(yaw) × 10 秒は進む（壁で止まっても滑る）
                    Assert.That(m.WalkS-s0,Is.EqualTo(5.2*Math.Cos(yaw*Deg)*10).Within(1e-6),"壁に沿って滑る（方位 "+yaw+"°）");
                }
            }
        }

        /// <summary>北端（s = 260 m）と南端（s = −15.5 m）で静かに止まる（越えない・跳ね返らない）。</summary>
        [Test]
        public void NorthAndSouthEndsStopTheWalker(){
            AsteriaFreeCameraModel north=this.Walker(0,250,0);
            AsteriaFreeCameraModel south=this.Walker(0,-5,180);
            for(int i=0;i<300;i++){
                north.Step(0.1,Forward,Vector2.zero,AsteriaFreeCamera.BoostFactor);
                south.Step(0.1,Forward,Vector2.zero,AsteriaFreeCamera.BoostFactor);
                Assert.That(north.WalkS,Is.LessThanOrEqualTo(AsteriaWalkArea.NorthEnd));
                Assert.That(south.WalkS,Is.GreaterThanOrEqualTo(AsteriaWalkArea.SouthEnd));
            }
            Assert.That(north.WalkS,Is.EqualTo(260.0).Within(1e-12));
            Assert.That(south.WalkS,Is.EqualTo(-15.5).Within(1e-12));
            Assert.That(north.WalkX,Is.EqualTo(0).Within(1e-9),"北端で横へずれない");
        }

        /// <summary>
        /// dt = 1 秒（1 回で 5.2 m、ホイール 2 倍で 10.4 m）でも昇降台の柱（外接箱 + 0.5 m）を抜けず、柱の手前の縁で止まる。止まった後の長いフレーム（dt = 30 秒）も 1 秒分しか進まない。
        /// </summary>
        [Test]
        public void LargeTimeStepsDoNotTunnelThroughThePillars(){
            AsteriaWalkArea area=this.PillarsOnly();
            Assert.That(area.Obstacles.Count,Is.EqualTo(4),"柱 4 本");
            double edge=AsteriaElevatorModel.PillarOffset-AsteriaElevatorModel.PillarSize/2-AsteriaWalkArea.Margin;
            foreach(double boost in new[]{AsteriaFreeCamera.BoostFactor,AsteriaFreeCamera.BoostFactor*AsteriaFreeCamera.WalkScaleMax}){
                // 北東の柱（x = 4、s = 4）へ南から向かう
                AsteriaFreeCameraModel m=this.Walker(4,-1,0);
                for(int i=0;i<5;i++){
                    m.Step(1.0,Forward,Vector2.zero,boost);
                    Assert.That(area.IsFree(m.WalkX,m.WalkS),Is.True,"倍率 "+boost+" の "+i+" 歩: ("+m.WalkX+", "+m.WalkS+")");
                }
                Assert.That(m.WalkS,Is.EqualTo(edge).Within(1e-6),"柱の南の縁（s = 4 − 0.4 − 0.5）で止まる");
            }
            AsteriaFreeCameraModel slow=this.Walker(-8,-10,0);
            slow.Step(30,Forward,Vector2.zero,1);
            Assert.That(slow.WalkS,Is.EqualTo(-10+AsteriaWalkArea.WalkSpeed*AsteriaWalkArea.MaxStepSeconds).Within(1e-9),"1 回は 1 秒分まで");
            // 柱の中へ入ろうとしても縁へ出す
            AsteriaFreeCameraModel inside=this.Walker(4,4,0);
            Assert.That(area.IsFree(inside.WalkX,inside.WalkS),Is.True,"入るときは柱の外へ寄せる");
        }

        /// <summary>
        /// 通りの標準の範囲（<see cref="AsteriaWalkArea.ForStreet"/>）は、昇降台の柱に加えて壁際の設備（構造柱・動力の箱・ゲート・リフト・充電ドック）でも止まる。
        /// 西の壁の構造柱（s = 12 m。壁から 1.75 m まで）へ西向きに Shift で押すと、柱の外接箱 + 0.5 m の縁（x = −(12.5 − 1.75) + 0.5 = −10.25 m）で止まり、設備の無い s = 0 の東では壁の手前（x = 12 m）まで行ける。
        /// どの歩でも設備の箱の中に入らない（dt = 1 秒でも）。
        /// </summary>
        [Test]
        public void StreetEquipmentStopsTheWalker(){
            AsteriaWalkArea street=AsteriaWalkArea.ForStreet(this.frame);
            Assert.That(street.Obstacles.Count,Is.GreaterThan(4),"柱 4 本と設備");
            float column=AsteriaStreetLayout.BayS(1);
            Assert.That(column,Is.EqualTo(12f),"区画 1 の構造柱は s = 12 m");
            AsteriaFreeCameraModel m=this.Walker(0,column,-90,0,street);
            for(int i=0;i<10;i++){
                m.Step(1.0,Forward,Vector2.zero,AsteriaFreeCamera.BoostFactor);
                Assert.That(street.IsFree(m.WalkX,m.WalkS),Is.True,"歩 "+i+": ("+m.WalkX+", "+m.WalkS+")");
            }
            double edge=-(AsteriaStreetLayout.WallX-1.75)+AsteriaWalkArea.Margin;
            Assert.That(m.WalkX,Is.EqualTo(edge).Within(1e-4),"構造柱の東の縁（外接箱 + 0.5 m）で止まる");
            // 構造柱の無い所（s = 0、区画の中で設備の無い s）は壁まで
            AsteriaFreeCameraModel open=this.Walker(0,0,90,0,street);
            for(int i=0;i<10;i++){open.Step(1.0,Forward,Vector2.zero,AsteriaFreeCamera.BoostFactor);}
            Assert.That(open.WalkX,Is.EqualTo(AsteriaWalkArea.HalfWidth).Within(1e-9),"s = 0 の東は設備が無く壁の手前まで");
            // どの障害物も歩ける範囲（|x| ≤ 12）の中に掛かる（壁から 0.5 m 以内の物は入れていない）
            foreach(AsteriaWalkBox b in street.Obstacles){Assert.That(Math.Min(Math.Abs(b.MinX),Math.Abs(b.MaxX)),Is.LessThan(AsteriaWalkArea.HalfWidth),"範囲に掛かる障害物だけ");}
        }

        // ───────────────────────── Settle（入る・引き継ぐときに歩ける所へ寄せる） ─────────────────────────

        /// <summary>広げる前の箱（x0..x1、s0..s1。通りの局所）だけを障害物にした範囲。</summary>
        private AsteriaWalkArea Boxes(params (double X0,double X1,double S0,double S1)[] raw){
            var boxes=new List<AsteriaWalkBox>();
            foreach((double x0,double x1,double s0,double s1) in raw){boxes.Add(new AsteriaWalkBox(x0,x1,s0,s1));}
            return new AsteriaWalkArea(this.frame,boxes);
        }

        /// <summary>
        /// 壁際の設備（壁 x = ±12.5 m から始まる箱）を 0.5 m 広げた外縁は壁の外（x = ±13.0 m）になる。範囲へ収めた x = −12 から最も近い縁はその外縁だが、そこは歩ける所ではない。
        /// 寄せ先は歩ける所（範囲の中で、どの箱の外）の中で最も近い所になる。
        /// </summary>
        [Test]
        public void SettleNextToTheWallDoesNotPickTheOutOfRangeEdge(){
            AsteriaWalkArea area=this.Boxes((-12.5,-10.75,10,11.5));   // 広げると x −13.0..−10.25、s 9.5..12.0
            double x=-12,s=10.5;
            Assert.That(area.IsFree(x,s),Is.False,"前提: 箱の内側");
            Assert.That(area.Settle(ref x,ref s),Is.True);
            Assert.That(area.IsFree(x,s),Is.True,"寄せ先は歩ける所: ("+x+", "+s+")");
            Assert.That(Math.Abs(x),Is.LessThanOrEqualTo(AsteriaWalkArea.HalfWidth),"壁の外へ出さない");
            Assert.That(x,Is.EqualTo(-12).Within(1e-12));Assert.That(s,Is.EqualTo(9.5).Within(1e-12),"最も近い歩ける所は箱の南の縁");
            Assert.That(area.LastSettleFailure,Is.Null);
        }

        /// <summary>
        /// 広げた箱どうしが重なる（元の箱の隙間 0.6 m < 2 × 0.5 m）と、前の箱の縁へ出した位置が後の箱の中になる。
        /// 二つの箱の間の段差（A の南の縁 s = 4.5 が B の東の縁 x = 4.2 の外へ出る角）のうち最も近い歩ける所 (4.2, 4.5) へ出る。
        /// </summary>
        [Test]
        public void SettleLeavesAClusterOfOverlappingObstacles(){
            AsteriaWalkArea area=this.Boxes((1.2,4.1,5.0,6.5),(1.9,3.7,2.2,4.4));   // 広げると 0.7..4.6 × 4.5..7.0 と 1.4..4.2 × 1.7..4.9
            double x=2.9,s=4.6;
            Assert.That(area.Settle(ref x,ref s),Is.True);
            Assert.That(area.IsFree(x,s),Is.True,"寄せ先は歩ける所: ("+x+", "+s+")");
            Assert.That(x,Is.EqualTo(4.2).Within(1e-12));Assert.That(s,Is.EqualTo(4.5).Within(1e-12));
        }

        /// <summary>範囲の角を箱が覆っていても、範囲の端と箱の縁を使って歩ける所へ出る（距離は 1.5 m）。</summary>
        [Test]
        public void SettleAtTheCornerOfTheRangeFindsAFreePoint(){
            AsteriaWalkArea area=this.Boxes((11,12.5,259,260.5));   // 広げると x 10.5..13.0、s 258.5..261.0
            double x=12,s=260;
            Assert.That(area.Settle(ref x,ref s),Is.True);
            Assert.That(area.IsFree(x,s),Is.True,"("+x+", "+s+")");
            Assert.That(Math.Sqrt((x-12)*(x-12)+(s-260)*(s-260)),Is.EqualTo(1.5).Within(1e-12));
        }

        /// <summary>
        /// 乱数で重ねた箱（1〜4 個）の中の点は、寄せた後に必ず歩ける所になり、距離も最小（同じ範囲の歩ける所の乱数標本のどれよりも遠くない）。
        /// 以前の「最も近い縁へ順に出す」方式は、後の箱の縁が前の箱の中・壁の外に当たり、歩ける所にならない例が多数ある。
        /// </summary>
        [Test]
        public void SettleAlwaysEndsOnTheNearestFreePointForRandomOverlappingObstacles(){
            var random=new System.Random(20261024);
            int settled=0,failedBecauseNothingFree=0;
            for(int i=0;i<1500;i++){
                var raw=new List<(double,double,double,double)>();
                int count=random.Next(1,5);
                for(int k=0;k<count;k++){
                    double x0=Math.Round(random.NextDouble()*16-11,1),w=Math.Round(1+random.NextDouble()*2.5,1);
                    double s0=Math.Round(random.NextDouble()*8,1),h=Math.Round(1+random.NextDouble()*2.5,1);
                    raw.Add((x0,x0+w,s0,s0+h));
                }
                AsteriaWalkArea area=this.Boxes(raw.ToArray());
                double px=Math.Round(random.NextDouble()*24-12,2),ps=Math.Round(random.NextDouble()*10,2);
                if(area.IsFree(px,ps)){continue;}
                double x=px,s=ps;
                if(!area.Settle(ref x,ref s)){failedBecauseNothingFree++;continue;}
                settled++;
                Assert.That(area.IsFree(x,s),Is.True,"例 "+i+": ("+px+", "+ps+") → ("+x+", "+s+")");
                double distance=Math.Sqrt((x-px)*(x-px)+(s-ps)*(s-ps));
                for(int k=0;k<400;k++){
                    double qx=px+(random.NextDouble()*2-1)*6,qs=ps+(random.NextDouble()*2-1)*6;
                    if(!area.IsFree(qx,qs)){continue;}
                    double qd=Math.Sqrt((qx-px)*(qx-px)+(qs-ps)*(qs-ps));
                    Assert.That(qd,Is.GreaterThanOrEqualTo(distance-1e-9),"例 "+i+": 標本 ("+qx+", "+qs+") の方が近い");
                }
            }
            Assert.That(settled,Is.GreaterThan(100),"十分な数の箱の内側の例を試した");
            Assert.That(failedBecauseNothingFree,Is.EqualTo(0),"この大きさの箱の塊では必ず出られる");
        }

        /// <summary>通りの標準の範囲（壁際の設備を含む）で、範囲の中のどの点も、寄せた後は歩ける所になる（0.25 m 格子）。</summary>
        [Test]
        public void SettleOnTheStreetAreaAlwaysEndsOnAFreePoint(){
            AsteriaWalkArea street=AsteriaWalkArea.ForStreet(this.frame);
            int inside=0;
            for(double x=-AsteriaWalkArea.HalfWidth;x<=AsteriaWalkArea.HalfWidth;x+=0.25){
                for(double s=AsteriaWalkArea.SouthEnd;s<=AsteriaWalkArea.NorthEnd;s+=0.25){
                    if(street.IsFree(x,s)){continue;}
                    inside++;
                    double rx=x,rs=s;
                    Assert.That(street.Settle(ref rx,ref rs),Is.True,"("+x+", "+s+")");
                    Assert.That(street.IsFree(rx,rs),Is.True,"("+x+", "+s+") → ("+rx+", "+rs+")");
                }
            }
            Assert.That(inside,Is.GreaterThan(1000),"設備の内側の点を試した");
            Assert.That(street.SettleFailureCount,Is.EqualTo(0));
        }

        /// <summary>
        /// 重なる箱の塊の中から寄せた位置から歩いても、どの歩も箱の中に入らない（Move は歩ける所から始めれば歩ける所に留まる）。
        /// </summary>
        [Test]
        public void MoveFromASettledPointNeverEntersOverlappingObstacles(){
            var random=new System.Random(77);
            for(int i=0;i<150;i++){
                var raw=new List<(double,double,double,double)>();
                int count=random.Next(2,5);
                for(int k=0;k<count;k++){
                    double x0=Math.Round(random.NextDouble()*16-11,1),w=Math.Round(1+random.NextDouble()*2.5,1);
                    double s0=Math.Round(random.NextDouble()*8,1),h=Math.Round(1+random.NextDouble()*2.5,1);
                    raw.Add((x0,x0+w,s0,s0+h));
                }
                AsteriaWalkArea area=this.Boxes(raw.ToArray());
                double x=random.NextDouble()*20-10,s=random.NextDouble()*10;
                Assert.That(area.Settle(ref x,ref s),Is.True);
                for(int step=0;step<300;step++){
                    double angle=random.NextDouble()*Math.PI*2,distance=random.NextDouble()*0.25*3;
                    area.Move(ref x,ref s,Math.Sin(angle)*distance,Math.Cos(angle)*distance);
                    Assert.That(area.IsFree(x,s),Is.True,"例 "+i+" 歩 "+step+": ("+x+", "+s+")");
                }
            }
        }

        /// <summary>
        /// 歩ける所が無ければ（範囲全体が箱に覆われている）Fail Closed: Settle は false で位置を動かさず、理由と回数を残す。
        /// 歩行に入ろうとしても入らず（状態を変えない）、歩行中の引き継ぎでも位置は動かない。
        /// </summary>
        [Test]
        public void SettleFailsClosedWhenNothingIsWalkable(){
            AsteriaWalkArea area=this.Boxes((-13,13,-16,261));   // 広げると範囲全体を覆う
            double x=3.25,s=40.5;
            Assert.That(area.Settle(ref x,ref s),Is.False);
            Assert.That(x,Is.EqualTo(3.25));Assert.That(s,Is.EqualTo(40.5),"動かさない");
            Assert.That(area.LastSettleFailure,Is.Not.Null.And.Not.Empty);
            Assert.That(area.SettleFailureCount,Is.EqualTo(1));

            AsteriaFreeCameraModel m=this.Model();
            Assert.That(m.EnterWalk(area,3.25,40.5,0,0),Is.False,"歩ける所が無ければ歩行に入らない");
            Assert.That(m.Walking,Is.False);
            Assert.That(area.SettleFailureCount,Is.EqualTo(2));
        }

        /// <summary>
        /// 重なって連鎖する箱の塊が上限（<see cref="AsteriaWalkArea.MaxSettleCluster"/>）を超える所では、寄せ先を探さず Fail Closed にする。
        /// 歩行中の引き継ぎ（SyncFrom）でその中へ置かれても、位置は今の歩ける所のまま動かない。
        /// </summary>
        [Test]
        public void SyncIntoAnOversizedObstacleClusterKeepsThePosition(){
            var raw=new List<(double,double,double,double)>();
            for(int k=0;k<AsteriaWalkArea.MaxSettleCluster+2;k++){raw.Add((-3,3,40+0.1*k,41+0.1*k));}   // 広げると互いに重なる連鎖
            AsteriaWalkArea area=this.Boxes(raw.ToArray());
            AsteriaFreeCameraModel m=this.Model();
            Assert.That(m.EnterWalk(area,8,10,0,0),Is.True,"塊の外から入る");
            this.frame.ToBody(0,1.7,41,out double bx,out double by,out double bz);
            m.SyncFrom(bx,by,bz,this.frame.EastX,this.frame.EastY,this.frame.EastZ);
            Assert.That(m.WalkX,Is.EqualTo(8).Within(1e-6));Assert.That(m.WalkS,Is.EqualTo(10).Within(1e-6),"寄せられないので動かさない");
            Assert.That(m.Yaw/Deg,Is.EqualTo(90).Within(1e-3),"向きは引き継ぐ");
            Assert.That(area.SettleFailureCount,Is.EqualTo(1));
        }

        /// <summary>目の高さは常に床 + 1.7 m（歩く・見回す・上下の入力・斜めの入力の間）。</summary>
        [Test]
        public void EyeHeightStaysAtFloorPlusEyeHeight(){
            AsteriaFreeCameraModel m=this.Walker(2,10,30);
            var random=new System.Random(7);
            for(int i=0;i<2000;i++){
                var move=new Vector3((float)(random.NextDouble()*2-1),(float)(random.NextDouble()*2-1),(float)(random.NextDouble()*2-1));
                var look=new Vector2((float)((random.NextDouble()-0.5)*0.2),(float)((random.NextDouble()-0.5)*0.2));
                m.Step(random.NextDouble()*0.2,move,look,random.NextDouble()<0.3?AsteriaFreeCamera.BoostFactor:1);
                Assert.That(m.HeightAboveFloor,Is.EqualTo(AsteriaFreeCameraModel.EyeHeight).Within(1e-6),"歩 "+i);
                Assert.That(m.Walking,Is.True);
            }
        }

        /// <summary>仰角 −60° で W を押しても水平に進む（下へ潜らない・遅くならない）。上下の入力（E・Q）は効かない。</summary>
        [Test]
        public void LookingDownStillWalksHorizontally(){
            AsteriaFreeCameraModel m=this.Walker(0,20,0,-60);
            m.Step(1,Forward,Vector2.zero,1);
            Assert.That(m.WalkS,Is.EqualTo(20+AsteriaWalkArea.WalkSpeed).Within(1e-9),"水平の速さは 1.3 m/s のまま");
            Assert.That(m.HeightAboveFloor,Is.EqualTo(AsteriaFreeCameraModel.EyeHeight).Within(1e-6));
            m.Step(1,new Vector3(0,1,0),Vector2.zero,1);
            Assert.That(m.WalkS,Is.EqualTo(20+AsteriaWalkArea.WalkSpeed).Within(1e-9),"上の入力では動かない");
            Assert.That(m.HeightAboveFloor,Is.EqualTo(AsteriaFreeCameraModel.EyeHeight).Within(1e-6));
            m.Forward(out double fx,out double fy,out double fz);
            this.frame.DirectionToLocal(fx,fy,fz,out _,out double upward,out double northward);
            Assert.That(Math.Asin(upward)/Deg,Is.EqualTo(-60).Within(1e-4),"視線は見下ろしたまま");
            Assert.That(northward,Is.GreaterThan(0));
        }

        /// <summary>
        /// 惑星の半径（6.5e6 m）の位置で 1 万歩（dt = 0.01 秒、北へ 1.3 cm ずつ。続けて東へ 1,000 歩）歩いた後も、位置は解析の値と 1 mm 以内、目の高さも 1 mm 以内。
        /// （位置は通りの局所の倍精度で持ち、天体座標は毎回原点から作る。float に途中で落とすと 0.5 m の刻みになる）
        /// </summary>
        [Test]
        public void TenThousandStepsAtPlanetaryCoordinatesStayWithinOneMillimetre(){
            AsteriaFreeCameraModel m=this.Walker(-6,0,0);
            for(int i=0;i<10000;i++){m.Step(0.01,Forward,Vector2.zero,1);}
            var right=new Vector3(1,0,0);
            for(int i=0;i<1000;i++){m.Step(0.01,right,Vector2.zero,1);}
            double expectedS=0.013*10000,expectedX=-6+0.013*1000;
            Assert.That(m.WalkS,Is.EqualTo(expectedS).Within(1e-6));
            Assert.That(m.WalkX,Is.EqualTo(expectedX).Within(1e-6));
            this.frame.ToBody(expectedX,AsteriaFreeCameraModel.EyeHeight,expectedS,out double ex,out double ey,out double ez);
            double error=Math.Sqrt((m.X-ex)*(m.X-ex)+(m.Y-ey)*(m.Y-ey)+(m.Z-ez)*(m.Z-ez));
            Assert.That(error,Is.LessThan(1e-3),"天体座標の誤差（m）");
            Assert.That(Math.Sqrt(m.X*m.X+m.Y*m.Y+m.Z*m.Z),Is.GreaterThan(6.4e6));
            Assert.That(m.HeightAboveFloor,Is.EqualTo(AsteriaFreeCameraModel.EyeHeight).Within(1e-3));
        }

        /// <summary>空中通路への移動（キー 1・2 の Teleport）で歩行をやめ、飛行の速さ（高さに比例）と上下の入力が戻る。</summary>
        [Test]
        public void TeleportLeavesWalkingAndRestoresFlight(){
            AsteriaFreeCameraModel m=this.Walker(0,10,0);
            Assert.That(m.Walking,Is.True);
            this.frame.ToBody(0,900,0,out double x,out double y,out double z);
            m.Teleport(x,y,z,0,0);
            Assert.That(m.Walking,Is.False);
            double h0=m.HeightAboveGround;
            m.Step(1,new Vector3(0,1,0),Vector2.zero,1);
            Assert.That(m.HeightAboveGround-h0,Is.EqualTo(m.Speed(h0)).Within(m.Speed(h0)*0.01),"上の入力で高さに比例した速さで昇る");
        }

        /// <summary>歩行の間に物語や撮影がカメラを置いても、引き継ぐときは通りの範囲へ写して目の高さへ戻す（SyncFrom）。</summary>
        [Test]
        public void SyncWhileWalkingProjectsOntoTheStreet(){
            AsteriaFreeCameraModel m=this.Walker(0,0,0);
            this.frame.ToBody(30,40,300,out double x,out double y,out double z);
            m.SyncFrom(x,y,z,this.frame.EastX,this.frame.EastY,this.frame.EastZ);
            Assert.That(m.Walking,Is.True);
            Assert.That(m.WalkX,Is.EqualTo(AsteriaWalkArea.HalfWidth).Within(1e-9));
            Assert.That(m.WalkS,Is.EqualTo(AsteriaWalkArea.NorthEnd).Within(1e-9));
            Assert.That(m.HeightAboveFloor,Is.EqualTo(AsteriaFreeCameraModel.EyeHeight).Within(1e-6));
            Assert.That(m.Yaw/Deg,Is.EqualTo(90).Within(1e-3),"東を向く");
        }
    }
}
