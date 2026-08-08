using System;
using UnityEditor;

namespace Omni.Editor.State
{
    /// <summary>
    /// 1つのScene Viewに属する一時的な表示状態です。
    /// </summary>
    public sealed class OmniViewState
    {
        private bool m_SyncViewToCamera;
        private bool m_ShowCoordOverlay;
        private bool m_UseGameCameraAsWarpCenter;
        private UnityEngine.Camera m_WarpCameraOverride;
        private bool m_RequiresRepaint;
        private bool m_PendingLevelReset;

        internal OmniViewState()
        {
            m_RequiresRepaint = true;
        }

        /// <summary>状態が変更されたときに発生します。</summary>
        public event Action Changed;

        /// <summary>Scene ViewをWarpカメラ位置に継続追従させるかどうかです。</summary>
        public bool SyncViewToCamera
        {
            get => m_SyncViewToCamera;
            set => SetValue(ref m_SyncViewToCamera, value);
        }

        /// <summary>
        /// 次のScene View描画時に、姿勢からYaw以外（ピッチ・ロール）を取り除いて
        /// 水平へ戻すことを要求する一回限りのフラグです。<see cref="SyncViewToCamera"/>を
        /// 外した直後、同期中に貼り付けていたWarpカメラの回転が傾いたまま残るのを
        /// 直すために使います。UIの変更通知（<see cref="Changed"/>）とは無関係な
        /// 内部シグナルなので、あえて<see cref="SetValue{T}"/>を経由しません。
        /// </summary>
        internal bool PendingLevelReset
        {
            get => m_PendingLevelReset;
            set => m_PendingLevelReset = value;
        }

        /// <summary>
        /// 視点座標（Logical座標とUnity座標）表示の有効状態です。
        /// <see cref="Overlay.OmniCoordOverlay"/> のパネル開閉と連動します。
        /// </summary>
        public bool ShowCoordOverlay
        {
            get => m_ShowCoordOverlay;
            set => SetValue(ref m_ShowCoordOverlay, value);
        }

        /// <summary>
        /// 対数レンダリングのワープ中心を「ゲームビューが実際に使うカメラ」にするかどうかです。
        /// falseのときはScene Viewカメラ自身が中心になります。
        /// </summary>
        public bool UseGameCameraAsWarpCenter
        {
            get => m_UseGameCameraAsWarpCenter;
            set => SetValue(ref m_UseGameCameraAsWarpCenter, value);
        }

        /// <summary>
        /// ワープ中心に使うゲームカメラを明示的に指定します。
        /// <c>null</c>（既定）なら優先順位1番のカメラが自動で選ばれます。
        /// </summary>
        public UnityEngine.Camera WarpCameraOverride
        {
            get => m_WarpCameraOverride;
            set => SetValue(ref m_WarpCameraOverride, value);
        }

        private SceneViewWarpMode m_SceneViewWarpMode = SceneViewWarpMode.Radial;

        /// <summary>
        /// <see cref="UseGameCameraAsWarpCenter"/>がfalseのとき（Scene Viewカメラ自身が
        /// 中心のとき）、実際にワープを掛けるかどうかです。Gameカメラを使う設定のときは
        /// 参照されません。
        /// </summary>
        public SceneViewWarpMode SceneViewMode
        {
            get => m_SceneViewWarpMode;
            set => SetValue(ref m_SceneViewWarpMode, value);
        }

        private OmniMeshDisplayMode m_StandardDisplayMode;
        private OmniMeshDisplayMode m_RadialDisplayMode = OmniMeshDisplayMode.Shading;
        private bool m_ConnectionWireEnabled;

        /// <summary>Standard側（ワープ前）の比較表示方式です。</summary>
        public OmniMeshDisplayMode StandardDisplayMode
        {
            get => m_StandardDisplayMode;
            set => SetValue(ref m_StandardDisplayMode, value);
        }

        /// <summary>Radial側（ワープ後）の比較表示方式です。</summary>
        public OmniMeshDisplayMode RadialDisplayMode
        {
            get => m_RadialDisplayMode;
            set => SetValue(ref m_RadialDisplayMode, value);
        }

        /// <summary>Standard-Radial間の接続ワイヤー表示です。</summary>
        public bool ConnectionWireEnabled
        {
            get => m_ConnectionWireEnabled;
            set => SetValue(ref m_ConnectionWireEnabled, value);
        }

        // 開発中にコード変更で再コンパイル（Domain Reload）が起きるたびに、
        // OmniViewStateRegistry.ClearTransientStatesで全Viewの状態が破棄されると
        // チェックが毎回外れて確認が煩雑になる。SessionStateはEditorプロセスの
        // 生存中だけ保持される値（Assetを生成せず、Editor終了で消える）なので、
        // ここに退避してDomain Reloadだけを生き延びさせる。
        private const string OrthoLogGridEnabledSessionKey = "Omni.OrthoLogGridEnabled";

        private bool m_OrthoLogGridEnabled = SessionState.GetBool(OrthoLogGridEnabledSessionKey, false);

        /// <summary>
        /// Orthographic Scene View専用の対数グリッド表示（画面中央50%が無歪みの矩形、
        /// その外側を対数圧縮）を有効にするかどうかです。Perspective側では参照されません。
        /// </summary>
        public bool OrthoLogGridEnabled
        {
            get => m_OrthoLogGridEnabled;
            set
            {
                SetValue(ref m_OrthoLogGridEnabled, value);
                SessionState.SetBool(OrthoLogGridEnabledSessionKey, value);
            }
        }

        /// <summary>再描画要求を消費します。</summary>
        public bool ConsumeRepaintRequest()
        {
            bool requiresRepaint = m_RequiresRepaint;
            m_RequiresRepaint = false;
            return requiresRepaint;
        }

        private void SetValue<T>(ref T field, T value)
        {
            if (Equals(field, value))
            {
                return;
            }

            field = value;
            NotifyChanged();
        }

        private void NotifyChanged()
        {
            m_RequiresRepaint = true;
            Changed?.Invoke();
        }
    }
}
