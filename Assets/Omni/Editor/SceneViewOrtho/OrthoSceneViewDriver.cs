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
    /// あわせて、対数グリッドが有効なOrthographic Scene Viewに限り、マウスホイールの意味を
    /// 再定義します（ScaleView_Plan J-3-b節）。Unity標準ではホイール＝<c>orthographicSize</c>
    /// 変更（拡大縮小）ですが、<c>cameraDistance = size * 2</c>という内部実装のため、拡大すると
    /// カメラの物理位置もpivotに対して前後に動く副作用があります。素のホイールは右クリック+WASD
    /// と同じ「奥行き移動」（<see cref="SceneView.pivot"/>の移動）に、Ctrl（Mac: Cmd）+ホイールは
    /// Unity標準の拡大縮小にそれぞれ割り当て直すことで、両操作を分離します。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class OrthoSceneViewDriver
    {
        // 素のホイール1クリックあたりの奥行き移動量を、現在のDz（恒等領域の半奥行き）に対する
        // 比率で決める。固定値だと極端なズーム段階で移動量が体感と合わなくなるため。
        private const double DepthMoveSpeedFactor = 0.05;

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

            if (evt.type == EventType.ScrollWheel)
            {
                HandleScrollWheel(sceneView, evt);
                return;
            }

            // 恒等領域の4隅ドラッグ（K節）。当たり判定・ドラッグ中ならイベントを消費し、
            // それ以外（矩形の外や対数グリッドOFF時）は素通りして通常のScene View操作
            // （オブジェクト選択等）に委ねる。
            if (OrthoIdentityRegionHandle.HandleEvent(sceneView, state, evt))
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
        /// 素のホイール＝奥行き移動（右クリック+WASDと同じ意味）、Ctrl/Cmd+ホイール＝
        /// Unity標準の拡大縮小、という操作割り当てを行います（ScaleView_Plan J-3-b節）。
        /// </summary>
        private static void HandleScrollWheel(SceneView sceneView, Event evt)
        {
            OmniViewState state = OmniViewStateRegistry.GetOrCreate(sceneView);

            // 診断用（ScaleView_Plan L-3節）: Ctrl+ホイールが効かない不具合の原因切り分け。
            // LogWarningなのはConsoleのInfoフィルタがOFFでも見えるようにするため。
            // 原因確定後にこの行は削除する。
            Debug.LogWarning(
                $"[Omni] ScrollWheel enter: OrthoLogGridEnabled={state.OrthoLogGridEnabled}, " +
                $"control={evt.control}, command={evt.command}, modifiers={evt.modifiers}, delta={evt.delta}");

            if (!state.OrthoLogGridEnabled)
            {
                return;
            }

            if (evt.control || evt.command)
            {
                // Ctrl/Cmd+ホイール: イベントを消費せず、Unity標準の拡大縮小（orthographicSize
                // 変更）へそのまま委譲する。
                return;
            }

            // 素のホイール: Unity標準の拡大縮小を打ち消し、代わりにpivotを奥行き方向へ動かす。
            Camera camera = sceneView.camera;
            OrthographicViewSettings settings = OrthoWarpCameraSelection.ResolveSceneViewSettings(camera, state);
            double depthMoveDistance = settings.HalfDepth * DepthMoveSpeedFactor * -evt.delta.y;
            sceneView.pivot += camera.transform.forward * (float)depthMoveDistance;
            sceneView.Repaint();
            evt.Use();
        }

        /// <summary>
        /// ワープ深度オフセット（ScaleView_Plan P-3節）を、<c>SceneView.cameraDistance</c>の
        /// フレーム差分だけを蓄積する形で更新します。ワープ原点は
        /// <c>camPos + forward*offset</c>として毎フレーム再構成される（<see cref="OrthoWarpCameraSelection.ResolveWarpOrigin"/>）ため、
        /// このoffsetの更新規則だけで、次の3つの要件がすべて自然に成り立ちます。
        /// <list type="bullet">
        /// <item>視点回転（Alt+ドラッグ・軸整列ビュー切替）: pivot・cameraDistanceとも不変 →
        /// offset不変 → ワープ原点はcamPos周りに回転し、常に画面中央（P-2節で特定した不具合の修正）。</item>
        /// <item>奥行き移動・パン（素のホイール／WASD）: pivotは動くがcameraDistanceは不変 →
        /// offset不変 → ワープ原点がカメラに追従し、対象を通り過ぎると背後に消える（J-3-c/d節）。</item>
        /// <item>Ctrl+ホイールでの拡大縮小: cameraDistanceが変わる →
        /// offsetをその差分だけ補正 → ワープ原点はワールド空間で不動（J-3-a節、Z窓がズレない）。</item>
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
