using System;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Core
{
    /// <summary>
    /// Float Origin のリベースモードです。
    /// </summary>
    public enum LogicalFloatOriginMode
    {
        /// <summary>グリッドスナップ+閾値超過時のみリベース（既定）。</summary>
        Threshold,

        /// <summary>毎フレーム Origin をカメラ位置に追従します。</summary>
        Continuous
    }

    /// <summary>
    /// 論理空間と Unity ワールド空間の間の浮動小数点原点を管理する静的サービスです。
    ///
    /// 基本式: UnityPosition = LogicalPosition - Origin
    ///
    /// Origin はカメラ相対のすべての計算で自動的に相殺されるため、
    /// 既存の Omni の GPU レンダリングパイプライン（<c>RadialGlobalRenderSystem</c> 等）は
    /// 変更する必要がありません。Origin が影響するのは Unity Transform の絶対位置のみです。
    ///
    /// Origin が <see cref="LogicalPosition3.Zero"/> のとき、全変換は恒等変換となり、
    /// システム全体が Origin なしの場合と完全に同じ動作になります。
    /// <para>
    /// <b>Origin自体は固定小数点（<see cref="LogicalPosition3"/>）で保持します。</b>
    /// 銀河スケール（絶対座標が1e20m級）ではdoubleの絶対分解能（相対2⁻⁵²）が
    /// 1m単位の追従に足りず（ulpが100km級）、<c>logicalFocus - Origin</c>をdoubleで
    /// 計算すると本来数百m程度の差分が桁落ちで消えます。巨大な絶対値同士の減算は
    /// 必ず固定小数点のまま行い、小さいことが保証された差分だけをdoubleへnarrowします。
    /// </para>
    /// </summary>
    public static class LogicalFloatOrigin
    {
        /// <summary>
        /// 論理空間上の、Unity ワールド (0,0,0) に対応する点です。
        /// </summary>
        public static LogicalPosition3 Origin { get; private set; } = LogicalPosition3.Zero;

        /// <summary>
        /// 直前の <see cref="Origin"/> です。<see cref="OriginChanged"/> は
        /// <see cref="Origin"/> を書き換えた<b>後</b>に発火するため、
        /// これが無いとハンドラ側で「いくら動いたか」を知る手段がありません。
        /// </summary>
        public static LogicalPosition3 PreviousOrigin { get; private set; } = LogicalPosition3.Zero;

        /// <summary>
        /// 直近のリベースで Origin が動いた量（<c>Origin - PreviousOrigin</c>）を試みます。
        /// <para>
        /// Unity Transform を追従させる側は、各オブジェクトを<b>この符号の逆</b>
        /// （<c>position -= shift</c>）へ動かします。
        /// <c>UnityPosition = LogicalPosition - Origin</c> なので、
        /// Origin が <c>+s</c> 動いたなら Unity 位置は <c>-s</c> 動くためです。
        /// </para>
        /// リベース1回あたりの移動量は設計上小さい（量子化済みの差分）ため、
        /// 表現不能になることは実質的にありません。失敗時は呼び出し側がシフトを諦められるよう
        /// falseを返します（Zero固定で誤魔化しません）。
        /// </summary>
        /// <param name="shift">Origin - PreviousOrigin。失敗時は<see cref="LogicalVector3.Zero"/>。</param>
        /// <returns>差分を求められた場合は true。</returns>
        public static bool TryGetLastShift(out LogicalVector3 shift)
        {
            return LogicalPosition3.TryDifference(Origin, PreviousOrigin, out shift);
        }

        /// <summary>
        /// Origin が変更されるたびに増える版数です。
        /// サブシステムがリベースを検知するために使用します。
        /// </summary>
        public static int Revision { get; private set; }

        /// <summary>
        /// true の間は<see cref="TryRebaseIfNeeded"/>・<see cref="UpdateOriginContinuous"/>が
        /// 何もしません（Originを一切変更しません）。Focusがシフト不能と判定された場合など、
        /// 「症状（ShiftRootsのスキップ）だけを止める」のではなく「発生源（Originの変化）を
        /// 止める」ために使います。
        /// </summary>
        public static bool Suspended { get; set; }

        /// <summary>
        /// Origin が変更されたときに発火します。引数は新しい Revision です。
        /// </summary>
        public static event Action<int> OriginChanged;

        /// <summary>
        /// シフト量の量子化に使う「2の冪」を求めます。要求値以下で最大の 2^k を返します。
        /// <para>
        /// なぜ2の冪なのか: シフト量を <c>m * 2^k</c>（m は小さい整数）の形に揃えると、
        /// <c>double</c> から <c>float</c> へキャストしても<b>情報が落ちません</b>。
        /// float の仮数は24bitあり、<c>|m|</c> が 2^24 未満なら m も 2^k も厳密に表せるためです。
        /// これにより「Origin（固定小数点の正本）」と「実際に Transform へ適用した float の
        /// 移動量」が食い違わなくなり、<c>UnityPosition = LogicalPosition - Origin</c> の
        /// 関係が何度リベースしても厳密に保たれます。
        /// </para>
        /// <para>
        /// 2の冪でない量子（例: 1000）だと <c>(float)1000.0</c> 自体は正確でも、
        /// 大きな座標へ加算した結果が丸められ、往復で誤差が蓄積します。
        /// </para>
        /// <para>
        /// <b>量子サイズ<c>q</c>が満たすべき2つの制約</b>（<c>R</c>=<c>maxLocalRange</c>）:
        /// <list type="bullet">
        /// <item><b>収束条件 <c>q ≤ 2R</c></b>: 破ると1回の量子化スナップが閾値の外側へ
        /// 着地し、次のフレームで即座に再リベースが発火し得ます。</item>
        /// <item><b>無損失条件 <c>q ≥ W × 2⁻²³</c></b>（<c>W</c>=シーン内最大のUnity座標。
        /// <see cref="LogicalTransform"/>の書き込みクランプ上限1e6より <c>q ≥ 0.12</c> 程度）:
        /// これを下回ると、量子未満の端数が<c>double→float</c>キャストで丸められ、
        /// 「量子の倍数だけシフトすれば厳密に戻る」という本メソッドの前提が崩れます。</item>
        /// </list>
        /// どちらもこのメソッド自体はチェックしません（呼び出し元の設定値の問題のため）。
        /// </para>
        /// </summary>
        /// <param name="requested">希望する量子サイズ。</param>
        /// <returns>requested 以下で最大の 2^k。requested が正で有限でなければ 0。</returns>
        public static double NormalizeShiftQuantum(double requested)
        {
            if (!IsFinite(requested) || requested <= 0.0)
            {
                return 0.0;
            }

            // 2の冪は double で厳密に表せるので、倍加／半減だけで求めます。
            // Log2 や Pow の丸めを経由すると、境界値（requested がちょうど 2^k のとき）で
            // 1段ずれることがあるため、比較だけで決めるこの形にしています。
            double quantum = 1.0;
            if (quantum <= requested)
            {
                while (quantum * 2.0 <= requested)
                {
                    quantum *= 2.0;
                }
            }
            else
            {
                while (quantum > requested && quantum > 0.0)
                {
                    quantum *= 0.5;
                }
            }

            return quantum;
        }

        /// <summary>
        /// シフト量を量子の倍数へ丸めます。量子が 0 以下なら丸めずそのまま返します。
        /// <para>
        /// この関数は常に「既に小さいことが保証された差分（シフト量）」だけを受け取ります。
        /// 巨大な絶対座標同士の減算はここへ来る前に固定小数点で済ませてください。
        /// </para>
        /// </summary>
        /// <param name="rawShift">丸める前のシフト量。</param>
        /// <param name="quantum">量子サイズ（<see cref="NormalizeShiftQuantum"/> の戻り値）。</param>
        /// <returns>量子の倍数へ丸めたシフト量。</returns>
        public static double3 QuantizeShift(double3 rawShift, double quantum)
        {
            if (!IsFinite(rawShift) || !IsFinite(quantum) || quantum <= 0.0)
            {
                return rawShift;
            }

            return new double3(
                Math.Round(rawShift.x / quantum) * quantum,
                Math.Round(rawShift.y / quantum) * quantum,
                Math.Round(rawShift.z / quantum) * quantum);
        }

        /// <summary>
        /// 論理位置を Unity ワールド位置へ変換します。<c>LogicalPosition - Origin</c>を
        /// 固定小数点のまま計算し、結果（Originの近傍にある前提の小さい値）だけをdoubleへ
        /// narrowします。
        /// </summary>
        /// <param name="logicalPosition">論理世界位置。</param>
        /// <param name="unityPosition">Origin 相対の Unity ワールド位置。失敗時は<see cref="double3.zero"/>。</param>
        /// <returns>変換できた場合は true。</returns>
        public static bool TryLogicalToUnity(in LogicalPosition3 logicalPosition, out double3 unityPosition)
        {
            unityPosition = double3.zero;
            if (!LogicalPosition3.TryDifference(logicalPosition, Origin, out LogicalVector3 relative))
            {
                return false;
            }

            unityPosition = relative.ToDouble3();
            return IsFinite(unityPosition);
        }

        /// <summary>
        /// Unity ワールド位置を論理位置へ変換します。<c>unityPosition</c>はOrigin近傍の
        /// 小さい値である前提で、<c>Origin + unityPosition</c>を固定小数点のまま計算します。
        /// </summary>
        /// <param name="unityPosition">Unity ワールド位置。</param>
        /// <param name="logicalPosition">絶対論理位置。失敗時は<see cref="Origin"/>。</param>
        /// <returns>変換できた場合は true。</returns>
        public static bool TryUnityToLogical(double3 unityPosition, out LogicalPosition3 logicalPosition)
        {
            logicalPosition = Origin;
            if (!IsFinite(unityPosition) || !LogicalVector3.TryFromDouble3(unityPosition, out LogicalVector3 offset))
            {
                return false;
            }

            return LogicalPosition3.TryAdd(Origin, offset, out logicalPosition);
        }

        /// <summary>
        /// 注視位置が現在の Origin から maxLocalRange を超えているかを判定します。
        /// <c>logicalFocus - Origin</c>を固定小数点のまま計算するため、両者が銀河スケールの
        /// 巨大な絶対値でも、実際の差が小さければ正しく閾値内と判定できます。
        /// </summary>
        /// <param name="logicalFocus">注視論理位置（通常はカメラやプレイヤー）。</param>
        /// <param name="maxLocalRange">許容する最大距離。</param>
        /// <returns>リベースが必要な場合は true。差分を固定小数点で求められなかった場合も true（安全側）。</returns>
        public static bool NeedsRebase(in LogicalPosition3 logicalFocus, double maxLocalRange)
        {
            if (!LogicalPosition3.TryDifference(logicalFocus, Origin, out LogicalVector3 local))
            {
                return true;
            }

            double3 localDouble = local.ToDouble3();
            if (!IsFinite(localDouble))
            {
                return true;
            }

            double maximumComponent = math.max(
                math.abs(localDouble.x),
                math.max(math.abs(localDouble.y), math.abs(localDouble.z)));
            return !(maximumComponent <= maxLocalRange);
        }

        /// <summary>
        /// Threshold モード用: focus が Origin から maxLocalRange を超えたとき、
        /// Origin を logicalFocus に直接設定します。グリッドスナップは使わず、
        /// oscillation を防ぐため SetOrigin 内部の minDelta ガードのみ適用します。
        /// </summary>
        /// <param name="logicalFocus">注視論理位置。</param>
        /// <param name="maxLocalRange">許容する最大距離（既定 1000）。</param>
        /// <param name="anchorGridSize">未使用（Continuous モードとのシグネチャ互換用）。</param>
        /// <param name="shiftQuantum">
        /// シフト量を丸める量子（<see cref="NormalizeShiftQuantum"/> 参照）。
        /// 0 以下なら丸めません（既定。従来の挙動）。
        /// </param>
        /// <returns>Origin を更新した場合は true。</returns>
        public static bool TryRebaseIfNeeded(
            in LogicalPosition3 logicalFocus,
            double maxLocalRange = 1.0,
            double anchorGridSize = 2.0,
            double shiftQuantum = 0.0)
        {
            if (Suspended)
            {
                return false;
            }

            if (!NeedsRebase(logicalFocus, maxLocalRange))
            {
                return false;
            }

            // Threshold モード: グリッドスナップしない。
            // グリッドスナップは境界で oscillation（0↔2 の交互変動）を起こすため、
            // 直接 logicalFocus を Origin に設定する。
            // 微小な差は SetOrigin 内の minDelta ガードで無視される。
            //
            // 量子化するのは「差分」であって Origin の絶対値ではない点が重要。
            // 絶対値を粗いグリッドへ吸着させると上記の oscillation が再発する。
            // 差分を丸める限り、リベース後の残差は量子の半分以下に収まるので
            // 次の発火までのヒステリシスが保たれる。
            //
            // 減算はOriginの正本（固定小数点）と行うため、この差分は既にNeedsRebaseの
            // 判定と同じ精度で求まっています。量子化・加算だけがdoubleを経由します
            // （差分自体は小さいことが保証されているため無損失）。
            if (!LogicalPosition3.TryDifference(logicalFocus, Origin, out LogicalVector3 rawShiftVector))
            {
                return false;
            }

            double3 quantizedShift = QuantizeShift(rawShiftVector.ToDouble3(), shiftQuantum);
            if (!LogicalVector3.TryFromDouble3(quantizedShift, out LogicalVector3 quantizedVector) ||
                !LogicalPosition3.TryAdd(Origin, quantizedVector, out LogicalPosition3 newOrigin))
            {
                return false;
            }

            SetOrigin(newOrigin);
            return true;
        }

        /// <summary>
        /// グリッド境界の不感帯の幅です。セルサイズに対する比で持ちます。
        /// <para>
        /// 絶対値で持つとグリッドサイズを変えたときに意味が変わってしまうため、比にしています。
        /// </para>
        /// </summary>
        private const double GridHysteresisFraction = 0.125;

        /// <summary>
        /// Continuous モード用: 毎フレーム呼び出し、Origin を注視位置のグリッドスナップ点に更新します。
        /// グリッド点が前回と同じ場合は OriginChanged を発火しません（実リベースなし）。
        /// <para>
        /// グリッド点の切り替えには不感帯を設けています。<c>Math.Round</c> だけで決めると、
        /// 注視位置がセル境界上をわずかに前後しただけで採用するグリッド点が反転し、
        /// <b>毎フレーム実リベースが起きます</b>（Continuous を常用すると顕在化します）。
        /// 現在の Origin を優先し、境界を <see cref="GridHysteresisFraction"/> ぶん
        /// 越えて初めて乗り換えます。
        /// </para>
        /// <para>
        /// <b>グリッド計算は「Originからの差分」空間で行います。</b>
        /// <c>logicalFocus</c>が銀河スケールの絶対値でも、Origin自体が固定小数点の正本なので
        /// <c>logicalFocus - Origin</c>は固定小数点で厳密に求まり、その結果（Origin近傍の
        /// 小さい値である前提）だけをdoubleでグリッドスナップします。
        /// Originは常にゼロまたは過去のグリッドスナップ差分の整数倍として構築されるため
        /// （帰納的に）、この「差分空間でのグリッドスナップ」は絶対座標系での
        /// <c>Math.Round(focus/gridSize)*gridSize</c>と同じ格子点集合を維持します
        /// （<c>anchorGridSize</c>が実行中に変わらない前提。変わった場合は新しい格子へ
        /// 即座に揃うため実害はありません）。
        /// </para>
        /// </summary>
        /// <param name="logicalFocus">注視論理位置。</param>
        /// <param name="anchorGridSize">グリッドサイズ（既定 2）。0 以下で毎フレーム真のリベース。</param>
        /// <param name="shiftQuantum">
        /// シフト量を丸める量子（<see cref="NormalizeShiftQuantum"/> 参照）。
        /// 0 以下なら丸めません（既定。従来の挙動）。
        /// </param>
        /// <returns>Origin を更新した場合は true。</returns>
        public static bool UpdateOriginContinuous(
            in LogicalPosition3 logicalFocus,
            double anchorGridSize = 2.0,
            double shiftQuantum = 0.0)
        {
            if (Suspended)
            {
                return false;
            }

            if (!LogicalPosition3.TryDifference(logicalFocus, Origin, out LogicalVector3 diffVector))
            {
                return false;
            }

            double3 diff = diffVector.ToDouble3();
            if (!IsFinite(diff))
            {
                return false;
            }

            double3 delta;
            if (anchorGridSize > 0.0)
            {
                double3 candidate = new double3(
                    Math.Round(diff.x / anchorGridSize) * anchorGridSize,
                    Math.Round(diff.y / anchorGridSize) * anchorGridSize,
                    Math.Round(diff.z / anchorGridSize) * anchorGridSize);

                // 「動くかどうか」の判断は、この後の量子化や minDelta ガードより手前で行います。
                // あちらは「動くと決めた後の丸め」であり、層が違うので混ぜません。
                delta = ApplyGridHysteresis(diff, candidate, anchorGridSize);
            }
            else
            {
                delta = diff;
            }

            // Threshold と同じ理由で、差分側を量子化します。
            delta = QuantizeShift(delta, shiftQuantum);

            // 微小な浮動小数点差を無視し、不要なリベース連鎖を防ぐ
            const double minDelta = 0.01;
            if (math.abs(delta.x) < minDelta && math.abs(delta.y) < minDelta && math.abs(delta.z) < minDelta)
            {
                return false;
            }

            if (!LogicalVector3.TryFromDouble3(delta, out LogicalVector3 deltaVector) ||
                !LogicalPosition3.TryAdd(Origin, deltaVector, out LogicalPosition3 newOrigin))
            {
                return false;
            }

            SetOrigin(newOrigin);
            return true;
        }

        /// <summary>
        /// グリッド点の乗り換えに不感帯を適用します。注視位置が現在の Origin から
        /// 「半セル + 不感帯」以内にいる軸は、候補ではなく「動かない」（差分0）を維持します。
        /// <para>
        /// 判定を「現在の Origin からの距離（<paramref name="diff"/>そのもの）」で行うのが
        /// 要点です。候補グリッド点どうしを比べる形にすると、Origin がグリッド上に
        /// 無いとき（Threshold からの切り替え後やグリッドサイズ変更後）に基準が定まりません。
        /// </para>
        /// <para>
        /// 定常状態での注視位置と Origin の距離は半セルから「半セル + 不感帯」へ広がりますが、
        /// 増分は不感帯ぶんだけで、Origin の役目（Unity 座標を原点近傍に保つ）に影響しません。
        /// </para>
        /// </summary>
        /// <param name="diff">注視論理位置と現在の Origin の差（固定小数点で求めた値）。</param>
        /// <param name="candidate">グリッドスナップで求めた候補差分。</param>
        /// <param name="anchorGridSize">グリッドサイズ（正であること）。</param>
        /// <returns>不感帯を適用した差分（Origin に加算する量）。</returns>
        private static double3 ApplyGridHysteresis(double3 diff, double3 candidate, double anchorGridSize)
        {
            double threshold = anchorGridSize * (0.5 + GridHysteresisFraction);

            return new double3(
                math.abs(diff.x) <= threshold ? 0.0 : candidate.x,
                math.abs(diff.y) <= threshold ? 0.0 : candidate.y,
                math.abs(diff.z) <= threshold ? 0.0 : candidate.z);
        }

        /// <summary>
        /// Origin を指定された値に設定します。Revision がインクリメントされ、
        /// OriginChanged イベントが発火します。
        /// </summary>
        /// <param name="newOrigin">新しい Origin 値。</param>
        public static void SetOrigin(in LogicalPosition3 newOrigin)
        {
            if (!LogicalPosition3.TryDifference(newOrigin, Origin, out LogicalVector3 deltaVector))
            {
                return;
            }

            double3 delta = deltaVector.ToDouble3();
            if (!IsFinite(delta))
            {
                return;
            }

            const double minDelta = 0.01;
            if (newOrigin.Equals(Origin) ||
                (math.abs(delta.x) < minDelta &&
                 math.abs(delta.y) < minDelta &&
                 math.abs(delta.z) < minDelta))
            {
                return;
            }

            // Origin は論理空間側のオフセットであり、Unity のワールド座標ではありません。
            // 巨大な論理座標を吸収して UnityPosition を原点近傍に保つのが役目なので、
            // ここで頭打ちにするとその役目自体が成立しなくなります
            // （論理 1e12 で Origin を 1e7 に抑えると UnityPosition は 1e12 のまま）。
            // Unity の範囲に収めるべきなのは差分の UnityPosition の側で、そちらは
            // LogicalTransform の書き出し時に 1e6 でクランプ済みです。
            //
            // PreviousOrigin は Origin より先に更新します。OriginChanged のハンドラが
            // LastShift を読んで Unity Transform を追従させるため、
            // イベント発火時点で両方が正しい値になっている必要があります。
            PreviousOrigin = Origin;
            Origin = newOrigin;
            Revision++;
            OriginChanged?.Invoke(Revision);
        }

        /// <summary>
        /// 直前の<see cref="SetOrigin"/>を取り消します。<see cref="OriginChanged"/>のハンドラが
        /// ルートのシフトを拒否した場合に使います。Originだけ動いてシーンルートが動かない状態を
        /// 残すと、論理オブジェクトと素のオブジェクトの間で世界が分裂するため、
        /// 「何も起きなかったことにする」ために<see cref="Origin"/>を<see cref="PreviousOrigin"/>へ
        /// 戻します。<see cref="OriginChanged"/>は発火しません（新しい状態変化ではなく、
        /// 取り消しのため）。
        /// </summary>
        internal static void RevertLastOrigin()
        {
            Origin = PreviousOrigin;
            Revision++;
        }

        /// <summary>
        /// このプロジェクトは Enter Play Mode Options で Domain Reload を無効化しているため、
        /// static な状態（<see cref="Origin"/>・<see cref="Revision"/>・購読中のイベント等）は
        /// Play セッションをまたいで生き残ります。一方 Unity は Transform 側を毎回セーブ済みの値へ
        /// 復元するため、何もしないと2回目以降の Play が「Transformは初期値・Originだけ前回の値」
        /// というズレた状態で始まります。<see cref="RuntimeInitializeLoadType.SubsystemRegistration"/>は
        /// Domain Reload の有無に関わらず Play セッションのたびに必ず呼ばれるため、ここで完全に
        /// ゼロへ戻します。
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticStateForNewSession()
        {
            Origin = LogicalPosition3.Zero;
            PreviousOrigin = LogicalPosition3.Zero;
            Revision = 0;
            Suspended = false;
            OriginChanged = null;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsFinite(double3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }
    }
}
