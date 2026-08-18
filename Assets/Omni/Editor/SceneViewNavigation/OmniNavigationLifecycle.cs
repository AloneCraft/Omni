using Omni.Editor.State;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Scene Viewごとのナビゲーション状態を、仕様で定められた契機でリセットします。
    /// </summary>
    /// <remarks>
    /// <para>
    /// リセット契機は5つあり、そのうち2つは既存の仕組みが無償で満たします。
    /// </para>
    /// <list type="bullet">
    /// <item><b>Domain Reload・再コンパイル</b>:
    /// <c>OmniViewStateRegistry</c>が<c>AssemblyReloadEvents.beforeAssemblyReload</c>で
    /// <c>ClearTransientStates</c>を呼び、<c>OmniViewState</c>ごと捨てます。</item>
    /// <item><b>Scene Viewを閉じた</b>:
    /// <c>OmniViewStateRegistry.PruneDestroyedOwners</c>が弱参照で回収します。</item>
    /// <item><b>Sceneの切り替え</b>: ここで購読します。</item>
    /// <item><b>Prefab Stageの切り替え</b>: ここで購読します。</item>
    /// <item><b>Play Modeの出入り</b>: ここで購読します。仕様の必須項目ではありませんが、
    /// Play中とEdit中でシーンの内容が変わり得るため、スケールの基準を持ち越しません。</item>
    /// </list>
    /// <para>
    /// <b>ここではイベントの引き取り状態に触れません。</b><c>GUIUtility.hotControl</c>を
    /// 掴んだまま再コンパイルするとScene Viewが入力を受け付けなくなりますが、その後始末は
    /// 掴んだ当人（入力を引き取るクラス）が<c>beforeAssemblyReload</c>で行います。
    /// 掴む側と離す側を別のクラスに分けると、片方だけが呼ばれる経路が生まれます。
    /// </para>
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniNavigationLifecycle
    {
        static OmniNavigationLifecycle()
        {
            // Domain Reloadのたびに静的コンストラクタが走るので、必ず解除してから購読します。
            // OmniViewStateRegistryと同じ作法です。
            EditorSceneManager.sceneOpened-=OnSceneOpened;
            EditorSceneManager.sceneOpened+=OnSceneOpened;
            EditorSceneManager.sceneClosed-=OnSceneClosed;
            EditorSceneManager.sceneClosed+=OnSceneClosed;
            EditorSceneManager.newSceneCreated-=OnNewSceneCreated;
            EditorSceneManager.newSceneCreated+=OnNewSceneCreated;
            EditorSceneManager.activeSceneChangedInEditMode-=OnActiveSceneChanged;
            EditorSceneManager.activeSceneChangedInEditMode+=OnActiveSceneChanged;
            PrefabStage.prefabStageOpened-=OnPrefabStageChanged;
            PrefabStage.prefabStageOpened+=OnPrefabStageChanged;
            PrefabStage.prefabStageClosing-=OnPrefabStageChanged;
            PrefabStage.prefabStageClosing+=OnPrefabStageChanged;
            EditorApplication.playModeStateChanged-=OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged+=OnPlayModeStateChanged;
        }

        /// <summary>
        /// 開いている全Scene Viewのナビゲーション状態を初期値へ戻します。
        /// </summary>
        /// <remarks>
        /// Current・Previous・平滑化値・接近状態・速度倍率・Surface Anchor・候補サイクルの
        /// すべてが対象です。初期Navigation ScaleはProject Settingsから読み直すので、
        /// 設定を変えた後の最初のリセットから新しい既定値が効きます。
        /// </remarks>
        internal static void ResetAll()
        {
            double defaultScale=OmniEditorSettings.instance.NavigationDefaultScale;
            foreach(SceneView sceneView in SceneView.sceneViews)
            {
                if(sceneView==null)
                {
                    continue;
                }

                OmniViewState state=OmniViewStateRegistry.GetOrCreate(sceneView);
                if(state==null)
                {
                    continue;
                }

                state.Navigation.Reset(defaultScale);
            }
        }

        private static void OnSceneOpened(
            UnityEngine.SceneManagement.Scene scene,OpenSceneMode mode)
        {
            ResetAll();
        }

        private static void OnSceneClosed(UnityEngine.SceneManagement.Scene scene)
        {
            ResetAll();
        }

        private static void OnNewSceneCreated(
            UnityEngine.SceneManagement.Scene scene,NewSceneSetup setup,NewSceneMode mode)
        {
            ResetAll();
        }

        private static void OnActiveSceneChanged(
            UnityEngine.SceneManagement.Scene previous,
            UnityEngine.SceneManagement.Scene next)
        {
            ResetAll();
        }

        private static void OnPrefabStageChanged(PrefabStage stage)
        {
            ResetAll();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            ResetAll();
        }
    }
}
