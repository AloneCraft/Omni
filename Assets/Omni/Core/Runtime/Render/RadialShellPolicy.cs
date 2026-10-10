using Omni.Core;

namespace Omni{
    /// <summary>
    /// 2つの論理シェル境界の比較結果です。<see cref="Indeterminate"/>は演算失敗・
    /// overflow・非有限入力を表し、描画判定では必ず可視側へ倒します。
    /// </summary>
    public enum RadialShellRelation{
        /// <summary>左辺が右辺より小さい状態です。</summary>
        Less,
        /// <summary>左辺と右辺が同じ状態です。</summary>
        Equal,
        /// <summary>左辺が右辺より大きい状態です。</summary>
        Greater,
        /// <summary>比較不能な状態です。描画では可視側へ倒します。</summary>
        Indeterminate,
    }

    /// <summary>
    /// Radial near/farシェルのfail-open判定規約です。
    /// SaturnシーンのMesoリングBRG Jobは、距離算出に失敗したセルを
    /// <see cref="RadialShellRelation.Indeterminate"/>として本規約へ渡します。
    /// </summary>
    public static class RadialShellPolicy{
        /// <summary>
        /// Logical AABBの距離範囲をnear/farの放射シェルと比較します。
        /// <paramref name="origin"/>は描画cameraと同じ意味のLogical eye、
        /// <paramref name="far"/>はそのeyeを中心とする到達半径として正しさを証明済みの値だけを
        /// 渡します。通常の透視far平面を無条件に渡してはいけません。
        /// </summary>
        /// <param name="origin">距離を測るLogical eyeです。Saturnセルのfloat Transformでは代用しません。</param>
        /// <param name="bounds">時間窓の移動量と粒子半径まで含む保守的なLogical AABBです。</param>
        /// <param name="near">正のnear放射境界です。0以下なら判定不能として可視側へ倒します。</param>
        /// <param name="far">正のfar放射境界です。<paramref name="hasFarClip"/>がfalseなら使いません。</param>
        /// <param name="hasFarClip">farがeye中心の保守的な到達半径として証明済みならtrueです。</param>
        /// <param name="maximumDistanceToNear">AABB最遠距離とnearの関係です。失敗時はIndeterminateです。</param>
        /// <param name="minimumDistanceToFar">AABB最短距離とfarの関係です。far未使用・失敗時はIndeterminateです。</param>
        /// <returns>距離範囲と必要な境界を安全に算出できた場合はtrueです。</returns>
        public static bool TryClassifyBounds(
            in Omni.Logical.Position3 origin,in Omni.Logical.Aabb bounds,
            in Omni.Logical.Scalar near,in Omni.Logical.Scalar far,bool hasFarClip,
            out RadialShellRelation maximumDistanceToNear,
            out RadialShellRelation minimumDistanceToFar){
            maximumDistanceToNear=RadialShellRelation.Indeterminate;
            minimumDistanceToFar=RadialShellRelation.Indeterminate;
            if(near<=Omni.Logical.Scalar.Zero||
                (hasFarClip&&(far<=Omni.Logical.Scalar.Zero||far<near))||
                !RadialDistanceBounds.TryGetRange(
                    origin,bounds,out Omni.Logical.Scalar minimumDistance,
                    out Omni.Logical.Scalar maximumDistance)){
                return false;
            }

            maximumDistanceToNear=Compare(in maximumDistance,in near);
            if(hasFarClip){
                minimumDistanceToFar=Compare(in minimumDistance,in far);
            }

            return true;
        }

        /// <summary>
        /// 自己中心RadialビューのLogical AABBをnear/farシェルと比較します。
        /// Observerや不完全Snapshotは、非線形の逆写像領域を通常シェルで表せないためfalseを返します。
        /// </summary>
        /// <param name="snapshot">現フレームの不変Radialビュー状態です。stale値を渡してはいけません。</param>
        /// <param name="bounds">時間窓全体を含むLogical AABBです。</param>
        /// <param name="maximumDistanceToNear">AABB最遠距離とnearの関係です。失敗時はIndeterminateです。</param>
        /// <param name="minimumDistanceToFar">AABB最短距離とfarの関係です。失敗時はIndeterminateです。</param>
        /// <returns>自己中心Radialのシェル判定入力が完全に利用可能な場合はtrueです。</returns>
        public static bool TryClassifyBounds(
            in Omni.Rendering.Radial.ViewSnapshot snapshot,in Omni.Logical.Aabb bounds,
            out RadialShellRelation maximumDistanceToNear,
            out RadialShellRelation minimumDistanceToFar){
            maximumDistanceToNear=RadialShellRelation.Indeterminate;
            minimumDistanceToFar=RadialShellRelation.Indeterminate;
            if(!snapshot.CanUseShellCulling){
                return false;
            }

            Omni.Logical.Position3 logicalEye=snapshot.Eye;
            Omni.Logical.Scalar logicalNear=snapshot.NearClip;
            Omni.Logical.Scalar logicalFar=snapshot.FarClip;
            return TryClassifyBounds(
                in logicalEye,in bounds,
                in logicalNear,in logicalFar,hasFarClip:true,
                out maximumDistanceToNear,out minimumDistanceToFar);
        }

        /// <summary>
        /// 比較演算の成功可否と比較値を公開契約の関係値へ変換します。
        /// </summary>
        /// <param name="comparisonSucceeded">安全な比較が完了した場合はtrueです。</param>
        /// <param name="comparison">left-rightの符号です。負/0/正以外の意味は持ちません。</param>
        /// <returns>失敗時は必ずIndeterminate、成功時は符号に対応する関係です。</returns>
        public static RadialShellRelation FromComparison(
            bool comparisonSucceeded,int comparison){
            if(!comparisonSucceeded){
                return RadialShellRelation.Indeterminate;
            }

            if(comparison<0){
                return RadialShellRelation.Less;
            }

            if(comparison>0){
                return RadialShellRelation.Greater;
            }

            return RadialShellRelation.Equal;
        }

        /// <summary>
        /// 2つの固定小数点論理距離を比較します。
        /// </summary>
        /// <param name="left">比較する左辺の有限論理距離です。</param>
        /// <param name="right">比較する右辺の有限論理距離です。</param>
        /// <returns>固定小数点の順序に対応する関係です。</returns>
        public static RadialShellRelation Compare(
            in Omni.Logical.Scalar left,in Omni.Logical.Scalar right){
            return FromComparison(true,left.CompareTo(right));
        }

        /// <summary>
        /// AABBの最遠距離がnearより完全に手前かを返します。
        /// EqualとIndeterminateは境界欠落を避けるためfalseです。
        /// </summary>
        /// <param name="maximumDistanceToNear">maxDistanceとnearの比較結果です。</param>
        /// <returns>Lessのときだけtrueです。</returns>
        public static bool IsFullyBeforeNear(
            RadialShellRelation maximumDistanceToNear){
            return maximumDistanceToNear==RadialShellRelation.Less;
        }

        /// <summary>
        /// AABBの最短距離がfarより完全に奥かを返します。
        /// EqualとIndeterminateは境界欠落を避けるためfalseです。
        /// </summary>
        /// <param name="minimumDistanceToFar">minDistanceとfarの比較結果です。</param>
        /// <returns>Greaterのときだけtrueです。</returns>
        public static bool IsFullyBeyondFar(
            RadialShellRelation minimumDistanceToFar){
            return minimumDistanceToFar==RadialShellRelation.Greater;
        }

        /// <summary>
        /// near/farシェルに対してセルを描画し続けるべきかを返します。
        /// Indeterminateは常に可視側です。falseを返すのは、near手前またはfar奥が
        /// 比較成功済みで完全に証明できた場合だけです。
        /// </summary>
        /// <param name="maximumDistanceToNear">maxDistanceとnearの比較結果です。</param>
        /// <param name="minimumDistanceToFar">minDistanceとfarの比較結果です。</param>
        /// <param name="hasFarClip">論理farを適用する場合はtrueです。</param>
        /// <returns>BRGの可視IDへ残すべきならtrueです。</returns>
        public static bool ShouldRemainVisible(
            RadialShellRelation maximumDistanceToNear,
            RadialShellRelation minimumDistanceToFar,bool hasFarClip){
            if(IsFullyBeforeNear(maximumDistanceToNear)){
                return false;
            }

            if(hasFarClip&&IsFullyBeyondFar(minimumDistanceToFar)){
                return false;
            }

            return true;
        }
    }
}
