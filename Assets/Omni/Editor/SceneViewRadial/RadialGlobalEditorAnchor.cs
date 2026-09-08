using Omni;
using Omni.Core;
using Omni.Editor.State;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewRadial
{
    /// <summary>
    /// GPU頂点ワープの中心をSceneViewカメラへ移すための隠しプロキシです。
    /// <see cref="Omni.RadialGlobalRenderSystem"/> は
    /// <see cref="RadialCamera"/> の transform.position をワープ中心として読むため、
    /// SceneViewカメラに追従するダミーのGameObjectを1つだけ用意し、そこへドライバを載せます。
    /// <para>
    /// Play モード中もこのアンカーは生き続けます（Scene View が Play 中もワープを継続する
    /// ようになったため）。境界（Domain Reload・Play モード終了）を跨いで孤児化しないよう、
    /// 明示的に後始末します。
    /// </para>
    /// </summary>
    [InitializeOnLoad]
    internal static class RadialGlobalEditorAnchor
    {
        private const string AnchorName = "[Omni] SceneView Radial Anchor";

        private static GameObject s_AnchorObject;
        private static RadialCamera s_Driver;

        static RadialGlobalEditorAnchor()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        internal static RadialCamera Current => s_Driver;

        internal static RadialCamera Update(
            Vector3 worldPosition, float nearClipPlane, in RadialSettings settings)
        {
            return Update(worldPosition, nearClipPlane, settings,
                OmniEditorSettings.instance.RadialLogicalNearClip);
        }

        /// <summary>描画中のビューが所有するNearを明示して適用します。</summary>
        internal static RadialCamera Update(
            Vector3 worldPosition, float nearClipPlane, in RadialSettings settings,
            in LogicalScalar logicalNear)
        {
            EnsureCreated();
            if (s_Driver == null) return null;

            s_AnchorObject.transform.position = worldPosition;

            // 実際に描画中のSceneViewカメラのNear Clipへ同期する。未同期のままだとUnity既定値
            // （0.1）のまま固定される。
            //
            // これは ApplyTo より前に行う必要がある。View Scale (M) は
            // Camera.nearClipPlane / RadialCamera.nearClip で決まり、ApplyTo は設定の M から
            // 逆算して nearClip を書くため、分子である Near Clip が古いままだと
            // SceneView の実際の描画と食い違う M が焼き付く。
            if (s_Driver.TryGetComponent(out Camera camera) && camera.nearClipPlane != nearClipPlane)
            {
                camera.nearClipPlane = nearClipPlane;
            }

            settings.ApplyTo(s_Driver);

            // Scene View自身が中心のときのNear/Farは、借りてきたカーブ（Mode/Scale/Radius）とは
            // 独立に、Omniオーバーレイでユーザーが調整する専用の値を正本にする。ApplyToが
            // ViewScaleから逆算したnearClipや、カーブ由来のfarClipをここで明示的に上書きする。
            // RadialCamera.EffectiveNearClip/EffectiveFarClipが非正・非有限値を
            // DefaultNearClip/DefaultFarClipへ丸めるため、ここでの追加検証は不要。
            s_Driver.nearClip = logicalNear;
            s_Driver.farClip = OmniEditorSettings.instance.RadialLogicalFarClip;

            return s_Driver;
        }

        internal static void Dispose()
        {
            if (s_AnchorObject != null)
            {
                // Play モード中は DestroyImmediate が使えないため Destroy を使う。
                if (Application.isPlaying)
                    Object.Destroy(s_AnchorObject);
                else
                    Object.DestroyImmediate(s_AnchorObject);
            }

            s_AnchorObject = null;
            s_Driver = null;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            // Play モードを抜けた直後の隠しアンカーは、次の Update() 呼び出しで
            // 作り直されるので破棄してよい。跨いだまま残すと Hierarchy の Debug 表示上で
            // 孤児化した GameObject が積み上がる。
            if (change == PlayModeStateChange.EnteredEditMode)
                Dispose();
        }

        private static void EnsureCreated()
        {
            if (s_AnchorObject != null && s_Driver != null) return;

            Dispose();

            s_AnchorObject = new GameObject(AnchorName)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };

            // RadialCameraはCameraを自動追加しなくなった（[RequireComponent]廃止。
            // Camera削除時にRadialCameraを道連れに削除する仕様にしたため）。ここでは
            // RadialCamera追加前に明示的にCameraを用意する。
            Camera camera = s_AnchorObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.cullingMask = 0;

            s_Driver = s_AnchorObject.AddComponent<RadialCamera>();
        }
    }
}
