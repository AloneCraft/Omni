using Omni.Editor.SceneViewRadial;
using System.Collections.Generic;
using Omni;
using Omni.Core;
using Omni.Editor.State;
using Omni.Localization;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omni.Logical
{
[global::UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Omni.Editor.SceneViewRadial", sourceAssembly: null, sourceClassName: "LogicalWarpCameraSelection")]
    /// <summary>
    /// Scene Viewが設定元として参照するRadialCameraと、実効ワープ中心を解決します。
    /// 設定元は常に<see cref="OmniViewState.WarpCameraOverride"/>です。ワープ中心は
    /// <see cref="OmniViewState.ExploreFromSceneView"/>に応じてScene View自身または
    /// 選択した実カメラへ切り替え、両者を同じCamera変数として扱いません。
    /// </summary>
    public static class WarpCameraSelection
    {
        /// <summary>
        /// ドロップダウンで設定元が未選択であることを表す表示名です。
        /// ワープの有無自体はOmniオーバーレイの表示/非表示で決まります
        /// （非表示＝Unity標準描画。<see cref="RadialGlobalEditorDriver"/>参照）。
        /// </summary>
        public static string NoRadialCameraChoiceLabel => OmniL10n.Tr("Standard Camera");

        private static readonly List<Camera> s_Candidates = new();
        private static readonly List<RadialCamera> s_Drivers = new();
        private static Camera s_TransientComparisonCamera;

        /// <summary>利用者向け比較で接続中の実カメラを、保存対象外のまま Scene View で選べるようにします。</summary>
        internal static void SetTransientComparisonCamera(Camera camera) => s_TransientComparisonCamera = camera;

        internal static bool IsTransientComparisonCamera(Camera camera) => camera != null && camera == s_TransientComparisonCamera;

        /// <summary>指定したScene Viewが設定元として選択した実カメラを返します。</summary>
        /// <returns>有効な設定元カメラ。未選択または失効時は<c>null</c>。</returns>
        public static Camera Resolve(OmniViewState state)
        {
            if (state == null)
            {
                return null;
            }

            // 基準カメラはユーザーが明示した1台だけです。無効化された場合にdepth順の別カメラへ
            // 自動で切り替えると、選んでいないカーブへ表示が変化するため代替解決しません。
            // 破棄された場合の選び直しは、NormalizeInvalidReferenceと初期選択が担います。
            Camera overrideCamera = state.WarpCameraOverride;
            return IsSelectableWarpCamera(overrideCamera) ? overrideCamera : null;
        }

        /// <summary>このカメラを「基準カメラ」として選べるかを返します。</summary>
        public static bool IsSelectableWarpCamera(Camera camera)
        {
            if (camera == null || EditorUtility.IsPersistent(camera) ||
                !camera.gameObject.scene.IsValid() || !camera.gameObject.scene.isLoaded ||
                EditorSceneManager.IsPreviewScene(camera.gameObject.scene) ||
                (camera != s_TransientComparisonCamera &&
                 (camera.hideFlags & (HideFlags.HideAndDontSave | HideFlags.DontSave)) != 0))
            {
                return false;
            }

            return camera.TryGetComponent(out RadialCamera driver) &&
                driver != null && driver.enabled;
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
        /// 表示名と同じ並びのカメラ。先頭1つは未選択を表す<c>null</c>です。
        /// </param>
        public static void BuildChoices(List<string> choices, List<Camera> cameras)
        {
            if (choices == null || cameras == null)
            {
                return;
            }

            choices.Clear();
            cameras.Clear();

            choices.Add(NoRadialCameraChoiceLabel);
            cameras.Add(null);

            s_Candidates.Clear();
            // 順序は直後のSortByInitialSelectionOrderで決めるため、取得順に依存しない
            // （FindObjectsSortMode付きのオーバーロードはUnity 6.5で非推奨）。
            // 自動付与のRadialCameraはDontSaveInEditorでFindObjectsByType<RadialCamera>に出ないため、
            // Cameraを経由して探します。
            s_Drivers.Clear();
            RadialCamera.FindAll(s_Drivers, FindObjectsInactive.Include);
            for (int index = 0; index < s_Drivers.Count; index++)
            {
                RadialCamera driver = s_Drivers[index];
                if (driver != null && driver.TryGetComponent(out Camera camera) &&
                    IsSelectableWarpCamera(camera))
                {
                    s_Candidates.Add(camera);
                }
            }
            s_Drivers.Clear();
            if (IsSelectableWarpCamera(s_TransientComparisonCamera) && !s_Candidates.Contains(s_TransientComparisonCamera))
                s_Candidates.Add(s_TransientComparisonCamera);
            SortByInitialSelectionOrder(s_Candidates);
            for (int i = 0; i < s_Candidates.Count; i++)
            {
                Camera camera = s_Candidates[i];
                if (!IsSelectableWarpCamera(camera))
                {
                    continue;
                }

                choices.Add(BuildCameraLabel(camera));
                cameras.Add(camera);
            }

            s_Candidates.Clear();
        }

        internal static string BuildCameraLabel(Camera camera)
        {
            string cameraName = EscapeMenuSegment(camera.name);
            var parents = new List<string>();
            for (global::UnityEngine.Transform current = camera.transform.parent;
                 current != null; current = current.parent)
            {
                parents.Insert(0, EscapeMenuSegment(current.name));
            }

            string location = EscapeMenuSegment(camera.gameObject.scene.name);
            if (parents.Count > 0)
                location += " › " + string.Join(" › ", parents);
            return $"{cameraName} — {location}";
        }

        internal static string BuildCameraTooltip(Camera camera)
        {
            if (camera == null) return string.Empty;
            var names = new List<string>();
            for (global::UnityEngine.Transform current = camera.transform;
                 current != null; current = current.parent)
                names.Insert(0, current.name);
            return $"{camera.gameObject.scene.name} › {string.Join(" › ", names)}";
        }

        private static string EscapeMenuSegment(string value) =>
            string.IsNullOrEmpty(value) ? "(unnamed)" : value.Replace('/', '∕');

        /// <summary>
        /// Scene Viewの初期選択とドロップダウン表示に使う順序です。実際に描画される
        /// Camera（<see cref="ActiveCameraResolver.IsCandidate"/>）を先にし、その中で
        /// depthの大きいもの（Game Viewが使う優先順位と同じ）、同じdepthではHierarchyのルートに
        /// 近いもの、先にロードされたScene、Hierarchy上で上のものの順に並べます。
        /// </summary>
        private static void SortByInitialSelectionOrder(List<Camera> cameras)
        {
            cameras.Sort(CompareInitialSelectionOrder);
        }

        private static int CompareInitialSelectionOrder(Camera a, Camera b)
        {
            int active = ActiveCameraResolver.IsCandidate(b).CompareTo(ActiveCameraResolver.IsCandidate(a));
            if (active != 0) return active;

            int priority = b.depth.CompareTo(a.depth);
            if (priority != 0) return priority;

            int depth = GetHierarchyDepth(a.transform).CompareTo(GetHierarchyDepth(b.transform));
            if (depth != 0) return depth;

            int scene = GetLoadedSceneIndex(a.gameObject.scene)
                .CompareTo(GetLoadedSceneIndex(b.gameObject.scene));
            return scene != 0 ? scene : CompareHierarchyOrder(a.transform, b.transform);
        }

        private static int GetHierarchyDepth(global::UnityEngine.Transform transform)
        {
            int depth = 0;
            for (global::UnityEngine.Transform current = transform.parent;
                 current != null; current = current.parent)
                depth++;
            return depth;
        }

        private static int GetLoadedSceneIndex(UnityEngine.SceneManagement.Scene scene)
        {
            for (int index = 0; index < UnityEngine.SceneManagement.SceneManager.sceneCount; index++)
            {
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(index) == scene)
                    return index;
            }
            return int.MaxValue;
        }

        /// <summary>
        /// 新しいScene Viewへ、優先順位（depthの大きい順）から決めた最初の設定元を一度だけ適用し、
        /// 視点は主観（Scene View自身を基準に論理空間を見る）にします。
        /// 候補が無い間は未完了のままにし、後からデバッグ用カメラを用意できるようにします。
        /// </summary>
        internal static bool TryApplyInitialSelection(OmniViewState state)
        {
            if (state == null)
                return false;

            // 選んでいたCameraが破棄されていれば、この読み出しで初期選択が未完了に戻ります。
            _ = state.WarpCameraOverride;
            if (state.InitialRadialCameraSelectionCompleted)
                return false;

            var choices = new List<string>();
            var cameras = new List<Camera>();
            BuildChoices(choices, cameras);
            if (cameras.Count <= 1 || cameras[1] == null)
                return false;

            state.WarpCameraOverride = cameras[1];
            state.ExploreFromSceneView = true;
            return true;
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
        /// Scene View探索に使う設定を、選択したRadialCameraから毎回解決します。
        /// <para>
        /// 実描画（RadialGlobalEditorDriver）・グリッド（旧OmniGridRenderer、削除済み）・
        /// ステータス表示（OmniSceneOverlay）の3箇所がそれぞれ別にこの判定を持っていたため、
        /// カーブが食い違っていました。自己中心モードのカーブ解決はこのメソッドだけに
        /// 限定してください。
        /// </para>
        /// </summary>
        public static RadialSettings ResolveSceneViewCurve(OmniViewState state)
        {
            RadialCamera driver = ResolveRadialCamera(state);
            return driver != null ? RadialSettings.FromDriver(driver) : RadialSettings.Default;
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
            if(selected!=null && state != null && !state.ExploreFromSceneView)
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
            return ResolveSceneViewCurve(state);
        }

        /// <summary>
        /// 失効した設定元を未選択へ正規化します。
        /// 描画コールバック中ではなく、次のbeforeSceneGuiから呼び出してください。
        /// </summary>
        /// <returns>状態を変更した場合はtrue。</returns>
        internal static bool NormalizeInvalidReference(OmniViewState state)
        {
            if (state == null || object.ReferenceEquals(state.WarpCameraOverride, null) ||
                Resolve(state) != null)
            {
                return false;
            }

            // 無効化されただけのCameraは、別カーブへ勝手に切り替えないよう未選択にします。
            // 破棄されたCameraは、OmniViewStateが参照を読む時点で空にして初期選択を戻します。
            state.WarpCameraOverride = null;
            return true;
        }

        /// <summary>現在の選択に対応する、<see cref="BuildChoices"/>が返した並びの中の添字を返します。</summary>
        public static int FindSelectedIndex(OmniViewState state, List<Camera> cameras)
        {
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
