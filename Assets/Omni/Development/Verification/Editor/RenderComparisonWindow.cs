using System;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Omni.Verification.Editor
{
    /// <summary>小規模 URP シーンの同一フレームを左右に表示する、開発用プレビューです。</summary>
    internal sealed class RenderComparisonWindow : EditorWindow
    {
        private Camera m_Source;
        private float m_LogicalNear = 0.03f;
        private Texture2D m_Standard;
        private Texture2D m_Radial;
        private string m_Error;
        private bool m_Pending;

        [MenuItem("Window/Omni Development/Render Comparison")]
        private static void Open() => GetWindow<RenderComparisonWindow>("Omni Render Comparison");

        private void OnGUI()
        {
            m_Source = (Camera)EditorGUILayout.ObjectField("元のゲームカメラ", m_Source, typeof(Camera), true);
            m_LogicalNear = EditorGUILayout.FloatField("論理 near (m)", m_LogicalNear);
            using (new EditorGUI.DisabledScope(!EditorApplication.isPlaying || m_Source == null || m_Pending))
            {
                if (GUILayout.Button("同一フレームを比較"))
                {
                    m_Pending = true;
                    EditorApplication.delayCall += CapturePreview;
                }
            }

            if (!string.IsNullOrEmpty(m_Error))
            {
                EditorGUILayout.HelpBox(m_Error, MessageType.Error);
            }
            if (m_Standard == null || m_Radial == null)
            {
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawPreview("標準", m_Standard);
                DrawPreview("対数", m_Radial);
            }
        }

        private void CapturePreview()
        {
            m_Pending = false;
            m_Error = null;
            ReleaseImages();
            try
            {
                if (m_Source == null || !Omni.Logical.Scalar.TryFromFloat(m_LogicalNear, out var near))
                {
                    throw new InvalidOperationException("元のカメラと有限な論理 near が必要です。");
                }

                var pair = RenderComparisonCameraPair.Capture(m_Source, m_Source.pixelWidth, m_Source.pixelHeight, near);
                m_Standard = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
                m_Radial = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
                if (!m_Standard.LoadImage(pair.Standard) || !m_Radial.LoadImage(pair.Radial))
                {
                    throw new InvalidOperationException("撮影画像を表示できません。");
                }
            }
            catch (Exception exception)
            {
                ReleaseImages();
                m_Error = exception.Message;
            }
            Repaint();
        }

        private static void DrawPreview(string label, Texture2D image)
        {
            using (new EditorGUILayout.VerticalScope())
            {
                EditorGUILayout.LabelField(label);
                Rect rect = GUILayoutUtility.GetAspectRect((float)image.width / image.height);
                EditorGUI.DrawPreviewTexture(rect, image, null, ScaleMode.ScaleToFit);
            }
        }

        private void OnEnable() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

        private void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingPlayMode)
            {
                CancelPreview();
            }
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            CancelPreview();
        }

        private void CancelPreview()
        {
            EditorApplication.delayCall -= CapturePreview;
            m_Pending = false;
            ReleaseImages();
        }

        private void ReleaseImages()
        {
            if (m_Standard != null)
            {
                Object.DestroyImmediate(m_Standard);
            }
            if (m_Radial != null)
            {
                Object.DestroyImmediate(m_Radial);
            }
            m_Standard = null;
            m_Radial = null;
        }
    }
}
