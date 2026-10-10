using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// 選択対象（GameObject）の接近対象（Logical位置と全直径）を、短時間だけ再利用する読取り専用の窓口です。
    /// </summary>
    /// <remarks>
    /// 責務: 値の計算は<see cref="OmniApproachDriver.TryResolveNavigationTarget(GameObject, out OmniNavigationTarget)"/>、
    /// ここは「いつ作り直すか」だけを持ちます。毎フレーム呼ばれる飛行速度・Overlayの距離表示向けで、
    /// Scene全体の親のように子Rendererが数千ある選択では、毎回の解決（子の全Rendererの8隅Logical演算）が
    /// フレーム時間を支配するためです。ジェスチャーの開始点などの確定には使わず、従来の関数を使います。
    /// 作り直す条件（どれか）: 選択対象が別のGameObject、<see cref="MaxAgeSeconds"/>経過、選択・階層・Undo・
    /// Play状態・Scene・アセンブリ再読込の通知。許容する古さは<see cref="MaxAgeSeconds"/>が上限です。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSelectionTargetCache
    {
        /// <summary>対象が動いても、基準距離の古さがこの秒数を（小さな階層では）超えないようにします。</summary>
        internal const double MaxAgeSeconds = 0.25;

        /// <summary>
        /// 解決に時間が掛かる大きな階層では、解決に使う時間の割合を約5%以下にするため、
        /// 解決時間の20倍まで再利用します（Scene全体の親を選択した場合など）。選択・階層・Undoの通知では常に作り直します。
        /// </summary>
        private const double CostToAgeFactor = 20.0;

        private static double s_AgeSeconds = MaxAgeSeconds;

        private static GameObject s_Selected;
        private static double s_Time = double.NegativeInfinity;
        private static bool s_Ok;
        private static OmniNavigationTarget s_Target;

        internal static int ComputeCount { get; private set; }

        static OmniSelectionTargetCache()
        {
            Selection.selectionChanged += Clear;
            EditorApplication.hierarchyChanged += Clear;
            Undo.undoRedoPerformed += Clear;
            EditorApplication.playModeStateChanged += _ => Clear();
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, _) => Clear();
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => Clear();
        }

        internal static void Clear()
        {
            s_Selected = null;
            s_AgeSeconds = MaxAgeSeconds;
            s_Time = double.NegativeInfinity;
            s_Ok = false;
            s_Target = default;
        }

        internal static bool TryGet(GameObject selected, out OmniNavigationTarget target)
        {
            target = default;
            if (selected == null)
            {
                return false;
            }

            double now = EditorApplication.timeSinceStartup;
            if (!ReferenceEquals(s_Selected, selected) || now - s_Time >= s_AgeSeconds || now < s_Time)
            {
                s_Ok = OmniApproachDriver.TryResolveNavigationTarget(selected, out s_Target);
                s_Selected = selected;
                double done = EditorApplication.timeSinceStartup;
                s_AgeSeconds = System.Math.Max(MaxAgeSeconds, (done - now) * CostToAgeFactor);
                s_Time = done;
                ComputeCount++;
            }

            target = s_Target;
            return s_Ok;
        }
    }
}
