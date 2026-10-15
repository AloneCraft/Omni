using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity標準のRMB自由飛行(見回し)のマウスdeltaを、発生源で反転します。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>なぜ発生源で反転するのか。</b><see cref="OmniNativeFlySuppressor"/>と同じ理由です。
    /// <c>SceneView.DoOnGUI</c>の実行順は<c>DoDrawCamera</c>（シーン描画）→
    /// <c>CallOnSceneGUI</c>（<c>duringSceneGui</c>、このクラスが呼ばれる場所）→
    /// <c>SceneViewMotion.DoViewTool</c>です。Unityが回転を適用するより前に
    /// <see cref="Event.current"/>の<c>delta</c>を書き換えれば、Unity自身が
    /// 反転後の値で回転を計算します。事後に<c>sceneView.rotation</c>を打ち消す方式
    /// （<see cref="OmniNativeFlySuppressor"/>のdocが却下している方式）とは異なり、
    /// 打ち消し前の姿勢が1フレーム描画される問題は起きません。
    /// </para>
    /// <para>
    /// <b>Alt+RMBには適用しません。</b>Alt+RMBはOmniのDolly
    /// （<see cref="OmniSceneNavigationGestureRouter"/>）が所有するため、この反転の対象外です。
    /// </para>
    /// </remarks>
    internal static class OmniNativeLookInverter
    {
        /// <summary>
        /// このイベントがRMB自由飛行の見回しドラッグであれば、設定に応じてdeltaを反転します。
        /// </summary>
        internal static void TryInvert(SceneView sceneView, Event current)
        {
            if (sceneView == null || current == null)
            {
                return;
            }

            if (current.type != EventType.MouseDrag || current.button != 1 || current.alt)
            {
                return;
            }

            if (Tools.viewTool != ViewTool.FPS || SceneView.mouseOverWindow != sceneView)
            {
                return;
            }

            if (!OmniSceneNavigationGestureRouter.IsNavigatorOverlayVisible(sceneView))
            {
                return;
            }

            OmniEditorSettings settings = OmniEditorSettings.instance;
            if (!settings.LookInvertHorizontal && !settings.LookInvertVertical)
            {
                return;
            }

            current.delta = OmniNavigationMath.ApplyLookInversion(
                current.delta, settings.LookInvertHorizontal, settings.LookInvertVertical);
        }
    }
}
