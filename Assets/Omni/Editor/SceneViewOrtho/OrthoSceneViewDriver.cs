using Omni.Core;
using Omni.Editor.SceneViewNavigation;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewOrtho
{
    /// <summary>
    /// Orthographic Scene View専用描画（対数ワープ後シーンプレビュー、対数グリッド）の
    /// <see cref="SceneView.duringSceneGui"/>購読を一本化する窓口です。
    /// <para>
    /// <see cref="OrthoScenePreviewRenderer"/>（オブジェクトのワープ後コピー）と
    /// <see cref="OrthoLogGridRenderer"/>（グリッド線・中央矩形）がそれぞれ独自に
    /// <c>duringSceneGui</c>を購読すると、呼び出し順が静的コンストラクタの初期化順に依存して
    /// 不定になります。順序が逆だとグリッド（ZWrite Off）が先に描かれてしまい、後から描く
    /// オブジェクト（ZWrite On）に上書きされ、「隠れたグリッドを半透明表示する」設計
    /// （<see cref="OrthoLogGridRenderer"/>側の2パス深度テスト）が機能しなくなります。
    /// ここで①オブジェクト→②グリッドの順を明示的に固定します（ScaleView_Plan E-1b節）。
    /// </para>
    /// <para>
    /// Pan / Orbit / Dolly / Wheelの入力は、表示中のOmni Navigatorに限り
    /// <see cref="OmniSceneNavigationGestureRouter"/>が一括して所有します。このDriverは入力を
    /// 横取りせず、対数ワープ深度の追跡・恒等領域ハンドル・描画順だけを担当します。
    /// Navigatorを非表示にした場合は、これらのOmni固有操作も停止してUnity標準操作へ戻ります。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class OrthoSceneViewDriver
    {
        static OrthoSceneViewDriver()
        {
            SceneView.duringSceneGui += OnSceneGui;
        }

        private static void OnSceneGui(SceneView sceneView)
        {
            if (Event.current == null)
            {
                return;
            }

            if (sceneView == null || sceneView.camera == null)
            {
                return;
            }

            Event evt = Event.current;
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);

            // ワープ深度オフセットの追跡は投影方式によらず毎フレーム行う（ScaleView_Plan M節・
            // P節）。camera.transformはPerspective/Orthographicで共有される同一のものなので、
            // Perspectiveで移動した分もここで反映しておかないと、Orthographicへ戻したときに
            // 古い位置のままワープしてしまう。UpdateWarpDepthOffset自身がOrthoLogGridEnabled
            // を見て無効なら何もしないため、無条件に呼んで安全。
            if (evt.type == EventType.Repaint)
            {
                UpdateWarpDepthOffset(sceneView, state);
            }

            if (!sceneView.camera.orthographic)
            {
                return;
            }

            // 恒等領域の4隅ドラッグ（K節）。当たり判定・ドラッグ中ならイベントを消費し、
            // それ以外（矩形の外や対数グリッドOFF時）は素通りして通常のScene View操作
            // （オブジェクト選択等）に委ねる。
            bool navigatorVisible =
                OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView);
            if (!navigatorVisible)
            {
                OrthoIdentityRegionHandle.Cancel(state);
            }
            else if (OrthoIdentityRegionHandle.HandleEvent(sceneView, state, evt))
            {
                return;
            }

            if (evt.type != EventType.Repaint)
            {
                return;
            }

            // ①オブジェクトのワープ後コピーを先に描く（ZWrite On、深度を残す）。
            OrthoScenePreviewRenderer.Draw(sceneView);

            // ②グリッド・中央矩形を後に描く（ZWrite Off、2パスで深度テストしながら重ねる）。
            OrthoLogGridRenderer.Draw(sceneView);
        }

        /// <summary>
        /// 統一ナビゲーションが直交ズームを確定した後、対数ワープ深度追跡の基準を同期します。
        /// </summary>
        internal static void NotifyNavigationZoom(SceneView sceneView, OmniViewState state)
        {
            if (sceneView?.camera == null || state == null)
            {
                return;
            }

            state.OrthoWarpLastCameraDistance = sceneView.cameraDistance;
            state.OrthoWarpLastWasOrthographic = sceneView.camera.orthographic;
            state.OrthoWarpDepthOffsetInitialized = true;
        }

        /// <summary>
        /// ワープ深度オフセット（ScaleView_Plan P-3節）を、<c>SceneView.cameraDistance</c>の
        /// フレーム差分だけを蓄積する形で更新します。ワープ原点は
        /// <c>camPos + forward*offset</c>として毎フレーム再構成される（<see cref="OrthoWarpCameraSelection.ResolveWarpOrigin"/>）ため、
        /// このoffsetの更新規則だけで、次の3つの要件がすべて自然に成り立ちます。
        /// <list type="bullet">
        /// <item>視点回転（Alt+左ドラッグ・軸整列ビュー切替）: pivot・cameraDistanceとも不変 →
        /// offset不変 → ワープ原点はcamPos周りに回転し、常に画面中央（P-2節で特定した不具合の修正）。</item>
        /// <item>平行移動（中クリックPan／Unity標準RMB+WASD）: pivotは動くがcameraDistanceは不変 →
        /// offset不変 → ワープ原点がカメラに追従し、対象を通り過ぎると背後に消える（J-3-c/d節）。</item>
        /// <item>Dolly（Alt+右ドラッグ）・ホイール: cameraDistanceが変わる → 統一Routerが
        /// 固定アンカーを保つようoffsetを解き、<see cref="NotifyNavigationZoom"/>で次フレームの
        /// 差分二重加算を防ぐ。</item>
        /// </list>
        /// 投影方式が切り替わった直後のフレームはcameraDistanceの定義が不連続に変わる
        /// （Orthoは<c>size*2</c>、Perspectiveは<c>size/sin(fov/2)</c>）ため、補正をスキップする。
        /// </summary>
        private static void UpdateWarpDepthOffset(SceneView sceneView, OmniViewState state)
        {
            if (!state.OrthoLogGridEnabled)
            {
                return;
            }

            bool isOrthographic = sceneView.camera.orthographic;
            float currentDistance = sceneView.cameraDistance;

            if (!state.OrthoWarpDepthOffsetInitialized)
            {
                state.OrthoWarpDepthOffset = 0f;
                state.OrthoWarpLastCameraDistance = currentDistance;
                state.OrthoWarpLastWasOrthographic = isOrthographic;
                state.OrthoWarpDepthOffsetInitialized = true;
                return;
            }

            if (isOrthographic == state.OrthoWarpLastWasOrthographic)
            {
                float delta = currentDistance - state.OrthoWarpLastCameraDistance;
                state.OrthoWarpDepthOffset += delta;
            }

            state.OrthoWarpLastCameraDistance = currentDistance;
            state.OrthoWarpLastWasOrthographic = isOrthographic;
        }
    }
}
