using System;
using System.Collections.Generic;
using System.Text;
using Omni;
using Omni.Core;
using Omni.Editor.SceneViewLogical;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.SceneViewRadial;
using Omni.Editor.State;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// <b>実際のScene Viewを駆動して</b>ナビゲーションの不変条件を検証します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// EditModeテストでは検証しきれない領域を埋めるためのものです。ヘッドレスに生成した
    /// <see cref="SceneView"/>は<see cref="SceneViewLogicalViewportController.UsesVirtualViewport(SceneView)"/>
    /// がfalseになり、安全上限が実機の250,000mではなく2,500mになるうえ、
    /// <c>camera.transform.position</c>がUnityの実描画サイクル抜きには更新されません
    /// （本プロジェクトで繰り返し踏んだ制約）。ここでは生きているScene Viewをそのまま使い、
    /// 描画サイクルを回しながら観測します。
    /// </para>
    /// <para>
    /// <b>テレポートの判定は「要求した論理位置」と「読み直した論理位置」の差</b>で行います。
    /// 症状の言葉（飛ぶ・戻る）ではなく、入出力の不一致という検証可能な形へ落としています。
    /// </para>
    /// <para>
    /// 検証の前後でScene Viewの視点は元へ戻します。
    /// </para>
    /// </remarks>
    public static class OmniSceneViewVerification
    {
        /// <summary>1手順ごとに描画サイクルを回すフレーム数です。</summary>
        private const int SettleFrames = 3;

        /// <summary>要求と読み直しの差をテレポートとみなす、要求距離に対する比率です。</summary>
        private const float TeleportRelativeTolerance = 1.0e-3f;

        private sealed class Step
        {
            internal Action Act;
            internal Action Sample;
        }

        private static readonly List<Step> Steps = new();
        private static readonly StringBuilder Report = new();
        private static Action<bool, string> s_OnComplete;
        private static SceneView s_SceneView;
        private static int s_Index;
        private static int s_Settle;
        private static bool s_Failed;
        private static bool s_Running;
        private static LogicalPosition3 s_RestorePosition;
        private static Quaternion s_RestoreRotation;
        private static bool s_HasRestorePosition;
        private static bool s_RestoreObserverMode;
        private static bool s_HasRestoreObserverMode;
        private static GameObject s_RestoreSelection;
        private static bool s_HasRestoreSelection;
        private static GameObject s_TempTarget;
        private static bool s_RestoreNavigatorVisible;
        private static bool s_HasRestoreNavigatorVisible;
        private static float s_RestoreSize;
        private static bool s_HasRestoreSize;

        /// <summary>検証を開始します。完了時に<paramref name="onComplete"/>を呼びます。</summary>
        public static void Run(string scenario, Action<bool, string> onComplete)
        {
            // 実行中かどうかは「Tickが購読されているか」で判定します。s_OnCompleteだけを見ると、
            // 準備中に例外が出てTickを購読しないまま抜けたときに、以後ずっと「実行中」と
            // report され続けます（実際に踏みました。未知のシナリオ名を投げただけで
            // ハーネスがドメインリロードまで復帰不能になりました）。
            if (s_Running)
            {
                throw new InvalidOperationException("Scene View verification is already running.");
            }

            s_OnComplete = null;
            Steps.Clear();

            SceneView sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null)
            {
                throw new InvalidOperationException(
                    "No active Scene View. Open one and give it focus once.");
            }

            s_SceneView = sceneView;
            s_OnComplete = onComplete;
            s_Index = 0;
            s_Settle = 0;
            s_Failed = false;
            Steps.Clear();
            Report.Clear();

            s_HasRestoreObserverMode = false;
            s_HasRestoreSelection = false;
            s_HasRestoreNavigatorVisible = false;
            s_TempTarget = null;

            // sceneView.size（＝cameraDistanceの素）は、これまで退避していませんでした。
            // そのためClampCameraDistanceが効いたシナリオの後、次の実行が別のズーム状態から
            // 始まり、見かけの大きさの測定が比較できなくなります（実測で cameraDistance が
            // 2500 と 250000 の2通りになるのを踏みました）。
            s_RestoreSize = sceneView.size;
            s_HasRestoreSize = true;
            s_HasRestorePosition = SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                sceneView, out s_RestorePosition);
            s_RestoreRotation = sceneView.rotation;

            Report.AppendLine(
                $"scenario={scenario} virtualViewport=" +
                $"{SceneViewLogicalViewportController.UsesVirtualViewport(sceneView)} " +
                $"limit={SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(sceneView):G6} " +
                $"cameraDistance={sceneView.cameraDistance:G6} " +
                $"orthographic={sceneView.camera.orthographic} " +
                $"in2D={sceneView.in2DMode}");

            try
            {
                BuildScenario(scenario);
                AppendRestoreStep();
            }
            catch
            {
                // 準備で失敗したらこの実行は無かったことにします。ここで状態を残すと
                // 次以降の要求がすべて「実行中」で弾かれます。
                s_OnComplete = null;
                s_SceneView = null;
                Steps.Clear();
                throw;
            }

            s_Running = true;
            EditorApplication.update += Tick;
        }

        private static void BuildScenario(string scenario)
        {
            switch (scenario)
            {
                case "idle":
                {
                    BuildIdle();
                    break;
                }
                case "far-idle":
                {
                    BuildFarIdle();
                    break;
                }
                case "orbit-boundary":
                {
                    BuildOrbitBoundary();
                    break;
                }
                case "teleport-sweep":
                {
                    BuildTeleportSweep();
                    break;
                }
                case "absorb-cross":
                {
                    BuildAbsorbCross();
                    break;
                }
                case "observer-absorb":
                {
                    BuildObserverAbsorb();
                    break;
                }
                case "trackball-orbit":
                {
                    BuildTrackballOrbit(TrackballOrbitNearDistanceMetres);
                    break;
                }
                case "trackball-boundary":
                {
                    BuildTrackballOrbitBoundary();
                    break;
                }
                case "trackball-reversible-near":
                {
                    BuildTrackballReversibility(TrackballOrbitNearDistanceMetres);
                    break;
                }
                case "trackball-reversible":
                {
                    BuildTrackballReversibility(ResolveScaledCameraPivotLimit(1.5f));
                    break;
                }
                case "trackball-orbit-far":
                {
                    BuildTrackballOrbit(ResolveScaledCameraPivotLimit(1.5f));
                    break;
                }
                case "all":
                {
                    BuildIdle();
                    BuildFarIdle();
                    BuildOrbitBoundary();
                    BuildTeleportSweep();
                    BuildAbsorbCross();
                    BuildObserverAbsorb();
                    BuildTrackballOrbit(TrackballOrbitNearDistanceMetres);
                    BuildTrackballOrbit(ResolveScaledCameraPivotLimit(1.5f));
                    BuildTrackballOrbitBoundary();
                    BuildTrackballReversibility(ResolveScaledCameraPivotLimit(1.5f));
                    break;
                }
                default:
                {
                    throw new InvalidOperationException(
                        $"Unknown scenario '{scenario}'. Use idle | far-idle | orbit-boundary | " +
                        "teleport-sweep | absorb-cross | observer-absorb | trackball-orbit | " +
                        "trackball-orbit-far | trackball-boundary | trackball-reversible | " +
                        "all.");
                }
            }
        }

        /// <summary>
        /// 入力せずに待つだけの区間です。ここで論理カメラ位置が動けば、
        /// 「入力していないのに動く」というRC-1の署名そのものになります。
        /// </summary>
        private static void BuildIdle()
        {
            AddHeader("[idle] 現在位置で静止");
            Steps.Add(new Step { Act = () => OmniInvariantMonitor.Clear() });
            for (int i = 0; i < 8; i++)
            {
                Steps.Add(new Step());
            }

            Steps.Add(new Step { Sample = () => SampleViolations("idle") });
        }

        /// <summary>
        /// floatのulpが約1mになる規模（実機で振動が報告された1.2e7m）で静止します。
        /// 検出器が機能していれば、ここでは<c>InputlessCameraStability</c>が発火するはずです。
        /// </summary>
        private static void BuildFarIdle()
        {
            LogicalScalar distance = LogicalScalarField.FromString("1.2e7");
            AddHeader($"[far-idle] 原点距離 {distance} m で静止");
            Steps.Add(new Step
            {
                Act = () =>
                {
                    MoveTo(distance);
                    OmniInvariantMonitor.Clear();
                },
            });
            for (int i = 0; i < 8; i++)
            {
                Steps.Add(new Step());
            }

            Steps.Add(new Step { Sample = () => SampleViolations("far-idle") });
        }

        /// <summary>
        /// 表現可否の境界付近で、カメラの向きだけを一周させます。Phase 3で回転依存を
        /// 取り除いたため、<c>PivotWritePath</c>は一度も変化しないはずです。
        /// </summary>
        private static void BuildOrbitBoundary()
        {
            if (!TryResolveCameraPivotLimit(out LogicalScalar limit) ||
                !TryScaleLogical(limit, 0.7f, out LogicalScalar distance))
            {
                throw new InvalidOperationException("Cannot resolve the logical camera pivot limit.");
            }

            AddHeader($"[orbit-boundary] 原点距離 {distance} m でカメラを一周");

            var paths = new List<string>();
            Steps.Add(new Step { Act = () => MoveTo(distance) });

            for (int degrees = 0; degrees < 360; degrees += 30)
            {
                float yaw = degrees;
                Steps.Add(new Step
                {
                    Act = () => SetRotation(Quaternion.Euler(15.0f, yaw, 0.0f)),
                    Sample = () => paths.Add(DescribePath()),
                });
            }

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    var distinct = new HashSet<string>(paths);
                    Report.AppendLine($"  経路の観測値: {string.Join(", ", paths)}");
                    if (distinct.Count <= 1)
                    {
                        Report.AppendLine("  PASS: カメラの向きを一周しても経路は一定でした。");
                        return;
                    }

                    s_Failed = true;
                    Report.AppendLine(
                        $"  FAIL: カメラの向きだけで経路が {distinct.Count} 種類に変化しました " +
                        "（閾値が回転に依存しています）。");
                },
            });
        }

        /// <summary>
        /// 論理距離を段階的に上げながら、要求した位置へ実際に到達できるかを見ます。
        /// </summary>
        /// <remarks>
        /// <b>Phase 5の受け入れテストです。</b>順写像と逆写像が食い違う瞬間に、
        /// 要求した論理位置と読み直した論理位置がずれます。閾値をまたぐ範囲を
        /// 端から端まで掃くことで、そのずれを再現性のある形で捕まえます。
        /// </remarks>
        private static void BuildTeleportSweep()
        {
            if (!TryResolveCameraPivotLimit(out LogicalScalar limit) ||
                !TryScaleLogical(limit, 0.4f, out LogicalScalar lower) ||
                !TryScaleLogical(limit, 1.6f, out LogicalScalar upper))
            {
                throw new InvalidOperationException("Cannot resolve the logical teleport sweep range.");
            }

            AddHeader($"[teleport-sweep] 原点距離 {lower} → {upper} m を掃引");

            var jumps = new List<string>();
            var paths = new List<string>();

            for (int i = 0; i <= 20; i++)
            {
                float ratio = 0.4f + (0.06f * i);
                if (!TryScaleLogical(limit, ratio, out LogicalScalar distance))
                {
                    throw new InvalidOperationException("Cannot construct a logical teleport sweep sample.");
                }

                Steps.Add(new Step
                {
                    Act = () => MoveTo(distance),
                    Sample = () =>
                    {
                        paths.Add(DescribePath());
                        if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                s_SceneView, out LogicalPosition3 actual) ||
                            !TryMagnitude(actual, out LogicalScalar actualDistance) ||
                            !TryAbsoluteDifference(
                                actualDistance, distance, out LogicalScalar error) ||
                            !TryScaleLogical(
                                distance, TeleportRelativeTolerance,
                                out LogicalScalar relativeTolerance))
                        {
                            jumps.Add($"{distance}:論理距離を測定できない");
                            return;
                        }

                        LogicalScalar tolerance = relativeTolerance > LogicalScalar.One
                            ? relativeTolerance
                            : LogicalScalar.One;
                        if (error > tolerance)
                        {
                            jumps.Add(
                                $"要求={distance} 実際={actualDistance} 差={error}");
                        }
                    },
                });
            }

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    var distinct = new List<string>();
                    string previous = null;
                    for (int i = 0; i < paths.Count; i++)
                    {
                        if (paths[i] != previous)
                        {
                            distinct.Add($"[{i}]{paths[i]}");
                            previous = paths[i];
                        }
                    }

                    Report.AppendLine($"  経路の遷移: {string.Join(" → ", distinct)}");
                    if (jumps.Count == 0)
                    {
                        Report.AppendLine(
                            "  PASS: 掃引した全ての距離で、要求した論理位置へ到達しました。");
                        return;
                    }

                    s_Failed = true;
                    Report.AppendLine($"  FAIL: 要求と実際が食い違った点が {jumps.Count} 件あります。");
                    for (int i = 0; i < jumps.Count && i < 8; i++)
                    {
                        Report.AppendLine($"    {jumps[i]}");
                    }
                },
            });
        }

        /// <summary>
        /// Unityが<c>sceneView.pivot</c>を書いたときの差分吸収を、表現可否の境界を
        /// またぎながら検証します。
        /// </summary>
        /// <remarks>
        /// <b>根本原因RC-2（順写像と逆写像の食い違い）の直接の検証です。</b>
        /// <see cref="BuildTeleportSweep"/>は<c>TryMoveLogicalCamera</c>（順方向）しか
        /// 通らないため、逆方向の<c>AbsorbViewportDelta</c>を一度も動かしません。
        /// ここではUnity純正のPan/オービットが行うのと同じ「pivotを直接動かす」操作を
        /// 模し、その差分が正本へ正しく積まれるかを見ます。
        /// </remarks>
        private static void BuildAbsorbCross()
        {
            const float panStep = 500.0f;
            if (!TryResolveCameraPivotLimit(out LogicalScalar limit) ||
                !TryScaleLogical(limit, 0.995f, out LogicalScalar start) ||
                !LogicalScalar.TryFromFloat(panStep, out LogicalScalar logicalPanStep) ||
                !TryScaleLogical(logicalPanStep, 0.5f, out LogicalScalar tolerance))
            {
                throw new InvalidOperationException("Cannot construct the logical absorb-cross range.");
            }

            AddHeader(
                $"[absorb-cross] 境界({limit} m)をまたぎながら pivot を {panStep} m ずつ動かす");

            var losses = new List<string>();
            var paths = new List<string>();
            LogicalScalar before = LogicalScalar.Zero;
            bool beforeResolved = false;

            // 境界の手前から、pan相当の移動を繰り返して境界を越える。
            Steps.Add(new Step { Act = () => MoveTo(start) });

            for (int i = 0; i < 24; i++)
            {
                Steps.Add(new Step
                {
                    Act = () =>
                    {
                        beforeResolved =
                            SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                s_SceneView, out LogicalPosition3 current) &&
                            TryMagnitude(current, out before);

                        // Unity純正のDoViewTool/Panがやるのと同じ、生のpivot書き込み。
                        s_SceneView.pivot += new Vector3(panStep, 0.0f, 0.0f);
                    },
                    Sample = () =>
                    {
                        paths.Add(DescribePath());
                        if (!beforeResolved ||
                            !SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                s_SceneView, out LogicalPosition3 actual) ||
                            !TryMagnitude(actual, out LogicalScalar actualDistance) ||
                            !LogicalScalar.TrySubtract(
                                actualDistance, before, out LogicalScalar moved) ||
                            !LogicalScalar.TrySubtract(
                                moved, logicalPanStep, out LogicalScalar deviation) ||
                            !TryAbsolute(deviation, out LogicalScalar error))
                        {
                            losses.Add("論理移動量を測定できない");
                            return;
                        }

                        // 期待は panStep 前後。0なら入力が捨てられ、桁違いなら誤った空間で
                        // 解釈されている（＝テレポート）。
                        if (error > tolerance)
                        {
                            losses.Add(
                                $"経路={paths[paths.Count - 1]} 期待={logicalPanStep} 実際={moved}");
                        }
                    },
                });
            }

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    var distinct = new List<string>();
                    string previous = null;
                    for (int i = 0; i < paths.Count; i++)
                    {
                        if (paths[i] != previous)
                        {
                            distinct.Add($"[{i}]{paths[i]}");
                            previous = paths[i];
                        }
                    }

                    Report.AppendLine($"  経路の遷移: {string.Join(" → ", distinct)}");
                    if (losses.Count == 0)
                    {
                        Report.AppendLine(
                            "  PASS: 境界をまたいでも、pivotの差分が正本へ正しく積まれました。");
                        return;
                    }

                    s_Failed = true;
                    Report.AppendLine($"  FAIL: 差分が正しく積まれなかった点が {losses.Count} 件。");
                    for (int i = 0; i < losses.Count && i < 8; i++)
                    {
                        Report.AppendLine($"    {losses[i]}");
                    }
                },
            });
        }

        /// <summary>
        /// 基準カメラ(Observer)モードで、pivotの差分が正本へ正しく積まれるかを検証します。
        /// </summary>
        /// <remarks>
        /// このモードの逆写像は<c>RadialSettings.TryUnmap</c>を経由します。順写像との往復は
        /// 厳密な恒等写像ではなく相対誤差<c>d×1e-6</c>を持つため（対数距離500万m規模で数m）、
        /// 差分吸収の閉ループで誤差が累積しないかがここでの関心事です。
        /// 適切な基準カメラがシーンに無い場合はスキップします。
        /// </remarks>
        private static void BuildObserverAbsorb()
        {
            AddHeader("[observer-absorb] 基準カメラモードで pivot の差分を積む");

            const float panStep = 50.0f;
            var problems = new List<string>();
            var paths = new List<string>();
            bool enabled = false;
            LogicalScalar before=LogicalScalar.Zero;
            bool beforeResolved=false;

            if (!TryResolveCameraPivotLimit(out LogicalScalar limit) ||
                !TryScaleLogical(limit, 1.5f, out LogicalScalar start))
            {
                throw new InvalidOperationException("Cannot construct the logical observer range.");
            }

            // ObserverWarpedは「素の変換(Native)が失敗したとき」にだけ選ばれる経路なので、
            // 表現可否の境界より外へ出ておかないとこの経路を一度も通りません。
            Steps.Add(new Step { Act = () => MoveTo(start) });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state == null)
                    {
                        return;
                    }

                    s_RestoreObserverMode = state.UseGameCameraAsWarpCenter;
                    s_HasRestoreObserverMode = true;
                    state.UseGameCameraAsWarpCenter = true;
                    enabled = LogicalWarpCameraSelection.Resolve(state) != null;
                    if (!enabled)
                    {
                        state.UseGameCameraAsWarpCenter = s_RestoreObserverMode;
                    }
                },
            });

            for (int i = 0; i < 12; i++)
            {
                Steps.Add(new Step
                {
                    Act = () =>
                    {
                        if (!enabled)
                        {
                            return;
                        }

                        if (SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                s_SceneView, out LogicalPosition3 current))
                        {
                            beforeResolved=TryMagnitude(current,out before);
                        }

                        s_SceneView.pivot += new Vector3(panStep, 0.0f, 0.0f);
                    },
                    Sample = () =>
                    {
                        if (!enabled)
                        {
                            return;
                        }

                        paths.Add(DescribePath());
                        if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                s_SceneView, out LogicalPosition3 actual))
                        {
                            problems.Add("読み取り不可");
                            return;
                        }

                        if(!beforeResolved||!TryMagnitude(actual,out LogicalScalar actualDistance)||
                           !LogicalScalar.TrySubtract(
                               actualDistance,before,out LogicalScalar moved))
                        {
                            problems.Add($"経路={paths[paths.Count - 1]} 論理移動量を求められない");
                            return;
                        }

                        // 対数圧縮された空間でのpanなので、論理移動量はpanStepと一致せず、
                        // 距離に比例して大きくなるのが正しい挙動です。したがって絶対値の
                        // しきい値では判定できません（以前ここを panStep*1000 という絶対値に
                        // していたため、正しい線形化まで失敗と報告していました）。
                        //
                        // 見るべきは「圧縮空間の差分が、その地点の局所倍率で割り戻されているか」
                        // だけです。期待値は本番の関数を呼ばず、カーブの数値微分から独立に
                        // 組み立てます（同じ関数で突き合わせると恒真になるため）。
                        // 素朴な逆写像（不具合時の実装）はこの期待値の10桁以上上を返すので、
                        // この比較がそのまま回帰テストになります。
                        if(moved.IsNegative&&
                           !LogicalScalar.TryNegate(moved,out moved))
                        {
                            problems.Add($"経路={paths[paths.Count - 1]} 論理移動量を正規化できない");
                            return;
                        }

                        if (!TryPredictObserverRadialDelta(
                                panStep,before,out LogicalScalar predicted)||
                            !LogicalScalar.TryDivide(
                                moved,predicted,out LogicalScalar logicalRatio)||
                            !logicalRatio.TryToFloat(out float ratio))
                        {
                            problems.Add($"経路={paths[paths.Count - 1]} 期待値を求められない");
                            return;
                        }

                        if (!float.IsFinite(ratio) || ratio > ObserverDeltaToleranceRatio ||
                            ratio < 1.0f / ObserverDeltaToleranceRatio)
                        {
                            problems.Add(
                                $"経路={paths[paths.Count - 1]} 論理移動量={moved} " +
                                $"期待={predicted} 比={ratio:G4}");
                        }
                    },
                });
            }

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    if (!enabled)
                    {
                        Report.AppendLine(
                            "  SKIP: 有効な基準カメラがシーンに見つかりませんでした。");
                        return;
                    }

                    var distinct = new HashSet<string>(paths);
                    Report.AppendLine($"  経路: {string.Join(", ", distinct)}");
                    if (problems.Count == 0)
                    {
                        Report.AppendLine(
                            "  PASS: 基準カメラモードでも差分が有界のまま積まれました。");
                        return;
                    }

                    s_Failed = true;
                    Report.AppendLine($"  FAIL: 桁が飛んだ点が {problems.Count} 件。");
                    for (int i = 0; i < problems.Count && i < 8; i++)
                    {
                        Report.AppendLine($"    {problems[i]}");
                    }
                },
            });
        }

        /// <summary>
        /// Trackball Orbitを線形域で検証するときの開始距離です。
        /// </summary>
        /// <remarks>
        /// 対数カーブの線形域に確実に収まる距離を選びます。ここを前のシナリオ任せにすると
        /// 実行順で結果が変わります（単独実行と all 実行で別の値が出るのを実際に踏みました）。
        /// </remarks>
        private static readonly LogicalScalar TrackballOrbitNearDistanceMetres =
            LogicalScalarField.FromString("1000");

        private static readonly LogicalScalar TrackballTargetOffsetMetres =
            LogicalScalarField.FromString("50");

        private static readonly LogicalScalar TrackballReversibilityToleranceMetres =
            LogicalScalarField.FromString("0.5");

        /// <summary>
        /// 合成したマウスイベントをScene Viewへ送り、消費されたかどうかを返します。
        /// </summary>
        /// <remarks>
        /// <c>EditorWindow.SendEvent</c>はそのウィンドウのOnGUIを同期的に1パス走らせるので、
        /// <c>duringSceneGui</c>（＝Omniの入力ハンドラ）まで届きます。これが無いと
        /// Alt+左ドラッグを要する経路を自動検証する手段がありませんでした。
        /// </remarks>
        private static bool SendMouse(
            EventType type, int button, Vector2 position, Vector2 delta, EventModifiers modifiers)
        {
            if (s_SceneView == null)
            {
                return false;
            }

            var synthetic = new Event
            {
                type = type,
                button = button,
                mousePosition = position,
                delta = delta,
                modifiers = modifiers,
            };
            return s_SceneView.SendEvent(synthetic);
        }

        /// <summary>合成イベントがどう扱われたかを1項目にまとめます。</summary>
        private static string DescribeSend(string label, bool used, int hotControlAfter)
        {
            return $"{label}:used={used},hot={hotControlAfter}";
        }

        /// <summary>Scene Viewの3Dビューポート中心のGUI座標を返します。</summary>
        private static Vector2 ViewportCentre()
        {
            if (s_SceneView == null || s_SceneView.camera == null)
            {
                return Vector2.zero;
            }

            return new Vector2(
                s_SceneView.camera.pixelWidth * 0.5f,
                s_SceneView.camera.pixelHeight * 0.5f);
        }

        /// <summary>検証で十分に観測可能な、Scene Viewサイズ比例のオービット入力を返します。</summary>
        private static Vector2 ResolveVerificationOrbitStep(Camera camera)
        {
            if (camera == null)
            {
                return new Vector2(96.0f, 32.0f);
            }

            float shortest = Mathf.Min(camera.pixelWidth, camera.pixelHeight);
            if (!float.IsFinite(shortest) || shortest <= 0.0f)
            {
                return new Vector2(96.0f, 32.0f);
            }

            float horizontal = Mathf.Max(96.0f, shortest * 0.07f);
            return new Vector2(horizontal, horizontal / 3.0f);
        }

        /// <summary>Trackball Orbitドライバの現在の状態を返します。</summary>
        private static string DescribeTrackballPhase()
        {
            if (s_SceneView != null &&
                OmniSceneNavigationGestureRouter.TryGetDiagnostics(s_SceneView, out string diagnostic))
            {
                return diagnostic;
            }

            return "none";
        }

        /// <summary>検証中だけ統一Navigatorを有効にし、最後に元の表示状態へ戻します。</summary>
        private static void EnableNavigatorForVerification()
        {
            if (s_SceneView == null)
            {
                return;
            }

            if (!s_HasRestoreNavigatorVisible)
            {
                s_RestoreNavigatorVisible =
                    OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(s_SceneView);
                s_HasRestoreNavigatorVisible = true;
            }

            OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(s_SceneView, true);
        }

        /// <summary>
        /// Trackballが実際に使う対象までの、カメラからの論理距離を返します。
        /// </summary>
        /// <remarks>
        /// 対象の解決はドライバと同じ<c>TryResolveTrackballTarget</c>を使い、
        /// 検証側で別の基準を作らないようにします。
        /// </remarks>
        /// <summary>
        /// カメラ⇔対象の論理距離を観測します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <b>論理カメラ位置は<c>TryGetTrackballLogicalCameraPosition</c>で取ります。</b>
        /// これは現在の物理状態を直読みして基準カメラ相対に逆写像するので、正本ベースの
        /// <c>TryGetLogicalCameraPosition</c>と違い、まだ差分が吸収されていないフレームでも
        /// 現在の見た目と一致します。
        /// </para>
        /// <para>
        /// <b>単位が混ざっているわけではありません（当初そう診断したが誤りだった）。</b>
        /// 順写像<c>TryResolveObserverModeGizmoPivot</c>は圧縮するのがpivotではなく<b>目</b>で、
        /// <c>pivot = ワープ後の目 − physicalCameraOffset</c>と書きます。したがってUnityの
        /// カメラモデルと噛み合って<c>camera.transform.position − sceneView.pivot</c>は恒等的に
        /// <c>−rotation*forward*cameraDistance</c>になり、pivotの値は式から消えます。
        /// どちらの読み取りも構造的には健全です。
        /// </para>
        /// <para>
        /// <b>実際に測定を壊していたのはタイミングです。</b>観測を<c>Act</c>の内側で同期取得すると、
        /// サンプルの間に描画も<c>camera.transform.position</c>の再同期も走らないため、
        /// 投影行列は前回描画のまま、物理カメラ位置は古いままになります。測定は必ず
        /// <c>Sample</c>で行ってください。
        /// </para>
        /// </remarks>
        private static bool TryResolveOrbitDistance(out LogicalScalar distance)
        {
            distance = LogicalScalar.Zero;
            if (!SceneViewLogicalViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out SceneViewLogicalViewportController.ViewportStateSnapshot snapshot) ||
                !SceneViewLogicalViewportController.TryResolveTrackballTarget(
                    s_SceneView, in snapshot.LogicalPivot, out LogicalPosition3 target,
                    out Vector2 _, out Vector3 _, out TrackballOrbitTargetMode _) ||
                !SceneViewLogicalViewportController.TryGetTrackballLogicalCameraPosition(
                    s_SceneView, out LogicalPosition3 camera) ||
                !LogicalPosition3.TryDifference(camera, target, out LogicalVector3 relative))
            {
                return false;
            }

            return LogicalVector3.TryLength(relative, out distance);
        }

        /// <summary>
        /// Trackball Orbitを駆動する検証で使う、探針の半径です（論理メートル）。
        /// </summary>
        /// <remarks>
        /// 対象までの論理距離の1/5程度にします。小さすぎると画面上で量子化に潰れ、
        /// 大きすぎると遠近で歪んで「見かけの大きさ」の指標として鈍ります。
        /// </remarks>
        private static readonly LogicalScalar OrbitProbeRadiusMetres =
            LogicalScalarField.FromString("10");

        /// <summary>
        /// 見かけの大きさを測るときの、細い方の探針半径です（論理メートル）。
        /// </summary>
        /// <remarks>
        /// <b>2つの半径で測って突き合わせるための片割れです。</b>RMS半径の向き不変性は
        /// 正射影に近い前提で成り立ちます。探針半径rが対象までの距離dに対して無視できないと
        /// （<c>OrbitProbeRadiusMetres</c>では r/d = 0.2）、回転で手前と奥の探針が入れ替わるたびに
        /// 遠近法の効果で数%動き、それを距離の変化と見分けられません。r/d = 0.04 の細い探針なら
        /// 遠近法の寄与は0.2%程度に落ちるので、<b>2つの比が一致すれば実際の距離変化、
        /// 食い違えば遠近法の交絡</b>と判定できます。
        /// </remarks>
        private static readonly LogicalScalar OrbitProbeRadiusFineMetres =
            LogicalScalarField.FromString("2");

        /// <summary>
        /// Trackball Orbitの検証で固定するScene Viewのズーム（<c>sceneView.size</c>）です。
        /// </summary>
        /// <remarks>
        /// 対象を50m前に置くので、それが画面に十分収まる大きさにします。ここを前の実行から
        /// 引き継ぐと<c>cameraDistance</c>が変わり、見かけの大きさの測定が比較できません。
        /// </remarks>
        private const float TrackballOrbitViewSizeMetres = 60.0f;

        /// <summary>
        /// 境界をまたぐシナリオで、ドラッグ開始時に残す境界までの余裕です（論理メートル）。
        /// </summary>
        /// <remarks>
        /// <b>この値は実測で追い込みます。</b>当初はオービットでカメラが50m級動くと見積もって
        /// 20m内側から始めましたが、実測すると余裕は110mのまま、ドラッグ中の変動は約2mでした
        /// （対象の周りを回る動きは、原点から見るとほとんど接線方向で、半径方向の成分は小さい）。
        /// 見積もりではなく、実際の余裕を読んでから位置を補正します。
        /// </remarks>
        private static readonly LogicalScalar BoundaryTargetMarginMetres =
            LogicalScalarField.FromString("0.5");

        /// <summary>
        /// 見かけの大きさとして意味を持つ最小のピクセル数です。
        /// </summary>
        /// <remarks>
        /// これを下回るなら対象が画面外か投影が退化しています。その状態で比を取っても
        /// 意味が無いので、判定せず失敗させます（「測れていない」を成功と読ませないため）。
        /// </remarks>
        private const float MinimumApparentSizePixels = 4.0f;

        /// <summary>
        /// 論理位置を、実際に描かれる画面座標へ写します。
        /// </summary>
        /// <remarks>
        /// <c>TryResolveTrackballDisplayPosition</c>がワープ後の描画位置を返し、
        /// <c>Camera.WorldToScreenPoint</c>がそれを画面へ落とします。基準カメラモードでは
        /// <c>worldToCameraMatrix</c>がワープ後の目へ上書きされたまま残るため
        /// （<c>RadialGlobalRenderSystem</c>の<c>OnEndCameraRendering</c>は<c>cullingMatrix</c>と
        /// far clipは戻すが<c>worldToCameraMatrix</c>は戻さない）、実際に描かれる位置を反映します。
        /// </remarks>
        private static bool TryProjectLogicalPoint(in LogicalPosition3 logical, out Vector2 screen)
        {
            screen = Vector2.zero;
            if (s_SceneView == null || s_SceneView.camera == null ||
                !SceneViewLogicalViewportController.TryResolveTrackballDisplayPosition(
                    s_SceneView, in logical, out Vector3 physical))
            {
                return false;
            }

            Vector3 point = s_SceneView.camera.WorldToScreenPoint(physical);
            if (!float.IsFinite(point.x) || !float.IsFinite(point.y) || !float.IsFinite(point.z) ||
                point.z <= 0.0f)
            {
                // カメラの後方、または投影が退化しています。
                return false;
            }

            screen = new Vector2(point.x, point.y);
            return true;
        }

        /// <summary>論理位置へ論理メートルの差分を足します。</summary>
        private static bool TryOffsetLogical(
            in LogicalPosition3 origin, in LogicalVector3 delta, out LogicalPosition3 result)
        {
            return LogicalPosition3.TryAdd(origin, delta, out result);
        }

        /// <summary>
        /// 対象の「見かけの大きさ」を、描画結果だけから測ります。
        /// </summary>
        /// <remarks>
        /// <para>
        /// カメラ⇔対象の距離が変われば見かけの大きさは必ず変わります。これはレンダリング結果
        /// だけで決まるので、<b>論理座標の読み取り関数に一切依存しません</b>。読み取りが
        /// 信用できるかどうかを争っている場面で、争いの外側にある基準として使えます。
        /// </para>
        /// <para>
        /// 対象の論理位置を中心に半径<paramref name="radiusMetres"/>の6点(±X/±Y/±Z)を置き、
        /// 画面へ投影した点群の<b>重心まわりRMS半径</b>を返します。
        /// </para>
        /// <para>
        /// <b>最大ペア間距離ではなくRMSを使うのは、向きに厳密に不変だからです。</b>
        /// 八面体の最大ペア間距離は視線が軸方向なら2r、対角方向なら1.633rと、
        /// 向きだけで最大18%変わります。オービットはまさに向きを変える操作なので、
        /// それでは距離の変化と見分けが付きません。一方RMSは、法線nの平面への投影で
        /// <c>Σ|P_proj|² = Σ(r² − (P·n)²) = 6r² − 2r²(nx²+ny²+nz²) = 4r²</c> となり、
        /// nに依存しません（点群の対称性による）。
        /// </para>
        /// <para>
        /// <b>必ずステップの<c>Sample</c>から呼びます。</b><c>Act</c>の内側から呼ぶと、その間に
        /// 描画もカメラTransformの再同期も走らないため投影行列が前回描画のままになり、何度
        /// 呼んでも同じ値が返ります（実際にそれで「画面移動0px」という無意味な観測を得ました）。
        /// </para>
        /// </remarks>
        private static bool TryMeasureApparentSize(
            in LogicalPosition3 target, in LogicalScalar radiusMetres,
            out float rmsRadiusPixels, out Vector2 centreScreen)
        {
            rmsRadiusPixels = 0f;
            centreScreen = Vector2.zero;
            if (radiusMetres.IsNegative || radiusMetres.IsZero ||
                !TryProjectLogicalPoint(in target, out centreScreen) ||
                !LogicalScalar.TryNegate(radiusMetres, out LogicalScalar negativeRadius))
            {
                return false;
            }

            var offsets = new LogicalVector3[]
            {
                new LogicalVector3(radiusMetres, LogicalScalar.Zero, LogicalScalar.Zero),
                new LogicalVector3(negativeRadius, LogicalScalar.Zero, LogicalScalar.Zero),
                new LogicalVector3(LogicalScalar.Zero, radiusMetres, LogicalScalar.Zero),
                new LogicalVector3(LogicalScalar.Zero, negativeRadius, LogicalScalar.Zero),
                new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, radiusMetres),
                new LogicalVector3(LogicalScalar.Zero, LogicalScalar.Zero, negativeRadius),
            };

            var probes = new Vector2[offsets.Length];
            for (int i = 0; i < offsets.Length; i++)
            {
                if (!TryOffsetLogical(in target, in offsets[i], out LogicalPosition3 probe) ||
                    !TryProjectLogicalPoint(in probe, out probes[i]))
                {
                    // 1点でも落ちたら推定値を捏造せず失敗させます。
                    return false;
                }
            }

            var centroid = Vector2.zero;
            for (int i = 0; i < probes.Length; i++)
            {
                centroid += probes[i];
            }

            centroid /= probes.Length;

            float sumOfSquares = 0f;
            for (int i = 0; i < probes.Length; i++)
            {
                float dx = probes[i].x - centroid.x;
                float dy = probes[i].y - centroid.y;
                sumOfSquares += (dx * dx) + (dy * dy);
            }

            rmsRadiusPixels = Mathf.Sqrt(sumOfSquares / probes.Length);
            return float.IsFinite(rmsRadiusPixels);
        }

        /// <summary>ドライバが実際にオービットする対象の論理位置を返します。</summary>
        private static bool TryResolveOrbitTarget(out LogicalPosition3 target)
        {
            target = LogicalPosition3.Zero;
            return SceneViewLogicalViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out SceneViewLogicalViewportController.ViewportStateSnapshot snapshot) &&
                SceneViewLogicalViewportController.TryResolveTrackballTarget(
                    s_SceneView, in snapshot.LogicalPivot, out target,
                    out Vector2 _, out Vector3 _, out TrackballOrbitTargetMode _);
        }

        /// <summary>
        /// Alt+左ドラッグでTrackball Orbitを実際に駆動し、対象の見かけの大きさから
        /// カメラ⇔対象の距離が保たれるか(I4)と、経路が固定されるか(I5)を観測します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// Phase Eの不変条件監査がI4とI5をFAILと判定しましたが、いずれも実機のAlt+ドラッグでしか
        /// 再現できず、当時のハーネスにはマウスイベントを生成する手段がありませんでした。
        /// <b>「実行時に検証する手段がリポジトリに存在しない」こと自体が所見だった</b>ので、
        /// まずその手段を作ってから判定します。
        /// </para>
        /// <para>
        /// <b>ドラッグは1ステップ内で連続して送ります。</b>ステップを分けて間にRepaintを挟むと、
        /// その描画パスで<c>OmniTrackballOrbitDriver</c>の「hotControlを他に奪われたら通常経路へ
        /// 返す」ガードが働いて<c>EndOrbit</c>してしまい、2回目以降のMouseDragがドライバへ
        /// 届きません（実測で確認）。
        /// </para>
        /// <para>
        /// <b>測定は必ずステップの<c>Sample</c>で行います。</b><c>Tick</c>は
        /// <c>Act</c> → <c>Repaint()</c>×3 → <c>Sample</c> の順で回るため、<c>Sample</c>の時点では
        /// 描画とカメラTransformの再同期が済んでいます。以前は<c>Act</c>の内側で観測しており、
        /// 同期送信の間に描画が走らないせいで投影行列も<c>camera.transform.position</c>も
        /// 更新されず、<b>3つの測定値がすべて無意味になっていました</b>
        /// （画面移動が常に0px、論理距離が読み取り関数ごとに桁で食い違う、など）。
        /// </para>
        /// <para>
        /// ドライバが実際に掴んだかどうかを必ず確認します。Unity標準Orbitが処理しただけでも
        /// 「経路は不変・距離も不変」という同じ出力になるため、これが無いと沈黙をPASSと
        /// 読むことになります。
        /// </para>
        /// </remarks>
        private static void BuildTrackballOrbit(in LogicalScalar distanceFromLogicalZero)
        {
            // 開始位置は毎回決め直し、前のシナリオに依存させません。
            bool far = distanceFromLogicalZero > TrackballOrbitNearDistanceMetres;
            LogicalScalar start = far ? distanceFromLogicalZero : TrackballOrbitNearDistanceMetres;
            AddHeader(
                far
                    ? $"[trackball-orbit-far] 原点距離 {start} m でAlt+左ドラッグを駆動する"
                    : $"[trackball-orbit] 原点距離 {start} m でAlt+左ドラッグを駆動する");

            var paths = new List<string>();
            var phases = new List<string>();
            var sends = new List<string>();
            bool enabled = false;
            bool restoreTrackball = true;
            bool hasBefore = false;
            bool hasAfter = false;
            float beforeSize = 0f;
            float afterSize = 0f;
            float beforeFine = 0f;
            float afterFine = 0f;
            bool hasBeforeFine = false;
            bool hasAfterFine = false;
            LogicalScalar beforeDistance = LogicalScalar.Zero;
            LogicalScalar afterDistance = LogicalScalar.Zero;
            bool hasBeforeDistance = false;
            bool hasAfterDistance = false;
            float beforeCameraDistance = 0f;
            float afterCameraDistance = 0f;
            Vector2 beforeCentre = Vector2.zero;
            Vector2 afterCentre = Vector2.zero;
            LogicalPosition3 targetLogical = LogicalPosition3.Zero;
            Quaternion startRotation = Quaternion.identity;
            float rotationDegrees = 0f;

            Steps.Add(new Step
            {
                Act = () =>
                {
                    // ズームも決め打ちします。cameraDistance が変わると見かけの大きさも
                    // 変わるため、これを前の実行から引き継ぐと測定が交絡します。
                    s_SceneView.size = TrackballOrbitViewSizeMetres;
                    MoveTo(start);
                },
            });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state == null)
                    {
                        return;
                    }

                    restoreTrackball = OmniEditorSettings.instance.TrackballOrbitEnabled;
                    OmniEditorSettings.instance.TrackballOrbitEnabled = true;
                    EnableNavigatorForVerification();

                    // 対象はシーンの中身に依存させない一時オブジェクトです。
                    s_RestoreSelection = Selection.activeGameObject;
                    s_HasRestoreSelection = true;
                    s_TempTarget = new GameObject("[Omni] Verification Orbit Target")
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                    };

                    var logical = s_TempTarget.AddComponent<LogicalTransform>();
                    if (SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                            s_SceneView, out LogicalPosition3 cameraLogical))
                    {
                        Vector3 forward = s_SceneView.camera.transform.forward;
                        if (TryOffsetLogicalPosition(
                                cameraLogical, forward, TrackballTargetOffsetMetres, out LogicalVector3 targetPosition))
                        {
                            logical.LocalPosition = targetPosition;
                        }

                        logical.SyncUnityTransform();
                    }

                    Selection.activeGameObject = s_TempTarget;

                    s_RestoreObserverMode = state.UseGameCameraAsWarpCenter;
                    s_HasRestoreObserverMode = true;
                    state.UseGameCameraAsWarpCenter = true;
                    enabled = LogicalWarpCameraSelection.Resolve(state) != null;
                    if (!enabled)
                    {
                        state.UseGameCameraAsWarpCenter = s_RestoreObserverMode;
                    }
                },
                Sample = () =>
                {
                    // 描画後に測ることで、投影行列とカメラTransformを同じフレームへ揃えます。
                    if (!enabled)
                    {
                        return;
                    }

                    startRotation = s_SceneView.rotation;
                    beforeCameraDistance = s_SceneView.cameraDistance;
                    hasBefore = TryResolveOrbitTarget(out targetLogical) &&
                        TryMeasureApparentSize(
                            targetLogical, OrbitProbeRadiusMetres,
                            out beforeSize, out beforeCentre);
                    hasBeforeFine = hasBefore && TryMeasureApparentSize(
                        targetLogical, OrbitProbeRadiusFineMetres,
                        out beforeFine, out Vector2 _);
                    hasBeforeDistance = TryResolveOrbitDistance(out beforeDistance);
                },
            });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    s_SceneView.Focus();
                    Vector2 cursor = ViewportCentre();
                    Vector2 step = ResolveVerificationOrbitStep(s_SceneView.camera);

                    bool downUsed = SendMouse(
                        EventType.MouseDown, 0, cursor, Vector2.zero, EventModifiers.Alt);
                    sends.Add(DescribeSend("down", downUsed, GUIUtility.hotControl));
                    RecordOrbitState(paths, phases);

                    for (int i = 0; i < 3; i++)
                    {
                        cursor += step;
                        bool dragUsed = SendMouse(
                            EventType.MouseDrag, 0, cursor, step, EventModifiers.Alt);
                        sends.Add(DescribeSend("drag", dragUsed, GUIUtility.hotControl));
                        RecordOrbitState(paths, phases);
                    }

                    bool upUsed = SendMouse(
                        EventType.MouseUp, 0, cursor, Vector2.zero, EventModifiers.Alt);
                    sends.Add(DescribeSend("up", upUsed, GUIUtility.hotControl));
                    RecordOrbitState(paths, phases);

                    OmniEditorSettings.instance.TrackballOrbitEnabled = restoreTrackball;
                },
                Sample = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    rotationDegrees = Quaternion.Angle(startRotation, s_SceneView.rotation);
                    afterCameraDistance = s_SceneView.cameraDistance;
                    hasAfter = TryMeasureApparentSize(
                        targetLogical, OrbitProbeRadiusMetres, out afterSize, out afterCentre);
                    hasAfterFine = hasAfter && TryMeasureApparentSize(
                        targetLogical, OrbitProbeRadiusFineMetres,
                        out afterFine, out Vector2 _);
                    hasAfterDistance = TryResolveOrbitDistance(out afterDistance);
                },
            });

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    if (!enabled)
                    {
                        Report.AppendLine(
                            "  SKIP: このシナリオでは有効な基準カメラを解決できませんでした。");
                        return;
                    }

                    Report.AppendLine($"  経路: {string.Join(", ", paths)}");
                    Report.AppendLine($"  Trackballの状態: {string.Join(", ", phases)}");
                    Report.AppendLine($"  合成イベント: {string.Join(" ", sends)}");
                    Report.AppendLine($"  回転量: {rotationDegrees:G4}度");

                    if (!phases.Exists(phase => phase.StartsWith("Omni Orbit:", StringComparison.Ordinal)))
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: Trackball Orbitドライバが一度も入力を掴みませんでした。" +
                            "この結果はTrackballの検証になっていません。");
                        return;
                    }

                    if (rotationDegrees <= 0.5f)
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: 一度も回転していません。オービットの検証になっていません。");
                        return;
                    }

                    if (!hasBefore || !hasAfter)
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: 見かけの大きさを測れませんでした" +
                            "（対象が画面外か、投影が退化しています）。");
                        return;
                    }

                    if (beforeSize < MinimumApparentSizePixels ||
                        afterSize < MinimumApparentSizePixels)
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            $"  FAIL: 見かけの大きさが小さすぎて判定できません" +
                            $"（前={beforeSize:G4}px 後={afterSize:G4}px）。");
                        return;
                    }

                    // 画面上の値は描画境界なのでfloatで扱います。
                    float coarseRatio = beforeSize / afterSize;
                    float screenDrift = (afterCentre - beforeCentre).magnitude;
                    Report.AppendLine(
                        $"  RMS半径(r={OrbitProbeRadiusMetres}m): " +
                        $"前={beforeSize:G4}px 後={afterSize:G4}px → 比={coarseRatio:G4}");

                    if (!hasBeforeFine || !hasAfterFine ||
                        beforeFine < MinimumApparentSizePixels ||
                        afterFine < MinimumApparentSizePixels)
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: 細い探針で測れませんでした。遠近法の交絡を切り分けられません。");
                        return;
                    }

                    float fineRatio = beforeFine / afterFine;
                    Report.AppendLine(
                        $"  RMS半径(r={OrbitProbeRadiusFineMetres}m): " +
                        $"前={beforeFine:G4}px 後={afterFine:G4}px → 比={fineRatio:G4}");

                    float probeGap = Mathf.Abs(coarseRatio - fineRatio);
                    Report.AppendLine($"  探針半径による比の差={probeGap:G3}（遠近法の寄与）");
                    Report.AppendLine($"  対象の画面上のズレ: {screenDrift:G4}px");
                    Report.AppendLine(
                        $"  cameraDistance: 前={beforeCameraDistance:G6} 後={afterCameraDistance:G6}");

                    if (!Mathf.Approximately(beforeCameraDistance, afterCameraDistance))
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: オービット中に cameraDistance が変化しました。" +
                            "見かけの大きさの変化がオービットによるものか判別できません。");
                        return;
                    }

                    Report.AppendLine(
                        $"  カメラ⇔対象の論理距離: 前={beforeDistance}m 後={afterDistance}m");
                    if (!hasBeforeDistance || !hasAfterDistance ||
                        beforeDistance.IsNegative || beforeDistance.IsZero ||
                        !LogicalScalar.TryDivide(
                            afterDistance, beforeDistance, out LogicalScalar logicalRatio) ||
                        !logicalRatio.TryToFloat(out float distanceRatio))
                    {
                        s_Failed = true;
                        Report.AppendLine("  FAIL: 論理距離を測れませんでした。");
                        return;
                    }

                    Report.AppendLine($"  論理距離の比={distanceRatio:G4}");
                    if (!float.IsFinite(distanceRatio) ||
                        distanceRatio > 1.05f || distanceRatio < 0.95f)
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL(I4): オービット中にカメラ⇔対象の論理距離が" +
                            "保存されていません。");
                    }
                    else
                    {
                        Report.AppendLine(
                            "  PASS(I4): カメラ⇔対象の論理距離は保存されました。");
                    }

                    var distinct = new HashSet<string>(paths);
                    if (distinct.Count <= 1)
                    {
                        Report.AppendLine(
                            $"  PASS(I5): ドラッグ中を通して経路は {paths[0]} のままでした。");
                    }
                    else
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL(I5): ドラッグ中に経路が変化しました。順写像と逆写像が" +
                            "別の空間を見る瞬間があり、テレポートの原因になります。");
                    }
                },
            });
        }
        /// <summary>
        /// Alt+左ドラッグで往復オービットし、開始位置へ戻れるかを検証します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// I4（オービット中に論理距離が一定）は、基準カメラモードでは破れます。ただしそれが
        /// <b>実害なのか、圧縮ビューの意味論なのか</b>は距離の変化量だけでは決まりません。
        /// observerWarped分岐はワープ空間で軌道を組むので、対象は画面上に固定される代わりに
        /// 論理距離は保存されません。これは設計上のトレードオフです。
        /// </para>
        /// <para>
        /// 実害かどうかを分けるのは<b>可逆性</b>です。往復して開始位置へ戻れるなら、
        /// 論理距離の変化は座標表示の見え方の問題にとどまります。戻れないなら、オービットを
        /// 繰り返すたびに視点が流されることになり、こちらは明確な不具合です。
        /// </para>
        /// </remarks>
        private static void BuildTrackballReversibility(in LogicalScalar distanceFromLogicalZero)
        {
            LogicalScalar targetDistance = distanceFromLogicalZero;
            AddHeader(
                $"[trackball-reversible] 原点距離 {targetDistance} m で往復オービットする");

            var phases = new List<string>();
            var notes = new List<string>();
            bool enabled = false;
            bool restoreTrackball = true;
            bool hasStart = false;
            LogicalPosition3 startCamera = LogicalPosition3.Zero;
            Quaternion startRotationForCheck = Quaternion.identity;

            Steps.Add(new Step { Act = () => MoveTo(targetDistance) });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state == null)
                    {
                        return;
                    }

                    restoreTrackball = OmniEditorSettings.instance.TrackballOrbitEnabled;
                    OmniEditorSettings.instance.TrackballOrbitEnabled = true;
                    EnableNavigatorForVerification();

                    s_RestoreSelection = Selection.activeGameObject;
                    s_HasRestoreSelection = true;
                    s_TempTarget = new GameObject("[Omni] Verification Orbit Target")
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                    };

                    var logical = s_TempTarget.AddComponent<LogicalTransform>();
                    if (SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                            s_SceneView, out LogicalPosition3 cameraLogical))
                    {
                        Vector3 forward = s_SceneView.camera.transform.forward;
                        if (TryOffsetLogicalPosition(
                                cameraLogical, forward, TrackballTargetOffsetMetres, out LogicalVector3 targetPosition))
                        {
                            logical.LocalPosition = targetPosition;
                        }

                        logical.SyncUnityTransform();
                    }

                    Selection.activeGameObject = s_TempTarget;

                    s_RestoreObserverMode = state.UseGameCameraAsWarpCenter;
                    s_HasRestoreObserverMode = true;
                    state.UseGameCameraAsWarpCenter = true;
                    enabled = LogicalWarpCameraSelection.Resolve(state) != null;
                    if (!enabled)
                    {
                        state.UseGameCameraAsWarpCenter = s_RestoreObserverMode;
                    }
                },
            });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    hasStart = SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                        s_SceneView, out startCamera);
                    Quaternion startRotation = s_SceneView.rotation;
                    startRotationForCheck = startRotation;

                    var outward = new Vector2(12.0f, 4.0f);
                    DragOrbit(outward, 6, phases);

                    // 「戻れた」のか「そもそも動いていない」のかを区別するため、回転量も見ます。
                    notes.Add(
                        $"往路の回転量={Quaternion.Angle(startRotation, s_SceneView.rotation):G4}度");

                    if (SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                            s_SceneView, out LogicalPosition3 afterOutward) && hasStart)
                    {
                        if (TrySeparation(startCamera, afterOutward, out LogicalScalar outwardDistance))
                        {
                            notes.Add($"往路後の移動量={outwardDistance}m");
                        }
                        else
                        {
                            notes.Add("往路後の移動量=測定不可");
                        }
                    }

                    DragOrbit(-outward, 6, phases);
                    OmniEditorSettings.instance.TrackballOrbitEnabled = restoreTrackball;
                },
                Sample = () =>
                {
                    if (!enabled)
                    {
                        Report.AppendLine(
                            "  SKIP: このシナリオでは有効な基準カメラを解決できませんでした。");
                        return;
                    }

                    Report.AppendLine($"  Trackballの状態: {string.Join(", ", phases)}");
                    foreach (string note in notes)
                    {
                        Report.AppendLine($"  {note}");
                    }

                    if (!phases.Exists(phase => phase.StartsWith("Omni Orbit:", StringComparison.Ordinal)))
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: Trackball Orbitドライバが一度も入力を掴みませんでした。");
                        return;
                    }

                    if (notes.Exists(note => note.Contains("往路の回転量=0")))
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: 往路で一度も回転していません。可逆性の検証になっていません。");
                        return;
                    }

                    if (!hasStart ||
                        !SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                            s_SceneView, out LogicalPosition3 endCamera) ||
                        !TrySeparation(startCamera, endCamera, out LogicalScalar drift))
                    {
                        s_Failed = true;
                        Report.AppendLine("  FAIL: 論理カメラ位置を観測できませんでした。");
                        return;
                    }

                    Report.AppendLine($"  往復後の開始位置からのズレ={drift}m");

                    // Quaternionの角度は表示境界なのでfloatです。
                    float netRotation =
                        Quaternion.Angle(startRotationForCheck, s_SceneView.rotation);
                    Report.AppendLine($"  往復後の正味の回転量={netRotation:G4}度");
                    if (netRotation > 0.5f)
                    {
                        Report.AppendLine(
                            "  SKIP: 戻りのドラッグが厳密な逆回転になっていないため、" +
                            "このシナリオでは可逆性を判定できません。");
                        return;
                    }

                    if (drift > TrackballReversibilityToleranceMetres)
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: 往復オービットで開始位置へ戻れませんでした。" +
                            "オービットを繰り返すたびに視点が流されます。");
                    }
                    else
                    {
                        Report.AppendLine(
                            "  PASS: 往復オービットで開始位置へ戻れました。" +
                            "オービット中の論理距離の変化は蓄積しません。");
                    }
                },
            });
        }
        /// <summary>Alt+左ドラッグを1ジェスチャぶん送ります。</summary>
        private static void DragOrbit(Vector2 step, int count, List<string> phases)
        {
            s_SceneView.Focus();
            Vector2 cursor = ViewportCentre();
            SendMouse(EventType.MouseDown, 0, cursor, Vector2.zero, EventModifiers.Alt);
            phases.Add(DescribeTrackballPhase());

            for (int i = 0; i < count; i++)
            {
                cursor += step;
                SendMouse(EventType.MouseDrag, 0, cursor, step, EventModifiers.Alt);
                phases.Add(DescribeTrackballPhase());
            }

            SendMouse(EventType.MouseUp, 0, cursor, Vector2.zero, EventModifiers.Alt);
        }

        /// <summary>2つの論理位置の距離をLogicalScalarで返します。</summary>
        private static bool TrySeparation(
            in LogicalPosition3 a, in LogicalPosition3 b, out LogicalScalar distance)
        {
            distance = LogicalScalar.Zero;
            return LogicalPosition3.TryDifference(a, b, out LogicalVector3 relative) &&
                LogicalVector3.TryLength(relative, out distance);
        }

        /// <summary>
        /// 表現可否の境界をまたぐ位置でAlt+左ドラッグし、ドラッグ中に経路が変わらないか(I5)を
        /// 検証します。
        /// </summary>
        /// <remarks>
        /// <para>
        /// <c>trackball-orbit</c> と <c>trackball-orbit-far</c> はどちらも境界から遠い位置で
        /// 回しているだけなので、<b>I5がPASSしてもそれは「境界をまたがなかった」ことしか
        /// 意味しません</b>。監査が挙げたもう一つの破れ方——ドラッグの最中に
        /// <c>|LogicalPivot| + cameraDistance</c> が <c>limit</c> を越えて
        /// <c>TryResolveNativeGizmoPivot</c> が失敗し始め、経路が Native から切り替わる——を
        /// 踏むにはここへ来る必要があります。
        /// </para>
        /// <para>
        /// 経路が変わる瞬間は RC-2（順写像と逆写像が別イベントの経路を見る1イベントの遅れ）が
        /// 顕在化する瞬間そのもので、ユーザーには視点のテレポートとして見えます。
        /// </para>
        /// <para>
        /// <b>本当に境界をまたいだかを必ず確認します。</b>またいでいないのに「経路は不変だった」と
        /// 報告するのは、落ちようのないテストで安全を主張することになります。境界までの余裕
        /// （<c>limit − (|LogicalPivot| + cameraDistance)</c>）をドラッグの前後で記録し、
        /// 符号が変わっていなければ判定せず失敗させます。
        /// </para>
        /// </remarks>
        private static void BuildTrackballOrbitBoundary()
        {
            AddHeader("[trackball-boundary] 表現可否の境界をまたぐ位置でAlt+左ドラッグする");

            var paths = new List<string>();
            var phases = new List<string>();
            var margins = new List<LogicalScalar>();
            bool enabled = false;
            bool restoreTrackball = true;
            bool hasBefore = false;
            bool hasAfter = false;
            float beforeSize = 0f;
            float afterSize = 0f;
            Vector2 beforeCentre = Vector2.zero;
            Vector2 afterCentre = Vector2.zero;
            LogicalPosition3 targetLogical = LogicalPosition3.Zero;

            Steps.Add(new Step
            {
                Act = () =>
                {
                    s_SceneView.size = TrackballOrbitViewSizeMetres;

                    // Scene View側のcameraDistanceだけは物理floatなので、境界でLogicalへ写します。
                    if (!TryResolveCameraPivotLimit(out LogicalScalar limit) ||
                        !LogicalScalar.TryFromFloat(
                            s_SceneView.cameraDistance, out LogicalScalar cameraDistance) ||
                        !LogicalScalar.TrySubtract(limit, cameraDistance, out LogicalScalar start) ||
                        start.IsNegative)
                    {
                        throw new InvalidOperationException(
                            "Cannot construct the logical trackball boundary start position.");
                    }

                    MoveTo(start);
                },
            });

            // 余裕を実測して位置を補正します。Logical空間の差分として補正するため、
            // 大きなカメラ座標でもfloatへ戻しません。
            for (int i = 0; i < 2; i++)
            {
                Steps.Add(new Step
                {
                    Act = () =>
                    {
                        if (!TryResolveBoundaryMargin(out LogicalScalar margin) ||
                            !SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                s_SceneView, out LogicalPosition3 cameraLogical) ||
                            !TryMagnitude(cameraLogical, out LogicalScalar current) ||
                            !LogicalScalar.TrySubtract(
                                margin, BoundaryTargetMarginMetres,
                                out LogicalScalar correction) ||
                            !LogicalScalar.TryAdd(
                                current, correction, out LogicalScalar corrected) ||
                            corrected.IsNegative)
                        {
                            return;
                        }

                        MoveTo(corrected);
                    },
                });
            }

            Steps.Add(new Step
            {
                Act = () =>
                {
                    OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                    if (state == null)
                    {
                        return;
                    }

                    restoreTrackball = OmniEditorSettings.instance.TrackballOrbitEnabled;
                    OmniEditorSettings.instance.TrackballOrbitEnabled = true;
                    EnableNavigatorForVerification();

                    s_RestoreSelection = Selection.activeGameObject;
                    s_HasRestoreSelection = true;
                    s_TempTarget = new GameObject("[Omni] Verification Orbit Target")
                    {
                        hideFlags = HideFlags.HideAndDontSave,
                    };

                    var logical = s_TempTarget.AddComponent<LogicalTransform>();
                    if (SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                            s_SceneView, out LogicalPosition3 cameraLogical))
                    {
                        Vector3 forward = s_SceneView.camera.transform.forward;
                        if (TryOffsetLogicalPosition(
                                cameraLogical, forward, TrackballTargetOffsetMetres, out LogicalVector3 targetPosition))
                        {
                            logical.LocalPosition = targetPosition;
                        }

                        logical.SyncUnityTransform();
                    }

                    Selection.activeGameObject = s_TempTarget;

                    s_RestoreObserverMode = state.UseGameCameraAsWarpCenter;
                    s_HasRestoreObserverMode = true;
                    state.UseGameCameraAsWarpCenter = true;
                    enabled = LogicalWarpCameraSelection.Resolve(state) != null;
                    if (!enabled)
                    {
                        state.UseGameCameraAsWarpCenter = s_RestoreObserverMode;
                    }
                },
                Sample = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    if (TryResolveBoundaryMargin(out LogicalScalar margin))
                    {
                        margins.Add(margin);
                    }

                    hasBefore = TryResolveOrbitTarget(out targetLogical) &&
                        TryMeasureApparentSize(
                            targetLogical, OrbitProbeRadiusFineMetres,
                            out beforeSize, out beforeCentre);
                },
            });

            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    s_SceneView.Focus();
                    Vector2 cursor = ViewportCentre();
                    SendMouse(EventType.MouseDown, 0, cursor, Vector2.zero, EventModifiers.Alt);
                    RecordOrbitState(paths, phases);

                    for (int i = 0; i < 10; i++)
                    {
                        var step = new Vector2(24.0f, 8.0f);
                        cursor += step;
                        SendMouse(EventType.MouseDrag, 0, cursor, step, EventModifiers.Alt);
                        RecordOrbitState(paths, phases);
                        if (TryResolveBoundaryMargin(out LogicalScalar margin))
                        {
                            margins.Add(margin);
                        }
                    }

                    SendMouse(EventType.MouseUp, 0, cursor, Vector2.zero, EventModifiers.Alt);
                    RecordOrbitState(paths, phases);
                    OmniEditorSettings.instance.TrackballOrbitEnabled = restoreTrackball;
                },
                Sample = () =>
                {
                    if (!enabled)
                    {
                        return;
                    }

                    if (TryResolveBoundaryMargin(out LogicalScalar margin))
                    {
                        margins.Add(margin);
                    }

                    hasAfter = TryMeasureApparentSize(
                        targetLogical, OrbitProbeRadiusFineMetres,
                        out afterSize, out afterCentre);
                },
            });

            Steps.Add(new Step
            {
                Sample = () =>
                {
                    if (!enabled)
                    {
                        Report.AppendLine(
                            "  SKIP: このシナリオでは有効な基準カメラを解決できませんでした。");
                        return;
                    }

                    Report.AppendLine($"  経路: {string.Join(", ", paths)}");
                    Report.AppendLine($"  Trackballの状態: {string.Join(", ", phases)}");

                    if (!phases.Exists(phase => phase.StartsWith("Omni Orbit:", StringComparison.Ordinal)))
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: Trackball Orbitドライバが一度も入力を掴みませんでした。");
                        return;
                    }

                    if (margins.Count < 2)
                    {
                        s_Failed = true;
                        Report.AppendLine("  FAIL: 境界までの余裕を観測できませんでした。");
                        return;
                    }

                    LogicalScalar minMargin = margins[0];
                    LogicalScalar maxMargin = margins[0];
                    for (int i = 1; i < margins.Count; i++)
                    {
                        if (margins[i] < minMargin)
                        {
                            minMargin = margins[i];
                        }

                        if (margins[i] > maxMargin)
                        {
                            maxMargin = margins[i];
                        }
                    }

                    Report.AppendLine(
                        $"  境界までの余裕: 最小={minMargin}m 最大={maxMargin}m " +
                        $"(負なら表現不能側)");

                    // 本当にまたいだかを確認します。またいでいないなら、このシナリオは
                    // I5について何も言えていません。
                    if (minMargin > LogicalScalar.Zero || maxMargin < LogicalScalar.Zero)
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: ドラッグ中に境界をまたぎませんでした。" +
                            "この結果はI5の検証になっていません（開始位置を調整してください）。");
                        return;
                    }

                    if (hasBefore && hasAfter &&
                        beforeSize >= MinimumApparentSizePixels &&
                        afterSize >= MinimumApparentSizePixels)
                    {
                        float ratio = beforeSize / afterSize;
                        float drift = (afterCentre - beforeCentre).magnitude;
                        Report.AppendLine(
                            $"  見かけの大きさ(RMS半径 r={OrbitProbeRadiusFineMetres}m): " +
                            $"前={beforeSize:G4}px 後={afterSize:G4}px → 比={ratio:G4}");
                        Report.AppendLine($"  対象の画面上のズレ: {drift:G4}px");
                    }
                    else
                    {
                        Report.AppendLine(
                            "  注意: 見かけの大きさを測れませんでした（絵の健全性は未確認）。");
                    }

                    var distinct = new HashSet<string>(paths);
                    if (distinct.Count <= 1)
                    {
                        Report.AppendLine(
                            $"  PASS(I5): 境界をまたいでも経路は {paths[0]} のままでした。");
                    }
                    else
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            $"  FAIL(I5): ドラッグ中に経路が変化しました（{string.Join(" → ", distinct)}）。" +
                            "順写像と逆写像が別の空間を見る瞬間があり、テレポートの原因になります。");
                    }
                },
            });
        }
        /// <summary>
        /// 表現可否の境界までの余裕を返します（負なら表現不能側）。
        /// </summary>
        /// <remarks>
        /// <c>TryResolveNativeGizmoPivot</c> が使う判定と同じ量
        /// <c>limit − (|LogicalPivot| + cameraDistance)</c> です。
        /// これを見ることで「本当に境界をまたいだのか」を確認できます。
        /// </remarks>
        private static bool TryResolveBoundaryMargin(out LogicalScalar margin)
        {
            margin = LogicalScalar.Zero;
            if (s_SceneView == null || s_SceneView.camera == null ||
                !SceneViewLogicalViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out SceneViewLogicalViewportController.ViewportStateSnapshot snapshot) ||
                !TryResolveCameraPivotLimit(out LogicalScalar limit) ||
                !TryMagnitude(snapshot.LogicalPivot, out LogicalScalar pivotMagnitude) ||
                !LogicalScalar.TryFromFloat(
                    s_SceneView.cameraDistance, out LogicalScalar offsetMagnitude) ||
                offsetMagnitude.IsNegative ||
                !LogicalScalar.TryAdd(
                    pivotMagnitude, offsetMagnitude, out LogicalScalar total))
            {
                return false;
            }

            return LogicalScalar.TrySubtract(limit, total, out margin);
        }

        /// <summary>
        /// オービット1手ぶんの、<b>描画に依存しない</b>状態だけを記録します。
        /// </summary>
        /// <remarks>
        /// これは<c>Act</c>の内側から同期的に呼ばれます。<c>PivotWritePath</c>と
        /// <c>TrackballOrbitPhase</c>はどちらもその場の状態なので同期取得で正しく読めますが、
        /// <b>投影やカメラ位置に依存する量をここで測ってはいけません</b>——サンプルの間に描画が
        /// 走らないため、前回描画時の行列とカメラ位置のまま固定された値が返ります。
        /// 距離や画面座標の測定はステップの<c>Sample</c>で行ってください。
        /// </remarks>
        private static void RecordOrbitState(List<string> paths, List<string> phases)
        {
            paths.Add(DescribePath());
            phases.Add(DescribeTrackballPhase());
        }

        private static void AppendRestoreStep()
        {
            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (s_HasRestoreNavigatorVisible)
                    {
                        OmniSceneNavigationGestureRouter.SetNavigatorOverlayVisible(
                            s_SceneView, s_RestoreNavigatorVisible);
                        s_HasRestoreNavigatorVisible = false;
                    }

                    if (s_HasRestoreObserverMode)
                    {
                        OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                        if (state != null)
                        {
                            state.UseGameCameraAsWarpCenter = s_RestoreObserverMode;
                        }

                        s_HasRestoreObserverMode = false;
                    }

                    if (s_HasRestoreSize)
                    {
                        s_SceneView.size = s_RestoreSize;
                        s_HasRestoreSize = false;
                    }

                    if (s_HasRestoreSelection)
                    {
                        Selection.activeGameObject = s_RestoreSelection;
                        s_HasRestoreSelection = false;
                    }

                    if (s_TempTarget != null)
                    {
                        UnityEngine.Object.DestroyImmediate(s_TempTarget);
                        s_TempTarget = null;
                    }

                    if (!s_HasRestorePosition)
                    {
                        return;
                    }

                    SceneViewLogicalViewportController.TryMoveLogicalCamera(
                        s_SceneView, s_RestorePosition, s_RestoreRotation);
                },
            });
        }

        private static void AddHeader(string text)
        {
            Steps.Add(new Step { Sample = () => Report.AppendLine(text) });
        }

        private static void Tick()
        {
            if (s_SceneView == null)
            {
                Finish(false, "Scene View was closed during verification.");
                return;
            }

            if (s_Index >= Steps.Count)
            {
                Finish(!s_Failed, Report.ToString());
                return;
            }

            Step step = Steps[s_Index];
            if (s_Settle == 0)
            {
                step.Act?.Invoke();
            }

            s_SceneView.Repaint();
            s_Settle++;
            if (s_Settle <= SettleFrames)
            {
                return;
            }

            step.Sample?.Invoke();
            s_Settle = 0;
            s_Index++;
        }

        private static void Finish(bool succeeded, string body)
        {
            EditorApplication.update -= Tick;
            s_Running = false;
            Action<bool, string> callback = s_OnComplete;
            s_OnComplete = null;
            s_SceneView = null;
            Steps.Clear();
            callback?.Invoke(succeeded, body);
        }

        /// <summary>
        /// 圧縮空間の差分吸収で許容する、期待値からの倍率の幅です。局所倍率は現在位置での
        /// 一次近似なので厳密には一致しません。素朴な逆写像との差は10桁以上あるため、
        /// この幅でも回帰は確実に捕まえられます。
        /// </summary>
        private const float ObserverDeltaToleranceRatio = 4.0f;

        private static bool TryResolveCameraPivotLimit(out LogicalScalar limit)
        {
            limit = LogicalScalar.Zero;
            return s_SceneView != null &&
                LogicalScalar.TryFromFloat(
                    SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(s_SceneView),
                    out limit);
        }

        private static bool TryScaleLogical(
            in LogicalScalar value, float factor, out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            return float.IsFinite(factor) &&
                LogicalScalar.TryFromFloat(factor, out LogicalScalar logicalFactor) &&
                LogicalScalar.TryMultiply(value, logicalFactor, out result);
        }

        private static LogicalScalar ResolveScaledCameraPivotLimit(float factor)
        {
            if (!TryResolveCameraPivotLimit(out LogicalScalar limit) ||
                !TryScaleLogical(limit, factor, out LogicalScalar result))
            {
                throw new InvalidOperationException(
                    "Cannot resolve a scaled logical camera pivot limit.");
            }

            return result;
        }
        private static bool TryAbsolute(in LogicalScalar value, out LogicalScalar result)
        {
            if (!value.IsNegative)
            {
                result = value;
                return true;
            }

            return LogicalScalar.TryNegate(value, out result);
        }

        private static bool TryAbsoluteDifference(
            in LogicalScalar left, in LogicalScalar right, out LogicalScalar result)
        {
            result = LogicalScalar.Zero;
            return LogicalScalar.TrySubtract(left, right, out LogicalScalar difference) &&
                TryAbsolute(difference, out result);
        }
        /// <summary>原点から指定距離だけ+X方向へ論理カメラを移動します。</summary>
        private static void MoveTo(in LogicalScalar distance)
        {
            var position = new LogicalPosition3(
                new LogicalVector3(distance, LogicalScalar.Zero, LogicalScalar.Zero));
            SceneViewLogicalViewportController.TryMoveLogicalCamera(
                s_SceneView, position, s_SceneView.rotation);
        }

        private static void SetRotation(Quaternion rotation)
        {
            if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    s_SceneView, out LogicalPosition3 current))
            {
                return;
            }

            SceneViewLogicalViewportController.TryMoveLogicalCamera(
                s_SceneView, current, rotation);
        }

        private static string DescribePath()
        {
            if (!SceneViewLogicalViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out SceneViewLogicalViewportController.ViewportStateSnapshot snapshot))
            {
                return "none";
            }

            return snapshot.PivotWritePath.ToString();
        }

        /// <summary>
        /// 監視器がラッチした不変条件の破れを報告し、<b>シナリオを失敗させます</b>。
        /// </summary>
        /// <remarks>
        /// 以前ここは<see cref="Report"/>へ文字列を足すだけで<c>s_Failed</c>を立てていませんでした。
        /// そのため、判定がこの関数しか無いシナリオ（idle / far-idle）は<b>破れがラッチされていても
        /// 必ずPASSを返していました</b>。「全シナリオPASS」が不変条件の成立を意味しない、という
        /// 検証系そのものの欠陥だったため、破れを検出したら失敗させる形へ直しています。
        /// </remarks>
        private static void SampleViolations(string label)
        {
            int kinds = OmniInvariantMonitor.ViolationKindCount;
            if (kinds <= 0)
            {
                // 「破れなし」だけでは、実際に評価して通ったのか、そもそも評価されなかったのかを
                // 区別できません。監視器はイベント種別や飛行中かどうかでSkipするため、
                // 沈黙は「安全」ではなく「見ていない」を意味しうるからです。実際に評価が
                // 走った件数を併記して、この報告が何を根拠にしているかを読めるようにします。
                int evaluated = 0;
                int skipped = 0;
                var skipReasons = new List<string>();
                foreach (OmniInvariantId id in Enum.GetValues(typeof(OmniInvariantId)))
                {
                    if (!OmniInvariantMonitor.TryGetLastResult(id, out OmniInvariantResult result))
                    {
                        continue;
                    }

                    if (result.Skipped)
                    {
                        skipped++;
                        skipReasons.Add($"{OmniInvariantMonitor.GetDisplayName(id)}({result.Detail})");
                        continue;
                    }

                    evaluated++;
                }

                Report.AppendLine(
                    $"  {label}: 不変条件の破れなし（実評価 {evaluated} 件 / スキップ {skipped} 件 / " +
                    $"全 {OmniInvariantMonitor.InvariantCount} 件）");
                if (skipReasons.Count > 0)
                {
                    Report.AppendLine($"    スキップ: {string.Join(", ", skipReasons)}");
                }

                if (evaluated <= 0)
                {
                    // 1件も評価されていないなら、このシナリオは不変条件について何も言えていません。
                    // 「破れなし」を成功として報告するのは誤りなので失敗させます。
                    s_Failed = true;
                    Report.AppendLine(
                        "    FAIL: 評価された不変条件が1件もありません。監視器が動いていないか、" +
                        "全条件がスキップされています。このシナリオの結果は根拠になりません。");
                }

                return;
            }

            s_Failed = true;
            Report.AppendLine($"  {label}: FAIL 破れ {kinds} 種類");
            foreach (OmniInvariantId id in Enum.GetValues(typeof(OmniInvariantId)))
            {
                if (!OmniInvariantMonitor.TryGetViolation(id, out OmniInvariantViolation violation))
                {
                    continue;
                }

                Report.AppendLine(
                    $"    {OmniInvariantMonitor.GetDisplayName(id)} x{violation.Count}: " +
                    violation.FirstDetail.Replace(Environment.NewLine, " ").Replace("\n", " "));
            }
        }

        /// <summary>
        /// 圧縮空間での<paramref name="panStep"/>の移動が、放射方向の局所倍率で割り戻された
        /// ときに論理空間で何メートルになるかを、カーブの数値微分から独立に求めます。
        /// </summary>
        /// <remarks>
        /// 本番の<c>TryResolveObserverModeLogicalDelta</c>を呼ぶと「自分自身と一致するか」を
        /// 見るだけの恒真な検査になるため、ここでは<see cref="RadialSettings.TryMapDistance"/>
        /// だけを使って期待値を組み立てます。
        /// </remarks>
        private static bool TryPredictObserverRadialDelta(
            float panStep,in LogicalScalar distance,out LogicalScalar predicted)
        {
            predicted=LogicalScalar.Zero;
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
            if (state == null || distance<=LogicalScalar.Zero||
                !LogicalScalar.TryFromFloat(1.0e-4f,out LogicalScalar relativeStep)||
                !LogicalScalar.TryFromFloat(1.0e-6f,out LogicalScalar minimumStep)||
                !LogicalScalar.TryMultiply(distance,relativeStep,out LogicalScalar h))
            {
                return false;
            }

            if(h<minimumStep)
            {
                h=minimumStep;
            }

            RadialSettings curve = LogicalWarpCameraSelection.ResolveEffectiveRadialCurve(state);
            LogicalScalar lower;
            if(!LogicalScalar.TrySubtract(distance,h,out lower)||lower.IsNegative)
            {
                lower=LogicalScalar.Zero;
            }

            if(!LogicalScalar.TryAdd(distance,h,out LogicalScalar upper)||
               !curve.TryMapDistance(lower,out float mappedLower)||
               !curve.TryMapDistance(upper,out float mappedUpper)||
               !LogicalScalar.TrySubtract(upper,lower,out LogicalScalar logicalSpan))
            {
                return false;
            }

            float mappedSpan=mappedUpper-mappedLower;
            float multiplier=panStep/mappedSpan;
            if (!(mappedSpan>0.0f)||!float.IsFinite(multiplier)||
                !LogicalScalar.TryFromFloat(multiplier,out LogicalScalar logicalMultiplier))
            {
                return false;
            }

            return LogicalScalar.TryMultiply(logicalSpan,logicalMultiplier,out predicted)&&
                predicted>LogicalScalar.Zero;
        }

        private static bool TryMagnitude(
            in LogicalPosition3 position,out LogicalScalar magnitude)
        {
            return LogicalVector3.TryLength(position.Value,out magnitude);
        }



        /// <summary>
        /// 論理位置へ、Unity方向ベクトル(float)をスカラー倍したオフセットを厳密に加算します。
        /// 途中で狭小化しないため、cameraLogicalが安全域外の巨大な値でも
        /// オフセット自体は正しく反映されます。
        /// </summary>
        private static bool TryOffsetLogicalPosition(
            in LogicalPosition3 origin, Vector3 direction, in LogicalScalar distance,
            out LogicalVector3 result)
        {
            result = origin.Value;
            if (!LogicalVector3.TryFromFloat3(
                    new float3(direction.x, direction.y, direction.z),
                    out LogicalVector3 logicalDirection) ||
                !LogicalVector3.TryScale(logicalDirection, distance, out LogicalVector3 offset))
            {
                return false;
            }

            return LogicalVector3.TryAdd(origin.Value, offset, out result);
        }
    }
}
