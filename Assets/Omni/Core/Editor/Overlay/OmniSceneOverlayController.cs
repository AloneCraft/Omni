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

        /// <summary>設定元のRadialCameraを持つCameraを、このScene Viewだけへ設定します。</summary>
        internal void SetRadialCamera(UnityEngine.Camera camera)
        {
            if (m_IsDisposed) return;

            State.WarpCameraOverride = camera;
        }

        /// <summary>Scene View自身を圧縮基準にして自由探索するかを設定します。</summary>
        internal void SetExploreFromSceneView(bool value)
        {
            if (m_IsDisposed) return;

            State.ExploreFromSceneView = value;
        }

        /// <summary>旧テスト・診断用入口。新UIは設定元と探索状態を個別に設定します。</summary>
        internal void SetWarpCamera(bool useGameCamera, UnityEngine.Camera camera)
        {
            if (m_IsDisposed) return;

            State.WarpCameraOverride = useGameCamera ? camera : null;
            State.ExploreFromSceneView = !useGameCamera;
        }

        /// <summary>
        /// 設定元カメラへの視点の追従を切り替えます。ONの間は毎フレーム視点が上書きされます。
        /// </summary>
        internal void SetFollowSourceCamera(bool value)
        {
            if (m_IsDisposed) return;

            State.FollowSourceCamera = value;
        }

        /// <summary>目の位置を保ったまま、設定元カメラの向きと画角へ1回だけ合わせます。</summary>
        internal void RequestRotationSync()
        {
            if (m_IsDisposed) return;

            State.PendingRotationSync = true;
            m_Repaint();
        }

        /// <summary>向きを保ったまま、変形前と変形後の両方が画面に入る位置へ、目を1回だけ動かします。</summary>
        internal void RequestFitBothSides()
        {
            if (m_IsDisposed) return;

            State.PendingFitBothSides = true;
            m_Repaint();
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

        /// <summary>有限な安全境界の半透明面を表示するかどうかを設定します。</summary>
        internal void SetShowSafetyBoundaryFaces(bool value)
        {
            if (m_IsDisposed) return;
            State.ShowSafetyBoundaryFaces = value;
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
