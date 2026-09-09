using Omni.Editor.Viewport;
using System;
using System.Reflection;
using Omni.Localization;
using UnityEditor;

namespace Omni.Editor.SceneViewNavigation
{
    /// <summary>
    /// Unity標準<c>SceneViewMotion.HandleMouseDrag</c>のFPSケースを<c>Use()</c>で止めた際に
    /// 失われる副作用のうち、見た目にだけ関わるものを肩代わりします。
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>対象は2つだけです。</b><c>view.pivot</c>の再計算は
    /// <see cref="SceneViewLogical.SceneViewCameraSyncMath.ComputePivotOffset"/>が同じ式で
    /// 既に行っているため肩代わり不要です。ここで扱うのは、Unity標準のFPSケースにだけ
    /// 実装が存在し、他に代替経路が無い2つのinternalメンバーだけです。
    /// </para>
    /// <para>
    /// <b><see cref="TryUpdateOrientationGizmos"/>。</b>隅の方位ギズモ（axis cube）のラベル向きは
    /// <c>SceneView.UpdateOrientationGizmos()</c>を呼ばない限り更新されません。呼ばなくても
    /// カメラの向き自体は正しく変わるため、これが解決できない場合はギズモの表示が一時的に
    /// 古いままになるだけの軽微な劣化に留まります。
    /// </para>
    /// <para>
    /// <b><see cref="TryClearViewLockedToObject"/>。</b>Unity標準はPerspectiveのFPSケースでのみ
    /// <c>view.viewIsLockedToObject = false</c>を行い、Orthographic分岐（Orbit相当）では触れません。
    /// ここでも同じ条件（Perspectiveのみ）で呼び出し元が判定してから使う想定です。
    /// </para>
    /// <para>
    /// <b>リフレクションの作法。</b><see cref="OmniNativeFlySuppressor"/>の完成形をそのまま
    /// 踏襲します。1回だけ遅延解決し、メンバーが見つからなければ以後は黙って何もしません。
    /// <c>m_Speed</c>の抑止と違い、ここで扱う2つはどちらも「戻せなくなる」種類の状態を持たない
    /// （呼ばなかった次のフレームで自然に追従する）ため、解決失敗を機能停止のトリガーにはしません。
    /// </para>
    /// </remarks>
    internal static class OmniSceneViewMotionBridge
    {
        private static bool s_Resolved;
        private static MethodInfo s_UpdateOrientationGizmosMethod;
        private static PropertyInfo s_ViewIsLockedToObjectProperty;
        private static string s_Diagnostic = OmniL10n.Tr("unresolved");

        /// <summary>隅の方位ギズモのラベル向きを、現在の<c>sceneView.rotation</c>へ合わせます。</summary>
        internal static bool TryUpdateOrientationGizmos(SceneView sceneView)
        {
            EnsureResolved();
            if (sceneView == null || s_UpdateOrientationGizmosMethod == null)
            {
                return false;
            }

            try
            {
                s_UpdateOrientationGizmosMethod.Invoke(sceneView, null);
                return true;
            }
            catch (Exception exception)
            {
                DisableOrientationGizmos(OmniL10n.Tr(
                    "An exception occurred while invoking UpdateOrientationGizmos: {0}",
                    exception.Message));
                return false;
            }
        }

        /// <summary>PerspectiveのRMB Look適用直後に、ロック中の注視対象追従を解除します。</summary>
        internal static bool TryClearViewLockedToObject(SceneView sceneView)
        {
            EnsureResolved();
            if (sceneView == null || s_ViewIsLockedToObjectProperty == null)
            {
                return false;
            }

            try
            {
                s_ViewIsLockedToObjectProperty.SetValue(sceneView, false);
                return true;
            }
            catch (Exception exception)
            {
                DisableViewLock(OmniL10n.Tr(
                    "An exception occurred while writing viewIsLockedToObject: {0}",
                    exception.Message));
                return false;
            }
        }

        private static void DisableOrientationGizmos(string reason)
        {
            s_UpdateOrientationGizmosMethod = null;
            s_Diagnostic = reason;
        }

        private static void DisableViewLock(string reason)
        {
            s_ViewIsLockedToObjectProperty = null;
            s_Diagnostic = reason;
        }

        private static void EnsureResolved()
        {
            if (s_Resolved)
            {
                return;
            }

            // 解決処理より前にフラグを立てます。失敗しても再試行ループになりません。
            s_Resolved = true;

            s_UpdateOrientationGizmosMethod = typeof(SceneView).GetMethod(
                "UpdateOrientationGizmos", BindingFlags.Instance | BindingFlags.NonPublic);
            if (s_UpdateOrientationGizmosMethod == null)
            {
                s_Diagnostic = OmniL10n.Tr(
                    "Could not resolve SceneView.UpdateOrientationGizmos " +
                    "(orientation gizmo will lag during RMB look).");
            }

            s_ViewIsLockedToObjectProperty = typeof(SceneView).GetProperty(
                "viewIsLockedToObject", BindingFlags.Instance | BindingFlags.NonPublic);
            if (s_ViewIsLockedToObjectProperty == null)
            {
                s_Diagnostic = OmniL10n.Tr(
                    "Could not resolve SceneView.viewIsLockedToObject " +
                    "(locked-object follow will not be cleared by RMB look).");
            }
        }
    }
}
