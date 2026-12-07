using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>索の部分。</summary>
    public enum AsteriaTetherPart{
        /// <summary>主索の L1 から下（摺動子まで）。</summary>
        Main=0,
        /// <summary>主索の L1 から上（衛星の表面の錨まで）。</summary>
        Anchor=1,
        /// <summary>下端をレールの面へ引き寄せる補助の索（扇）。</summary>
        Bridle=2,
    }

    /// <summary>摺動子の種類。</summary>
    public enum AsteriaSliderKind{
        /// <summary>主索の下端の摺動子。</summary>
        Foot=0,
        /// <summary>補助の索の下端の摺動子。</summary>
        Bridle=1,
        /// <summary>レールを走る予備の摺動子。</summary>
        Spare=2,
    }

    /// <summary>索の 1 区間（直線の角柱）。位置は天体座標（惑星の中心から、m）。</summary>
    public readonly struct AsteriaTetherPiece{
        public readonly AsteriaTetherPart Part;
        public readonly double StartX,StartY,StartZ,EndX,EndY,EndZ;
        /// <summary>両端の断面の幅（m）。</summary>
        public readonly double StartWidth,EndWidth;
        /// <summary>区間の始まりの UV0.x（m。トラスの区切りの模様の位相）。</summary>
        public readonly double UvStart;
        /// <summary>長さの向きの分割の数。</summary>
        public readonly int Along;

        public AsteriaTetherPiece(AsteriaTetherPart part,double sx,double sy,double sz,double ex,double ey,double ez,double startWidth,double endWidth,double uvStart,int along){
            this.Part=part;this.StartX=sx;this.StartY=sy;this.StartZ=sz;this.EndX=ex;this.EndY=ey;this.EndZ=ez;
            this.StartWidth=startWidth;this.EndWidth=endWidth;this.UvStart=uvStart;this.Along=along;
        }

        /// <summary>区間の長さ（m）。</summary>
        public double Length{
            get{
                double dx=this.EndX-this.StartX,dy=this.EndY-this.StartY,dz=this.EndZ-this.StartZ;
                return Math.Sqrt(dx*dx+dy*dy+dz*dz);
            }
        }
    }

    /// <summary>レールの上の摺動子（箱）。局所座標の約束はリングの区間と同じ（X = 接線、Y = レールの面の法線、Z = 外向き）。</summary>
    public readonly struct AsteriaSlider{
        public readonly AsteriaSliderKind Kind;
        /// <summary>レールの角度（度、リングの角度の基準）。</summary>
        public readonly double AngleDeg;
        /// <summary>箱の中心と局所の軸（天体座標）。</summary>
        public readonly AsteriaRingPiece Frame;
        /// <summary>箱の大きさ（m。閃光の分を含む）: 接線の向き、法線の向き、外向き。</summary>
        public readonly double Length,Height,Depth;
        /// <summary>レールの欠けた区間の端を跳ぶときの閃光（0〜1）。</summary>
        public readonly double Flash;

        public AsteriaSlider(AsteriaSliderKind kind,double angleDeg,AsteriaRingPiece frame,double length,double height,double depth,double flash){
            this.Kind=kind;this.AngleDeg=angleDeg;this.Frame=frame;this.Length=length;this.Height=height;this.Depth=depth;this.Flash=flash;
        }

        /// <summary>箱を囲む球の半径（m）。</summary>
        public double BoundingRadius=>0.5*Math.Sqrt(this.Length*this.Length+this.Height*this.Height+this.Depth*this.Depth);
    }

    /// <summary>衛星の 1 つの位置に対する索の形（AsteriaTetherModel.Shape）。位置は天体座標（惑星の中心から、m）。</summary>
    public sealed class AsteriaTetherShape{
        /// <summary>衛星の中心。</summary>
        public double MoonX,MoonY,MoonZ;
        /// <summary>衛星の表面の錨（主索の上端。表面から少し中へ入れる）。</summary>
        public double AnchorX,AnchorY,AnchorZ;
        /// <summary>惑星と衛星の L1（衛星の向き、寸法表の l1FromPlanet）。</summary>
        public double L1X,L1Y,L1Z;
        /// <summary>主索の下端（下端の摺動子の外面の中央）。</summary>
        public double FootX,FootY,FootZ;
        /// <summary>補助の索の分かれ目（主索の上、下端から JunctionDistance）。</summary>
        public double JunctionX,JunctionY,JunctionZ;
        /// <summary>下端のレールの角度（度。衛星の向きをレールの面へ投影した向き）。</summary>
        public double FootAngleDeg;
        /// <summary>衛星の向きとレールの面のなす角（度、北が正）。</summary>
        public double MoonLatitudeDeg;
        /// <summary>補助の索の扇の半分の開き（度、レールの角度）。</summary>
        public double FanHalfAngleDeg;
        /// <summary>補助の索の下端（[0] = 角度の大きい側、[1] = 小さい側。x, y, z）。</summary>
        public readonly double[,] BridleFeet=new double[2,3];
        public readonly List<AsteriaTetherPiece> Pieces=new();
        public readonly List<AsteriaSlider> Sliders=new();
    }

    /// <summary>
    /// イシュアの索（設計書 DevelopmentDocs/Plans/AsteriaOrbitalMining.md §3.2 方式 A、§7、§8）の寸法と形。寸法は寸法表の moons[].tether と rings。
    /// <list type="bullet">
    /// <item>主索: 衛星の表面（錨）→ 惑星と衛星の L1（惑星から l1FromPlanet）→ 下端。L1 より上は衛星の向きの直線、下は L1 から下端への直線。</item>
    /// <item>下端: レール（半径 lowerEndRadius のリング。リング A）の外側を滑る摺動子。角度は衛星の向きをレールの面へ投影した向き。
    /// 衛星の軌道はレールの面に対して傾く（イシュアは 2°）ので、L1 は面から最大 l1 × sin i 離れ、主索は面へ斜めに（最大約 2.1°）降りて、下端はいつも面の上にある。</item>
    /// <item>補助の索（扇）: 主索の分かれ目から、下端の前後の摺動子へ 2 本。L1 が面から離れるほど開き、面を横切るとき閉じる（§8 の 8「月の振り子」。力は求めない見た目）。</item>
    /// <item>予備の摺動子: 下端から決まった角度だけ離れてレールを走る（seed から決定論）。</item>
    /// </list>
    /// 下端は惑星と一緒に回る地面に対して、(2π/自転周期 − 2π/公転周期) × レールの半径 の速さで西へ滑ります（寸法表の sliderSpeed）。
    /// 形は衛星の位置だけから決まります（同じ位置なら同じ形）。物語の時刻での衛星の位置は MoonPosition（惑星の自転を差し引いた暦）。
    /// 太さと摺動子の大きさは見た目の値（遠景で線と光点に見える大きさ。力学から決めた値ではない）。
    /// </summary>
    public sealed class AsteriaTetherModel{
        /// <summary>主索の幅（m）: 下端と、L1 より上。間は中心からの距離で直線に太る（張力は L1 で最大）。</summary>
        public const double FootWidth=6000,TopWidth=30000;
        /// <summary>補助の索の幅（m）。</summary>
        public const double BridleWidth=2000;
        /// <summary>補助の索の分かれ目の、下端からの距離（m）。</summary>
        public const double JunctionDistance=1500000;
        /// <summary>補助の索の扇の半分の開き（度）: L1 が面の上にあるときと、最も離れたとき。</summary>
        public const double FanMinDeg=0.6,FanMaxDeg=3.0;
        /// <summary>錨を衛星の表面から中へ入れる深さ（m。地形の起伏で浮かないように）。</summary>
        public const double AnchorDepth=5000;
        /// <summary>下端の摺動子の大きさ（m）: 接線の向き、法線の向き、外向き。</summary>
        public const double FootSliderLength=40000,FootSliderHeight=8000,FootSliderDepth=8000;
        /// <summary>補助の索と予備の摺動子の大きさ（m）。</summary>
        public const double SmallSliderLength=24000,SmallSliderHeight=5000,SmallSliderDepth=5000;
        /// <summary>摺動子とレール（トラスと軌道都市の外面）の隙間（m）。</summary>
        public const double SliderGap=1000;
        /// <summary>予備の摺動子の数。下端から約 90° ごと（±10° のばらつき）。</summary>
        public const int SpareCount=3;
        /// <summary>閃光: 欠けた区間の端からの弧の長さのぼかし（m）と、端での大きさの倍率の増し分。</summary>
        public const double FlashSigma=20000,FlashGrowth=1.5;
        /// <summary>細かい区間の長さ（m）と三角形の辺（m）。下端の近く（中心から FineRadius 以内）と L1 より上で使う。</summary>
        public const double FinePieceLength=100000,FineEdge=5000;
        /// <summary>粗い区間の長さ（m）と三角形の辺（m）。</summary>
        public const double CoarsePieceLength=1000000,CoarseEdge=50000;
        /// <summary>細かい区間にする中心からの距離（m）。移民船の待機軌道（16,000 km）と降下の経路の全体を含む。</summary>
        public const double FineRadius=30000000;
        /// <summary>トラスの区切りの模様の間隔（m）と、弦材の模様の幅（m。材質の値と同じ）。</summary>
        public const double Bay=20000,PatternWidth=6000;

        /// <summary>索を持つ衛星。</summary>
        public readonly AsteriaMoon Moon;
        /// <summary>下端の摺動子が走るレールのリング。</summary>
        public readonly AsteriaRing Rail;
        /// <summary>寸法表: L1 の惑星の中心からの距離、レールの半径（m）、下端の地面に対する速さ（m/s）。</summary>
        public readonly double L1Distance,RailRadius,SliderSpeed;
        /// <summary>惑星の自転周期（s）。</summary>
        public readonly double RotationPeriod;
        /// <summary>摺動子の内面のレールの中心線からの距離（m。トラスと軌道都市の外面 + 隙間）。</summary>
        public readonly double SliderInnerOffset;
        /// <summary>予備の摺動子の、下端からの角度（度）。</summary>
        public readonly double[] SpareOffsetsDeg=new double[SpareCount];

        public AsteriaTetherModel(AsteriaWorld world){
            if(world==null){throw new ArgumentNullException(nameof(world));}
            AsteriaMoon[] moons=AsteriaMoon.Read(world);
            IReadOnlyList<AsteriaNode> nodes=world.Root.Children("moons");
            AsteriaNode tether=null;
            for(int k=0;k<nodes.Count;k++){
                if(!nodes[k].Has("tether")){continue;}
                if(tether!=null){throw new FormatException("寸法表に索を持つ衛星が 2 つ以上あります。");}
                tether=nodes[k].Child("tether");
                this.Moon=moons[k];
            }
            if(tether==null){throw new KeyNotFoundException("寸法表の衛星に tether がありません。");}
            this.L1Distance=tether.Number("l1FromPlanet");
            this.RailRadius=tether.Number("lowerEndRadius");
            this.SliderSpeed=tether.Number("sliderSpeed");
            this.RotationPeriod=world.Node("planet").Number("rotationPeriod");
            var rings=new AsteriaRingModel(world);
            if(rings.RailIndex<0){throw new KeyNotFoundException("寸法表に半径 "+this.RailRadius+" m のリング（索のレール）がありません。");}
            this.Rail=rings.Rings[rings.RailIndex];
            this.SliderInnerOffset=0.5*Math.Max(this.Rail.Width,this.Rail.CityCount>0?rings.CityWidth:0)+SliderGap;
            if(!(this.L1Distance>this.RailRadius)||!(this.Moon.SemiMajorAxis-this.Moon.Radius>this.L1Distance)){
                throw new FormatException("寸法表の索の寸法が、レール < L1 < 衛星の表面 になっていません。");
            }
            for(int k=0;k<SpareCount;k++){
                double jitter=AsteriaHash.Unit(AsteriaHash.Hash4((uint)k,0x7E7u,world.Seed,0x51DEu))-0.5;
                this.SpareOffsetsDeg[k]=360.0*(k+1)/(SpareCount+1)+20*jitter;
            }
        }

        /// <summary>下端が地面に対して西へ回る角速度（rad/s）: 2π/自転周期 − 2π/公転周期。</summary>
        public double GroundAngularRate=>2*Math.PI/this.RotationPeriod-2*Math.PI/this.Moon.PeriodSeconds;

        /// <summary>下端の地面に対する速さ（m/s。レールの半径 × GroundAngularRate。寸法表の sliderSpeed と一致する）。</summary>
        public double FootGroundSpeed=>this.RailRadius*this.GroundAngularRate;

        /// <summary>
        /// 元期から t 秒後の衛星の位置（天体座標 = 惑星と一緒に回る座標、惑星の中心から、m）。AsteriaMoon.Position（元期の惑星の向きに固定した暦）を、
        /// 惑星の自転の角度だけ北極の周りに戻した位置です。t = 0 では AsteriaMoon.Position(0)（Scene の衛星の位置）と同じです。
        /// phaseShiftDeg は元期の位相（寸法表 phaseAtEpochDeg）に足す角度（位相を決める検討用。既定 0）。
        /// </summary>
        public void MoonPosition(double t,out double x,out double y,out double z,double phaseShiftDeg=0){
            this.Moon.Position(t+phaseShiftDeg/360.0*this.Moon.PeriodSeconds,out double bx,out double by,out double bz);
            AsteriaFrames.BodyToLayout(bx,by,bz,out double lx,out double ly,out double lz);
            double theta=-2*Math.PI*t/this.RotationPeriod,c=Math.Cos(theta),s=Math.Sin(theta);
            AsteriaFrames.LayoutToBody(c*lx-s*ly,s*lx+c*ly,lz,out x,out y,out z);
        }

        /// <summary>主索の幅（m）: 中心からの距離 radius の点で。</summary>
        public double MainWidthAt(double radius){
            double f=Math.Clamp((radius-this.RailRadius)/(this.L1Distance-this.RailRadius),0,1);
            return FootWidth+(TopWidth-FootWidth)*f;
        }

        /// <summary>レールの角度（度）での閃光（0〜1）: 欠けた区間の端で 1、端から弧の長さ FlashSigma ごとに exp(−d²) で弱まる。</summary>
        public double GapFlash(double angleDeg){
            double degrees=this.Rail.DegreesToNearestGapEdge(angleDeg);
            if(double.IsInfinity(degrees)){return 0;}
            double d=degrees*(Math.PI/180)*this.RailRadius/FlashSigma;
            return Math.Exp(-d*d);
        }

        /// <summary>衛星の中心が (x, y, z)（天体座標、m）にあるときの索の形。withPieces が false なら区間（Pieces）を作らず、点と摺動子だけを求めます。</summary>
        public AsteriaTetherShape Shape(double moonX,double moonY,double moonZ,bool withPieces=true){
            double distance=Math.Sqrt(moonX*moonX+moonY*moonY+moonZ*moonZ);
            if(!(distance>this.L1Distance)){throw new ArgumentOutOfRangeException(nameof(moonX),"衛星が L1 より内側にあります。");}
            double cx=moonX/distance,cy=moonY/distance,cz=moonZ/distance;
            var shape=new AsteriaTetherShape{MoonX=moonX,MoonY=moonY,MoonZ=moonZ};
            double anchor=distance-this.Moon.Radius+AnchorDepth;
            shape.AnchorX=cx*anchor;shape.AnchorY=cy*anchor;shape.AnchorZ=cz*anchor;
            shape.L1X=cx*this.L1Distance;shape.L1Y=cy*this.L1Distance;shape.L1Z=cz*this.L1Distance;
            double sine=this.Rail.PlaneSine(cx,cy,cz);
            shape.MoonLatitudeDeg=Math.Asin(Math.Clamp(sine,-1,1))*(180/Math.PI);
            shape.FootAngleDeg=this.Rail.AngleOf(cx,cy,cz);
            // 扇の開き: L1 がレールの面から離れるほど開く（軌道の傾きで決まる最大で FanMaxDeg）
            double maxSine=Math.Sin(this.Moon.InclinationDeg*(Math.PI/180));
            double open=maxSine>1e-9?Math.Min(1,Math.Abs(sine)/maxSine):0;
            shape.FanHalfAngleDeg=FanMinDeg+(FanMaxDeg-FanMinDeg)*open;
            // 摺動子
            AsteriaSlider foot=this.Slider(AsteriaSliderKind.Foot,shape.FootAngleDeg);
            shape.Sliders.Add(foot);
            AsteriaSlider ahead=this.Slider(AsteriaSliderKind.Bridle,shape.FootAngleDeg+shape.FanHalfAngleDeg);
            AsteriaSlider behind=this.Slider(AsteriaSliderKind.Bridle,shape.FootAngleDeg-shape.FanHalfAngleDeg);
            shape.Sliders.Add(ahead);
            shape.Sliders.Add(behind);
            foreach(double offset in this.SpareOffsetsDeg){shape.Sliders.Add(this.Slider(AsteriaSliderKind.Spare,shape.FootAngleDeg+offset));}
            // 主索の下端は下端の摺動子の外面（閃光で大きくなっても索は外面の基準の位置につなぐ）
            this.OuterFace(shape.FootAngleDeg,FootSliderDepth,out shape.FootX,out shape.FootY,out shape.FootZ);
            double mx=shape.L1X-shape.FootX,my=shape.L1Y-shape.FootY,mz=shape.L1Z-shape.FootZ;
            double mainLength=Math.Sqrt(mx*mx+my*my+mz*mz);
            double ux=mx/mainLength,uy=my/mainLength,uz=mz/mainLength;
            shape.JunctionX=shape.FootX+ux*JunctionDistance;shape.JunctionY=shape.FootY+uy*JunctionDistance;shape.JunctionZ=shape.FootZ+uz*JunctionDistance;
            // 補助の索の下端（前後の摺動子の外面）
            for(int k=0;k<2;k++){
                this.OuterFace((k==0?ahead:behind).AngleDeg,SmallSliderDepth,out double bx,out double by,out double bz);
                shape.BridleFeet[k,0]=bx;shape.BridleFeet[k,1]=by;shape.BridleFeet[k,2]=bz;
            }
            if(!withPieces){return shape;}
            // 主索（下端 → L1）: 中心から FineRadius までは細かく、その先は粗く
            double fx=shape.FootX,fy=shape.FootY,fz=shape.FootZ;
            double fd=fx*ux+fy*uy+fz*uz,ff=fx*fx+fy*fy+fz*fz;
            double fine=Math.Clamp(-fd+Math.Sqrt(Math.Max(0,fd*fd-ff+FineRadius*FineRadius)),0,mainLength);
            this.AddLine(shape,AsteriaTetherPart.Main,fx,fy,fz,ux,uy,uz,0,fine,FinePieceLength,FineEdge,0);
            this.AddLine(shape,AsteriaTetherPart.Main,fx,fy,fz,ux,uy,uz,fine,mainLength,CoarsePieceLength,CoarseEdge,0);
            // 主索（L1 → 錨）
            double ax=shape.AnchorX-shape.L1X,ay=shape.AnchorY-shape.L1Y,az=shape.AnchorZ-shape.L1Z;
            double anchorLength=Math.Sqrt(ax*ax+ay*ay+az*az);
            this.AddLine(shape,AsteriaTetherPart.Anchor,shape.L1X,shape.L1Y,shape.L1Z,ax/anchorLength,ay/anchorLength,az/anchorLength,0,anchorLength,FinePieceLength,FineEdge,mainLength);
            // 補助の索（分かれ目 → 前後の摺動子の外面）
            for(int k=0;k<2;k++){
                double bx=shape.BridleFeet[k,0],by=shape.BridleFeet[k,1],bz=shape.BridleFeet[k,2];
                double dx=bx-shape.JunctionX,dy=by-shape.JunctionY,dz=bz-shape.JunctionZ;
                double length=Math.Sqrt(dx*dx+dy*dy+dz*dz);
                this.AddLine(shape,AsteriaTetherPart.Bridle,shape.JunctionX,shape.JunctionY,shape.JunctionZ,dx/length,dy/length,dz/length,0,length,FinePieceLength,FineEdge,0);
            }
            return shape;
        }

        /// <summary>レールの角度 angleDeg の摺動子（閃光の分だけ大きくする）。</summary>
        private AsteriaSlider Slider(AsteriaSliderKind kind,double angleDeg){
            double a=AsteriaRing.Wrap(angleDeg);
            bool foot=kind==AsteriaSliderKind.Foot;
            double length=foot?FootSliderLength:SmallSliderLength,height=foot?FootSliderHeight:SmallSliderHeight,depth=foot?FootSliderDepth:SmallSliderDepth;
            double flash=this.GapFlash(a);
            double grow=1+FlashGrowth*flash;
            // 大きくしても内面はレールから離れたまま（中心を外へずらす）
            double center=this.RailRadius+this.SliderInnerOffset+0.5*depth*grow;
            AsteriaRingPiece frame=this.Rail.Frame("Slider",a,center);
            return new AsteriaSlider(kind,a,frame,length*grow,height*grow,depth*grow,flash);
        }

        /// <summary>閃光の無い摺動子の外面の中央（索をつなぐ点）。</summary>
        private void OuterFace(double angleDeg,double depth,out double x,out double y,out double z){
            AsteriaRingPiece p=this.Rail.Frame("Face",AsteriaRing.Wrap(angleDeg),this.RailRadius+this.SliderInnerOffset+depth);
            x=p.X;y=p.Y;z=p.Z;
        }

        /// <summary>直線 origin + s·u の s0..s1 を、pieceLength 以下の等しい長さの区間に分けて加えます。uvOrigin は s = 0 の点の模様の位相（m）。</summary>
        private void AddLine(AsteriaTetherShape shape,AsteriaTetherPart part,double ox,double oy,double oz,double ux,double uy,double uz,
            double s0,double s1,double pieceLength,double edge,double uvOrigin){
            double span=s1-s0;
            if(!(span>1)){return;}
            int count=(int)Math.Ceiling(span/pieceLength);
            double step=span/count;
            int along=Math.Max(1,(int)Math.Ceiling(step/edge));
            for(int k=0;k<count;k++){
                double a=s0+step*k,b=s0+step*(k+1);
                double sx=ox+ux*a,sy=oy+uy*a,sz=oz+uz*a,ex=ox+ux*b,ey=oy+uy*b,ez=oz+uz*b;
                double w0,w1;
                switch(part){
                    case AsteriaTetherPart.Main:
                        w0=this.MainWidthAt(Math.Sqrt(sx*sx+sy*sy+sz*sz));
                        w1=this.MainWidthAt(Math.Sqrt(ex*ex+ey*ey+ez*ez));
                        break;
                    case AsteriaTetherPart.Anchor:w0=w1=TopWidth;break;
                    default:w0=w1=BridleWidth;break;
                }
                double phase=(uvOrigin+a)%Bay;
                shape.Pieces.Add(new AsteriaTetherPiece(part,sx,sy,sz,ex,ey,ez,w0,w1,phase,along));
            }
        }
    }
}
