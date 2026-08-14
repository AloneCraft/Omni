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

        internal void SetOrthoLogGridEnabled(bool value)
        {
            if (m_IsDisposed) return;
            State.OrthoLogGridEnabled = value;
        }

        internal void SetOrthoLogGridDataType(OrthoLogGridDataType value)
        {
            if (m_IsDisposed) return;
            State.OrthoLogGridDataType = value;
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

        /// <summary>固定グリッドの3平面を原点に置くか、カメラへ追従させるかを設定します。</summary>
        internal void SetGridFollowsCamera(bool value)
        {
            if (m_IsDisposed) return;
            State.GridFollowsCamera = value;
        }

        /// <summary>YZ平面（法線がX軸）の格子を描くかどうかを設定します。</summary>
        internal void SetGridShowPlaneYZ(bool value)
        {
            if (m_IsDisposed) return;
            State.GridShowPlaneYZ = value;
        }

        /// <summary>XZ平面（法線がY軸）の格子を描くかどうかを設定します。</summary>
        internal void SetGridShowPlaneXZ(bool value)
        {
            if (m_IsDisposed) return;
            State.GridShowPlaneXZ = value;
        }

        /// <summary>XY平面（法線がZ軸）の格子を描くかどうかを設定します。</summary>
        internal void SetGridShowPlaneXY(bool value)
        {
            if (m_IsDisposed) return;
            State.GridShowPlaneXY = value;
        }

        /// <summary>標準・対数Scene Viewで共有する固定グリッド基準スケールを設定します。</summary>
        internal void SetGridScaleExponent(int value)
        {
            if (m_IsDisposed) return;
            State.GridScaleExponent = value;
        }

        internal void SetGridXAxisColor(UnityEngine.Color value)
        {
            if (m_IsDisposed) return;
            State.GridXAxisColor = value;
        }

        internal void SetGridYAxisColor(UnityEngine.Color value)
        {
            if (m_IsDisposed) return;
            State.GridYAxisColor = value;
        }

        internal void SetGridZAxisColor(UnityEngine.Color value)
        {
            if (m_IsDisposed) return;
            State.GridZAxisColor = value;
        }

        internal void SetGridXAxisStrength(float value)
        {
            if (m_IsDisposed) return;
            State.GridXAxisStrength = value;
        }

        internal void SetGridYAxisStrength(float value)
        {
            if (m_IsDisposed) return;
            State.GridYAxisStrength = value;
        }

        internal void SetGridZAxisStrength(float value)
        {
            if (m_IsDisposed) return;
            State.GridZAxisStrength = value;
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
