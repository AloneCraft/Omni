using NUnit.Framework;
using Omni.Editor.SceneViewNavigation;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>
    /// <see cref="OmniNavigationMath"/>の回帰テストです。
    /// </summary>
    [TestFixture]
    public sealed class OmniNavigationMathTests
    {
        [Test]
        public void ResolveSpeedMultiplier()
        {
            {
                //既定比率でstep=0が1倍になることのテスト
                double result = OmniNavigationMath.ResolveSpeedMultiplier(0, 2.0);

                Assert.That(result, Is.EqualTo(1.0).Within(1e-12));
            }
            {
                //正のstepで加速側になることのテスト
                double result = OmniNavigationMath.ResolveSpeedMultiplier(3, 2.0);

                Assert.That(result, Is.EqualTo(8.0).Within(1e-9));
            }
            {
                //負のstepで減速側になることのテスト
                double result = OmniNavigationMath.ResolveSpeedMultiplier(-2, 2.0);

                Assert.That(result, Is.EqualTo(0.25).Within(1e-12));
            }
            {
                //比率が不正(<=0)なら既定比率へフォールバックすることのテスト
                double result = OmniNavigationMath.ResolveSpeedMultiplier(1, -1.0);

                Assert.That(
                    result, Is.EqualTo(OmniNavigationMath.DefaultSpeedStepRatio).Within(1e-12));
            }
            {
                //比率が1なら既定比率へフォールバックすることのテスト（1だと倍率が常に1で段の意味が消える）
                double result = OmniNavigationMath.ResolveSpeedMultiplier(2, 1.0);

                Assert.That(
                    result,
                    Is.EqualTo(OmniNavigationMath.DefaultSpeedStepRatio * OmniNavigationMath.DefaultSpeedStepRatio)
                        .Within(1e-9));
            }
        }

        [Test]
        public void AdvanceSpeedStep()
        {
            {
                //fasterで1段進むことのテスト
                int result = OmniNavigationMath.AdvanceSpeedStep(0, true, false, 2.0);

                Assert.That(result, Is.EqualTo(1));
            }
            {
                //slowerで1段戻ることのテスト
                int result = OmniNavigationMath.AdvanceSpeedStep(0, false, true, 2.0);

                Assert.That(result, Is.EqualTo(-1));
            }
            {
                //fasterとslowerが同時のときは据え置くことのテスト
                int result = OmniNavigationMath.AdvanceSpeedStep(5, true, true, 2.0);

                Assert.That(result, Is.EqualTo(5));
            }
            {
                //どちらも偽のときは据え置くことのテスト
                int result = OmniNavigationMath.AdvanceSpeedStep(5, false, false, 2.0);

                Assert.That(result, Is.EqualTo(5));
            }
        }

        [Test]
        public void ResolveScrollSteps()
        {
            {
                //閾値未満は0段で、蓄積値がそのまま残ることのテスト
                int steps = OmniNavigationMath.ResolveScrollSteps(0.5, 1.0, 8, out double remaining);

                Assert.That(steps, Is.EqualTo(0));
                Assert.That(remaining, Is.EqualTo(0.5));
            }
            {
                //閾値を跨いだ分だけ正の段数が進むことのテスト
                int steps = OmniNavigationMath.ResolveScrollSteps(2.5, 1.0, 8, out double remaining);

                Assert.That(steps, Is.EqualTo(2));
                Assert.That(remaining, Is.EqualTo(0.5).Within(1e-9));
            }
            {
                //逆方向は負の段数になることのテスト
                int steps = OmniNavigationMath.ResolveScrollSteps(-2.5, 1.0, 8, out double remaining);

                Assert.That(steps, Is.EqualTo(-2));
                Assert.That(remaining, Is.EqualTo(-0.5).Within(1e-9));
            }
            {
                //maxStepsPerEventで頭打ちになり、端数を捨てることのテスト
                int steps = OmniNavigationMath.ResolveScrollSteps(100.0, 1.0, 3, out double remaining);

                Assert.That(steps, Is.EqualTo(3));
                Assert.That(remaining, Is.EqualTo(0.0));
            }
            {
                //しきい値が不正(<=0)なら0段のままであることのテスト
                int steps = OmniNavigationMath.ResolveScrollSteps(10.0, 0.0, 8, out double remaining);

                Assert.That(steps, Is.EqualTo(0));
                Assert.That(remaining, Is.EqualTo(10.0));
            }
        }

        [Test]
        public void ResolveDeltaTime()
        {
            {
                //通常のフレーム間隔をそのまま返すことのテスト
                double result = OmniNavigationMath.ResolveDeltaTime(10.5, 10.483, 0.25);

                Assert.That(result, Is.EqualTo(0.017).Within(1e-9));
            }
            {
                //経過が負またはゼロなら0を返すことのテスト
                double result = OmniNavigationMath.ResolveDeltaTime(10.0, 10.0, 0.25);

                Assert.That(result, Is.EqualTo(0.0));
            }
            {
                //Domain Reload明け等で経過が上限を超えたら上限へ丸めることのテスト
                double result = OmniNavigationMath.ResolveDeltaTime(100.0, 10.0, 0.25);

                Assert.That(result, Is.EqualTo(0.25));
            }
        }

        [Test]
        public void ResolveAutoFlightSpeed()
        {
            {
                //距離÷目標秒数がそのまま基準速度になることのテスト。
                //実測相当のケース: 1.16e6mの対象を10秒で詰めるなら116,000 m/s。
                double result = OmniNavigationMath.ResolveAutoFlightSpeed(1.16e6, 10.0, 10.0);

                Assert.That(result, Is.EqualTo(116000.0).Within(1.0));
            }
            {
                //距離が0（対象の内部）ならフォールバック値を返すことのテスト
                double result = OmniNavigationMath.ResolveAutoFlightSpeed(0.0, 10.0, 10.0);

                Assert.That(result, Is.EqualTo(10.0));
            }
            {
                //距離が負（対象の内部にめり込んでいる）でもフォールバック値を返すことのテスト
                double result = OmniNavigationMath.ResolveAutoFlightSpeed(-5.0, 10.0, 10.0);

                Assert.That(result, Is.EqualTo(10.0));
            }
            {
                //目標秒数が非有限・非正ならフォールバック値を返すことのテスト
                Assert.That(
                    OmniNavigationMath.ResolveAutoFlightSpeed(1000.0, 0.0, 10.0), Is.EqualTo(10.0));
                Assert.That(
                    OmniNavigationMath.ResolveAutoFlightSpeed(1000.0, double.NaN, 10.0),
                    Is.EqualTo(10.0));
            }
            {
                //距離が非有限ならフォールバック値を返すことのテスト
                double result = OmniNavigationMath.ResolveAutoFlightSpeed(
                    double.PositiveInfinity, 10.0, 10.0);

                Assert.That(result, Is.EqualTo(10.0));
            }
        }

        [Test]
        public void TryResolveApproachDistance()
        {
            {
                //1ノッチで残り距離が30%縮む（ApproachStepRatio=1/0.7相当）ことのテスト
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    100.0, 1, 1.0 / 0.7, 1e-6, out double newDistance);

                Assert.That(ok, Is.True);
                Assert.That(newDistance, Is.EqualTo(70.0).Within(1e-9));
            }
            {
                //30%×48ノッチで2.5e7m規模から1m未満まで踏破できることのテスト
                //（本仕様の数値的根拠そのもの。旧仕様の「23,000年かかる」問題の解決を示す）
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    2.5e7, 48, 1.0 / 0.7, 1e-6, out double newDistance);

                Assert.That(ok, Is.True);
                Assert.That(newDistance, Is.LessThan(1.0));
            }
            {
                //離れる方向(steps<0)が寄る方向の逆写像になることのテスト
                bool approachOk = OmniNavigationMath.TryResolveApproachDistance(
                    100.0, 5, 1.0 / 0.7, 1e-6, out double approached);
                bool recedeOk = OmniNavigationMath.TryResolveApproachDistance(
                    approached, -5, 1.0 / 0.7, 1e-6, out double receded);

                Assert.That(approachOk, Is.True);
                Assert.That(recedeOk, Is.True);
                Assert.That(receded, Is.EqualTo(100.0).Within(1e-6));
            }
            {
                //離れる方向は上限なく距離が伸びることのテスト
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    1.0, -50, 1.0 / 0.7, 1e-6, out double newDistance);

                Assert.That(ok, Is.True);
                Assert.That(newDistance, Is.GreaterThan(1.0e6));
            }
            {
                //内側（currentDistance<=0）で近づく方向(steps>=0)は無効になることのテスト
                //（これ以上近づく先が無いため。対象の内部へ自由飛行で貫通したときに、
                //ホイールがどちらへ回しても反応しなくなっていた実機不具合の直接の回帰）
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    -5.0, 1, 1.0 / 0.7, 1e-6, out double _);

                Assert.That(ok, Is.False);
            }
            {
                //内側で後退方向(steps<0)は、めり込み深さを外側と同じ比率で縮めることのテスト
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    -100.0, -1, 1.0 / 0.7, 1e-6, out double newDistance);

                Assert.That(ok, Is.True);
                //depth=100が1ノッチで70(=30%縮む)になり、まだ内側なので符号は負のまま
                Assert.That(newDistance, Is.EqualTo(-70.0).Within(1e-9));
            }
            {
                //内側から後退を繰り返すと、めり込み深さがminimumを下回った時点で
                //表面を通過したとみなし外側(+minimum)へ切り替わることのテスト
                //（実機で報告された「274kmめり込んだ状態」と同程度の桁の回帰）
                double distance = -274000.0;
                bool crossedToOutside = false;
                for (int i = 0; i < 200 && !crossedToOutside; i++)
                {
                    bool ok = OmniNavigationMath.TryResolveApproachDistance(
                        distance, -1, 1.0 / 0.7, 1e-6, out double next);
                    Assert.That(ok, Is.True);

                    //後退を繰り返すほど、中心からの距離(=distance+radius相当)は
                    //単調に増える、すなわちnextはdistanceより大きい(0に近い、または正)
                    Assert.That(next, Is.GreaterThan(distance));

                    distance = next;
                    crossedToOutside = distance > 0.0;
                }

                Assert.That(crossedToOutside, Is.True,
                    "既定の後退ノッチ数の範囲内で表面の外側へ抜け出せませんでした。");
                Assert.That(distance, Is.EqualTo(1e-6).Within(1e-12));
            }
            {
                //境界値: ちょうど表面(currentDistance=0)から後退すると、
                //即座に外側(+minimum)へ切り替わることのテスト
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    0.0, -1, 1.0 / 0.7, 1e-6, out double newDistance);

                Assert.That(ok, Is.True);
                Assert.That(newDistance, Is.EqualTo(1e-6).Within(1e-12));
            }
            {
                //比率が不正(<=0または1)なら失敗することのテスト
                bool ok1 = OmniNavigationMath.TryResolveApproachDistance(
                    100.0, 1, 0.0, 1e-6, out double _);
                bool ok2 = OmniNavigationMath.TryResolveApproachDistance(
                    100.0, 1, 1.0, 1e-6, out double _);

                Assert.That(ok1, Is.False);
                Assert.That(ok2, Is.False);
            }
            {
                //非有限な入力では失敗することのテスト
                bool ok = OmniNavigationMath.TryResolveApproachDistance(
                    double.NaN, 1, 1.0 / 0.7, 1e-6, out double _);

                Assert.That(ok, Is.False);
            }
        }

        [Test]
        public void ResolveCappedApproachDistance()
        {
            {
                //上限以下ならそのまま通り、超過分は0であることのテスト
                OmniNavigationMath.ResolveCappedApproachDistance(
                    100.0, 250000.0, out double cappedTotalDistance, out double pivotExcess);

                Assert.That(cappedTotalDistance, Is.EqualTo(100.0).Within(1e-9));
                Assert.That(pivotExcess, Is.EqualTo(0.0));
            }
            {
                //上限ちょうどでも超過分は0であることのテスト（境界値、上限自体は許容する）
                OmniNavigationMath.ResolveCappedApproachDistance(
                    250000.0, 250000.0, out double cappedTotalDistance, out double pivotExcess);

                Assert.That(cappedTotalDistance, Is.EqualTo(250000.0).Within(1e-9));
                Assert.That(pivotExcess, Is.EqualTo(0.0));
            }
            {
                //上限を超えると、cameraDistance側は上限で頭打ちになり、
                //超過分が正しく分離されることのテスト
                //（実機で報告された「実距離250,000mで後退が効かない」の直接の回帰）
                OmniNavigationMath.ResolveCappedApproachDistance(
                    369215.5, 250000.0, out double cappedTotalDistance, out double pivotExcess);

                Assert.That(cappedTotalDistance, Is.EqualTo(250000.0).Within(1e-9));
                Assert.That(pivotExcess, Is.EqualTo(119215.5).Within(1e-6));
            }
            {
                //非有限・非正な入力では超過分を0に据え置き、安全側に倒れることのテスト
                OmniNavigationMath.ResolveCappedApproachDistance(
                    double.NaN, 250000.0, out double cappedTotalDistance1, out double pivotExcess1);
                OmniNavigationMath.ResolveCappedApproachDistance(
                    100.0, -1.0, out double cappedTotalDistance2, out double pivotExcess2);
                OmniNavigationMath.ResolveCappedApproachDistance(
                    -100.0, 250000.0, out double cappedTotalDistance3, out double pivotExcess3);

                Assert.That(pivotExcess1, Is.EqualTo(0.0));
                Assert.That(pivotExcess2, Is.EqualTo(0.0));
                Assert.That(pivotExcess3, Is.EqualTo(0.0));
                Assert.That(double.IsNaN(cappedTotalDistance1), Is.True);
                Assert.That(cappedTotalDistance2, Is.EqualTo(100.0));
                Assert.That(cappedTotalDistance3, Is.EqualTo(-100.0));
            }
        }

        [Test]
        public void ResolveFloat32Ulp()
        {
            {
                //刻み幅が値の大きさに比例することのテスト。float32の仮数は2^23段なので
                //1e11mでは約1.2e4m、つまりこの規模では数km単位でしか表せない
                double ulp=OmniNavigationMath.ResolveFloat32Ulp(1.0e11);

                Assert.That(ulp, Is.EqualTo(1.0e11/8388608.0).Within(1.0e-6));
                Assert.That(ulp, Is.GreaterThan(1.0e4));
            }
            {
                //通常の距離では1m未満に収まることのテスト。監視の許容(1m)の方が
                //支配的になり、従来の判定がそのまま維持される
                double ulp=OmniNavigationMath.ResolveFloat32Ulp(1000.0);

                Assert.That(ulp, Is.LessThan(1.0));
            }
            {
                //非有限・非正では0を返し、比較の下限として無害に振る舞うことのテスト
                Assert.That(OmniNavigationMath.ResolveFloat32Ulp(0.0), Is.EqualTo(0.0));
                Assert.That(OmniNavigationMath.ResolveFloat32Ulp(-1.0), Is.EqualTo(0.0));
                Assert.That(OmniNavigationMath.ResolveFloat32Ulp(double.NaN), Is.EqualTo(0.0));
                Assert.That(
                    OmniNavigationMath.ResolveFloat32Ulp(double.PositiveInfinity),
                    Is.EqualTo(0.0));
            }
        }

        [Test]
        public void ResolveCameraDistancePrecisionCeiling()
        {
            {
                //実機で報告されたケース（半径131,072mの球の表面1.07mm、1ノッチ0.46mm）で、
                //上限が現在のcameraDistance(131,072m)を大きく下回ることのテスト。
                //これが効かないと移動量がfloat32のulp(15.6mm)に飲まれてホイールが効かなくなる。
                double ceiling = OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(0.00046);

                Assert.That(ceiling, Is.LessThan(131072.0));
                Assert.That(ceiling, Is.GreaterThan(0.0));
            }
            {
                //通常の対象・通常距離（10m先から1ノッチ4.3m）では上限が十分大きく、
                //実質無制限（＝従来と同じ経路）になることのテスト
                double ceiling = OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(4.286);

                Assert.That(ceiling, Is.GreaterThan(100000.0));
            }
            {
                //返す上限のulpが、移動量に対して確実に細かいことのテスト（この関数の存在理由）
                double step = 0.00046;
                double ceiling = OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(step);
                double ulpAtCeiling = ceiling / 8388608.0;

                Assert.That(ulpAtCeiling * OmniNavigationMath.PrecisionStepUlpMargin,
                    Is.EqualTo(step).Within(step * 1e-9),
                    "上限におけるulpが、移動量のPrecisionStepUlpMargin分の1になっていません。");
                Assert.That(ulpAtCeiling, Is.LessThan(step));
            }
            {
                //移動量が0または非有限なら上限なし(PositiveInfinity)を返すことのテスト
                Assert.That(
                    OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(0.0),
                    Is.EqualTo(double.PositiveInfinity));
                Assert.That(
                    OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(double.NaN),
                    Is.EqualTo(double.PositiveInfinity));
                Assert.That(
                    OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(-1.0),
                    Is.EqualTo(double.PositiveInfinity));
            }
        }

        /// <summary>
        /// <c>OmniApproachDriver.ApplyApproachStep</c>が行う「安全上限と精度上限の合成」を、
        /// 実機で報告された数値でそのまま再現します。
        /// </summary>
        /// <remarks>
        /// ライブなScene Viewを使う統合テストではこの状況を作れません
        /// （ヘッドレスなEditModeでは<c>camera.transform.position</c>が実描画サイクル抜きには
        /// 更新されず、目がpivotの位置に留まるため、「表面すれすれ」を再現できない。
        /// 本セッションで確認済みの制約）。ここでは駆動側と同じ順序で2つの純関数を合成し、
        /// 判断そのものを検証します。
        /// </remarks>
        [Test]
        public void ApproachCeilingComposition_MatchesReportedHugeSurfaceCase()
        {
            // 実機の報告値: 半径131,072mの球の表面から1.07mm。
            const double radius = 131072.0;
            const double currentSurfaceDistance = 0.00107;
            const double ratio = 1.0 / 0.7;
            const double minimum = 1e-6;

            // 自己中心(Radial)モードの安全上限（CameraPivotFloatLimit 1,000,000 × 0.25）。
            const double safeCeiling = 250000.0;

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    currentSurfaceDistance, -1, ratio, minimum, out double newSurfaceDistance),
                Is.True);

            double newTotalDistance = newSurfaceDistance + radius;
            double stepMagnitude = System.Math.Abs(newSurfaceDistance - currentSurfaceDistance);
            double precisionCeiling =
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(stepMagnitude);
            double ceiling = System.Math.Min(safeCeiling, precisionCeiling);

            OmniNavigationMath.ResolveCappedApproachDistance(
                newTotalDistance, ceiling,
                out double cappedTotalDistance, out double pivotExcess);

            {
                //1ノッチの移動量が、修正前のcameraDistance(131,072m)のfloat32刻み(15.6mm)より
                //ずっと小さい——これが「ホイールが効かない」ことの数値的な正体
                Assert.That(stepMagnitude, Is.EqualTo(0.00046).Within(1e-5));
                Assert.That(stepMagnitude, Is.LessThan(radius / 8388608.0));
            }
            {
                //精度上限が安全上限より厳しく効き、cameraDistanceが大幅に抑えられること
                Assert.That(precisionCeiling, Is.LessThan(safeCeiling));
                Assert.That(cappedTotalDistance, Is.EqualTo(precisionCeiling).Within(1e-9));
                Assert.That(cappedTotalDistance, Is.LessThan(radius * 0.01));
            }
            {
                //抑えたぶんはLogicalPivot（固定小数点、精度無限）へ逃がされること。
                //合計は望んだ距離と厳密に一致していなければならない。
                Assert.That(pivotExcess, Is.GreaterThan(radius * 0.9));
                Assert.That(
                    cappedTotalDistance + pivotExcess,
                    Is.EqualTo(newTotalDistance).Within(1e-6),
                    "cameraDistance分とpivot押し出し分の合計が、望んだ合計距離と一致していません。");
            }
            {
                //抑えた後のcameraDistanceなら、1ノッチの移動量がfloat32で確実に表現できること
                double ulpAfter = cappedTotalDistance / 8388608.0;
                Assert.That(
                    ulpAfter, Is.LessThan(stepMagnitude),
                    "抑えた後もulpが移動量より粗いままです（修正になっていません）。");
            }
        }

        /// <summary>
        /// 通常サイズの対象・通常距離では、精度上限が効かず従来とまったく同じ経路になることを
        /// 確認します（今回の修正が「必要なときしか効かない」ことの回帰テスト）。
        /// </summary>
        [Test]
        public void ApproachCeilingComposition_NormalDistanceIsUnaffected()
        {
            const double radius = 0.5;
            const double currentSurfaceDistance = 9.5;
            const double ratio = 1.0 / 0.7;
            const double minimum = 1e-6;
            const double safeCeiling = 250000.0;

            Assert.That(
                OmniNavigationMath.TryResolveApproachDistance(
                    currentSurfaceDistance, -1, ratio, minimum, out double newSurfaceDistance),
                Is.True);

            double newTotalDistance = newSurfaceDistance + radius;
            double stepMagnitude = System.Math.Abs(newSurfaceDistance - currentSurfaceDistance);
            double precisionCeiling =
                OmniNavigationMath.ResolveCameraDistancePrecisionCeiling(stepMagnitude);
            double ceiling = System.Math.Min(safeCeiling, precisionCeiling);

            OmniNavigationMath.ResolveCappedApproachDistance(
                newTotalDistance, ceiling,
                out double cappedTotalDistance, out double pivotExcess);

            Assert.That(precisionCeiling, Is.GreaterThan(newTotalDistance),
                "通常距離では精度上限が望んだ距離を超えており、効いてはいけません。");
            Assert.That(pivotExcess, Is.EqualTo(0.0),
                "通常距離ではpivotを押し出してはいけません（オービット中心が対象からずれます）。");
            Assert.That(cappedTotalDistance, Is.EqualTo(newTotalDistance).Within(1e-12));
        }

        /// <summary>
        /// Hierarchyダブルクリック・Fキーのフレーミング
        /// （<c>SceneViewLogicalViewportController.FrameLogicalTransform</c>）が、
        /// 巨大な対象で<c>cameraDistance</c>の安全上限を超える距離を要求したときの合成を
        /// 検証します。
        /// </summary>
        /// <remarks>
        /// <c>FrameLogicalTransform</c>自体は<c>ViewportState</c>（privateな入れ子クラス）を
        /// 引数に取るためテストから直接呼べず、またヘッドレスなEditModeでは
        /// <c>UsesVirtualViewport</c>がfalseになり安全上限が実機（250,000m）と異なるため、
        /// ライブなSceneViewを使う統合テストは成立しません（本セッションで実測済み）。
        /// ここでは駆動側と同じ順序で純関数を合成し、実機の報告値をそのまま入力します。
        /// </remarks>
        [Test]
        public void FrameCeilingComposition_MatchesReportedHugeSphereCase()
        {
            // 実機の報告値: 直径524,288m（半径262,144m）の球をHierarchyでダブルクリックすると
            // 「表面まで -12.1 km」＝カメラが対象の内部へめり込んでいた。
            const double radius = 262144.0;
            const double farFrameMargin = 1.2;
            const double safeCeiling = 250000.0;

            // FrameLogicalTransformはsize基準で計算するが、size:cameraDistanceは
            // fovだけで決まる線形関係なので、比が1のケースで代表させる。
            double desiredTotalDistance = radius * farFrameMargin;

            OmniNavigationMath.ResolveCappedApproachDistance(
                desiredTotalDistance, safeCeiling,
                out double cappedTotalDistance, out double pivotExcess);

            {
                //修正前は、この要求距離がそのままLookAtへ渡り、直後にClampCameraDistanceが
                //250,000mへ潰していた。その結果cameraDistanceが半径を下回り内部へめり込む
                Assert.That(desiredTotalDistance, Is.GreaterThan(safeCeiling));
                Assert.That(safeCeiling, Is.LessThan(radius),
                    "この対象では、上限まで潰されたcameraDistanceが半径を下回る（＝めり込む）。");
            }
            {
                //安全上限で切り分けられ、cameraDistanceは上限ちょうどに収まること
                Assert.That(cappedTotalDistance, Is.EqualTo(safeCeiling).Within(1e-9));
            }
            {
                //超過分はLogicalPivot（固定小数点）へ逃がされ、合計は望んだ距離と厳密に一致する。
                //＝目の実際の位置は変わらず、画面上の見え方は意図どおりのまま
                Assert.That(pivotExcess, Is.EqualTo(desiredTotalDistance - safeCeiling).Within(1e-9));
                Assert.That(
                    cappedTotalDistance + pivotExcess,
                    Is.EqualTo(desiredTotalDistance).Within(1e-9),
                    "cameraDistance分とpivot押し出し分の合計が、望んだ合計距離と一致していません。");
            }
            {
                //押し出し後の実効距離が半径を上回る＝対象の外側に居ること（本不具合の解消そのもの）
                Assert.That(
                    cappedTotalDistance + pivotExcess, Is.GreaterThan(radius),
                    "実効距離が半径以下のままです（対象の内部にめり込んでいます）。");
            }
        }

        /// <summary>
        /// 半径が安全上限を下回る通常の対象では、フレーミングが従来どおり
        /// pivotを押し出さないことを確認します（今回の修正が「必要なときしか効かない」ことの回帰）。
        /// </summary>
        [Test]
        public void FrameCeilingComposition_SmallSphereIsUnaffected()
        {
            // 1つ手前の球: 直径262,144m（半径131,072m）。報告でも正しくフレーミングできていた。
            const double radius = 131072.0;
            const double farFrameMargin = 1.2;
            const double safeCeiling = 250000.0;

            double desiredTotalDistance = radius * farFrameMargin;

            OmniNavigationMath.ResolveCappedApproachDistance(
                desiredTotalDistance, safeCeiling,
                out double cappedTotalDistance, out double pivotExcess);

            Assert.That(desiredTotalDistance, Is.LessThan(safeCeiling),
                "この対象では要求距離が安全上限を超えないため、切り分けは起きてはいけません。");
            Assert.That(pivotExcess, Is.EqualTo(0.0),
                "上限内ではpivotを押し出してはいけません（オービット中心が対象からずれます）。");
            Assert.That(cappedTotalDistance, Is.EqualTo(desiredTotalDistance).Within(1e-12));
        }
    }
}
