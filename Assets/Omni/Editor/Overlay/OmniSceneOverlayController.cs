using System;
using Omni.Editor.State;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// 1つのScene View Overlayと、そのScene View専用状態を接続します。
    /// カーブ（Mode / RadialScale / LinearRadius）は、実体である<c>RadialCamera</c>を
    /// Property Editorで直接編集します（二重管理を無くすため）。
    /// </summary>
    internal sealed class OmniSceneOverlayController : IDisposable
    {
        private readonly Action m_Repaint;
        private bool m_IsDisposed;

        internal OmniSceneOverlayController(UnityEngine.Object owner, Action repaint)
        {
            m_Repaint = repaint ?? throw new ArgumentNullException(nameof(repaint));
            State = OmniViewStateRegistry.GetOrCreate(owner);
            State.Changed += OnStateChanged;
        }

        internal event Action Changed;

        internal OmniViewState State { get; }

        /// <summary>「基準カメラ」の選択を1回の操作として書き込みます。</summary>
        /// <param name="sceneViewMode">
        /// <paramref name="useGameCamera"/>がfalseのとき（Scene Viewカメラ自身が中心のとき）
        /// にワープするかどうかです。trueのときは無視されます。
        /// </param>
        internal void SetWarpCamera(
            bool useGameCamera, UnityEngine.Camera camera,
            SceneViewWarpMode sceneViewMode = SceneViewWarpMode.Radial)
        {
            if (m_IsDisposed) return;

            State.WarpCameraOverride = useGameCamera ? camera : null;
            State.UseGameCameraAsWarpCenter = useGameCamera;

            if (!useGameCamera)
            {
                State.SceneViewMode = sceneViewMode;
            }
        }

        internal void SetSyncViewToCamera(bool value)
        {
            if (m_IsDisposed) return;

            if (State.SyncViewToCamera && !value)
            {
                // 同期中はWarpカメラの回転（傾き得る）をそのまま貼り付けていたため、
                // 外した直後のScene Viewはその傾きを引き継いだままになる。
                // 次の描画でYaw以外を取り除いて水平へ戻す。
                State.PendingLevelReset = true;
            }

            State.SyncViewToCamera = value;
        }

        internal void SetShowGridX(bool value)
        {
            if (m_IsDisposed) return;
            State.ShowGridX = value;
        }

        internal void SetShowGridY(bool value)
        {
            if (m_IsDisposed) return;
            State.ShowGridY = value;
        }

        internal void SetShowGridZ(bool value)
        {
            if (m_IsDisposed) return;
            State.ShowGridZ = value;
        }

        internal void SetGridSpacingBase(OmniGridSpacingBase value)
        {
            if (m_IsDisposed) return;
            State.GridSpacingBase = value;
        }

        internal void SetStandardDisplayMode(OmniMeshDisplayMode value)
        {
            if (m_IsDisposed) return;
            State.StandardDisplayMode = value;
        }

        internal void SetRadialDisplayMode(OmniMeshDisplayMode value)
        {
            if (m_IsDisposed) return;
            State.RadialDisplayMode = value;
        }

        internal void SetConnectionWireEnabled(bool value)
        {
            if (m_IsDisposed) return;
            State.ConnectionWireEnabled = value;
        }

        public void Dispose()
        {
            if (m_IsDisposed)
            {
                return;
            }

            m_IsDisposed = true;
            State.Changed -= OnStateChanged;
            Changed = null;
        }

        private void OnStateChanged()
        {
            m_Repaint();
            Changed?.Invoke();
        }
    }
}
