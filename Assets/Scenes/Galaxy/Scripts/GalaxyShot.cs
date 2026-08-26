using System;
using Omni.Core;
using UnityEngine;

namespace Omni.Galaxy{
    /// <summary>イージングの種類です。ショットごとに動きの質感を選びます。</summary>
    public enum GalaxyEaseKind{
        /// <summary>等速。ゆっくり流れ続けるドリーに使います。</summary>
        Linear=0,

        /// <summary>両端が遅く中間が速いS字。カット内での寄り／引きの基本です。</summary>
        EaseInOutSharp=1,

        /// <summary>両端は等速で中央だけ緩急。天体に張り付いた状態で止まって見えるのを防ぎます。</summary>
        ConstantSpeedEdges=2,
    }

    /// <summary>効果音のキューです。ショット開始時に1度だけ鳴ります。</summary>
    public enum GalaxySoundCue{
        /// <summary>鳴らしません。</summary>
        None=0,

        /// <summary>カット切り替えのホワッシュ。</summary>
        Whoosh=1,

        /// <summary>見せ場のインパクト（太陽の登場、整列の引き）。</summary>
        Impact=2,

        /// <summary>低周波のうねり。太陽の接近など長いカットの下敷きに。</summary>
        Rumble=3,
    }

    /// <summary>
    /// デモの1カット分の定義です。カメラの軌道・尺・イージング・キャプション・効果音を
    /// すべてこの1つの構造体が持ちます。
    /// <para>
    /// キャプションを別のタイムラインに持たせず同じ構造体に入れているのは、
    /// カメラとキャプションの同期ズレを構造的に起こせなくするためです
    /// （どちらも同じショット索引から評価されるので、ズレようがありません）。
    /// </para>
    /// </summary>
    [Serializable]
    public struct GalaxyShot:ISerializationCallbackReceiver{
        /// <summary>注視する天体のキー（<see cref="GalaxyBodyCatalog"/> のキー）。</summary>
        public string TargetBody;

        /// <summary>天体が属する島の名前（"Lineup" / "Pair_MoonEarth" など）。</summary>
        public string TargetIsland;

        /// <summary>このカットの尺（秒）。時刻・経過時間だけはdoubleで保持します。</summary>
        public double DurationSeconds;

        // 距離・offsetはUnityのfloatシリアライズではなく、raw limbを持つLogicalScalarFieldで
        // 保存します。これによりShowアセットからDirectorまでの空間値を一度もfloatへ戻しません。
        [SerializeField]private LogicalScalarField m_StartDistanceRadii;
        [SerializeField]private LogicalScalarField m_EndDistanceRadii;
        [SerializeField]private LogicalScalarField m_LookOffsetRadiiX;
        [SerializeField]private LogicalScalarField m_LookOffsetRadiiY;
        [SerializeField]private LogicalScalarField m_LookOffsetRadiiZ;

        /// <summary>開始時のカメラ距離。注視天体半径に掛けるLogicalな無次元倍率です。</summary>
        public LogicalScalar StartDistanceRadii{
            get{
                return this.m_StartDistanceRadii;
            }
            set{
                this.m_StartDistanceRadii=value;
            }
        }

        /// <summary>終了時のカメラ距離。注視天体半径に掛けるLogicalな無次元倍率です。</summary>
        public LogicalScalar EndDistanceRadii{
            get{
                return this.m_EndDistanceRadii;
            }
            set{
                this.m_EndDistanceRadii=value;
            }
        }

        /// <summary>開始時の方位角（度）。</summary>
        public float StartYawDegrees;

        /// <summary>終了時の方位角（度）。</summary>
        public float EndYawDegrees;

        /// <summary>開始時の仰角（度）。</summary>
        public float StartPitchDegrees;

        /// <summary>終了時の仰角（度）。</summary>
        public float EndPitchDegrees;

        /// <summary>開始時の垂直画角（度）。</summary>
        public float StartFieldOfView;

        /// <summary>終了時の垂直画角（度）。</summary>
        public float EndFieldOfView;

        /// <summary>注視点のoffset（注視天体の半径の倍数）。全成分をLogical値で保持します。</summary>
        public LogicalVector3 LookOffsetRadii{
            get{
                return new LogicalVector3(this.m_LookOffsetRadiiX,this.m_LookOffsetRadiiY,this.m_LookOffsetRadiiZ);
            }
            set{
                this.m_LookOffsetRadiiX=value.X;
                this.m_LookOffsetRadiiY=value.Y;
                this.m_LookOffsetRadiiZ=value.Z;
            }
        }

        /// <summary>イージングの種類。</summary>
        public GalaxyEaseKind Ease;

        /// <summary>イージングの強さ。<see cref="GalaxyEaseKind.Linear"/> では無視されます。</summary>
        public float EaseSharpness;

        /// <summary>両端を等速で通す幅(0〜0.49)。<see cref="GalaxyEaseKind.ConstantSpeedEdges"/> のみ有効。</summary>
        public float ConstantSpeedEdgeFraction;

        /// <summary>画面中央の大きな見出し（タイトル／エンドカード用）。空なら出しません。</summary>
        public string TitleText;

        /// <summary>画面下部のメインキャプション。空なら出しません。</summary>
        public string CaptionMain;

        /// <summary>メインキャプションの下に出す補足。空なら出しません。</summary>
        public string CaptionSub;

        /// <summary>キャプションのフェードイン秒。</summary>
        public float CaptionFadeIn;

        /// <summary>キャプションのフェードアウト秒。</summary>
        public float CaptionFadeOut;

        /// <summary>ショット開始時に鳴らす効果音。</summary>
        public GalaxySoundCue SoundCue;

        /// <inheritdoc/>
        public void OnBeforeSerialize(){
            this.m_StartDistanceRadii.OnBeforeSerialize();
            this.m_EndDistanceRadii.OnBeforeSerialize();
            this.m_LookOffsetRadiiX.OnBeforeSerialize();
            this.m_LookOffsetRadiiY.OnBeforeSerialize();
            this.m_LookOffsetRadiiZ.OnBeforeSerialize();
        }

        /// <inheritdoc/>
        public void OnAfterDeserialize(){
            this.m_StartDistanceRadii.OnAfterDeserialize();
            this.m_EndDistanceRadii.OnAfterDeserialize();
            this.m_LookOffsetRadiiX.OnAfterDeserialize();
            this.m_LookOffsetRadiiY.OnAfterDeserialize();
            this.m_LookOffsetRadiiZ.OnAfterDeserialize();
        }

        /// <summary>
        /// 補間比率tへイージングを適用した位置比率を返します。
        /// </summary>
        /// <param name="t">区間内の生の経過比率(0〜1)。</param>
        public float ApplyEase(float t){
            if(this.Ease==GalaxyEaseKind.Linear){
                return Mathf.Clamp01(t);
            }

            if(this.Ease==GalaxyEaseKind.ConstantSpeedEdges){
                return GalaxyMath.RemapWithConstantSpeedEdges(t,this.ConstantSpeedEdgeFraction,this.EaseSharpness);
            }

            return GalaxyMath.EaseInOutSharp(t,this.EaseSharpness);
        }
    }
}
