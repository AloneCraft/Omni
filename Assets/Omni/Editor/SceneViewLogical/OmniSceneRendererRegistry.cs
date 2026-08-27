using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Omni.Editor.SceneViewLogical
{
    /// <summary>
    /// Scene View用のRenderer一覧を、Unity Sceneを正本として保持する派生キャッシュです。
    /// </summary>
    /// <remarks>
    /// <para>
    /// GalaxyなどRenderer数の多いScene Viewで、カメラcallbackやRepaintごとに
    /// <see cref="UnityEngine.Object.FindObjectsByType{T}(UnityEngine.FindObjectsInactive, UnityEngine.FindObjectsSortMode)"/>
    /// を実行しないためのEditor専用一覧です。Rendererのenabled状態、Transform、Logical poseは
    /// 呼び出し側が描画時に評価します。この一覧は所属だけをキャッシュします。
    /// </para>
    /// <para>
    /// 変更通知を取りこぼした可能性がある初回・dirty時には、空の一覧を返さず一度だけ
    /// Unity Sceneを全走査して再構築します。これは遮蔽用途でRendererを見落として線を消す
    /// false negativeを避けるfail-open契約です。描画ループが破棄済み参照を検出した場合は
    /// 次のcallbackだけをdirty化し、通常フレームの全件probeは行いません。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSceneRendererRegistry
    {
        private static readonly Renderer[] Empty = Array.Empty<Renderer>();

        private static Renderer[] s_Renderers = Empty;
        private static bool s_IsDirty = true;
        private static bool s_HasSnapshot;

        static OmniSceneRendererRegistry()
        {
            EditorApplication.hierarchyChanged -= MarkDirty;
            EditorApplication.hierarchyChanged += MarkDirty;
            Undo.undoRedoPerformed -= MarkDirty;
            Undo.undoRedoPerformed += MarkDirty;
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorSceneManager.sceneOpened -= OnSceneOpened;
            EditorSceneManager.sceneOpened += OnSceneOpened;
            EditorSceneManager.sceneClosed -= OnSceneClosed;
            EditorSceneManager.sceneClosed += OnSceneClosed;
            ObjectChangeEvents.changesPublished -= OnObjectChangesPublished;
            ObjectChangeEvents.changesPublished += OnObjectChangesPublished;
            AssemblyReloadEvents.beforeAssemblyReload -= ClearSnapshot;
            AssemblyReloadEvents.beforeAssemblyReload += ClearSnapshot;
        }

        /// <summary>
        /// 現在の有効Hierarchyに属するRendererの不変スナップショットを返します。
        /// </summary>
        /// <remarks>
        /// スナップショットと列挙子の取得ではGCを発生させません。返却後にUnity Objectを
        /// 破棄してはならないことは保証できないため、長時間保持する呼び出し側も
        /// <c>renderer == null</c>を確認します。
        /// </remarks>
        internal static OmniSceneRendererSnapshot GetSnapshot()
        {
            EnsureSnapshot();
            return new OmniSceneRendererSnapshot(s_Renderers);
        }

        /// <summary>
        /// GCを発生させずにRendererスナップショットをforeach列挙します。
        /// </summary>
        internal static OmniSceneRendererEnumerable Enumerate()
        {
            return new OmniSceneRendererEnumerable(GetSnapshot());
        }

        /// <summary>
        /// Unityの通知に加えて、外部のEditor処理がScene構成を変更した直後に呼ぶ無効化入口です。
        /// </summary>
        internal static void MarkDirty()
        {
            s_IsDirty = true;
        }

        private static void OnObjectChangesPublished(ref ObjectChangeEventStream stream)
        {
            if (stream.length > 0)
            {
                MarkDirty();
            }
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            MarkDirty();
        }

        private static void OnSceneClosed(Scene scene)
        {
            MarkDirty();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            MarkDirty();
        }

        private static void ClearSnapshot()
        {
            s_Renderers = Empty;
            s_HasSnapshot = false;
            s_IsDirty = true;
        }

        private static void EnsureSnapshot()
        {
            if (!s_HasSnapshot || s_IsDirty)
            {
                // 初回・通知欠落・破棄済み参照では必ずUnity Sceneから一度だけ再取得する。
                // 空配列を返して遮蔽対象を消すより、全件を表示側に倒す方が安全です。
                s_Renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                    FindObjectsInactive.Exclude);

                s_HasSnapshot = true;
                s_IsDirty = false;
            }
        }


    }

    /// <summary>
    /// <see cref="OmniSceneRendererRegistry"/>が返すRenderer配列を、配列公開なしで読む値です。
    /// </summary>
    internal readonly struct OmniSceneRendererSnapshot
    {
        private readonly Renderer[] m_Renderers;

        internal OmniSceneRendererSnapshot(Renderer[] renderers)
        {
            m_Renderers = renderers ?? Array.Empty<Renderer>();
        }

        /// <summary>スナップショットに含まれるRenderer数です。</summary>
        internal int Count => m_Renderers.Length;

        /// <summary>指定位置のRendererを返します。</summary>
        internal Renderer this[int index] => m_Renderers[index];

        /// <summary>GCを発生させないforeach用の列挙子を返します。</summary>
        internal Enumerator GetEnumerator()
        {
            return new Enumerator(m_Renderers);
        }

        /// <summary>配列をboxingせずに走査するforeach用列挙子です。</summary>
        internal struct Enumerator
        {
            private readonly Renderer[] m_Renderers;
            private int m_Index;

            internal Enumerator(Renderer[] renderers)
            {
                m_Renderers = renderers;
                m_Index = -1;
            }

            internal Renderer Current => m_Renderers[m_Index];

            internal bool MoveNext()
            {
                int next = m_Index + 1;
                if (next >= m_Renderers.Length)
                {
                    return false;
                }

                m_Index = next;
                return true;
            }
        }
    }

    /// <summary>
    /// <see cref="OmniSceneRendererRegistry.Enumerate"/>専用のGCを発生させないforeach値です。
    /// </summary>
    internal readonly struct OmniSceneRendererEnumerable
    {
        private readonly OmniSceneRendererSnapshot m_Snapshot;

        internal OmniSceneRendererEnumerable(OmniSceneRendererSnapshot snapshot)
        {
            m_Snapshot = snapshot;
        }

        /// <summary>Rendererスナップショットの値型列挙子を返します。</summary>
        internal OmniSceneRendererSnapshot.Enumerator GetEnumerator()
        {
            return m_Snapshot.GetEnumerator();
        }
    }
}
