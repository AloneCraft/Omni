using System;
using UnityEngine;
using Omni.SolarSystem.Ephemeris;
using L=Omni.Logical;

namespace Omni.SolarSystem{
    /// <summary>SolarSystemの経路を、実Cameraを変更せず評価した姿勢。位置はLogicalメートル。</summary>
    public readonly struct SolarMotionPose{
        public readonly L.Vector3 Position;
        public readonly Quaternion Rotation;
        /// <summary>縦FOV(度)。0は現在のCameraの値を使う。</summary>
        public readonly float FieldOfView;
        public SolarMotionPose(L.Vector3 position,Quaternion rotation,float fieldOfView=0){this.Position=position;this.Rotation=rotation;this.FieldOfView=fieldOfView;}
    }
    /// <summary>移動の種類。開始時に経路が決まっている移動(着陸・旅行)は、粗い段階で覆えれば進める。</summary>
    public enum SolarMotionKind{Manual,Path}
    /// <summary>現在の描画完全性と独立した、経路に対する地表の移動許可。</summary>
    public interface ISolarSurfaceMotion{
        double HorizonSeconds{get;}
        double Rate{get;}
        string MotionStatus{get;}
        /// <summary>要求時刻(秒)の姿勢を先読みし、今回進める秒数を返す。停止中も要求を更新する。</summary>
        double AdvanceMotion(SolarBody body,double deltaSeconds,Func<double,SolarMotionPose> sample,SolarMotionKind kind=SolarMotionKind.Manual);
        void CancelMotion();
    }
    /// <summary>経路の到着地点(天体固定の方向)の足元を最大の細かさで保護する。</summary>
    public interface ISolarSurfaceMotionContact{
        void SetMotionContact(SolarBody body,Double3 localDirection);
    }
    /// <summary>
    /// 経路の先行カーソルが差し出す将来の視点を、任意の先読み(低優先度・予算内)として受ける。
    /// 現在の描画と必須予約を追い出さず、必須区間が未完成の間は重い選択をしない(受けずに false を返し、次のフレームに再び差し出される)。
    /// </summary>
    public interface ISolarSurfaceLookahead{
        /// <summary>1つの将来の視点を先読みする。受けて要求を出せたら true、休止中・容量不足・別の天体なら false。</summary>
        bool Prefetch(SolarBody body,in SolarMotionPose pose,double slackSeconds);
    }
    /// <summary>自動探索を有限に終了できる地表経路の失敗。既存の移動提供元への追加実装は要求しない。</summary>
    public interface ISolarSurfaceMotionFailure{
        string MotionFailure{get;}
    }
    /// <summary>元テクセルの投影倍率と、次の半分の尺度の細部への連続的な重み。</summary>
    public static class SolarSurfaceDetail{
        public static double Blend(double pixels){double t=Math.Clamp(pixels-1,0,1);return t*t*(3-2*t);}
        public static int Stage(double pixels)=>pixels>1?Math.Max(0,(int)Math.Ceiling(Math.Log(pixels,2))):0;
        /// <summary>メートル/画素から求める。0・非有限の分解能は未知としてNaNを返す。</summary>
        public static double SourcePixels(double sourceMeters,double pixelMeters)=>sourceMeters>0&&double.IsFinite(sourceMeters)&&pixelMeters>0&&double.IsFinite(pixelMeters)?sourceMeters/pixelMeters:double.NaN;
    }
    /// <summary>生成完了までの遅延から先読み秒数を決める。描画callback数やfpsでは更新しない。</summary>
    public sealed class SolarPredictionHorizon{
        public double Seconds{get;private set;}=1;
        public void Observe(double latency){if(!double.IsFinite(latency)||latency<0)throw new ArgumentOutOfRangeException(nameof(latency));this.Seconds=Math.Clamp(Math.Max(latency*2,this.Seconds*.8),.5,4);}
        public void Reset(){this.Seconds=1;}
    }
    /// <summary>次のフレームに予約する必須区間の長さ。未完成の予約は同じ長さで保持し、frame時間の揺れで組み直さない。</summary>
    public sealed class SolarRequiredWindow{
        public double Remaining{get;private set;}
        public bool Holding=>this.Remaining>1e-9;
        public double Next(double dt,bool visibleFirst)=>this.Holding?this.Remaining:visibleFirst?SolarMotionProgress.RequiredWindowSeconds(dt):Math.Max(dt,1.0/30);
        /// <summary>予約できなかった、または未完成の区間を次のフレームへ持ち越す。</summary>
        public void Hold(double required){this.Remaining=required;}
        /// <summary>
        /// 準備済みの区間を進んだら、残りは持ち越さない。残り(数ms)だけを次のフレームの許可にすると、待ちが無いのに
        /// 許可がdtより短くなり速度率まで落ちる。次のフレームは現在位置から新しい区間を予約する(残りもその中に含まれる)。
        /// </summary>
        public void Complete(double required,double advance,bool ready){this.Remaining=ready?0:required;}
        public void Reset(){this.Remaining=0;}
    }
    /// <summary>SolarSystemの移動時計。指数応答の積分と準備済み区間の上限を両方守る。</summary>
    public sealed class SolarMotionProgress{
        /// <summary>遅いframe全体ではなく、既存の経路sample間隔以下のprefixをまず準備する。</summary>
        public static double RequiredWindowSeconds(double dt){
            if(!double.IsFinite(dt)||dt<0)throw new ArgumentOutOfRangeException(nameof(dt));
            return dt==0?0:Math.Clamp(dt,1.0/30,.05);
        }
        public double Rate{get;private set;}=1;
        public double Elapsed{get;private set;}
        public void Reset(){this.Rate=1;this.Elapsed=0;}
        /// <summary>今回進める必須区間だけで速度を決める。遠方の任意先読み不足は速度に混ぜない。</summary>
        public double AdvanceRequired(double dt,double readySeconds){
            if(!double.IsFinite(dt)||dt<0||!double.IsFinite(readySeconds)||readySeconds<0)throw new ArgumentOutOfRangeException();
            return dt==0?0:this.Advance(dt,readySeconds,dt);
        }
        public double Advance(double dt,double readySeconds,double horizon){
            if(!double.IsFinite(dt)||dt<0||!double.IsFinite(readySeconds)||readySeconds<0||!double.IsFinite(horizon)||horizon<=0)throw new ArgumentOutOfRangeException();
            if(dt==0)return 0;
            double target=Math.Clamp(readySeconds/horizon,0,1),tau=target<this.Rate?.20:.75;
            double decay=Math.Exp(-dt/tau);
            double step=target*dt+(this.Rate-target)*tau*(1-decay);
            this.Rate=target+(this.Rate-target)*decay;
            // 応答の慣性で、まだ用意できていない経路へ踏み出さない。
            step=Math.Min(step,Math.Min(dt,readySeconds));this.Elapsed+=step;
            return step;
        }
    }
}
