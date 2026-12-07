using System;
using System.Collections.Generic;

namespace Omni.Asteria{
    /// <summary>通りの局所座標（x = 東、s = 北、m）の軸にそろえた長方形（歩行の障害物）。境の上は外として扱う（縁に沿って滑れる）。</summary>
    public readonly struct AsteriaWalkBox{
        public readonly double MinX,MaxX,MinS,MaxS;
        public AsteriaWalkBox(double minX,double maxX,double minS,double maxS){
            if(!(maxX>minX)||!(maxS>minS)){throw new ArgumentException("障害物の大きさが不正です。");}
            this.MinX=minX;this.MaxX=maxX;this.MinS=minS;this.MaxS=maxS;
        }
        /// <summary>中心 (x, s) と大きさ（東西、南北）の長方形。</summary>
        public static AsteriaWalkBox Centered(double x,double s,double sizeX,double sizeS)=>new(x-sizeX/2,x+sizeX/2,s-sizeS/2,s+sizeS/2);
        /// <summary>四方へ margin m 広げた長方形。</summary>
        public AsteriaWalkBox Inflate(double margin)=>new(this.MinX-margin,this.MaxX+margin,this.MinS-margin,this.MaxS+margin);
        /// <summary>内側（境を含まない）か。</summary>
        public bool Contains(double x,double s)=>x>this.MinX&&x<this.MaxX&&s>this.MinS&&s<this.MaxS;
    }

    /// <summary>
    /// 夜の通りを歩ける範囲（計画書 DevelopmentDocs/Plans/AsteriaNightStreet.md「決定案」の自由歩行）。|x| ≤ <see cref="HalfWidth"/>、s = <see cref="SouthEnd"/>〜<see cref="NorthEnd"/> m
    /// （北端は見えない境で静かに止める）。障害物は静止物の外接箱を <see cref="Margin"/> m 広げた長方形（カメラの半径の分）。
    /// 移動は 1 歩 <see cref="MaxSubstep"/> m 以下に分け、各歩で東西・南北の順に判定して、障害物の縁で止める（すり抜けない。縁に沿って滑る）。
    /// 純粋な計算（Unity に依存しない）。
    /// </summary>
    public sealed class AsteriaWalkArea{
        /// <summary>壁から壁まで 25 m（面 x = ±12.5 m）から、カメラの半径 0.5 m 内側。</summary>
        public const double HalfWidth=12.0;
        /// <summary>歩ける区間の南端・北端（s、m）。</summary>
        public const double SouthEnd=-15.5,NorthEnd=260.0;
        /// <summary>障害物（静止物の外接箱）を広げる幅（m。カメラの半径）。</summary>
        public const double Margin=0.5;
        /// <summary>歩く速さ（m/s。寸法表の walkSpeed）。左 Shift で <see cref="AsteriaFreeCamera.BoostFactor"/> 倍。</summary>
        public const double WalkSpeed=1.3;
        /// <summary>判定の 1 歩の上限（m）。障害物の最小の幅（柱 0.8 m + 2 × Margin = 1.8 m）より十分小さい。</summary>
        public const double MaxSubstep=0.25;
        /// <summary>1 回の Step で進める時間の上限（秒。止まった後の長いフレームで遠くへ飛ばない）。</summary>
        public const double MaxStepSeconds=1.0;

        private readonly AsteriaWalkBox[] obstacles;

        /// <summary>通りの枠。</summary>
        public AsteriaStreetFrame Frame{get;}
        /// <summary>広げた後の障害物（通りの局所 x・s）。</summary>
        public IReadOnlyList<AsteriaWalkBox> Obstacles=>this.obstacles;

        /// <param name="frame">通りの枠（原点 O、向き）。</param>
        /// <param name="solids">静止物の外接箱（通りの局所 x・s。広げる前）。</param>
        public AsteriaWalkArea(AsteriaStreetFrame frame,IEnumerable<AsteriaWalkBox> solids){
            if(!frame.IsValid){throw new ArgumentException("通りの枠がありません。",nameof(frame));}
            this.Frame=frame;
            var list=new List<AsteriaWalkBox>();
            if(solids!=null){foreach(AsteriaWalkBox b in solids){list.Add(b.Inflate(Margin));}}
            this.obstacles=list.ToArray();
        }

        /// <summary>
        /// 通りの標準の範囲: 障害物は昇降台の柱 4 本（<see cref="AsteriaElevatorModel.PillarFootprints"/>）と、通りの壁際の設備（<see cref="AsteriaStreetLayout.WalkSolids"/>。
        /// 構造柱・動力の箱・ゲート・リフト・充電ドック）。段に依らない（遠くの段で設備を描いていなくても、歩けるのは目の高さの通りの中だけなので同じ）。
        /// </summary>
        public static AsteriaWalkArea ForStreet(AsteriaStreetFrame frame){
            var solids=new List<AsteriaWalkBox>(AsteriaElevatorModel.PillarFootprints());
            solids.AddRange(AsteriaStreetLayout.WalkSolids());
            return new(frame,solids);
        }

        /// <summary>(x, s) が歩ける所か（範囲の中で、どの障害物の内側でもない）。</summary>
        public bool IsFree(double x,double s){
            if(!(Math.Abs(x)<=HalfWidth)||!(s>=SouthEnd)||!(s<=NorthEnd)){return false;}
            foreach(AsteriaWalkBox b in this.obstacles){if(b.Contains(x,s)){return false;}}
            return true;
        }

        /// <summary>直近の <see cref="Settle"/> が歩ける所を見つけられなかった理由（成功なら null）。</summary>
        public string LastSettleFailure{get;private set;}
        /// <summary><see cref="Settle"/> が歩ける所を見つけられなかった回数（Fail Closed の記録）。</summary>
        public int SettleFailureCount{get;private set;}
        /// <summary>寄せ先を探すときに連鎖して重なる障害物の数の上限（これを超える塊は寄せ先を探さず Fail Closed にする）。</summary>
        public const int MaxSettleCluster=128;

        /// <summary>
        /// (x, s) を歩ける所（<see cref="IsFree"/>）へ寄せる。範囲へ収め、障害物の内側なら、歩ける所のうち最も近い点へ出す
        /// （壁際の設備の外縁は壁の外になりうるし、広げた箱どうしは重なりうるので、障害物の最も近い縁が歩ける所とは限らない。縁・範囲の端の交点を含めて、歩ける所だけを選ぶ）。
        /// 入るとき・引き継ぐときに使う。歩ける所が見つからなければ false を返し、x・s は動かさない（Fail Closed。<see cref="LastSettleFailure"/> に残す）。
        /// </summary>
        public bool Settle(ref double x,ref double s){
            double px=double.IsFinite(x)?x:0,ps=double.IsFinite(s)?s:0;
            px=Math.Clamp(px,-HalfWidth,HalfWidth);
            ps=Math.Clamp(ps,SouthEnd,NorthEnd);
            if(this.IsFree(px,ps)||this.TryNearestFree(px,ps,out px,out ps)){
                x=px;s=ps;this.LastSettleFailure=null;
                return true;
            }
            this.SettleFailureCount++;
            this.LastSettleFailure=FormattableString.Invariant($"歩ける所が見つかりません（x = {x:0.###}, s = {s:0.###}）。");
            return false;
        }

        /// <summary>
        /// (px, ps)（範囲の中で障害物の内側）から最も近い歩ける所。歩ける領域は軸にそろった長方形で囲まれるので、最も近い点は
        /// 「px または ps をそのままに、障害物の縁・範囲の端へ出した点」か「縁と縁の交点」のどれか。(px, ps) を含む障害物と、それに連鎖して重なる障害物の縁だけを候補にする。
        /// </summary>
        private bool TryNearestFree(double px,double ps,out double bestX,out double bestS){
            bestX=px;bestS=ps;
            var cluster=new List<AsteriaWalkBox>();
            foreach(AsteriaWalkBox b in this.obstacles){if(b.Contains(px,ps)){cluster.Add(b);}}
            // 重なる障害物を連鎖して加える（内部が重なるものだけ。縁が接するだけの箱は歩ける境になる）
            for(int i=0;i<cluster.Count;i++){
                AsteriaWalkBox c=cluster[i];
                foreach(AsteriaWalkBox b in this.obstacles){
                    if(b.MinX<c.MaxX&&b.MaxX>c.MinX&&b.MinS<c.MaxS&&b.MaxS>c.MinS&&!cluster.Contains(b)){cluster.Add(b);}
                }
                if(cluster.Count>MaxSettleCluster){return false;}
            }
            var xs=new List<double>{px,-HalfWidth,HalfWidth};
            var ss=new List<double>{ps,SouthEnd,NorthEnd};
            foreach(AsteriaWalkBox b in cluster){xs.Add(b.MinX);xs.Add(b.MaxX);ss.Add(b.MinS);ss.Add(b.MaxS);}
            double best=double.PositiveInfinity;
            bool found=false;
            double fx=px,fs=ps;
            void Try(double cx,double cs){
                double d=(cx-px)*(cx-px)+(cs-ps)*(cs-ps);
                if(d<best&&this.IsFree(cx,cs)){best=d;fx=cx;fs=cs;found=true;}
            }
            foreach(double cs in ss){Try(px,cs);}
            foreach(double cx in xs){
                Try(cx,ps);
                foreach(double cs in ss){Try(cx,cs);}
            }
            bestX=fx;bestS=fs;
            return found;
        }

        /// <summary>
        /// (x, s) から (dx, ds) m 進む。1 歩 MaxSubstep 以下に分け、各歩で東西を動かして範囲へ収め、障害物に入ったら入った側の縁で止める。続けて南北も同じ。
        /// 前提: (x, s) は歩ける所（<see cref="Settle"/> が true を返した後）。
        /// </summary>
        public void Move(ref double x,ref double s,double dx,double ds){
            if(!double.IsFinite(dx)||!double.IsFinite(ds)){return;}
            double distance=Math.Sqrt(dx*dx+ds*ds);
            if(!(distance>0)){return;}
            int steps=Math.Max(1,(int)Math.Ceiling(distance/MaxSubstep));
            double sx=dx/steps,ss=ds/steps;
            for(int i=0;i<steps;i++){
                double nx=Math.Clamp(x+sx,-HalfWidth,HalfWidth);
                foreach(AsteriaWalkBox b in this.obstacles){
                    if(b.Contains(nx,s)){nx=sx>0?b.MinX:b.MaxX;}
                }
                x=nx;
                double ns=Math.Clamp(s+ss,SouthEnd,NorthEnd);
                foreach(AsteriaWalkBox b in this.obstacles){
                    if(b.Contains(x,ns)){ns=ss>0?b.MinS:b.MaxS;}
                }
                s=ns;
            }
        }
    }
}
