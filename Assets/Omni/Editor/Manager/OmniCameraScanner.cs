using System;
using System.Collections.Generic;
using ScaleSpace;
using ScaleSpace.Render;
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
        /// <summary>スキャンされたカメラ情報です。</summary>
        public struct CameraInfo
        {
            public GameObject GameObject;
            public Camera Camera;
            public RadialCamera RadialCamera;
            public bool IsMainCamera;
            public bool IsActive;
            public bool HasOmniCamera;
            public string Status;
            public List<string> Warnings;
        }

        /// <summary>
        /// アクティブシーンの全カメラをスキャンします。
        /// </summary>
        public static List<CameraInfo> ScanScene()
        {
            var result = new List<CameraInfo>();
            Camera[] cameras = Object.FindObjectsByType<Camera>();

            for (int i = 0; i < cameras.Length; i++)
            {
                Camera cam = cameras[i];
                if (cam == null) continue;

                var info = new CameraInfo
                {
                    GameObject = cam.gameObject,
                    Camera = cam,
                    RadialCamera = cam.GetComponent<RadialCamera>(),
                    IsMainCamera = cam.CompareTag("MainCamera"),
                    IsActive = cam.isActiveAndEnabled,
                    Warnings = new List<string>(),
                };

                info.HasOmniCamera = info.RadialCamera != null;
                info.Status = DiagnoseStatus(info);
                result.Add(info);
            }

            return result;
        }

        private static string DiagnoseStatus(CameraInfo info)
        {
            if (!info.HasOmniCamera) return "Omni Camera なし";
            if (!info.IsActive) return "無効";
            if (info.RadialCamera != null && info.RadialCamera.isActiveAndEnabled) return "OK";
            return "コンポーネント無効";
        }

        /// <summary>
        /// Omni Camera が存在しないカメラに RadialCamera を追加します。
        /// </summary>
        public static RadialCamera AddOmniCamera(Camera camera)
        {
            if (camera == null) return null;
            return RadialCamera.GetOrAdd(camera);
        }

        /// <summary>
        /// シーン内の RadiaCamera コンポーネントの総数を返します。
        /// </summary>
        public static int CountOmniCameras()
        {
            return Object.FindObjectsByType<RadialCamera>().Length;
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
        // 上の ScanScene() / CountAllCameras() はどのタブにも配線されていない
        // 既存の未使用ユーティリティで、非アクティブなカメラを除外します。
        // 統合スイッチはシーン全体を確実に切り替える必要があるため、
        // 別途ここで「非アクティブを含む・複数シーンをまたぐ・Prefab Stage は除外」
        // という規則の列挙を用意します（RadialSceneMaterialState.EnumerateRenderers
        // と同じ規則。食い違うと「切替完了のはずなのに一覧では未完了」という
        // 不整合が起きるため、両者は必ず揃えること）。

        /// <summary>
        /// ロード済み全シーンのカメラを列挙します。非アクティブな GameObject も含み、
        /// Prefab Stage を開いている間はそのシーンを除外します。
        /// </summary>
        public static IEnumerable<Camera> EnumerateCameras()
        {
            Camera[] all = Object.FindObjectsByType<Camera>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);

            foreach (Camera c in all)
            {
                if (c == null) continue;
                if (EditorSceneManager.IsPreviewScene(c.gameObject.scene)) continue;
                yield return c;
            }
        }

        /// <summary>
        /// 指定カメラへ <see cref="RadialCamera"/> を追加します（Undo 対応）。
        /// 既に付いている場合は何もしません。
        /// </summary>
        public static void AddRadialCameraComponents(IEnumerable<Camera> cameras)
        {
            foreach (Camera cam in cameras)
            {
                if (cam == null || cam.TryGetComponent(out RadialCamera _)) continue;
                Undo.AddComponent<RadialCamera>(cam.gameObject);
            }
        }

        /// <summary>指定 <see cref="RadialCamera"/> 群を有効化します（Undo 対応）。</summary>
        public static void EnableRadialCameraComponents(IEnumerable<RadialCamera> components)
        {
            foreach (RadialCamera rc in components)
            {
                if (rc == null || rc.enabled) continue;
                Undo.RecordObject(rc, "Enable RadialCamera");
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
                    Undo.RecordObject(rc, "Disable RadialCamera");
                    rc.enabled = false;
                }

                if (rc.TryGetComponent(out Camera cam))
                {
                    RadialGlobalRenderSystem.RestoreCameraOverrides(cam);
                }
            }
        }

        /// <summary>指定 <see cref="RadialCamera"/> 群を削除します（Undo 対応）。</summary>
        public static void RemoveRadialCameraComponents(IEnumerable<RadialCamera> components)
        {
            foreach (RadialCamera rc in components)
            {
                if (rc == null) continue;
                Undo.DestroyObjectImmediate(rc);
            }
        }
    }
}
