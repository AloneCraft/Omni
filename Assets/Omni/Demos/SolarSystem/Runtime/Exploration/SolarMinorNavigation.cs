using System;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using L=Omni.Logical;

namespace Omni.SolarSystem.Exploration{
    /// <summary>SolarSystem の共通 UI 用の小天体への移動と周回。中心は毎更新 Logical で受け、半径と相対 offset だけを倍精度で扱う。</summary>
    public sealed class SolarMinorNavigation{
        public const double FrameSeconds=2.5,ApproachSeconds=8;
        private double elapsed,duration,radius;
        private Double3 startOffset,endOffset;
        public bool Active{get;private set;}
        public bool Moving=>this.Active&&this.elapsed<this.duration;
        /// <summary>移動の経過秒と長さ(Timeline の時刻と突き合わせる)。</summary>
        public double Elapsed=>this.elapsed;
        public double Duration=>this.duration;
        public double LookProgress=>SolarSystemMath.SmoothStep(Math.Min(1,this.elapsed/(this.duration*.4)));
        public ExplorationTargetId TargetId{get;private set;}
        public int Row{get;private set;}=-1;
        public L.Vector3 Position{get;private set;}
        public Double3 Offset{get;private set;}
        public static double MinimumDistance(double radius)=>radius+Math.Max(20,radius*.10);

        /// <summary>選択とは独立した明示移動。地表 provider のない小天体の Land は拒否し、開始時の raw 位置を保持する。</summary>
        public bool Begin(ExplorationTarget target,ExplorationAction action,L.Vector3 camera,L.Vector3 center){
            if(target==null||target.LegacyBody>=0||target.MinorRow<0||action!=ExplorationAction.Frame&&action!=ExplorationAction.Approach){return false;}
            Double3 offset=SolarSystemMath.Difference(camera,center);
            if(!offset.IsFinite||double.IsInfinity(offset.Length)){return false;}
            this.radius=target.RadiusMeters;
            double distance=action==ExplorationAction.Frame?Math.Max(this.radius*4,MinimumDistance(this.radius)):MinimumDistance(this.radius);
            // 中心と一致する開始位置でも移動先を原点へ偽装しない。相対視線の退化だけを固定方向で解決する。
            Double3 direction=offset.Length>0?offset.Normalized:new Double3(0,0,-1);
            this.startOffset=offset;this.endOffset=direction*distance;this.Offset=offset;
            this.Position=camera;this.TargetId=target.Id;this.Row=target.MinorRow;
            this.elapsed=0;this.duration=action==ExplorationAction.Frame?FrameSeconds:ApproachSeconds;this.Active=true;
            return true;
        }

        /// <summary>現在のoffsetとraw位置を維持し、自動移動だけ終了して手動周回を受ける。</summary>
        public void InterruptTravel(){if(this.Active){this.elapsed=this.duration;}}

        /// <summary>暦を評価した後の中心で更新する。周回/zoom は到着後だけ受け、取消後は position の raw 値を一切変更しない。</summary>
        public void Update(L.Vector3 center,double seconds,double orbitX=0,double orbitY=0,double scroll=0){
            if(!this.Active){return;}
            if(double.IsNaN(seconds)||double.IsInfinity(seconds)||seconds<0||!Finite(orbitX)||!Finite(orbitY)||!Finite(scroll)){throw new ArgumentOutOfRangeException(nameof(seconds));}
            if(this.Moving){
                this.elapsed=Math.Min(this.duration,this.elapsed+seconds);
                if(this.elapsed==0){return;}
                double t=SolarSystemMath.SmoothStep(this.elapsed/this.duration);
                double start=this.startOffset.Length,end=this.endOffset.Length;
                if(start>0){
                    double distance=t>=1?end:Math.Exp(Math.Log(start)*(1-t)+Math.Log(end)*t);
                    this.Offset=SolarSystemMath.Slerp(this.startOffset.Normalized,this.endOffset.Normalized,t)*distance;
                }else{this.Offset=this.endOffset*t;}
            }else{
                double length=this.Offset.Length;
                Double3 direction=this.Offset.Normalized;
                if(orbitX!=0||orbitY!=0){
                    direction=Rotate(direction,new Double3(0,1,0),orbitX*.25*Math.PI/180);
                    Double3 axis=Double3.Cross(new Double3(0,1,0),direction);
                    if(axis.Length<1e-8){axis=new Double3(1,0,0);}
                    Double3 pitched=Rotate(direction,axis.Normalized,orbitY*.25*Math.PI/180);
                    if(Math.Abs(pitched.Y)<.9998){direction=pitched;}
                }
                if(scroll!=0){length=Math.Max(MinimumDistance(this.radius),length*Math.Pow(1.2,-Math.Clamp(scroll,-100,100)));}
                if(orbitX!=0||orbitY!=0||scroll!=0){this.Offset=direction.Normalized*length;}
            }
            this.Position=SolarSystemMath.Add(center,SolarSystemMath.Vector(this.Offset));
        }

        /// <summary>追従を解除する。現在位置は保持し、再選択や履歴移動で呼ばない。</summary>
        public void Cancel(){this.Active=false;}
        private static bool Finite(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        private static Double3 Rotate(Double3 value,Double3 axis,double angle)=>value*Math.Cos(angle)+Double3.Cross(axis,value)*Math.Sin(angle)+axis*(Double3.Dot(axis,value)*(1-Math.Cos(angle)));
    }
}
