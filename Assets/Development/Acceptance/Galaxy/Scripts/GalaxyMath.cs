using System;
using Omni.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Galaxy{
    /// <summary>
    /// カメラ演出で使う補間・イージングの純関数群です。UnityのSceneやコンポーネントに
    /// 一切触れないため、EditModeテストからそのまま検証できます。
    /// <para>
    /// <see cref="EaseInOutSharp"/> と <see cref="RemapWithConstantSpeedEdges"/> は
    /// Assets/Development/ReferenceAssets/SharedAssets/Scripts/Runtime/CubeTourCameraController.cs の同名メソッドから
    /// 移植しました（あちらはCinemachine依存のクラス内privateなので、依存を持ち込まずに
    /// 使うために関数だけを持ってきています）。
    /// </para>
    /// </summary>
    public static class GalaxyMath{
        /// <summary>
        /// 線形のt(0〜1)を、両端ほど遅く中間ほど速いS字カーブへ変換します。
        /// シグモイドを0〜1で厳密に0→1になるよう正規化しているため、
        /// 区間をつないでも位置が飛びません。sharpnessが0以下なら等速(t自身)です。
        /// </summary>
        /// <param name="t">区間内の経過比率(0〜1)。範囲外はClamp01されます。</param>
        /// <param name="sharpness">緩急の強さ。大きいほど両端の停滞と中間の加速が強くなります。</param>
        public static float EaseInOutSharp(float t,float sharpness){
            if(sharpness<=0.0f){
                return Mathf.Clamp01(t);
            }

            float s0=Sigmoid(0.0f,sharpness);
            float s1=Sigmoid(1.0f,sharpness);
            float st=Sigmoid(Mathf.Clamp01(t),sharpness);
            return Mathf.Clamp01((st-s0)/(s1-s0));
        }

        /// <summary>
        /// シグモイド関数です。<see cref="EaseInOutSharp"/> の正規化前の生の値を返します。
        /// </summary>
        /// <param name="t">入力値。</param>
        /// <param name="sharpness">傾きの鋭さ。</param>
        public static float Sigmoid(float t,float sharpness){
            return 1.0f/(1.0f+Mathf.Exp(-sharpness*(t-0.5f)));
        }

        /// <summary>
        /// 生の(等速の)t(0〜1)を、両端からedgeFractionの範囲は等速のまま、
        /// 中央部分だけ<see cref="EaseInOutSharp"/>で緩急を付けた比率へ変換します。
        /// 境界(t=edgeFraction, 1-edgeFraction)で位置が連続につながります。
        /// <para>
        /// 天体の直近ではカメラの視界が天体で塞がれるため、そこで極端に減速すると
        /// 「塞がれたまま止まって見える」時間が生まれます。端だけ素通りさせる目的の関数です。
        /// </para>
        /// </summary>
        /// <param name="t">区間内の経過比率(0〜1)。</param>
        /// <param name="edgeFraction">等速で通過させる両端の幅(0〜0.49)。0以下なら全区間イージング。</param>
        /// <param name="sharpness">中央部分の緩急の強さ。</param>
        public static float RemapWithConstantSpeedEdges(float t,float edgeFraction,float sharpness){
            if(edgeFraction<=0.0f){
                return EaseInOutSharp(t,sharpness);
            }

            float clampedEdge=Mathf.Clamp(edgeFraction,0.0f,0.49f);
            float clampedT=Mathf.Clamp01(t);
            if(clampedT<=clampedEdge||clampedT>=1.0f-clampedEdge){
                return clampedT;
            }

            float coreSpan=1.0f-2.0f*clampedEdge;
            float localT=(clampedT-clampedEdge)/coreSpan;
            float localEased=EaseInOutSharp(localT,sharpness);
            return clampedEdge+localEased*coreSpan;
        }

        /// <summary>
        /// Logical距離を対数2空間で補間します。端点はraw一致で保持し、中間だけを
        /// 倍精度の対数境界で評価してLogicalScalarへ無損失変換します。
        /// </summary>
        public static bool TryLerpDistanceLog2(in Omni.Logical.Scalar fromDistance,in Omni.Logical.Scalar toDistance,float t,out Omni.Logical.Scalar result){
            result=Omni.Logical.Scalar.Zero;
            return GalaxyLogDistanceCurve.TryCreate(
                    fromDistance,toDistance,out GalaxyLogDistanceCurve curve)&&
                curve.TryEvaluate(t,out result);
        }

        /// <summary>
        /// 角度(度)を最短経路で補間します。0度と350度の間を10度分だけ動かすためのものです。
        /// </summary>
        /// <param name="fromDegrees">開始角(度)。</param>
        /// <param name="toDegrees">終了角(度)。</param>
        /// <param name="t">補間比率(0〜1)。</param>
        public static float LerpAngleDegrees(float fromDegrees,float toDegrees,float t){
            float delta=Mathf.Repeat(toDegrees-fromDegrees,360.0f);
            if(delta>180.0f){
                delta-=360.0f;
            }

            return fromDegrees+delta*t;
        }

        /// <summary>
        /// 方位角(yaw)・仰角(pitch)からLogical単位方向を作ります。
        /// 三角関数は角度のfloat境界で評価し、得られた成分はただちにLogicalVector3へ
        /// 無損失変換して以後の空間演算へ渡します。
        /// </summary>
        /// <param name="yawDegrees">方位角(度)。</param>
        /// <param name="pitchDegrees">仰角(度)。±90度付近も安全です。</param>
        /// <param name="result">Logicalな単位方向。変換・正規化に失敗した場合はゼロです。</param>
        public static bool TryDirectionFromYawPitch(float yawDegrees,float pitchDegrees,out Omni.Logical.Vector3 result){
            result=Omni.Logical.Vector3.Zero;
            float yaw=yawDegrees*Mathf.Deg2Rad;
            float pitch=Mathf.Clamp(pitchDegrees,-89.9f,89.9f)*Mathf.Deg2Rad;
            float cosPitch=Mathf.Cos(pitch);
            var unityBoundaryDirection=new float3(
                cosPitch*Mathf.Sin(yaw),
                Mathf.Sin(pitch),
                cosPitch*Mathf.Cos(yaw));
            return Omni.Logical.Vector3.TryFromFloat3(unityBoundaryDirection,out Omni.Logical.Vector3 unnormalized)&&
                Omni.Logical.Vector3.TryNormalize(unnormalized,out result);
        }

        /// <summary>
        /// 0〜1へのフェード係数を返します。区間の先頭fadeIn秒で0→1、末尾fadeOut秒で1→0になります。
        /// キャプションの表示アルファに使います。
        /// </summary>
        /// <param name="elapsedInShot">ショット開始からの経過秒。</param>
        /// <param name="shotDuration">ショットの尺(秒)。0以下なら0を返します。</param>
        /// <param name="fadeIn">フェードインの秒数。</param>
        /// <param name="fadeOut">フェードアウトの秒数。</param>
        public static float FadeAlpha(double elapsedInShot,double shotDuration,float fadeIn,float fadeOut){
            if(shotDuration<=0.0){
                return 0.0f;
            }

            if(elapsedInShot<0.0||elapsedInShot>shotDuration){
                return 0.0f;
            }

            double alpha=1.0;
            if(fadeIn>0.0f&&elapsedInShot<fadeIn){
                alpha=elapsedInShot/fadeIn;
            }

            if(fadeOut>0.0f){
                double remaining=shotDuration-elapsedInShot;
                if(remaining<fadeOut){
                    double outAlpha=remaining/fadeOut;
                    if(outAlpha<alpha){
                        alpha=outAlpha;
                    }
                }
            }

            // UIのCanvasGroupへ渡す最終係数だけをfloat境界へ狭小化します。
            return Mathf.Clamp01((float)alpha);
        }
    }

    /// <summary>
    /// Galaxyショットの不変な距離端点から作る、割当なしの対数距離カーブです。
    /// 正本は端点のLogical値であり、キャッシュ一致判定もraw値だけで行います。
    /// </summary>
    internal readonly struct GalaxyLogDistanceCurve{
        private readonly Omni.Logical.Scalar m_From;
        private readonly Omni.Logical.Scalar m_To;
        private readonly double m_FromLog2;
        private readonly double m_ToLog2;
        private readonly bool m_UsesLogSpace;
        private readonly bool m_IsValid;

        private GalaxyLogDistanceCurve(
            in Omni.Logical.Scalar from,in Omni.Logical.Scalar to,
            double fromLog2,double toLog2,bool usesLogSpace){
            this.m_From=from;
            this.m_To=to;
            this.m_FromLog2=fromLog2;
            this.m_ToLog2=toLog2;
            this.m_UsesLogSpace=usesLogSpace;
            this.m_IsValid=true;
        }

        internal bool Matches(in Omni.Logical.Scalar from,in Omni.Logical.Scalar to){
            return this.m_IsValid&&this.m_From==from&&this.m_To==to;
        }

        internal static bool TryCreate(
            in Omni.Logical.Scalar from,in Omni.Logical.Scalar to,out GalaxyLogDistanceCurve curve){
            curve=default;
            if(from<=Omni.Logical.Scalar.Zero||to<=Omni.Logical.Scalar.Zero){
                curve=new GalaxyLogDistanceCurve(from,to,0.0,0.0,false);
                return true;
            }

            if(!from.TryToDouble(out double fromValue)||
                !to.TryToDouble(out double toValue)||
                !(fromValue>0.0)||!(toValue>0.0)||
                double.IsNaN(fromValue)||double.IsNaN(toValue)||
                double.IsInfinity(fromValue)||double.IsInfinity(toValue)){
                return false;
            }

            curve=new GalaxyLogDistanceCurve(
                from,to,Math.Log(fromValue,2.0),Math.Log(toValue,2.0),true);
            return true;
        }

        internal bool TryEvaluate(float t,out Omni.Logical.Scalar result){
            result=Omni.Logical.Scalar.Zero;
            if(!this.m_IsValid||float.IsNaN(t)||t<0.0f||t>1.0f){
                return false;
            }

            if(t==0.0f||this.m_From==this.m_To){
                result=this.m_From;
                return true;
            }

            if(t==1.0f){
                result=this.m_To;
                return true;
            }

            if(!this.m_UsesLogSpace){
                return Omni.Logical.Scalar.TryFromFloat(t,out Omni.Logical.Scalar logicalT)&&
                    Omni.Logical.Scalar.TryLerp(this.m_From,this.m_To,logicalT,out result);
            }

            double logValue=this.m_FromLog2+
                ((this.m_ToLog2-this.m_FromLog2)*(double)t);
            double value=Math.Pow(2.0,logValue);
            return Omni.Logical.Scalar.TryFromDouble(value,out result);
        }
    }
}
