using Omni.Core;
using Unity.Mathematics;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Ctrlを押した瞬間に確定した表面Anchorの固定スナップショットです。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>なぜ論理座標で持つのか。</b>カメラ相対の<c>double3</c>で持つと、我々自身が
    /// カメラを動かすたびに差分を引き算していくことになり、長距離を飛ぶと桁落ちします。
    /// 固定小数点で1回だけ確定し、毎フレーム<see cref="LogicalPosition3.TryDifference"/>で
    /// カメラ相対を計算し直せば精度が落ちません（<c>LogicalRenderPose.TryGetRelative</c>と
    /// 同じ考え方）。
    /// </para>
    /// <para>
    /// <b>なぜGameObjectを持たないのか。</b>Anchor確定後に元オブジェクトが移動しても
    /// Navigation基準は追従せず、削除・非表示・無効化されてもCtrlを離すまでAnchorを
    /// 維持する契約だからです。参照ではなく値のコピーだけを持てば、この契約が
    /// 構造的に守られます。対象名は表示用に文字列で複製します。
    /// </para>
    /// </remarks>
    internal readonly struct SurfaceAnchor
    {
        /// <summary>Anchorが確定しているかどうかです。</summary>
        internal readonly bool IsValid;

        /// <summary>確定した表面上の論理位置です。</summary>
        internal readonly LogicalPosition3 Point;

        /// <summary>表面の外向き法線です。<see cref="HasNormal"/>がfalseなら未定義です。</summary>
        internal readonly double3 Normal;

        /// <summary>
        /// 法線が得られたかどうかです。
        /// </summary>
        /// <remarks>
        /// RendererもColliderも持たないLogicalTransformを点Anchorにした場合は法線がありません。
        /// このとき法線ベースの脱出処理は適用しません。
        /// </remarks>
        internal readonly bool HasNormal;

        /// <summary>表示用の対象名です。元オブジェクトが消えても残るよう複製しています。</summary>
        internal readonly string TargetName;

        /// <summary>
        /// 距離が論理AABBの近似で求められたかどうかです。
        /// </summary>
        /// <remarks>
        /// レイと三角形の厳密な交差ではなく近似へ落ちるのは、頂点数が予算を超えた場合、
        /// Meshを持たない対象の場合、比較モード（ワープ中心が視点と異なるため画面上の
        /// 直線が論理空間で曲線になる）の場合です。Overlayでこの旨を示せるようにします。
        /// </remarks>
        internal readonly bool IsApproximate;

        /// <summary>確定した時点での、視点からAnchorまでの論理距離（メートル）です。</summary>
        internal readonly double Distance;

        internal SurfaceAnchor(
            in LogicalPosition3 point,in double3 normal,bool hasNormal,string targetName,
            bool isApproximate,double distance)
        {
            this.IsValid=true;
            this.Point=point;
            this.Normal=normal;
            this.HasNormal=hasNormal;
            this.TargetName=targetName;
            this.IsApproximate=isApproximate;
            this.Distance=distance;
        }

        /// <summary>Anchorが確定していない状態です。</summary>
        internal static SurfaceAnchor None => default;
    }
}
