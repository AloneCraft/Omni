using System;

namespace Omni
{
    /// <summary>
    /// 論理スケールを<b>対数軸で</b>連続に掃引するための純関数群です。
    /// <para>
    /// ナノからメガまでを 1 本の時間軸で見せるとき、線形補間は使えません。1nm から 1e7m へ
    /// 線形に進めると、時間の 99.99999% が「ほぼ 1e7m」に費やされ、小さい側が一瞬で
    /// 通り過ぎます。桁を等速で進む（＝ log2 上で線形に進む）のが唯一まともな見せ方です。
    /// </para>
    /// <para>
    /// 掃引先は <see cref="RadialCamera.nearClip"/>（論理 Near Clip、<c>double</c>）です。
    /// View Scale は <c>M = Camera.nearClipPlane / nearClip</c> なので、これを対数で動かすと
    /// 「いま手の届く距離にあるスケール」が等速で移動します。<c>nearClip</c> を
    /// ある球の論理距離まで下げると、その球の手前側が描画空間の Near 平面（
    /// <c>Camera.nearClipPlane</c>）にちょうど重なります（<c>RadialCamera.nearClip</c> の doc
    /// 参照）。掃引中にその球の距離を通過することが、視覚的に「その球のそばを通り過ぎる」
    /// 瞬間になります。
    /// </para>
    /// <para>
    /// <see cref="RadialCamera.nearClip"/> は <c>double</c> であり、掃引対象の指数範囲
    /// （おおむね ±60 桁程度）は double の指数範囲（±308）に対して十分小さいため、
    /// ここでは固定小数点 <see cref="Omni.Core.LogicalScalar"/> を経由せず double のまま
    /// 計算します（消費側の型に合わせ、不要な変換を挟みません）。
    /// </para>
    /// </summary>
    public static class LogicalScaleSweep
    {
        /// <summary>これ未満の尺は「進行なし」として扱う下限です。0除算を避けます。</summary>
        private const double MinimumDuration = 1.0e-6;

        /// <summary>
        /// <c>1/ln(2)</c>。<c>Math.Log2</c> がこのプロジェクトの API 互換レベルでは
        /// 使えないため、<c>Math.Log(x) * InverseNaturalLogOfTwo</c> で代用します
        /// （<c>RadialCamera.Log2</c> と同じ式）。
        /// </summary>
        private const double InverseNaturalLogOfTwo = 1.4426950408889634074;

        /// <summary>
        /// 経過時間を [0,1] の正規化時間へ畳みます。
        /// </summary>
        /// <param name="elapsedSeconds">非負の経過秒数。</param>
        /// <param name="durationSeconds">正の総尺（秒）。</param>
        /// <param name="loop">終端で先頭へ戻す場合はtrue。</param>
        /// <param name="pingPong">終端で折り返す場合はtrue（<paramref name="loop"/>より優先）。</param>
        /// <returns>[0,1] の正規化時間。</returns>
        public static double NormalizeTime(
            double elapsedSeconds, double durationSeconds, bool loop, bool pingPong)
        {
            if (!IsFinite(elapsedSeconds) || elapsedSeconds <= 0.0)
            {
                return 0.0;
            }

            if (!IsFinite(durationSeconds) || durationSeconds < MinimumDuration)
            {
                return 0.0;
            }

            double cycles = elapsedSeconds / durationSeconds;
            if (!IsFinite(cycles))
            {
                return 0.0;
            }

            if (pingPong)
            {
                // 0→1→0→1… と往復します。周期は 2 で、後半は折り返しです。
                double phase = cycles % 2.0;
                return phase <= 1.0 ? phase : 2.0 - phase;
            }

            if (loop)
            {
                return cycles % 1.0;
            }

            return cycles >= 1.0 ? 1.0 : cycles;
        }

        /// <summary>
        /// 2 つの正のスケールの間を、<b>対数軸で</b>線形補間します。
        /// </summary>
        /// <remarks>
        /// <c>exp2(lerp(log2(start), log2(end), t))</c> そのものです。端点は特別扱いし、
        /// 丸め誤差で <paramref name="start"/>/<paramref name="end"/> と1ビットもずれないように
        /// します（掃引の開始・終了が設定値ちょうどであることを保証するため）。
        /// </remarks>
        /// <param name="start">正で有限な開始スケール。</param>
        /// <param name="end">正で有限な終了スケール。</param>
        /// <param name="normalizedTime">[0,1] の正規化時間。範囲外はクランプします。</param>
        /// <param name="value">補間結果。失敗時は 0。</param>
        /// <returns>算出に成功した場合はtrue。</returns>
        public static bool TryEvaluateLogarithmic(
            double start, double end, double normalizedTime, out double value)
        {
            value = 0.0;
            if (!IsPositiveFinite(start) || !IsPositiveFinite(end) || !IsFinite(normalizedTime))
            {
                return false;
            }

            double time = Math.Clamp(normalizedTime, 0.0, 1.0);
            if (time <= 0.0)
            {
                value = start;
                return true;
            }

            if (time >= 1.0)
            {
                value = end;
                return true;
            }

            double startLog2 = Math.Log(start) * InverseNaturalLogOfTwo;
            double endLog2 = Math.Log(end) * InverseNaturalLogOfTwo;
            double exponent = startLog2 + ((endLog2 - startLog2) * time);
            if (!IsFinite(exponent))
            {
                return false;
            }

            double candidate = Math.Pow(2.0, exponent);
            if (!IsPositiveFinite(candidate))
            {
                return false;
            }

            value = candidate;
            return true;
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static bool IsPositiveFinite(double value)
        {
            return IsFinite(value) && value > 0.0;
        }
    }
}
