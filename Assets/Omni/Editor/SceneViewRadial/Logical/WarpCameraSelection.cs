using Omni.Editor.SceneViewRadial;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Editor.State;
using Omni.Localization;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.SceneViewRadial", sourceAssembly: null, sourceClassName: "LogicalWarpCameraSelection")]
    /// <summary>
    /// 「この Scene View はどのカメラを基準に対数ワープするのか」を解決する唯一の場所です。
    /// 基準の情報は<see cref="OmniViewState.UseGameCameraAsWarpCenter"/>と
    /// <see cref="OmniViewState.WarpCameraOverride"/>の2つに分かれているため、
    /// 実効カメラを求める経路はこの型の<see cref="Resolve"/>だけに限定します。
    /// </summary>
    public static class WarpCameraSelection
    {
        /// <summary>
        /// ドロップダウンで「Scene View カメラ自身が中心」を表す表示名です。
        /// ワープの有無自体はOmniオーバーレイの表示/非表示で決まります
        /// （非表示＝Unity標準描画。<see cref="RadialGlobalEditorDriver"/>参照）。
        /// </summary>
        public static string SceneViewRadialChoiceLabel => OmniL10n.Tr("Scene View (Radial)");

        private static readonly List<Camera> s_Candidates = new();

        /// <summary>指定した Scene View の実効ワープ中心カメラを返します。</summary>
        /// <returns>基準カメラ。Scene View カメラ自身が中心のとき、および候補が1台も無いときは<c>null</c>。</returns>
        public static Camera Resolve(OmniViewState state)
        {
            if (state == null || !state.UseGameCameraAsWarpCenter)
            {
                return null;
            }

            Omni.Logical.ActiveCameraResolver.GetRankedCandidates(s_Candidates);
            try
            {
                Camera overrideCamera = state.WarpCameraOverride;

                // BuildChoices の一覧（＝この s_Candidates）に実在するものだけを採用する。
                // IsSelectableWarpCamera 単体の判定だけでは Camera.allCameras の実際の
                // 含有条件（非アクティブなシーン・Prefab Stage 分離シーン等）を反映できず、
                // 「単体では有効に見えるが一覧には出てこない」カメラを誤って採用し、
                // オーバーレイの基準カメラ表示が「（一覧外）」になっていた。
                if (IsSelectableWarpCamera(overrideCamera) && s_Candidates.Contains(overrideCamera))
                {
                    return overrideCamera;
                }

                for (int i = 0; i < s_Candidates.Count; i++)
                {
                    if (IsSelectableWarpCamera(s_Candidates[i]))
                    {
                        return s_Candidates[i];
                    }
                }

                return null;
            }
            finally
            {
                s_Candidates.Clear();
            }
        }

        /// <summary>このカメラを「基準カメラ」として選べるかを返します。</summary>
        public static bool IsSelectableWarpCamera(Camera camera)
        {
            return camera != null &&
                   Omni.Logical.ActiveCameraResolver.IsCandidate(camera) &&
                   camera.TryGetComponent(out RadialCamera driver) &&
                   driver.enabled;
        }

        /// <summary>
        /// 指定した Scene View の実効ワープ中心カメラに付いている<see cref="RadialCamera"/>を返します。
        /// </summary>
        public static RadialCamera ResolveRadialCamera(OmniViewState state)
        {
            Camera camera = Resolve(state);
            if (camera == null || !camera.TryGetComponent(out RadialCamera driver))
            {
                return null;
            }

            return driver.enabled ? driver : null;
        }

        /// <summary>「基準カメラ」ドロップダウンの選択肢を組み立てます。</summary>
        /// <param name="choices">表示名の格納先。呼び出し時にクリアされます。</param>
        /// <param name="cameras">
        /// 表示名と同じ並びのカメラ。先頭1つは Scene View カメラ自身を表す<c>null</c>です。
        /// </param>
        public static void BuildChoices(List<string> choices, List<Camera> cameras)
        {
            if (choices == null || cameras == null)
            {
                return;
            }

            choices.Clear();
            cameras.Clear();

            choices.Add(SceneViewRadialChoiceLabel);
            cameras.Add(null);

            Omni.Logical.ActiveCameraResolver.GetRankedCandidates(s_Candidates);
            SortByHierarchyOrder(s_Candidates);
            for (int i = 0; i < s_Candidates.Count; i++)
            {
                Camera camera = s_Candidates[i];
                if (!IsSelectableWarpCamera(camera))
                {
                    continue;
                }

                choices.Add($"({(int)camera.depth}),{camera.name}");
                cameras.Add(camera);
            }

            s_Candidates.Clear();
        }

        /// <summary>
        /// ドロップダウン表示専用の並び替えです。<see cref="GetRankedCandidates"/>のdepth降順は
        /// 実際の描画優先順位（<see cref="Resolve"/>・<see cref="ResolveSceneViewCurve"/>が使う）を
        /// 表すためのものでHierarchy上の見た目とは無関係なため、表示だけをHierarchy展開順
        /// （兄弟インデックスを根まで辿った辞書式比較）へ並べ替えます。
        /// </summary>
        private static void SortByHierarchyOrder(List<Camera> cameras)
        {
            cameras.Sort((a, b) => CompareHierarchyOrder(a.transform, b.transform));
        }

        private static int CompareHierarchyOrder(global::UnityEngine.Transform a, global::UnityEngine.Transform b)
        {
            List<int> pathA = GetSiblingPath(a);
            List<int> pathB = GetSiblingPath(b);
            int count = Mathf.Min(pathA.Count, pathB.Count);
            for (int i = 0; i < count; i++)
            {
                if (pathA[i] != pathB[i])
                {
                    return pathA[i] - pathB[i];
                }
            }

            return pathA.Count - pathB.Count;
        }

        private static List<int> GetSiblingPath(global::UnityEngine.Transform t)
        {
            var path = new List<int>();
            for (global::UnityEngine.Transform cur = t; cur != null; cur = cur.parent)
            {
                path.Insert(0, cur.GetSiblingIndex());
            }

            return path;
        }

        /// <summary>
        /// Scene View カメラ自身が中心のとき（<see cref="OmniViewState.UseGameCameraAsWarpCenter"/> が
        /// false）に実際に使うカーブを解決します。優先度1位カメラ（<see cref="Omni.Logical.ActiveCameraResolver"/>）に
        /// 有効な<see cref="RadialCamera"/>があればそのカーブ、無ければ
        /// <see cref="OmniEditorSettings.DefaultRadialSettings"/>にフォールバックします。
        /// <para>
        /// 実描画（RadialGlobalEditorDriver）・グリッド（旧OmniGridRenderer、削除済み）・
        /// ステータス表示（OmniSceneOverlay）の3箇所がそれぞれ別にこの判定を持っていたため、
        /// カーブが食い違っていました。自己中心モードのカーブ解決はこのメソッドだけに
        /// 限定してください。
        /// </para>
        /// </summary>
        public static RadialSettings ResolveSceneViewCurve(OmniViewState state)
        {
            Camera priority = Omni.Logical.ActiveCameraResolver.Resolve();
            if (priority != null && priority.TryGetComponent(out RadialCamera driver) && driver.enabled)
            {
                return RadialSettings.FromDriver(driver);
            }

            return OmniEditorSettings.instance.DefaultRadialSettings;
        }

        /// <summary>
        /// Scene Viewが実際に使うRadial中心を解決します。
        /// 基準カメラ選択時はそのLogical位置を優先し、未装備時はUnityのfloat位置を
        /// Logicalへ無損失で取り込みます。基準カメラ未選択時だけ凍結コンテキストを使います。
        /// </summary>
        public static bool TryResolveEffectiveRadialCenter(
            OmniViewState state,
            SceneView sceneView,
            in Omni.Logical.SceneViewRenderContext context,
            out Omni.Logical.Position3 center)
        {
            center=Omni.Logical.Position3.Zero;
            Camera selected=Resolve(state);
            if(selected!=null)
            {
                if(selected.TryGetComponent(out Omni.Logical.Transform logical)&&
                    logical.TryGetWorld(
                        out center,out Omni.Logical.Quaternion _,out Omni.Logical.Scalar _))
                {
                    return true;
                }

                global::UnityEngine.Vector3 unityPosition=selected.transform.position;
                return Omni.Logical.Position3.TryFromFloat3(
                    new float3(unityPosition.x,unityPosition.y,unityPosition.z),out center);
            }

            if(sceneView==null||sceneView.camera==null)
            {
                return false;
            }

            if(context.TryGetCameraPosition(
                    sceneView.camera.transform,out center))
            {
                return true;
            }

            global::UnityEngine.Vector3 fallback=sceneView.camera.transform.position;
            return Omni.Logical.Position3.TryFromFloat3(
                new float3(fallback.x,fallback.y,fallback.z),out center);
        }

        /// <summary>Scene Viewの実効Radialカーブを基準カメラと同じ設定で返します。</summary>
        public static RadialSettings ResolveEffectiveRadialCurve(OmniViewState state)
        {
            Camera selected=Resolve(state);
            if(selected!=null&&selected.TryGetComponent(out RadialCamera driver)&&driver.enabled)
            {
                return RadialSettings.FromDriver(driver);
            }

            if(state!=null&&state.UseGameCameraAsWarpCenter)
            {
                return OmniEditorSettings.instance.DefaultRadialSettings;
            }

            if(state!=null && RadialSettings.TryGetLog2(state.NearClip, out float nearLog2))
            {
                RadialSettings basis = ResolveSceneViewCurve(state);
                return new RadialSettings(basis.Mode, basis.RadialScale, basis.LinearRadius,
                    Mathf.Log(Omni.Logical.SceneViewViewportController.RadialFixedCameraNearClip, 2f) - nearLog2,
                    OmniEditorSettings.instance.RadialFarClip);
            }

            return ResolveSceneViewCurve(state);
        }

        /// <summary>現在の選択に対応する、<see cref="BuildChoices"/>が返した並びの中の添字を返します。</summary>
        public static int FindSelectedIndex(OmniViewState state, List<Camera> cameras)
        {
            // Scene View自身が中心のときはカメラがnullのままなので、先頭の
            // null スロット（Scene View自身）を指す 0 を直接返す。
            if (state != null && !state.UseGameCameraAsWarpCenter)
            {
                return 0;
            }

            return FindSelectedIndex(Resolve(state), cameras);
        }

        /// <summary><b>解決済みの</b>実効カメラに対応する、並びの中の添字を返します。</summary>
        public static int FindSelectedIndex(Camera resolved, List<Camera> cameras)
        {
            if (cameras == null || cameras.Count == 0)
            {
                return resolved == null ? 0 : -1;
            }

            if (resolved == null)
            {
                return 0;
            }

            for (int i = 0; i < cameras.Count; i++)
            {
                if (ReferenceEquals(cameras[i], resolved))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
