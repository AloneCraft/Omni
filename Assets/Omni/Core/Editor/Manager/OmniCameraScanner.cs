using System;
using System.Collections.Generic;
using Omni;
using Omni.Localization;
using Omni.Observer;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// シーン内カメラのスキャンと診断を行うクラスです。
    /// </summary>
    public static class OmniCameraScanner
    {
        /// <summary>
        /// シーン内の RadiaCamera コンポーネントの総数を返します。
        /// </summary>
        public static int CountOmniCameras()
        {
            // 自動付与のRadialCameraはDontSaveInEditorでFindObjectsByType<RadialCamera>に出ないため、Cameraを経由して数えます。
            var drivers = new List<RadialCamera>();
            RadialCamera.FindAll(drivers);
            return drivers.Count;
        }

        /// <summary>
        /// シーン内の Camera コンポーネントの総数を返します。
        /// </summary>
        public static int CountAllCameras()
        {
            return Object.FindObjectsByType<Camera>().Length;
        }

        // ── 全カメラ一括操作（Unity/Radial 統合スイッチ用）─────────────
        //
        // 上の CountOmniCameras() / CountAllCameras() は OmniSceneScanner のサマリー集計用で、
        // 非アクティブなカメラを除外します。統合スイッチはシーン全体を確実に切り替える
        // 必要があるため、別途ここで「非アクティブを含む・複数シーンをまたぐ・
        // Prefab Stage は除外」という規則の列挙を用意します（RadialSceneMaterialState.
        // EnumerateRenderers と同じ規則。食い違うと「切替完了のはずなのに一覧では
        // 未完了」という不整合が起きるため、両者は必ず揃えること）。

        /// <summary>
        /// ロード済み全シーンのカメラを列挙します。非アクティブな GameObject も含み、
        /// Prefab Stage を開いている間はそのシーンを除外します。
        /// </summary>
        public static IEnumerable<Camera> EnumerateCameras()
        {
            Camera[] all = Object.FindObjectsByType<Camera>(
                FindObjectsInactive.Include);

            foreach (Camera c in all)
            {
                if (c == null) continue;
                if (EditorSceneManager.IsPreviewScene(c.gameObject.scene)) continue;
                if (!Omni.Converter.RadialSwitchSceneScope.Includes(c.gameObject.scene)) continue;
                if (!IsRadialSwitchTarget(c)) continue;
                yield return c;
            }
        }

        /// <summary>
        /// 統合スイッチが <see cref="RadialCamera"/> を追加・有効化・無効化してよいカメラかを返します。
        /// <para>
        /// 保存されない隠しカメラ（Scene View の隠しアンカー等。<c>WarpCameraSelection</c> と同じ規則）と、
        /// 観察Rigの枠カメラは対象外です。観察カメラに <see cref="RadialCamera"/> を付けると、描画カメラ自身が
        /// ワープ中心（Owner）になり、メインカメラの変形後の世界を観察できなくなります。
        /// </para>
        /// </summary>
        public static bool IsRadialSwitchTarget(Camera camera)
        {
            if (camera == null) return false;
            if ((camera.hideFlags & (HideFlags.HideAndDontSave | HideFlags.DontSave)) != 0) return false;
            // 標準の Unity のまま比べる Camera(RadialSwitchExcludedCamera)も対象外。
            return camera.GetComponentInParent<RadialObserverSlot>(true) == null &&
                camera.GetComponentInParent<RadialSwitchExcludedCamera>(true) == null;
        }

        private static Func<UnityEngine.SceneManagement.Scene, bool> s_SceneMaterialsRadialOverrideForTests;

        /// <summary>テスト用: Sceneの対数判定を差し替えます。nullで元に戻します。</summary>
        internal static void SetSceneMaterialsRadialOverrideForTests(
            Func<UnityEngine.SceneManagement.Scene, bool> probe)
        {
            s_SceneMaterialsRadialOverrideForTests = probe;
        }

        /// <summary>
        /// このSceneのMaterialが対数（Radial）になっているかを返します。対数レンダリングの記録がある間の
        /// RadialCameraの自動付与は、この判定がtrueのSceneだけに行います。標準のMaterialのSceneへ
        /// RadialCameraを付けると、LogicalTransform配下の標準Materialが安全側で非表示になり、
        /// Sceneを標準では見られなくなるためです。
        /// <para>
        /// 対数のMaterial（適用済み・対数契約を直接実装・変換エラーの診断表示）、または
        /// 対数の描画準備が済んだVFX、または実行時に対数Materialを生成する設定済みの水面が1つ以上あり、
        /// 対数へ変換できるのに標準のままのMaterialが無いときだけtrueです。
        /// </para>
        /// </summary>
        public static bool IsSceneMaterialsRadial(UnityEngine.SceneManagement.Scene scene)
        {
            if (s_SceneMaterialsRadialOverrideForTests != null)
            {
                return s_SceneMaterialsRadialOverrideForTests(scene);
            }

            if (!scene.IsValid() || !scene.isLoaded)
            {
                return false;
            }

            Omni.Converter.RadialSceneState state = Omni.Converter.RadialSceneMaterialState.Scan(scene);
            return state.ApplicableSlots == 0 && (state.AppliedSlots + state.NativeRadialSlots +
                state.DiagnosticSlots > 0 || OmniWaterSurfaceConverter.HasSurface(scene) ||
                Omni.Converter.RadialVfxBackend.HasReadyRenderOutputs(scene));
        }

        /// <summary>
        /// 1つのSceneの切替対象カメラへ <see cref="RadialCamera"/> を付けて有効にします
        /// （<see cref="OmniRenderingModeSettings"/> の対数モード用）。Undoへ記録せず、Sceneを
        /// 未保存（dirty）にもしません。PlayとBuildの処理中に呼ばれるためと、開くたびに保存を
        /// 求めないためです。
        /// </summary>
        /// <returns>追加または有効化したカメラの数です。</returns>
        /// <param name="onChanged">付けた・有効にしたRadialCameraごとに呼びます（第2引数は新規に付けたか）。</param>
        public static int EnsureRadialCameras(
            UnityEngine.SceneManagement.Scene scene, Action<RadialCamera, bool> onChanged = null)
        {
            if (!scene.IsValid() || !scene.isLoaded ||
                !Omni.Converter.RadialSwitchSceneScope.Includes(scene))
            {
                return 0;
            }

            int changed = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Camera camera in root.GetComponentsInChildren<Camera>(true))
                {
                    if (!IsRadialSwitchTarget(camera))
                    {
                        continue;
                    }

                    if (!camera.TryGetComponent(out RadialCamera radial))
                    {
                        RadialCamera added = RadialCamera.GetOrAdd(camera);
                        InheritCameraFarClip(camera, added);
                        onChanged?.Invoke(added, true);
                        changed++;
                    }
                    else if (!radial.enabled)
                    {
                        radial.enabled = true;
                        onChanged?.Invoke(radial, false);
                        changed++;
                    }
                }
            }

            return changed;
        }

        /// <summary>
        /// 指定カメラへ <see cref="RadialCamera"/> を追加します（Undo 対応）。
        /// 既に付いている場合は何もしません。
        /// <para>
        /// 付けたComponentは <see cref="HideFlags.DontSaveInEditor"/> にします。切替が足した分をSceneファイルへ書かず、
        /// 標準へ戻す／対数モードの記録が標準になったときに <c>OmniRenderingModeAutoApply</c> が外すためです
        /// （自動付与と同じ扱い）。保存すると、標準へ戻した後も無効なRadialCameraがgitの差分として残ります。
        /// </para>
        /// </summary>
        public static void AddRadialCameraComponents(IEnumerable<Camera> cameras)
        {
            foreach (Camera cam in cameras)
            {
                if (cam == null || cam.TryGetComponent(out RadialCamera _)) continue;
                RadialCamera added = Undo.AddComponent<RadialCamera>(cam.gameObject);
                if (added != null)
                {
                    added.SetIdentityViewScale();
                    InheritCameraFarClip(cam, added);
                    added.hideFlags |= HideFlags.DontSaveInEditor;
                }
            }
        }

        // 自動付与の初回だけ。Logical のカメラでは Unity の遠面は巨大空間の表示範囲を表さない。
        private static void InheritCameraFarClip(Camera camera, RadialCamera added)
        {
            if (camera.cameraType != CameraType.Game ||
                camera.GetComponentInParent<Omni.Logical.Transform>(true) != null)
                return;

            float far = RadialCameraProjectionOverrides.GetAuthoredClipRange(camera).y;
            if (Omni.Logical.Scalar.TryFromFloat(far, out var logicalFar) && logicalFar > added.EffectiveNearClip)
                added.farClip = logicalFar;
        }

        /// <summary>指定 <see cref="RadialCamera"/> 群を有効化します（Undo 対応）。</summary>
        public static void EnableRadialCameraComponents(IEnumerable<RadialCamera> components)
        {
            foreach (RadialCamera rc in components)
            {
                if (rc == null || rc.enabled) continue;
                Undo.RecordObject(rc, OmniL10n.Tr("Enable RadialCamera"));
                rc.enabled = true;
            }
        }

        /// <summary>
        /// 指定 <see cref="RadialCamera"/> 群を無効化します（Undo 対応）。
        /// <para>
        /// 無効化と同時に、そのカメラの <see cref="Camera.cullingMatrix"/> /
        /// <see cref="Camera.projectionMatrix"/> の上書き（非シリアライズのネイティブ実行時
        /// プロパティ）も同期的に復元します。これらは Radial 描画中に上書きされたカメラが
        /// 再描画されて初めて元に戻る仕組みのため、無効化した後そのカメラが一度も描画されずに
        /// 終わると上書きが永久に残り、以後そのカメラが何も描画しなくなる不具合があったためです。
        /// </para>
        /// </summary>
        public static void DisableRadialCameraComponents(IEnumerable<RadialCamera> components)
        {
            foreach (RadialCamera rc in components)
            {
                if (rc == null) continue;

                if (rc.enabled)
                {
                    Undo.RecordObject(rc, OmniL10n.Tr("Disable RadialCamera"));
                    rc.enabled = false;
                }

                if (rc.TryGetComponent(out Camera cam))
                {
                    RadialGlobalRenderSystem.RestoreCameraOverrides(cam);
                }
            }
        }
    }
}
