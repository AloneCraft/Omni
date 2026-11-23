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
        /// 受入: 客観・接続線ありで、視点を変形の中心から横へずらしたとき、接続線が画面で見える長さ（1 画素以上）で、
        /// 1 つ以上の対象へ配られることを確かめます。2026-11-23 に、線を近い順に配る上限を変形の中心の近く（線の長さ 0）で
        /// 使い切り、頂点の多い物を丸ごと外していたため、EarthToMoon で線が 1 本も見えなかった見逃しの回帰の確認です。
        /// 既存の Scene View の撮影は重ね描きを写さないため、画像ではなく、線を配った対象と画面上の長さの数で判定します。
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
            string moved = Apply("explore=objective;standard=Shading;radial=Shading;connection=true;move=300,200,600");
            int frames = 0;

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
                frames++;
                if (frames == 3)
                {
                    Omni.Logical.LinearReferenceMeshRenderer.BeginConnectionDiagnostics();
                    return;
                }

                if (frames < 8)
                {
                    return;
                }

                EditorApplication.update -= Tick;
                var lines = Omni.Logical.LinearReferenceMeshRenderer.EndConnectionDiagnostics();
                int connectionVertices = Omni.Logical.LinearReferenceMeshRenderer.ConnectionVertexCount;
                Restore();
                if (moved.Contains("Unavailable"))
                {
                    completion(false, "verify-comparison-connection: outcome=Unavailable reason=move-failed");
                    return;
                }

                int shortLines = 0;
                foreach (string line in lines)
                {
                    int at = line.IndexOf("maxPx=", StringComparison.Ordinal);
                    int end = at >= 0 ? line.IndexOf(',', at) : -1;
                    if (at < 0 || end < 0 ||
                        !float.TryParse(line.Substring(at + 6, end - at - 6), NumberStyles.Float, CultureInfo.InvariantCulture, out float px) ||
                        px < 1f)
                    {
                        shortLines++;
                    }
                }

                bool passed = lines.Count > 0 && shortLines == 0 && connectionVertices > 0;
                completion(passed, string.Format(CultureInfo.InvariantCulture,
                    "verify-comparison-connection: outcome={0} scene={1} connectionTargets={2} shortLines={3} connectionVertices={4} first={5}",
                    passed ? "Passed" : "Failed",
                    UnityEngine.SceneManagement.SceneManager.GetActiveScene().name,
                    lines.Count, shortLines, connectionVertices, lines.Count > 0 ? lines[0] : "none"));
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
