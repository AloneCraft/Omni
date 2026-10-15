using System;
using Omni.Core;
using UnityEngine;

namespace Omni.Logical{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Sequencer", sourceAssembly: null, sourceClassName: "LogicalPoseBake")]
    /// <summary>
    /// 固定演出の姿勢を、時刻の等間隔サンプル列としてLogicalのまま焼き込んだアセットです。
    /// <para>
    /// 再生時に「対象天体を探す」「親子合成をやり直す」「カメラ距離と注視点を組み直す」
    /// 「主光源の向きを導出する」をすべて省くために作ります。これらは時刻の純関数なので、
    /// 演出が固定なら毎フレーム計算する理由がありません。
    /// </para>
    /// <para>
    /// 空間値は<see cref="Omni.Logical.IntRaw"/>のraw limbのまま保存します。ToDouble・double3・
    /// 絶対float3による保存は行いません。doubleを使うのはサンプル時刻と間隔だけで、
    /// これは空間量ではなく時刻契約です。
    /// </para>
    /// <para>
    /// Galaxy専用ではありません。<see cref="Omni.Logical.Transform"/>と<see cref="Light"/>を
    /// 駆動できるシーンであればどれでも同じ形式を使えます。
    /// </para>
    /// </summary>
    public sealed class PoseBake:ScriptableObject{
        /// <summary>
        /// 現在の実装が読める形式バージョンです。データの意味を変える修正をしたら上げます。
        /// 一致しないベイクは詰め直さずリアルタイム経路へ倒します。
        /// </summary>
        public const int CurrentFormatVersion=1;

        [SerializeField]private int m_FormatVersion;
        [SerializeField]private int m_TotalBits;
        [SerializeField]private int m_FractionalBits;
        [SerializeField]private int m_RotationFractionalBits;
        [SerializeField]private string m_SceneGuid="";
        [SerializeField]private string m_SourceGuid="";
        [SerializeField]private string m_SourceContentHash="";
        [SerializeField]private string m_BakedUtc="";
        [SerializeField]private double m_StartTimeSeconds;
        [SerializeField]private double m_SampleIntervalSeconds;
        [SerializeField]private int m_SampleCount;
        [SerializeField]private string[] m_TargetIds=Array.Empty<string>();
        [SerializeField]private Omni.Logical.PoseBakeChannel[] m_Channels=Array.Empty<Omni.Logical.PoseBakeChannel>();

        /// <summary>ベイクデータの形式バージョン。</summary>
        public int FormatVersion{
            get{
                return this.m_FormatVersion;
            }
        }

        /// <summary>ベイク元シーンのアセットGUID。</summary>
        public string SceneGuid{
            get{
                return this.m_SceneGuid;
            }
        }

        /// <summary>ベイク元シーケンス（Timelineアセット）のGUID。</summary>
        public string SourceGuid{
            get{
                return this.m_SourceGuid;
            }
        }

        /// <summary>ベイク時のシーケンス内容と天体配置のハッシュ。陳腐化検出に使います。</summary>
        public string SourceContentHash{
            get{
                return this.m_SourceContentHash;
            }
        }

        /// <summary>ベイクを実行した時刻（ISO 8601、UTC）。診断表示用です。</summary>
        public string BakedUtc{
            get{
                return this.m_BakedUtc;
            }
        }

        /// <summary>最初のサンプルの時刻（秒）。</summary>
        public double StartTimeSeconds{
            get{
                return this.m_StartTimeSeconds;
            }
        }

        /// <summary>サンプル間隔（秒）。</summary>
        public double SampleIntervalSeconds{
            get{
                return this.m_SampleIntervalSeconds;
            }
        }

        /// <summary>サンプル数。</summary>
        public int SampleCount{
            get{
                return this.m_SampleCount;
            }
        }

        /// <summary>最後のサンプルの時刻（秒）。</summary>
        public double EndTimeSeconds{
            get{
                if(this.m_SampleCount<=0){
                    return this.m_StartTimeSeconds;
                }

                return this.m_StartTimeSeconds+this.m_SampleIntervalSeconds*(this.m_SampleCount-1);
            }
        }

        /// <summary>注視対象の安定ID表。チャンネルの索引はここを指します。</summary>
        public string[] TargetIds{
            get{
                return this.m_TargetIds;
            }
        }

        /// <summary>ベイクされたチャンネル一覧。</summary>
        public Omni.Logical.PoseBakeChannel[] Channels{
            get{
                return this.m_Channels;
            }
        }

        /// <summary>
        /// ベイク結果を設定します。ベイカーからのみ呼ぶ想定です。
        /// </summary>
        public void SetData(
            string sceneGuid,
            string sourceGuid,
            string sourceContentHash,
            string bakedUtc,
            double startTimeSeconds,
            double sampleIntervalSeconds,
            int sampleCount,
            string[] targetIds,
            Omni.Logical.PoseBakeChannel[] channels){
            this.m_FormatVersion=CurrentFormatVersion;
            this.m_TotalBits=Omni.Logical.Precision.TotalBits;
            this.m_FractionalBits=Omni.Logical.Precision.FractionalBits;
            this.m_RotationFractionalBits=Omni.Logical.Precision.RotationFractionalBits;
            this.m_SceneGuid=sceneGuid;
            this.m_SourceGuid=sourceGuid;
            this.m_SourceContentHash=sourceContentHash;
            this.m_BakedUtc=bakedUtc;
            this.m_StartTimeSeconds=startTimeSeconds;
            this.m_SampleIntervalSeconds=sampleIntervalSeconds;
            this.m_SampleCount=sampleCount;

            if(targetIds==null){
                this.m_TargetIds=Array.Empty<string>();
            }else{
                this.m_TargetIds=targetIds;
            }

            if(channels==null){
                this.m_Channels=Array.Empty<Omni.Logical.PoseBakeChannel>();
            }else{
                this.m_Channels=channels;
            }
        }

        /// <summary>
        /// 指定した対象パスのチャンネルを引きます。
        /// </summary>
        /// <param name="targetPath">バインド対象の安定識別子。</param>
        /// <param name="channel">見つかったチャンネル。</param>
        public bool TryGetChannel(string targetPath,out Omni.Logical.PoseBakeChannel channel){
            channel=null;
            if(this.m_Channels==null){
                return false;
            }

            for(int i=0;i<this.m_Channels.Length;i++){
                Omni.Logical.PoseBakeChannel candidate=this.m_Channels[i];
                if(candidate==null){
                    continue;
                }

                if(string.Equals(candidate.TargetPath,targetPath,StringComparison.Ordinal)){
                    channel=candidate;
                    return true;
                }
            }

            return false;
        }

        /// <summary>索引から注視対象の安定IDを引きます。</summary>
        public bool TryGetTargetId(int index,out string targetId){
            targetId=null;
            if(this.m_TargetIds==null||index<0||index>=this.m_TargetIds.Length){
                return false;
            }

            targetId=this.m_TargetIds[index];
            return true;
        }

        /// <summary>
        /// このベイクをそのまま使えるかを検証します。
        /// <para>
        /// 固定小数点の構成を保存して比較しているのが要点です。Project Settings で
        /// ビット幅を変えるとraw limbの意味が変わりますが、limb本数が同じままだと
        /// 壊れた値が「正しい値の顔をして」通ってしまいます。ここで弾いて
        /// リアルタイム経路へ倒します。
        /// </para>
        /// </summary>
        /// <param name="expectedSceneGuid">現在のシーンのGUID。空なら照合しません。</param>
        /// <param name="expectedSourceGuid">現在のシーケンスのGUID。空なら照合しません。</param>
        /// <param name="expectedContentHash">現在の内容ハッシュ。空なら照合しません。</param>
        /// <param name="rejection">使えない場合の理由。</param>
        public bool TryValidate(
            string expectedSceneGuid,
            string expectedSourceGuid,
            string expectedContentHash,
            out Omni.Logical.PoseBakeRejection rejection){
            rejection=Omni.Logical.PoseBakeRejection.None;

            if(this.m_FormatVersion!=CurrentFormatVersion){
                rejection=Omni.Logical.PoseBakeRejection.FormatVersionMismatch;
                return false;
            }

            if(this.m_TotalBits!=Omni.Logical.Precision.TotalBits||
                this.m_FractionalBits!=Omni.Logical.Precision.FractionalBits||
                this.m_RotationFractionalBits!=Omni.Logical.Precision.RotationFractionalBits){
                rejection=Omni.Logical.PoseBakeRejection.PrecisionMismatch;
                return false;
            }

            if(!string.IsNullOrEmpty(expectedSceneGuid)&&
                !string.Equals(this.m_SceneGuid,expectedSceneGuid,StringComparison.Ordinal)){
                rejection=Omni.Logical.PoseBakeRejection.SceneMismatch;
                return false;
            }

            if(!string.IsNullOrEmpty(expectedSourceGuid)&&
                !string.Equals(this.m_SourceGuid,expectedSourceGuid,StringComparison.Ordinal)){
                rejection=Omni.Logical.PoseBakeRejection.SourceMismatch;
                return false;
            }

            if(!string.IsNullOrEmpty(expectedContentHash)&&
                !string.Equals(this.m_SourceContentHash,expectedContentHash,StringComparison.Ordinal)){
                rejection=Omni.Logical.PoseBakeRejection.ContentHashMismatch;
                return false;
            }

            if(this.m_SampleCount<=0||this.m_SampleIntervalSeconds<=0.0||
                this.m_Channels==null||this.m_Channels.Length==0){
                rejection=Omni.Logical.PoseBakeRejection.EmptySamples;
                return false;
            }

            for(int i=0;i<this.m_Channels.Length;i++){
                Omni.Logical.PoseBakeChannel channel=this.m_Channels[i];
                if(channel==null||channel.SampleCount!=this.m_SampleCount||!channel.IsWellFormed()){
                    rejection=Omni.Logical.PoseBakeRejection.EmptySamples;
                    return false;
                }
            }

            return true;
        }
    }
}
