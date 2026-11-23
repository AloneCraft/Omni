using System;
using System.Globalization;
using System.Text;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// Scene View の比較表示（視点・変形前・変形後・対応点を結ぶ）の状態と、直近の描画の数を、自動操作から読み書きします。
    /// 受入テストで「表示されているはずの線や比較が、実際に描かれたか」を、画面の見た目ではなく数で確かめるためのものです。
    /// 値は直近の SceneGUI のものなので、設定を変えたあとは Scene View を 1 回描き直してから読みます。
    /// </summary>
    public static class OmniComparisonDisplayProbe
    {
        /// <summary>
        /// 直近に使った Scene View の比較表示の状態と、直近の描画の数を、1 行の文字列で返します。
        /// 呼ぶたびに Scene View の描き直しを頼むので、設定を変えた直後は 2 回呼んで後の値を使います。
        /// </summary>
        public static string Status()
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null)
            {
                return "comparison-status: outcome=Unavailable reason=no-scene-view";
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            view.Repaint();
            var text = new StringBuilder("comparison-status:");
            text.Append(" scene=").Append(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
            text.Append(" explore=").Append(state.ExploreFromSceneView ? "subjective" : "objective");
            text.Append(" radialSceneView=").Append(state.IsRadialSceneViewActive);
            text.Append(" standard=").Append(state.StandardDisplayMode);
            text.Append(" radial=").Append(state.RadialDisplayMode);
            text.Append(" connection=").Append(state.ConnectionWireEnabled);
            text.Append(" statsValid=").Append(Omni.Logical.LinearReferenceMeshRenderer.StatsValid);
            text.Append(" candidates=").Append(Omni.Logical.LinearReferenceMeshRenderer.CandidateCount);
            text.Append(" skipped=").Append(Omni.Logical.LinearReferenceMeshRenderer.SkippedCount);
            text.Append(" connectionVertices=").Append(Omni.Logical.LinearReferenceMeshRenderer.ConnectionVertexCount);
            text.Append(" standardProxies=").Append(Omni.Logical.LinearReferenceMeshRenderer.StandardProxyCount);
            text.Append(" vertexLimitExcluded=").Append(Omni.Logical.LinearReferenceMeshRenderer.VertexLimitExcluded.Count);
            int listed = 0;
            foreach (GameObject excluded in Omni.Logical.LinearReferenceMeshRenderer.VertexLimitExcluded)
            {
                if (excluded == null)
                {
                    continue;
                }

                text.Append(listed == 0 ? " [" : ",").Append(excluded.name);
                if (++listed >= 12)
                {
                    break;
                }
            }

            if (listed > 0)
            {
                text.Append(']');
            }

            Omni.Logical.SceneViewRenderContext context =
                Omni.Logical.SceneViewViewportController.GetLastRenderedContext(view.camera);
            text.Append(" suppressComparisonTargets=").Append(context.SuppressRadialComparisonTargets);
            // 外部描画経路（Earth2 の地表など）が変形前を描いた結果（前回の呼び出しの後の描画）。読んだら消すので、次の呼び出しは新しい描画の値になる。
            string standardReport = ExternalDrawPaths.LastStandardComparisonReport;
            text.Append(" externalStandard=").Append(string.IsNullOrEmpty(standardReport) ? "none" : standardReport);
            ExternalDrawPaths.ClearStandardComparisonReport();
            text.Append(" pivotDistance=").Append(view.cameraDistance.ToString("G4", CultureInfo.InvariantCulture));
            // 画面の中央にカーソルがあるときの、ホイールで近づく先（前回の Scene View の描画の中で求めた値）。
            // カーソル下の物を探す処理は Scene View の描画の中でしか動かないため、次の描画で 1 回求めておき、次の呼び出しで返す。
            text.Append(s_WheelReport ?? " wheelAnchor=pending");
            SceneView.duringSceneGui -= MeasureWheelAnchor;
            SceneView.duringSceneGui += MeasureWheelAnchor;
            view.Repaint();
            return FinishStatus(text);
        }

        private static string s_WheelReport;

        private static void MeasureWheelAnchor(SceneView view)
        {
            SceneView.duringSceneGui -= MeasureWheelAnchor;
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            var text = new StringBuilder();
            var center = new Vector2(view.position.width * 0.5f, view.position.height * 0.5f);
            if (Omni.Editor.SceneViewNavigation.OmniNavigationAnchorResolver.TryResolveWheel(
                    view, state, center, out Omni.Editor.SceneViewNavigation.OmniNavigationAnchor anchor, out _) &&
                Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view, out Omni.Logical.Position3 eye) &&
                anchor.Position.Value.X.TryToDouble(out double ax) && anchor.Position.Value.Y.TryToDouble(out double ay) &&
                anchor.Position.Value.Z.TryToDouble(out double az) &&
                eye.Value.X.TryToDouble(out double ex) && eye.Value.Y.TryToDouble(out double ey) && eye.Value.Z.TryToDouble(out double ez))
            {
                double distance = Math.Sqrt((ax - ex) * (ax - ex) + (ay - ey) * (ay - ey) + (az - ez) * (az - ez));
                float ratio = Omni.Editor.SceneViewNavigation.OmniNavigationMath.ResolveWheelApproachStepRatio(anchor.Source);
                text.Append(" wheelAnchor=").Append(anchor.Source)
                    .Append(" wheelTarget=").Append(anchor.Target != null ? anchor.Target.name : "none")
                    .Append(" eyeFromOrigin=").Append(Math.Sqrt(ex * ex + ey * ey + ez * ez).ToString("G7", CultureInfo.InvariantCulture))
                    .Append(" wheelAnchorDistance=").Append(distance.ToString("G4", CultureInfo.InvariantCulture))
                    .Append(" wheelStepMeters=").Append((distance * (1.0 - 1.0 / ratio)).ToString("G4", CultureInfo.InvariantCulture));
            }
            else
            {
                text.Append(" wheelAnchor=none");
            }

            s_WheelReport = text.ToString();
        }

        private static string FinishStatus(StringBuilder text)
        {
            // 前回の呼び出しから記録した、接続線を渡した対象ごとの画面上の線の長さ。次の描画からまた記録する。
            var lines = Omni.Logical.LinearReferenceMeshRenderer.EndConnectionDiagnostics();
            text.Append(" connectionTargets=").Append(lines.Count);
            if (lines.Count > 0)
            {
                text.Append(" [").Append(string.Join(",", lines)).Append(']');
            }

            Omni.Logical.LinearReferenceMeshRenderer.BeginConnectionDiagnostics();
            return text.ToString();
        }

        /// <summary>
        /// 受入: 客観・接続線ありで、視点を写像の中心から横へずらし、さらに左右へ向きを変えても、接続線が 1 つ以上の対象へ
        /// 配られ続けることを確かめます。2026-11-23 の見逃しの回帰の確認です（線を近い順に頂点の数で配る上限を写像の中心の近くで
        /// 使い切り、頂点の多い物を丸ごと外していたため EarthToMoon で線が 1 本も見えなかった。直した後も、CPU で見積もった
        /// 線の長さで絞ったため、向きを変えると見えている線まで消えた）。
        /// 既存の Scene View の撮影は重ね描きを写さないため、画像ではなく、線を配った対象の数で判定します。
        /// 終わったら、比較表示の設定と視点を元に戻します。
        /// </summary>
        public static void BeginConnectionVerification(Action<bool, string> completion)
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null)
            {
                completion(false, "verify-comparison-connection: outcome=Unavailable reason=no-scene-view");
                return;
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            bool explore = state.ExploreFromSceneView;
            OmniMeshDisplayMode standard = state.StandardDisplayMode, radial = state.RadialDisplayMode;
            bool connection = state.ConnectionWireEnabled;
            bool hadEye = Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view, out Omni.Logical.Position3 eye);
            Quaternion rotation = view.rotation;
            // 視点の段: 設定元カメラに合わせる（線は視線に沿って点になるが、配られてはいる）→ 横へずらす → 左へ 40 度 → 右へ 40 度（左から 80 度）。
            // 最初の段は、CPU で見積もった線の長さで配る対象を絞っていた版で 0 になった視点。
            string[] stages =
            {
                "explore=objective;standard=Shading;radial=Shading;connection=true;align=true",
                "move=300,200,600",
                "turn=-40",
                "turn=80",
            };
            var report = new StringBuilder();
            bool passed = true;
            int stage = -1, frames = 0;

            void Restore()
            {
                state.ExploreFromSceneView = explore;
                state.StandardDisplayMode = standard;
                state.RadialDisplayMode = radial;
                state.ConnectionWireEnabled = connection;
                if (hadEye)
                {
                    Omni.Logical.SceneViewViewportController.TryMoveCamera(view, eye, rotation);
                }

                view.Repaint();
            }

            void Tick()
            {
                view.Repaint();
                if (stage >= 0 && ++frames < 8)
                {
                    if (frames == 3)
                    {
                        Omni.Logical.LinearReferenceMeshRenderer.BeginConnectionDiagnostics();
                        ExternalDrawPaths.ClearStandardComparisonReport();
                    }

                    return;
                }

                if (stage >= 0)
                {
                    var lines = Omni.Logical.LinearReferenceMeshRenderer.EndConnectionDiagnostics();
                    int vertices = Omni.Logical.LinearReferenceMeshRenderer.ConnectionVertexCount;
                    // 外部描画経路（Earth2 の地表など）の線があるなら、その経路は変形前（Shading）も描いていなければならない
                    // （2026-11-23、Earth2 の地表に変形前も線も無かった）。
                    bool external = false;
                    for (int i = 0; i < lines.Count; i++)
                    {
                        external |= lines[i].Contains("(external,");
                    }

                    string standardReport = ExternalDrawPaths.LastStandardComparisonReport;
                    bool standardOk = !external ||
                        (!string.IsNullOrEmpty(standardReport) && !standardReport.Contains("(parts=0"));
                    bool ok = lines.Count > 0 && vertices > 0 && standardOk;
                    passed &= ok;
                    report.Append(" [").Append(stages[stage]).Append(": connectionTargets=").Append(lines.Count)
                        .Append(" connectionVertices=").Append(vertices)
                        .Append(" externalStandard=").Append(string.IsNullOrEmpty(standardReport) ? "none" : standardReport)
                        .Append(" first=").Append(lines.Count > 0 ? lines[0] : "none").Append(ok ? "" : " FAILED").Append(']');
                }

                if (++stage >= stages.Length)
                {
                    EditorApplication.update -= Tick;
                    Restore();
                    completion(passed, "verify-comparison-connection: outcome=" + (passed ? "Passed" : "Failed") +
                        " scene=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name + report);
                    return;
                }

                frames = 0;
                if (Apply(stages[stage]).Contains("Unavailable"))
                {
                    EditorApplication.update -= Tick;
                    Restore();
                    completion(false, "verify-comparison-connection: outcome=Unavailable reason=view-change-failed stage=" + stages[stage]);
                }
            }

            EditorApplication.update += Tick;
        }

        /// <summary>
        /// 直近に使った Scene View の比較表示を設定します。spec は「explore=objective;standard=Shading;radial=Shading;connection=true」の形で、書いた項目だけを変えます。
        /// </summary>
        public static string Apply(string spec)
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null)
            {
                return "comparison-set: outcome=Unavailable reason=no-scene-view";
            }

            OmniViewState state = OmniViewStateRegistry.GetOrCreate(view);
            foreach (string part in (spec ?? string.Empty).Split(';'))
            {
                string[] pair = part.Split('=');
                if (pair.Length != 2)
                {
                    continue;
                }

                string key = pair[0].Trim();
                string value = pair[1].Trim();
                switch (key)
                {
                    case "explore":
                        state.ExploreFromSceneView = value == "subjective";
                        break;
                    case "standard":
                        state.StandardDisplayMode = (OmniMeshDisplayMode)Enum.Parse(typeof(OmniMeshDisplayMode), value, true);
                        break;
                    case "radial":
                        state.RadialDisplayMode = (OmniMeshDisplayMode)Enum.Parse(typeof(OmniMeshDisplayMode), value, true);
                        break;
                    case "connection":
                        state.ConnectionWireEnabled = bool.Parse(value);
                        break;
                    case "align":
                        // align=true: Scene View の目と向きを設定元カメラへ合わせる（次の描画で反映）。
                        if (state.WarpCameraOverride == null)
                        {
                            return "comparison-set: outcome=Unavailable reason=no-source-camera";
                        }

                        state.PendingViewSync = bool.Parse(value);
                        break;
                    case "turn":
                    {
                        // turn=度: Scene View のカメラを、目の位置を保ったまま、上の軸のまわりに回す（正 = 右、負 = 左）。
                        float degrees = float.Parse(value, CultureInfo.InvariantCulture);
                        Quaternion turned = Quaternion.AngleAxis(degrees, view.rotation * Vector3.up) * view.rotation;
                        if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view, out Omni.Logical.Position3 at) ||
                            !Omni.Logical.SceneViewViewportController.TryMoveCamera(view, at, turned))
                        {
                            return "comparison-set: outcome=Unavailable reason=turn-failed";
                        }

                        break;
                    }
                    case "move":
                    {
                        // move=右,上,後ろ(m): Scene View のカメラを、向きを保ったまま、カメラの向きの軸で動かす（変形の中心から視点をずらして接続線を見るため）。
                        string[] v = value.Split(',');
                        var local = new Vector3(
                            float.Parse(v[0], CultureInfo.InvariantCulture),
                            float.Parse(v[1], CultureInfo.InvariantCulture),
                            -float.Parse(v[2], CultureInfo.InvariantCulture));
                        Quaternion rotation = view.rotation;
                        if (!Omni.Logical.SceneViewViewportController.TryGetCameraPosition(view, out Omni.Logical.Position3 eye) ||
                            !Omni.Logical.SceneViewViewportController.TryAddUnityDelta(eye, rotation * local, out Omni.Logical.Position3 moved) ||
                            !Omni.Logical.SceneViewViewportController.TryMoveCamera(view, moved, rotation))
                        {
                            return "comparison-set: outcome=Unavailable reason=move-failed";
                        }

                        break;
                    }
                    default:
                        throw new ArgumentException("comparison-set の知らない項目: " + key);
                }
            }

            view.Repaint();
            return "comparison-set: outcome=Applied " + spec;
        }
    }
}
