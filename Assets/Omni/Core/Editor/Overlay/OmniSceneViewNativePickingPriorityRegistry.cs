using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// Scene Viewの標準Pickingへ実描画を提出するEditor拡張が、Omniの
    /// Radial GameObject pickerより先に入力を受け取るための登録先です。
    /// </summary>
    /// <remarks>
    /// 登録はScene View CameraのEntity ID単位です。拡張側が登録ハンドルを
    /// 破棄するまで有効ですが、predicateがfalseなら入力を所有しません。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniSceneViewNativePickingPriorityRegistry
    {
        private sealed class Registration : IDisposable
        {
            internal readonly ulong CameraId;
            internal readonly Func<bool> IsLive;
            internal bool Active = true;
            private bool m_ExceptionReported;

            internal Registration(ulong cameraId, Func<bool> isLive)
            {
                CameraId = cameraId;
                IsLive = isLive;
            }

            public void Dispose()
            {
                if (!Active)
                {
                    return;
                }

                Active = false;
                s_Registrations.Remove(this);
            }

            internal void ReportException(Exception exception)
            {
                if (m_ExceptionReported)
                {
                    return;
                }

                m_ExceptionReported = true;
                Debug.LogException(exception);
            }
        }

        private static readonly List<Registration> s_Registrations = new();

        static OmniSceneViewNativePickingPriorityRegistry()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Clear;
            EditorApplication.quitting += Clear;
        }

        /// <summary>
        /// 指定Scene View Cameraに標準Picking優先権を登録します。
        /// 複数登録は独立し、返されたハンドルをDisposeするとその登録だけを解除します。
        /// </summary>
        internal static IDisposable Register(Camera sceneViewCamera, Func<bool> isLive)
        {
            if (sceneViewCamera == null ||
                sceneViewCamera.cameraType != CameraType.SceneView)
            {
                throw new ArgumentException(
                    "A live Scene View camera is required.", nameof(sceneViewCamera));
            }

            if (isLive == null)
            {
                throw new ArgumentNullException(nameof(isLive));
            }

            var registration = new Registration(
                EntityId.ToULong(sceneViewCamera.GetEntityId()), isLive);
            s_Registrations.Add(registration);
            return registration;
        }

        /// <summary>現在のScene Viewに生存中の標準Picking経路がある場合だけtrueです。</summary>
        internal static bool HasPriority(SceneView sceneView)
        {
            Camera camera = sceneView != null ? sceneView.camera : null;
            if (camera == null || camera.cameraType != CameraType.SceneView)
            {
                return false;
            }

            ulong cameraId = EntityId.ToULong(camera.GetEntityId());
            for (int index = s_Registrations.Count - 1; index >= 0; index--)
            {
                Registration registration = s_Registrations[index];
                if (!registration.Active || registration.CameraId != cameraId)
                {
                    continue;
                }

                try
                {
                    if (registration.IsLive())
                    {
                        return true;
                    }
                }
                catch (Exception exception)
                {
                    registration.ReportException(exception);
                    registration.Dispose();
                }
            }

            return false;
        }

        private static void Clear()
        {
            foreach (Registration registration in s_Registrations)
            {
                registration.Active = false;
            }
            s_Registrations.Clear();
        }
    }
}
