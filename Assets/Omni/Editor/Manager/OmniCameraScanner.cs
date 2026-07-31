using System;
using System.Collections.Generic;
using ScaleSpace;
using UnityEditor;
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
            Camera[] cameras = Object.FindObjectsByType<Camera>(FindObjectsSortMode.None);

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
            return Object.FindObjectsByType<RadialCamera>(FindObjectsSortMode.None).Length;
        }

        /// <summary>
        /// シーン内の Camera コンポーネントの総数を返します。
        /// </summary>
        public static int CountAllCameras()
        {
            return Object.FindObjectsByType<Camera>(FindObjectsSortMode.None).Length;
        }
    }
}
