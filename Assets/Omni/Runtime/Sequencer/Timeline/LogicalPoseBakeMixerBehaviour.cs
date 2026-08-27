using Omni.Core;
using UnityEngine;
using UnityEngine.Playables;

namespace Omni.Sequencer.Timeline{
    /// <summary>
    /// ベイク済みLogical姿勢を<see cref="LogicalTransform"/>へ書き出すミキサーです。
    /// <para>
    /// 書き込み先は必ず<see cref="LogicalTransform.LocalPosition"/> /
    /// <see cref="LogicalTransform.LocalRotation"/> と
    /// <see cref="LogicalTransform.SyncUnityTransform"/> です。TimelineのAnimationTrackのように
    /// Transformを直接書く経路は使いません（LogicalTransformがTransformの唯一の書き手である
    /// という不変条件を壊すためです）。
    /// </para>
    /// </summary>
    public class LogicalPoseBakeMixerBehaviour:LogicalBakeMixerBehaviour{
        /// <summary>
        /// 直近に適用したLogical位置です。リアルタイム経路と結果を突き合わせる検証で使います。
        /// </summary>
        public LogicalPosition3 LastPosition{
            get;
            protected set;
        }

        /// <summary>直近に適用したLogical回転です。</summary>
        public LogicalQuaternion LastRotation{
            get;
            protected set;
        }

        /// <summary>直近に適用した画角（度）。ベイクに画角が無い場合は0です。</summary>
        public float LastFieldOfView{
            get;
            protected set;
        }

        /// <summary>
        /// 画角とクリップ範囲の反映先です。未設定なら姿勢だけを書きます。
        /// </summary>
        public Camera Camera{
            get;
            set;
        }

        /// <inheritdoc/>
        public override void ProcessFrame(Playable playable,FrameData info,object playerData){
            var target=playerData as LogicalTransform;
            this.LastApplied=this.TryApply(playable,target);
            this.ReportToController();
        }

        /// <summary>
        /// 有効クリップのベイクを解決し、補間して書き込みます。
        /// </summary>
        /// <param name="playable">ミキサーのPlayable。</param>
        /// <param name="target">バインドされた書き込み先。</param>
        protected bool TryApply(Playable playable,LogicalTransform target){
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
                    out LogicalPosition3 position,out LogicalQuaternion rotation,
                    out float fieldOfView,out float nearClip,out float farClip)){
                return false;
            }

            this.WritePose(target,in position,in rotation);
            this.ApplyCameraSettings(fieldOfView,nearClip,farClip);
            this.LastRejection=LogicalPoseBakeRejection.None;
            return true;
        }

        /// <summary>時刻からLogical姿勢とカメラ設定を復元します。</summary>
        protected bool TryInterpolate(
            LogicalPoseBake bake,
            LogicalPoseBakeChannel channel,
            double sequenceTime,
            out LogicalPosition3 position,
            out LogicalQuaternion rotation,
            out float fieldOfView,
            out float nearClip,
            out float farClip){
            position=LogicalPosition3.Zero;
            rotation=LogicalQuaternion.Identity;
            fieldOfView=0.0f;
            nearClip=0.0f;
            farClip=0.0f;

            if(!this.TryResolveIndices(bake,sequenceTime,out int index,out int nextIndex,out LogicalScalar fraction)){
                return false;
            }

            if(!LogicalPoseBakeSampler.TrySamplePosition(channel,index,nextIndex,fraction,out position)||
                !LogicalPoseBakeSampler.TrySampleRotation(channel,index,nextIndex,fraction,out rotation)){
                this.LastRejection=LogicalPoseBakeRejection.InterpolationFailed;
                return false;
            }

            float floatFraction=ToFloatFraction(fraction);
            LogicalPoseBakeSampler.TrySampleFieldOfView(channel,index,nextIndex,floatFraction,out fieldOfView);
            LogicalPoseBakeSampler.TrySampleClipRange(channel,index,nextIndex,floatFraction,out nearClip,out farClip);
            return true;
        }

        /// <summary>Logical姿勢を書き込み、Unity Transformへ同期します。</summary>
        protected void WritePose(LogicalTransform target,in LogicalPosition3 position,in LogicalQuaternion rotation){
            target.LocalPosition=position.Value;
            target.LocalRotation=rotation;
            target.SyncUnityTransform();
            this.LastPosition=position;
            this.LastRotation=rotation;
        }

        /// <summary>画角とクリップ範囲をカメラへ反映します。</summary>
        protected void ApplyCameraSettings(float fieldOfView,float nearClip,float farClip){
            this.LastFieldOfView=fieldOfView;
            if(this.Camera==null||fieldOfView<=0.0f){
                return;
            }

            if(this.Camera.fieldOfView!=fieldOfView){
                this.Camera.fieldOfView=fieldOfView;
            }

            if(nearClip>0.0f&&farClip>nearClip){
                if(this.Camera.nearClipPlane!=nearClip){
                    this.Camera.nearClipPlane=nearClip;
                }

                if(this.Camera.farClipPlane!=farClip){
                    this.Camera.farClipPlane=farClip;
                }
            }
        }
    }
}
