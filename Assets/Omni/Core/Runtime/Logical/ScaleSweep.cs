using Omni;
namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni", sourceAssembly: null, sourceClassName: "LogicalScaleSweep")]
    /// <summary>
    /// 経過時間を対数スケール掃引用の正規化時間 <c>[0,1]</c> へ畳む純関数です。
    /// <para>
    /// ナノからメガまでを 1 本の時間軸で見せるとき、線形補間は使えません。1nm から 1e7m へ
    /// 線形に進めると、時間の 99.99999% が「ほぼ 1e7m」に費やされ、小さい側が一瞬で
    /// 通り過ぎます。桁を等速で進める（＝対数空間で線形に進む）必要があります。
    /// </para>
    /// <para>
    /// <b>実際のスケール値（<see cref="RadialCamera.nearClip"/>）の対数補間は、このクラスでは
    /// 行いません。</b><see cref="Omni.Logical.Scalar.TryLerpLog2"/> が固定小数点のまま
    /// 丸め誤差なく対数空間の幾何補間を行う正本として既に存在するため、そちらを直接使って
    /// ください（<c>Assets/Omni/Development/Tests/Harness/LegacyRuntime/ScaleSweepFlyThrough.cs</c> が実例です）。このクラスが担うのは
    /// 「経過秒数を `[0,1]` の位相へ畳む」という、`LogicalScalar` と無関係な時間軸の話だけです。
    /// </para>
    /// </summary>
    public static class ScaleSweep
    {
        /// <summary>これ未満の尺は「進行なし」として扱う下限です。0除算を避けます。</summary>
        private const double MinimumDuration = 1.0e-6;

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

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
