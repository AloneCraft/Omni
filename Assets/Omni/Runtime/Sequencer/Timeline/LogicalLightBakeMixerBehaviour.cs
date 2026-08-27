using Omni.Core;
using UnityEngine;
using UnityEngine.Playables;

namespace Omni.Sequencer.Timeline{
    /// <summary>
    /// ベイク済みの主光源姿勢を<see cref="Light"/>へ書き出すミキサーです。
    /// <para>
    /// 光源には位置がありません。Directional Lightの陰影は向きだけで決まるうえ、
    /// 天体どうしが何千万kmも離れている構図で光源に絶対位置を持たせても意味がないためです。
    /// したがってこのチャンネルは回転・強度・色だけを持ちます。
    /// </para>
    /// <para>
    /// 回転はLogicalQuaternionとして焼き、ここで初めてUnityのQuaternionへ狭小化します。
    /// 回転は無次元量なので、この変換は巨大座標のfloat化とは性質が違います。
    /// </para>
    /// </summary>
    public class LogicalLightBakeMixerBehaviour:LogicalBakeMixerBehaviour{
        /// <summary>直近に適用したLogical回転です。</summary>
        public LogicalQuaternion LastRotation{
            get;
            protected set;
        }

        /// <inheritdoc/>
        public override void ProcessFrame(Playable playable,FrameData info,object playerData){
            var target=playerData as Light;
            this.LastApplied=this.TryApply(playable,target);
            this.ReportToController();
        }

        /// <summary>有効クリップのベイクを解決し、補間して書き込みます。</summary>
        protected bool TryApply(Playable playable,Light target){
            if(target==null){
                this.LastRejection=LogicalPoseBakeRejection.TargetUnresolved;
                return false;
            }

            if(!this.TryResolveActiveSample(
                    playable,null,out LogicalPoseBake bake,
                    out LogicalPoseBakeChannel channel,out double sequenceTime)){
                return false;
            }

            if(!this.TryInterpolate(bake,channel,sequenceTime,
                    out LogicalQuaternion rotation,out float intensity,out Color color)){
                return false;
            }

            if(!TryToUnityRotation(rotation,out Quaternion unityRotation)){
                this.LastRejection=LogicalPoseBakeRejection.InterpolationFailed;
                return false;
            }

            Transform lightTransform=target.transform;
            if(lightTransform.rotation!=unityRotation){
                lightTransform.rotation=unityRotation;
            }

            if(intensity>0.0f&&target.intensity!=intensity){
                target.intensity=intensity;
            }

            if(target.color!=color){
                target.color=color;
            }

            this.LastRotation=rotation;
            this.LastRejection=LogicalPoseBakeRejection.None;
            return true;
        }

        /// <summary>時刻から光源の回転・強度・色を復元します。</summary>
        protected bool TryInterpolate(
            LogicalPoseBake bake,
            LogicalPoseBakeChannel channel,
            double sequenceTime,
            out LogicalQuaternion rotation,
            out float intensity,
            out Color color){
            rotation=LogicalQuaternion.Identity;
            intensity=0.0f;
            color=Color.white;

            if(!this.TryResolveIndices(bake,sequenceTime,out int index,out int nextIndex,out LogicalScalar fraction)){
                return false;
            }

            if(!LogicalPoseBakeSampler.TrySampleRotation(channel,index,nextIndex,fraction,out rotation)){
                this.LastRejection=LogicalPoseBakeRejection.InterpolationFailed;
                return false;
            }

            LogicalPoseBakeSampler.TrySampleLightShading(
                channel,index,nextIndex,ToFloatFraction(fraction),out intensity,out color);
            return true;
        }
    }
}
