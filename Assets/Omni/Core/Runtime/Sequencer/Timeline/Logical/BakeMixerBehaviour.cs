using Omni.Core;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Playables;

namespace Omni.Logical{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Sequencer.Timeline", sourceAssembly: null, sourceClassName: "LogicalBakeMixerBehaviour")]
    /// <summary>
    /// ベイクトラックのミキサー共通部です。「今どのクリップが有効か」「そのベイクは使えるか」
    /// 「時刻からLogical値をどう復元するか」だけを持ち、何へ書き込むかは派生に委ねます。
    /// <para>
    /// Timelineのバインド対象はミキサーの<c>playerData</c>にしか渡されないため、
    /// 値の適用はクリップ側ではなくミキサー側の責務になります。
    /// </para>
    /// </summary>
    public abstract class BakeMixerBehaviour:PlayableBehaviour{
        /// <summary>
        /// 直近の評価でベイクを使えなかった理由です。使えた場合は
        /// <see cref="Omni.Logical.PoseBakeRejection.None"/> になります。
        /// </summary>
        public Omni.Logical.PoseBakeRejection LastRejection{
            get;
            protected set;
        }

        /// <summary>
        /// 直近の評価でベイク済みサンプルを適用できた場合はtrueです。
        /// falseの間は、上位（Director）がリアルタイム経路で姿勢を決めます。
        /// </summary>
        public bool LastApplied{
            get;
            protected set;
        }

        /// <summary>
        /// ベイク再生の可否を集約するコンポーネント。<c>PlayableDirector</c>と同じGameObjectから
        /// トラックが見つけて渡します。nullでも動きます（テストでは付けません）。
        /// </summary>
        public Omni.Logical.BakePlaybackController Controller{
            get;
            set;
        }

        /// <summary>
        /// このトラックが駆動するチャンネル識別子。状態報告のキーになります。
        /// クリップが自分でチャンネルを指定していればそちらが優先されます。
        /// </summary>
        public string TrackChannelTargetPath{
            get;
            set;
        }

        /// <summary>
        /// ベイク済み姿勢の適用を、外部の都合で一時的に禁止します。
        /// ユーザーがカメラを操作した、Observerの視点差分が要る、といった
        /// 「データは正しいが今は使ってはいけない」状況で立てます。
        /// <see cref="Controller"/>があればそちらの値が優先されます。
        /// </summary>
        public Omni.Logical.PoseBakeRejection ExternalOverride{
            get;
            set;
        }

        /// <summary>照合するシーンGUID。空なら照合しません。</summary>
        public string ExpectedSceneGuid{
            get;
            set;
        }

        /// <summary>照合するシーケンスGUID。空なら照合しません。</summary>
        public string ExpectedSourceGuid{
            get;
            set;
        }

        /// <summary>照合する内容ハッシュ。空なら照合しません。</summary>
        public string ExpectedContentHash{
            get;
            set;
        }

        /// <summary>直近に評価したチャンネル識別子です。</summary>
        protected string LastChannelPath{
            get;
            private set;
        }

        /// <summary>
        /// 今フレームの結果を<see cref="Controller"/>へ報告します。
        /// 派生の<c>ProcessFrame</c>の最後で必ず呼びます。
        /// </summary>
        protected void ReportToController(){
            if(this.Controller==null){
                return;
            }

            string path=this.LastChannelPath;
            if(string.IsNullOrEmpty(path)){
                path=this.TrackChannelTargetPath;
            }

            if(string.IsNullOrEmpty(path)){
                path="";
            }

            this.Controller.ReportChannel(path,this.LastApplied,this.LastRejection);
        }

        /// <summary>
        /// 重みが最大のクリップを選び、そのベイク・チャンネル・シーケンス時刻を返します。
        /// </summary>
        /// <param name="playable">ミキサーのPlayable。</param>
        /// <param name="channelTargetPath">引きたいチャンネルの識別子。空ならクリップの指定に従います。</param>
        /// <param name="bake">解決したベイクアセット。</param>
        /// <param name="channel">解決したチャンネル。</param>
        /// <param name="sequenceTime">シーケンス先頭からの時刻（秒）。</param>
        protected bool TryResolveActiveSample(
            Playable playable,
            string channelTargetPath,
            out Omni.Logical.PoseBake bake,
            out Omni.Logical.PoseBakeChannel channel,
            out double sequenceTime){
            bake=null;
            channel=null;
            sequenceTime=0.0;
            this.LastChannelPath=this.TrackChannelTargetPath;

            Omni.Logical.PoseBakeRejection external=this.ExternalOverride;
            string expectedScene=this.ExpectedSceneGuid;
            string expectedSource=this.ExpectedSourceGuid;
            string expectedHash=this.ExpectedContentHash;
            if(this.Controller!=null){
                external=this.Controller.ExternalOverride;
                expectedScene=this.Controller.ExpectedSceneGuid;
                expectedSource=this.Controller.ExpectedSourceGuid;
                expectedHash=this.Controller.ExpectedContentHash;
            }

            if(external!=Omni.Logical.PoseBakeRejection.None){
                this.LastRejection=external;
                return false;
            }

            if(!TryGetActiveClip(playable,out Omni.Logical.PoseBakeClipBehaviour clip,out double clipTime)){
                this.LastRejection=Omni.Logical.PoseBakeRejection.TimeOutOfRange;
                return false;
            }

            string path=channelTargetPath;
            if(string.IsNullOrEmpty(path)){
                path=clip.ChannelTargetPath;
            }

            if(string.IsNullOrEmpty(path)){
                path=this.TrackChannelTargetPath;
            }

            this.LastChannelPath=path;

            bake=clip.Bake;
            if(bake==null){
                this.LastRejection=Omni.Logical.PoseBakeRejection.MissingAsset;
                return false;
            }

            if(!bake.TryValidate(
                    expectedScene,
                    expectedSource,
                    expectedHash,
                    out Omni.Logical.PoseBakeRejection rejection)){
                this.LastRejection=rejection;
                bake=null;
                return false;
            }

            if(!bake.TryGetChannel(path,out channel)){
                this.LastRejection=Omni.Logical.PoseBakeRejection.ChannelUnavailable;
                bake=null;
                return false;
            }

            // 標準のクリップと同じく、クリップの中の時刻(Clip In・速さを含む)で焼き込みを読む。クリップを動かすと動きもその分ずれる。
            sequenceTime=bake.StartTimeSeconds+clipTime;
            return true;
        }

        /// <summary>時刻から前後サンプルの索引と比率を求めます。</summary>
        protected bool TryResolveIndices(
            Omni.Logical.PoseBake bake,double sequenceTime,out int index,out int nextIndex,out Omni.Logical.Scalar fraction){
            if(!Omni.Logical.PoseBakeSampler.TryResolveSample(
                    bake,sequenceTime,out index,out nextIndex,out fraction,
                    out Omni.Logical.PoseBakeRejection rejection)){
                this.LastRejection=rejection;
                return false;
            }

            return true;
        }

        /// <summary>
        /// 比率をfloatへ落とします。画角や光の強さなど、空間量ではない値の補間に使います。
        /// </summary>
        protected static float ToFloatFraction(in Omni.Logical.Scalar fraction){
            if(!fraction.TryToFloat(out float value)){
                return 0.0f;
            }

            return value;
        }

        /// <summary>
        /// 重みが最大の入力クリップと、そのクリップ内での経過時刻を返します。
        /// </summary>
        protected static bool TryGetActiveClip(
            Playable playable,out Omni.Logical.PoseBakeClipBehaviour clip,out double clipTime){
            clip=null;
            clipTime=0.0;

            int inputCount=playable.GetInputCount();
            float bestWeight=0.0f;
            for(int i=0;i<inputCount;i++){
                float weight=playable.GetInputWeight(i);
                if(weight<=bestWeight){
                    continue;
                }

                Playable input=playable.GetInput(i);
                if(!input.IsValid()){
                    continue;
                }

                var scriptPlayable=(ScriptPlayable<Omni.Logical.PoseBakeClipBehaviour>)input;
                Omni.Logical.PoseBakeClipBehaviour candidate=scriptPlayable.GetBehaviour();
                if(candidate==null){
                    continue;
                }

                bestWeight=weight;
                clip=candidate;
                clipTime=input.GetTime();
            }

            return clip!=null;
        }

        /// <summary>
        /// LogicalQuaternionをUnityのQuaternionへ狭小化します。
        /// 回転は無次元量なので、この変換は巨大座標のfloat化とは別物です。
        /// </summary>
        protected static bool TryToUnityRotation(in Omni.Logical.Quaternion value,out global::UnityEngine.Quaternion result){
            result=global::UnityEngine.Quaternion.identity;
            if(!value.TryToFloat4(out float x,out float y,out float z,out float w)){
                return false;
            }

            var candidate=new global::UnityEngine.Quaternion(x,y,z,w);
            if(!float.IsFinite(candidate.x)||!float.IsFinite(candidate.y)||
                !float.IsFinite(candidate.z)||!float.IsFinite(candidate.w)){
                return false;
            }

            float squared=candidate.x*candidate.x+candidate.y*candidate.y+
                candidate.z*candidate.z+candidate.w*candidate.w;
            if(squared<=0.0f){
                return false;
            }

            result=candidate;
            return true;
        }

        /// <summary>LogicalVector3をUnityのVector3へ狭小化します。</summary>
        protected static bool TryToUnityVector(in Omni.Logical.Vector3 value,out global::UnityEngine.Vector3 result){
            result=global::UnityEngine.Vector3.zero;
            if(!value.TryToFloat3(out float3 converted)){
                return false;
            }

            result=new global::UnityEngine.Vector3(converted.x,converted.y,converted.z);
            return true;
        }
    }
}
