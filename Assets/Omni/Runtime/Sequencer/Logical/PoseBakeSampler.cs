using Omni.Core;
using UnityEngine;

namespace Omni.Logical{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Sequencer", sourceAssembly: null, sourceClassName: "LogicalPoseBakeSampler")]
    /// <summary>
    /// ベイク済みサンプル列から、任意時刻の姿勢をLogicalのまま復元する純関数群です。
    /// <para>
    /// Unityのシーンにもコンポーネントにも触れないため、EditModeテストからそのまま検証できます。
    /// 実行時の割り当てはありません（limbは<see cref="System.ReadOnlySpan{T}"/>経由で読みます）。
    /// </para>
    /// </summary>
    public static class PoseBakeSampler{
        /// <summary>
        /// 時刻から、前後のサンプル索引と区間内の比率を求めます。
        /// <para>
        /// 範囲外の時刻は棄却せずに端のサンプルへクランプします。演出の末尾や
        /// 浮動小数の丸めでわずかに範囲を出た瞬間だけリアルタイム経路へ切り替わると、
        /// そこで絵が跳ねます。範囲外は「端で止まる」方が破綻しません。
        /// </para>
        /// </summary>
        /// <param name="bake">ベイクデータ。</param>
        /// <param name="timeSeconds">評価する時刻（秒）。</param>
        /// <param name="index">区間の開始サンプル索引。</param>
        /// <param name="nextIndex">区間の終了サンプル索引。末尾では<paramref name="index"/>と同じです。</param>
        /// <param name="fraction">区間内の比率(0〜1)をLogical化したもの。</param>
        /// <param name="rejection">失敗した場合の理由。</param>
        public static bool TryResolveSample(
            Omni.Logical.PoseBake bake,
            double timeSeconds,
            out int index,
            out int nextIndex,
            out Omni.Logical.Scalar fraction,
            out Omni.Logical.PoseBakeRejection rejection){
            index=0;
            nextIndex=0;
            fraction=Omni.Logical.Scalar.Zero;
            rejection=Omni.Logical.PoseBakeRejection.None;

            if(bake==null){
                rejection=Omni.Logical.PoseBakeRejection.MissingAsset;
                return false;
            }

            int sampleCount=bake.SampleCount;
            double interval=bake.SampleIntervalSeconds;
            if(sampleCount<=0||interval<=0.0){
                rejection=Omni.Logical.PoseBakeRejection.EmptySamples;
                return false;
            }

            double elapsed=timeSeconds-bake.StartTimeSeconds;
            if(elapsed<=0.0){
                index=0;
                nextIndex=0;
                return true;
            }

            double position=elapsed/interval;
            if(position>=sampleCount-1){
                index=sampleCount-1;
                nextIndex=sampleCount-1;
                return true;
            }

            double floor=System.Math.Floor(position);
            index=(int)floor;
            nextIndex=index+1;

            if(!TryFractionTo(position-floor,out fraction)){
                rejection=Omni.Logical.PoseBakeRejection.InterpolationFailed;
                return false;
            }

            return true;
        }

        /// <summary>前後サンプルの位置を補間します。</summary>
        public static bool TrySamplePosition(
            Omni.Logical.PoseBakeChannel channel,int index,int nextIndex,in Omni.Logical.Scalar fraction,out Omni.Logical.Position3 value){
            value=Omni.Logical.Position3.Zero;
            if(channel==null||!channel.TryReadPosition(index,out Omni.Logical.Position3 from)){
                return false;
            }

            if(index==nextIndex||fraction.IsZero){
                value=from;
                return true;
            }

            if(!channel.TryReadPosition(nextIndex,out Omni.Logical.Position3 to)){
                return false;
            }

            if(!Omni.Logical.Vector3.TryLerp(from.Value,to.Value,fraction,out Omni.Logical.Vector3 interpolated)){
                return false;
            }

            value=new Omni.Logical.Position3(interpolated);
            return true;
        }

        /// <summary>前後サンプルの回転を補間します。</summary>
        public static bool TrySampleRotation(
            Omni.Logical.PoseBakeChannel channel,int index,int nextIndex,in Omni.Logical.Scalar fraction,out Omni.Logical.Quaternion value){
            value=Omni.Logical.Quaternion.Identity;
            if(channel==null||!channel.TryReadRotation(index,out Omni.Logical.Quaternion from)){
                return false;
            }

            if(index==nextIndex||fraction.IsZero){
                value=from;
                return true;
            }

            if(!channel.TryReadRotation(nextIndex,out Omni.Logical.Quaternion to)){
                return false;
            }

            return Omni.Logical.Quaternion.TryNlerp(from,to,fraction,out value);
        }

        /// <summary>前後サンプルのカメラ距離を補間します。</summary>
        public static bool TrySampleDistance(
            Omni.Logical.PoseBakeChannel channel,int index,int nextIndex,in Omni.Logical.Scalar fraction,out Omni.Logical.Scalar value){
            value=Omni.Logical.Scalar.Zero;
            if(channel==null||!channel.TryReadDistance(index,out Omni.Logical.Scalar from)){
                return false;
            }

            if(index==nextIndex||fraction.IsZero){
                value=from;
                return true;
            }

            if(!channel.TryReadDistance(nextIndex,out Omni.Logical.Scalar to)){
                return false;
            }

            return Omni.Logical.Scalar.TryLerp(from,to,fraction,out value);
        }

        /// <summary>前後サンプルの注視点Logicalオフセットを補間します。</summary>
        public static bool TrySampleLookOffset(
            Omni.Logical.PoseBakeChannel channel,int index,int nextIndex,in Omni.Logical.Scalar fraction,out Omni.Logical.Vector3 value){
            value=Omni.Logical.Vector3.Zero;
            if(channel==null||!channel.TryReadLookOffset(index,out Omni.Logical.Vector3 from)){
                return false;
            }

            if(index==nextIndex||fraction.IsZero){
                value=from;
                return true;
            }

            if(!channel.TryReadLookOffset(nextIndex,out Omni.Logical.Vector3 to)){
                return false;
            }

            return Omni.Logical.Vector3.TryLerp(from,to,fraction,out value);
        }

        /// <summary>
        /// 前後サンプルの画角を補間します。画角は空間量ではないのでfloatのまま扱います。
        /// </summary>
        public static bool TrySampleFieldOfView(
            Omni.Logical.PoseBakeChannel channel,int index,int nextIndex,float fraction,out float value){
            value=0.0f;
            if(channel==null||!channel.TryReadFieldOfView(index,out float from)){
                return false;
            }

            if(index==nextIndex){
                value=from;
                return true;
            }

            if(!channel.TryReadFieldOfView(nextIndex,out float to)){
                return false;
            }

            value=Mathf.Lerp(from,to,fraction);
            return true;
        }

        /// <summary>
        /// 前後サンプルのクリップ範囲を補間します。近クリップは対数的に変化するため、
        /// 線形ではなく対数で補間します（数十桁を線形に補間すると手前側が潰れます）。
        /// </summary>
        public static bool TrySampleClipRange(
            Omni.Logical.PoseBakeChannel channel,int index,int nextIndex,float fraction,out float nearClip,out float farClip){
            nearClip=0.0f;
            farClip=0.0f;
            if(channel==null||!channel.TryReadClipRange(index,out float fromNear,out float fromFar)){
                return false;
            }

            if(index==nextIndex){
                nearClip=fromNear;
                farClip=fromFar;
                return true;
            }

            if(!channel.TryReadClipRange(nextIndex,out float toNear,out float toFar)){
                return false;
            }

            nearClip=LerpPositiveLog(fromNear,toNear,fraction);
            farClip=LerpPositiveLog(fromFar,toFar,fraction);
            return true;
        }

        /// <summary>前後サンプルの光の強さ・色を補間します。</summary>
        public static bool TrySampleLightShading(
            Omni.Logical.PoseBakeChannel channel,int index,int nextIndex,float fraction,out float intensity,out Color color){
            intensity=0.0f;
            color=Color.white;
            if(channel==null||!channel.TryReadLightShading(index,out float fromIntensity,out Color fromColor)){
                return false;
            }

            if(index==nextIndex){
                intensity=fromIntensity;
                color=fromColor;
                return true;
            }

            if(!channel.TryReadLightShading(nextIndex,out float toIntensity,out Color toColor)){
                return false;
            }

            intensity=Mathf.Lerp(fromIntensity,toIntensity,fraction);
            color=Color.Lerp(fromColor,toColor,fraction);
            return true;
        }

        /// <summary>
        /// 時刻由来の無次元比率をLogicalScalarへ取り込みます。
        /// <para>
        /// doubleを単精度1回で受けると仮数が24ビットに落ち、1/60秒区間の内側が
        /// 6e-8刻みになります。上位floatと残差floatの2回に分けて取り込むことで
        /// 48ビット相当の分解能を保ちます。ここで扱うのは時刻の比率であって
        /// 空間量ではないため、doubleを入力に取ることは空間double APIには当たりません。
        /// </para>
        /// </summary>
        /// <param name="fraction">0〜1の比率。</param>
        /// <param name="result">Logical化した比率。</param>
        public static bool TryFractionTo(double fraction,out Omni.Logical.Scalar result){
            result=Omni.Logical.Scalar.Zero;
            if(fraction<=0.0){
                return true;
            }

            if(fraction>=1.0){
                result=Omni.Logical.Scalar.One;
                return true;
            }

            float high=(float)fraction;
            float low=(float)(fraction-high);
            if(!Omni.Logical.Scalar.TryFromFloat(high,out Omni.Logical.Scalar logicalHigh)){
                return false;
            }

            if(low==0.0f){
                result=logicalHigh;
                return true;
            }

            if(!Omni.Logical.Scalar.TryFromFloat(low,out Omni.Logical.Scalar logicalLow)||
                !Omni.Logical.Scalar.TryAdd(logicalHigh,logicalLow,out result)){
                result=Omni.Logical.Scalar.Zero;
                return false;
            }

            if(result<Omni.Logical.Scalar.Zero){
                result=Omni.Logical.Scalar.Zero;
            }

            if(result>Omni.Logical.Scalar.One){
                result=Omni.Logical.Scalar.One;
            }

            return true;
        }

        /// <summary>
        /// 正の値どうしを対数空間で補間します。どちらかが0以下なら線形へ落とします。
        /// </summary>
        private static float LerpPositiveLog(float from,float to,float fraction){
            if(from<=0.0f||to<=0.0f){
                return Mathf.Lerp(from,to,fraction);
            }

            if(from==to){
                return from;
            }

            float logFrom=Mathf.Log(from);
            float logTo=Mathf.Log(to);
            return Mathf.Exp(Mathf.Lerp(logFrom,logTo,fraction));
        }
    }
}
