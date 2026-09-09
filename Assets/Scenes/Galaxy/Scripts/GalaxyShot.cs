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
        [SerializeField]private Omni.Logical.ScalarField m_StartDistanceRadii;
        [SerializeField]private Omni.Logical.ScalarField m_EndDistanceRadii;
        [SerializeField]private Omni.Logical.ScalarField m_LookOffsetRadiiX;
        [SerializeField]private Omni.Logical.ScalarField m_LookOffsetRadiiY;
        [SerializeField]private Omni.Logical.ScalarField m_LookOffsetRadiiZ;
        [SerializeField]private bool m_InterpolateLookOffsetByDistance;
        [SerializeField]private Omni.Logical.ScalarField m_StartLookOffsetRadiiX;
        [SerializeField]private Omni.Logical.ScalarField m_StartLookOffsetRadiiY;
        [SerializeField]private Omni.Logical.ScalarField m_StartLookOffsetRadiiZ;
        [SerializeField]private Omni.Logical.ScalarField m_EndLookOffsetRadiiX;
        [SerializeField]private Omni.Logical.ScalarField m_EndLookOffsetRadiiY;
        [SerializeField]private Omni.Logical.ScalarField m_EndLookOffsetRadiiZ;

        /// <summary>開始時のカメラ距離。注視天体半径に掛けるLogicalな無次元倍率です。</summary>
        public Omni.Logical.Scalar StartDistanceRadii{
            get{
                return this.m_StartDistanceRadii;
            }
            set{
                this.m_StartDistanceRadii=value;
            }
        }

        /// <summary>終了時のカメラ距離。注視天体半径に掛けるLogicalな無次元倍率です。</summary>
        public Omni.Logical.Scalar EndDistanceRadii{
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
        public Omni.Logical.Vector3 LookOffsetRadii{
            get{
                return new Omni.Logical.Vector3(this.m_LookOffsetRadiiX,this.m_LookOffsetRadiiY,this.m_LookOffsetRadiiZ);
            }
            set{
                this.m_LookOffsetRadiiX=value.X;
                this.m_LookOffsetRadiiY=value.Y;
                this.m_LookOffsetRadiiZ=value.Z;
            }
        }

        /// <summary>距離の引き量に合わせて開始/終了注視点を補間する内部Show契約です。</summary>
        internal bool InterpolateLookOffsetByDistance{
            get => this.m_InterpolateLookOffsetByDistance;
            set => this.m_InterpolateLookOffsetByDistance=value;
        }

        internal Omni.Logical.Vector3 StartLookOffsetRadii{
            get => new Omni.Logical.Vector3(
                this.m_StartLookOffsetRadiiX,
                this.m_StartLookOffsetRadiiY,
                this.m_StartLookOffsetRadiiZ);
            set{
                this.m_StartLookOffsetRadiiX=value.X;
                this.m_StartLookOffsetRadiiY=value.Y;
                this.m_StartLookOffsetRadiiZ=value.Z;
            }
        }

        internal Omni.Logical.Vector3 EndLookOffsetRadii{
            get => new Omni.Logical.Vector3(
                this.m_EndLookOffsetRadiiX,
                this.m_EndLookOffsetRadiiY,
                this.m_EndLookOffsetRadiiZ);
            set{
                this.m_EndLookOffsetRadiiX=value.X;
                this.m_EndLookOffsetRadiiY=value.Y;
                this.m_EndLookOffsetRadiiZ=value.Z;
            }
        }

        /// <summary>
        /// Camera距離の線形な引き量を0〜1へ正規化し、注視点をLogical値のまま補間します。
        /// 対数距離補間の中間で注視点だけ先行し、対象が画角外へ出ることを防ぎます。
        /// </summary>
        internal bool TryEvaluateLookOffset(
            in Omni.Logical.Scalar startDistance,
            in Omni.Logical.Scalar endDistance,
            in Omni.Logical.Scalar currentDistance,
            out Omni.Logical.Vector3 result){
            if(!this.m_InterpolateLookOffsetByDistance){
                result=this.LookOffsetRadii;
                return true;
            }

            if(!Omni.Logical.Scalar.TrySubtract(
                    endDistance,startDistance,out Omni.Logical.Scalar distanceRange)||
                distanceRange==Omni.Logical.Scalar.Zero){
                result=this.EndLookOffsetRadii;
                return true;
            }
            if(!Omni.Logical.Scalar.TrySubtract(
                    currentDistance,startDistance,out Omni.Logical.Scalar elapsedDistance)||
                !Omni.Logical.Scalar.TryDivide(
                    elapsedDistance,distanceRange,out Omni.Logical.Scalar fraction)){
                result=Omni.Logical.Vector3.Zero;
                return false;
            }
            if(fraction<Omni.Logical.Scalar.Zero){
                fraction=Omni.Logical.Scalar.Zero;
            }else if(fraction>Omni.Logical.Scalar.One){
                fraction=Omni.Logical.Scalar.One;
            }
            return Omni.Logical.Vector3.TryLerp(
                this.StartLookOffsetRadii,
                this.EndLookOffsetRadii,
                fraction,
                out result);
        }

        /// <summary>
        /// 注視点を画面中央からずらすShotでも基準天体が実Camera画角外へ出ないよう、
        /// Camera距離へ必要最小値を適用します。offsetの視線方向成分は画面位置へ影響しないため
        /// 除外し、画面の水平・垂直成分だけを評価します。既に収まる画面では入力距離を保持します。
        /// </summary>
        internal bool TryFitTargetDistanceForAspect(
            in Omni.Logical.Scalar targetRadius,
            in Omni.Logical.Vector3 lookOffsetRadii,
            in Omni.Logical.Vector3 cameraOffsetDirection,
            in Omni.Logical.Scalar currentDistance,
            float verticalFieldOfViewDegrees,
            float aspect,
            out Omni.Logical.Scalar result){
            result=currentDistance;
            if(!float.IsFinite(verticalFieldOfViewDegrees)||
                !float.IsFinite(aspect)||aspect<=0.0f||
                !lookOffsetRadii.TryToFloat3(out var offsetValue)||
                !cameraOffsetDirection.TryToFloat3(out var directionValue)){
                return false;
            }

            var direction=new Vector3(
                directionValue.x,directionValue.y,directionValue.z);
            if(direction.sqrMagnitude<=1.0e-12f){
                return false;
            }
            direction.Normalize();
            Vector3 viewForward=-direction;
            Vector3 viewRight=Vector3.Cross(Vector3.up,viewForward);
            if(viewRight.sqrMagnitude<=1.0e-8f){
                viewRight=Vector3.Cross(Vector3.forward,viewForward);
            }
            viewRight.Normalize();
            Vector3 viewUp=Vector3.Cross(viewForward,viewRight).normalized;
            var lookOffset=new Vector3(
                offsetValue.x,offsetValue.y,offsetValue.z);
            double horizontalOffset=Math.Abs(Vector3.Dot(lookOffset,viewRight));
            double verticalOffset=Math.Abs(Vector3.Dot(lookOffset,viewUp));
            double halfVerticalRadians=
                Math.Clamp(verticalFieldOfViewDegrees,1.0f,179.0f)*
                (Math.PI/360.0);
            double verticalExtentPerDistance=Math.Tan(halfVerticalRadians);
            double horizontalExtentPerDistance=
                verticalExtentPerDistance*Math.Max(0.01,aspect);
            if(!double.IsFinite(verticalExtentPerDistance)||
                !double.IsFinite(horizontalExtentPerDistance)||
                verticalExtentPerDistance<=0.0||horizontalExtentPerDistance<=0.0){
                return false;
            }

            // anchor半径1個に10%の余白を足し、球全体を画面内へ残します。
            double requiredHorizontalDistanceRadii=
                (horizontalOffset+1.1)/horizontalExtentPerDistance;
            double requiredVerticalDistanceRadii=
                (verticalOffset+1.1)/verticalExtentPerDistance;
            double requiredDistanceRadii=Math.Max(
                requiredHorizontalDistanceRadii,
                requiredVerticalDistanceRadii);
            if(!double.IsFinite(requiredDistanceRadii)||requiredDistanceRadii<=0.0||
                !Omni.Logical.Scalar.TryFromFloat(
                    (float)requiredDistanceRadii,out Omni.Logical.Scalar requiredRadii)||
                !Omni.Logical.Scalar.TryMultiply(
                    targetRadius,requiredRadii,out Omni.Logical.Scalar requiredDistance)){
                return false;
            }

            if(requiredDistance>result){
                result=requiredDistance;
            }
            return true;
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
            this.m_StartLookOffsetRadiiX.OnBeforeSerialize();
            this.m_StartLookOffsetRadiiY.OnBeforeSerialize();
            this.m_StartLookOffsetRadiiZ.OnBeforeSerialize();
            this.m_EndLookOffsetRadiiX.OnBeforeSerialize();
            this.m_EndLookOffsetRadiiY.OnBeforeSerialize();
            this.m_EndLookOffsetRadiiZ.OnBeforeSerialize();
        }

        /// <inheritdoc/>
        public void OnAfterDeserialize(){
            this.m_StartDistanceRadii.OnAfterDeserialize();
            this.m_EndDistanceRadii.OnAfterDeserialize();
            this.m_LookOffsetRadiiX.OnAfterDeserialize();
            this.m_LookOffsetRadiiY.OnAfterDeserialize();
            this.m_LookOffsetRadiiZ.OnAfterDeserialize();
            this.m_StartLookOffsetRadiiX.OnAfterDeserialize();
            this.m_StartLookOffsetRadiiY.OnAfterDeserialize();
            this.m_StartLookOffsetRadiiZ.OnAfterDeserialize();
            this.m_EndLookOffsetRadiiX.OnAfterDeserialize();
            this.m_EndLookOffsetRadiiY.OnAfterDeserialize();
            this.m_EndLookOffsetRadiiZ.OnAfterDeserialize();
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
