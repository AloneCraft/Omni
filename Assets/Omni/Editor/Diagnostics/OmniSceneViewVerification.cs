using System;
using System.Collections.Generic;
using System.Globalization;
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
        private const double TeleportRelativeTolerance = 1.0e-3;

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
            s_TempTarget = null;
            s_HasRestorePosition = SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                sceneView, out s_RestorePosition);
            s_RestoreRotation = sceneView.rotation;

            Report.AppendLine(
                $"scenario={scenario} virtualViewport=" +
                $"{SceneViewLogicalViewportController.UsesVirtualViewport(sceneView)} " +
                $"limit={SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(sceneView):G6} " +
                $"cameraDistance={sceneView.cameraDistance:G6}");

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
                case "trackball-reversible-near":
                {
                    BuildTrackballReversibility(TrackballOrbitNearDistanceMetres);
                    break;
                }
                case "trackball-reversible":
                {
                    BuildTrackballReversibility(
                        SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(
                            s_SceneView) * 1.5);
                    break;
                }
                case "trackball-orbit-far":
                {
                    BuildTrackballOrbit(
                        SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(
                            s_SceneView) * 1.5);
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
                    BuildTrackballOrbit(
                        SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(
                            s_SceneView) * 1.5);
                    BuildTrackballReversibility(
                        SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(
                            s_SceneView) * 1.5);
                    break;
                }
                default:
                {
                    throw new InvalidOperationException(
                        $"Unknown scenario '{scenario}'. Use idle | far-idle | orbit-boundary | " +
                        "teleport-sweep | absorb-cross | observer-absorb | trackball-orbit | " +
                        "trackball-orbit-far | trackball-reversible | all.");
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
            const double distance = 1.2e7;
            AddHeader($"[far-idle] 原点距離 {distance:G3} m で静止");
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
            double limit = SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(s_SceneView);
            double distance = limit * 0.7;
            AddHeader($"[orbit-boundary] 原点距離 {distance:G6} m でカメラを一周");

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
            double limit = SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(s_SceneView);
            AddHeader($"[teleport-sweep] 原点距離 {limit * 0.4:G6} → {limit * 1.6:G6} m を掃引");

            var jumps = new List<string>();
            var paths = new List<string>();

            for (int i = 0; i <= 20; i++)
            {
                double distance = limit * (0.4 + 0.06 * i);
                Steps.Add(new Step
                {
                    Act = () => MoveTo(distance),
                    Sample = () =>
                    {
                        paths.Add(DescribePath());
                        if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                s_SceneView, out LogicalPosition3 actual))
                        {
                            jumps.Add($"{distance:G6}:読み取り不可");
                            return;
                        }

                        double actualDistance = Magnitude(actual);
                        double error = Math.Abs(actualDistance - distance);
                        double tolerance = Math.Max(1.0, distance * TeleportRelativeTolerance);
                        if (error > tolerance)
                        {
                            jumps.Add(
                                $"要求={distance:G6} 実際={actualDistance:G6} 差={error:G4}");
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
            double limit = SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(s_SceneView);
            const float panStep = 500.0f;
            AddHeader(
                $"[absorb-cross] 境界({limit:G6} m)をまたぎながら pivot を {panStep} m ずつ動かす");

            var losses = new List<string>();
            var paths = new List<string>();
            double before = 0.0;

            // 境界の手前から、pan相当の移動を繰り返して境界を越える。
            Steps.Add(new Step { Act = () => MoveTo(limit * 0.995) });

            for (int i = 0; i < 24; i++)
            {
                Steps.Add(new Step
                {
                    Act = () =>
                    {
                        if (SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                s_SceneView, out LogicalPosition3 current))
                        {
                            before = Magnitude(current);
                        }

                        // Unity純正のDoViewTool/Panがやるのと同じ、生のpivot書き込み。
                        s_SceneView.pivot += new Vector3(panStep, 0.0f, 0.0f);
                    },
                    Sample = () =>
                    {
                        paths.Add(DescribePath());
                        if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                                s_SceneView, out LogicalPosition3 actual))
                        {
                            losses.Add("読み取り不可");
                            return;
                        }

                        double moved = Magnitude(actual) - before;

                        // 期待は panStep 前後。0なら入力が捨てられ、桁違いなら誤った空間で
                        // 解釈されている（＝テレポート）。
                        if (Math.Abs(moved - panStep) > panStep * 0.5)
                        {
                            losses.Add(
                                $"経路={paths[paths.Count - 1]} 期待={panStep:G4} 実際={moved:G4}");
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
            double before = 0.0;

            double limit = SceneViewLogicalViewportController.ResolveCameraPivotFloatLimit(s_SceneView);

            // ObserverWarpedは「素の変換(Native)が失敗したとき」にだけ選ばれる経路なので、
            // 表現可否の境界より外へ出ておかないとこの経路を一度も通りません。
            Steps.Add(new Step { Act = () => MoveTo(limit * 1.5) });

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
                            before = Magnitude(current);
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

                        double moved = Magnitude(actual) - before;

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
                        if (!double.IsFinite(moved))
                        {
                            problems.Add($"経路={paths[paths.Count - 1]} 論理移動量が非有限");
                            return;
                        }

                        if (!TryPredictObserverRadialDelta(panStep, before, out double predicted))
                        {
                            problems.Add($"経路={paths[paths.Count - 1]} 期待値を求められない");
                            return;
                        }

                        double ratio = Math.Abs(moved) / predicted;
                        if (!double.IsFinite(ratio) || ratio > ObserverDeltaToleranceRatio ||
                            ratio < 1.0 / ObserverDeltaToleranceRatio)
                        {
                            problems.Add(
                                $"経路={paths[paths.Count - 1]} 論理移動量={moved:G6} " +
                                $"期待={predicted:G6} 比={ratio:G4}");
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
        private const double TrackballOrbitNearDistanceMetres = 1000.0;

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

        /// <summary>Trackball Orbitドライバの現在の状態を返します。</summary>
        private static string DescribeTrackballPhase()
        {
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
            if (state == null)
            {
                return "none";
            }

            return state.TrackballOrbitPhase.ToString();
        }

        /// <summary>
        /// Trackballが実際に使う対象までの、カメラからの論理距離を返します。
        /// </summary>
        /// <remarks>
        /// 対象の解決はドライバと同じ<c>TryResolveTrackballTarget</c>を使い、
        /// 検証側で別の基準を作らないようにします。
        /// </remarks>
        private static bool TryResolveOrbitDistance(out double distance)
        {
            distance = 0.0;
            if (!SceneViewLogicalViewportController.TryGetViewportStateSnapshot(
                    s_SceneView,
                    out SceneViewLogicalViewportController.ViewportStateSnapshot snapshot) ||
                !SceneViewLogicalViewportController.TryResolveTrackballTarget(
                    s_SceneView, in snapshot.LogicalPivot, out LogicalPosition3 target,
                    out Vector2 _, out Vector3 _, out TrackballOrbitTargetMode _) ||
                !SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    s_SceneView, out LogicalPosition3 camera) ||
                !LogicalPosition3.TryDifference(camera, target, out LogicalVector3 relative))
            {
                return false;
            }

            distance = math.length(new double3(
                relative.X.ToDouble(), relative.Y.ToDouble(), relative.Z.ToDouble()));
            return double.IsFinite(distance);
        }

        /// <summary>
        /// Alt+左ドラッグでTrackball Orbitを実際に駆動し、経路の固定(I5)と
        /// 論理距離の保存(I4)を観測します。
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
        /// ドライバが実際に掴んだかどうかを必ず確認します。Unity標準Orbitが処理しただけでも
        /// 「経路は不変・距離も不変」という同じ出力になるため、これが無いと沈黙をPASSと
        /// 読むことになります。
        /// </para>
        /// </remarks>
        private static void BuildTrackballOrbit(double distanceFromOrigin)
        {
            // ワープ中心から十分離れた位置でも掃きます。監査が予測したI4の破れは対数域でのみ
            // 現れるため、線形域だけを見て「PASS」と報告すると、落ちようのないテストで
            // 安全を主張することになります。
            bool far = distanceFromOrigin > TrackballOrbitNearDistanceMetres;
            double start = far ? distanceFromOrigin : TrackballOrbitNearDistanceMetres;
            AddHeader(
                far
                    ? $"[trackball-orbit-far] 原点距離 {start:G3} m でAlt+左ドラッグを駆動する"
                    : $"[trackball-orbit] 原点距離 {start:G3} m でAlt+左ドラッグを駆動する");

            var paths = new List<string>();
            var distances = new List<double>();
            var phases = new List<string>();
            var sends = new List<string>();
            bool enabled = false;
            bool restoreTrackball = true;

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

                    restoreTrackball = OmniEditorSettings.instance.TrackballOrbitEnabled;
                    OmniEditorSettings.instance.TrackballOrbitEnabled = true;

                    // 対象はシーンの中身に依存させたくないので一時オブジェクトを作ります。
                    // HideAndDontSaveなのでシーンをdirtyにしません。論理座標で置くのが要点で、
                    // 素のUnity Transformだけで置くと遠方では対象の論理位置が原点付近になり、
                    // TryResolveTrackballTargetがpivotフォールバックへ落ちて、I4が壊れると
                    // 予測されたActiveSelection分岐を一度も通らないまま「PASS」になります。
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
                        logical.LogicalLocalPosition =
                            ToDouble3(cameraLogical) +
                            (new double3(forward.x, forward.y, forward.z) * 50.0);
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

                    // IMGUIのイベント処理はウィンドウのGUIコンテキスト上で動くため、
                    // 先にフォーカスを通します。
                    s_SceneView.Focus();
                    Vector2 cursor = ViewportCentre();

                    bool downUsed = SendMouse(
                        EventType.MouseDown, 0, cursor, Vector2.zero, EventModifiers.Alt);
                    sends.Add(DescribeSend("down", downUsed, GUIUtility.hotControl));
                    RecordOrbitSample(paths, phases, distances);

                    for (int i = 0; i < 6; i++)
                    {
                        var step = new Vector2(12.0f, 4.0f);
                        cursor += step;
                        bool dragUsed = SendMouse(
                            EventType.MouseDrag, 0, cursor, step, EventModifiers.Alt);
                        sends.Add(DescribeSend("drag", dragUsed, GUIUtility.hotControl));
                        RecordOrbitSample(paths, phases, distances);
                    }

                    bool upUsed = SendMouse(
                        EventType.MouseUp, 0, cursor, Vector2.zero, EventModifiers.Alt);
                    sends.Add(DescribeSend("up", upUsed, GUIUtility.hotControl));
                    RecordOrbitSample(paths, phases, distances);

                    OmniEditorSettings.instance.TrackballOrbitEnabled = restoreTrackball;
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

                    // ドライバが一度も掴んでいないなら、この結果はTrackballについて何も
                    // 言えていません。Unity標準Orbitが処理しただけでも同じ出力になります。
                    if (!phases.Exists(phase => phase != "Idle"))
                    {
                        s_Failed = true;
                        Report.AppendLine(
                            "  FAIL: Trackball Orbitドライバが一度も入力を掴みませんでした。" +
                            "この結果はTrackballの検証になっていません。");
                        return;
                    }

                    if (distances.Count >= 2)
                    {
                        double first = distances[0];
                        double last = distances[distances.Count - 1];
                        double ratio = first > 0.0 ? last / first : double.NaN;
                        Report.AppendLine(
                            $"  カメラ⇔対象の論理距離: 開始={first:G6}m 終了={last:G6}m 比={ratio:G4}");

                        // オービットは対象を中心に回す操作なので論理距離は保存されるべきです。
                        // 見たいのは数%の誤差ではなく、桁で変わっていないかどうかです。
                        if (!double.IsFinite(ratio) || ratio > 1.25 || ratio < 0.8)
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
                    }
                    else
                    {
                        s_Failed = true;
                        Report.AppendLine("  FAIL: 論理距離を一度も観測できませんでした。");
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
        private static void BuildTrackballReversibility(double distanceFromOrigin)
        {
            AddHeader(
                $"[trackball-reversible] 原点距離 {distanceFromOrigin:G3} m で往復オービットする");

            var phases = new List<string>();
            var notes = new List<string>();
            bool enabled = false;
            bool restoreTrackball = true;
            bool hasStart = false;
            LogicalPosition3 startCamera = LogicalPosition3.Zero;
            Quaternion startRotationForCheck = Quaternion.identity;

            Steps.Add(new Step { Act = () => MoveTo(distanceFromOrigin) });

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
                        logical.LogicalLocalPosition =
                            ToDouble3(cameraLogical) +
                            (new double3(forward.x, forward.y, forward.z) * 50.0);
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
                    // 回転が0ならこのシナリオは可逆性について何も言えていません。
                    notes.Add(
                        $"往路の回転量={Quaternion.Angle(startRotation, s_SceneView.rotation):G4}度");

                    if (SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                            s_SceneView, out LogicalPosition3 afterOutward) && hasStart)
                    {
                        notes.Add($"往路後の移動量={Separation(startCamera, afterOutward):G6}m");
                    }

                    // 同じ量だけ逆向きへ戻す。ドライバはドラッグ開始状態から毎回絶対計算するので、
                    // 2回目のドラッグは1回目の終了状態を新しい開始状態として始まります。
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

                    if (!phases.Exists(phase => phase != "Idle"))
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
                            s_SceneView, out LogicalPosition3 endCamera))
                    {
                        s_Failed = true;
                        Report.AppendLine("  FAIL: 論理カメラ位置を観測できませんでした。");
                        return;
                    }

                    double drift = Separation(startCamera, endCamera);
                    Report.AppendLine($"  往復後の開始位置からのズレ={drift:G6}m");

                    // 戻りのドラッグが厳密な逆回転になっている保証はありません。正味の回転が
                    // 残っていれば、位置が戻らないのは当然であり、このテストは可逆性について
                    // 何も言えていません。判定の前に必ず確認します。
                    double netRotation = Quaternion.Angle(startRotationForCheck, s_SceneView.rotation);
                    Report.AppendLine($"  往復後の正味の回転量={netRotation:G4}度");
                    if (netRotation > 0.5)
                    {
                        Report.AppendLine(
                            "  SKIP: 戻りのドラッグが厳密な逆回転になっていないため、" +
                            "このシナリオでは可逆性を判定できません。");
                        return;
                    }

                    // 対象までは50mなので、その1%を許容にします。往復で戻れないなら
                    // オービットを繰り返すたびに視点が流されることになります。
                    if (!double.IsFinite(drift) || drift > 0.5)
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

        /// <summary>2つの論理位置の距離を返します。求められなければNaNを返します。</summary>
        private static double Separation(in LogicalPosition3 a, in LogicalPosition3 b)
        {
            if (!LogicalPosition3.TryDifference(a, b, out LogicalVector3 relative))
            {
                return double.NaN;
            }

            return math.length(new double3(
                relative.X.ToDouble(), relative.Y.ToDouble(), relative.Z.ToDouble()));
        }

        /// <summary>オービット1手ぶんの観測値を記録します。</summary>
        private static void RecordOrbitSample(
            List<string> paths, List<string> phases, List<double> distances)
        {
            paths.Add(DescribePath());
            phases.Add(DescribeTrackballPhase());
            if (TryResolveOrbitDistance(out double distance))
            {
                distances.Add(distance);
            }
        }

        private static void AppendRestoreStep()
        {
            Steps.Add(new Step
            {
                Act = () =>
                {
                    if (s_HasRestoreObserverMode)
                    {
                        OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
                        if (state != null)
                        {
                            state.UseGameCameraAsWarpCenter = s_RestoreObserverMode;
                        }

                        s_HasRestoreObserverMode = false;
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
                        s_SceneView, ToDouble3(s_RestorePosition), s_RestoreRotation);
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

        /// <summary>原点から指定距離だけ+X方向へ論理カメラを移動します。</summary>
        /// <summary>
        /// 圧縮空間の差分吸収で許容する、期待値からの倍率の幅です。局所倍率は現在位置での
        /// 一次近似なので厳密には一致しません。素朴な逆写像との差は10桁以上あるため、
        /// この幅でも回帰は確実に捕まえられます。
        /// </summary>
        private const double ObserverDeltaToleranceRatio = 4.0;

        private static void MoveTo(double distance)
        {
            SceneViewLogicalViewportController.TryMoveLogicalCamera(
                s_SceneView, new double3(distance, 0.0, 0.0), s_SceneView.rotation);
        }

        private static void SetRotation(Quaternion rotation)
        {
            if (!SceneViewLogicalViewportController.TryGetLogicalCameraPosition(
                    s_SceneView, out LogicalPosition3 current))
            {
                return;
            }

            SceneViewLogicalViewportController.TryMoveLogicalCamera(
                s_SceneView, ToDouble3(current), rotation);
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
            double panStep, double distance, out double predicted)
        {
            predicted = 0.0;
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(s_SceneView);
            if (state == null || !double.IsFinite(distance) || distance <= 0.0)
            {
                return false;
            }

            RadialSettings curve = LogicalWarpCameraSelection.ResolveEffectiveRadialCurve(state);
            double h = Math.Max(distance * 1.0e-4, 1.0e-6);
            double lower = Math.Max(distance - h, 0.0);
            double upper = distance + h;
            if (!curve.TryMapDistance(lower, out double mappedLower) ||
                !curve.TryMapDistance(upper, out double mappedUpper))
            {
                return false;
            }

            double slope = (mappedUpper - mappedLower) / (upper - lower);
            if (!double.IsFinite(slope) || slope <= 0.0)
            {
                return false;
            }

            predicted = panStep / slope;
            return double.IsFinite(predicted) && predicted > 0.0;
        }

        private static double Magnitude(in LogicalPosition3 position)
        {
            double3 value = ToDouble3(position) - LogicalFloatOrigin.Origin;
            return math.length(value);
        }

        private static double3 ToDouble3(in LogicalPosition3 position)
        {
            return new double3(
                position.Value.X.ToDouble(),
                position.Value.Y.ToDouble(),
                position.Value.Z.ToDouble());
        }
    }
}
