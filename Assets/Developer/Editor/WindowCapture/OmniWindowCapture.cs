using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Omni.Development.WindowCapture
{
    /// <summary>
    /// Editor の窓(Scene View・Game View)の絵を、利用者が見ているとおりに撮る、試験と自動操作のための部品です。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 比較表示の変形前・変形後・輪郭・対応点の線・Overlay・Game View の UI まで写ります。
    /// カメラだけを描き直す撮影(<c>capture-sceneview</c>)では、Handles や GL で描く重ね描きが写らないため、
    /// AI が見た目を確かめられるように作りました(2026-11-24、利用者の提案)。
    /// </para>
    /// <para>
    /// 窓の描画を読み出す Unity 内部の <c>GUIView.GrabPixels</c> を使います。窓が他の窓に隠れていても、
    /// Editor が前面でなくても、窓自身の描画を読むので写ります。内部の関数なので、Unity の版が変わって
    /// 見つからないときは <see cref="IsAvailable"/> が false になり、撮影は例外で止まります(黙って空の絵を返さない)。
    /// </para>
    /// <para>
    /// 写るのは、窓が最後に描いた絵です。設定を変えた直後に撮るときは、描き直し(Repaint)を待ってから撮ります。
    /// </para>
    /// </remarks>
    public static class OmniWindowCapture
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>この Unity の版で、窓の撮影に使う内部の関数が見つかるかを返します。</summary>
        public static bool IsAvailable =>
            typeof(EditorWindow).GetField("m_Parent", Flags) != null &&
            FindGrabMethod(typeof(EditorWindow).Assembly.GetType("UnityEditor.GUIView")) != null;

        /// <summary>開いている Game View の窓を返します。無ければ null です。</summary>
        public static EditorWindow FindGameView()
        {
            foreach (EditorWindow window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (window != null && window.GetType().Name == "GameView")
                {
                    return window;
                }
            }

            return null;
        }

        /// <summary>最後に使われた Scene View の窓の絵を PNG へ書き、結果の文を返します。</summary>
        public static string SaveSceneView(string path)
        {
            SceneView view = SceneView.lastActiveSceneView;
            if (view == null)
            {
                throw new InvalidOperationException("No Scene View is open.");
            }

            return SaveWindow(view, path);
        }

        /// <summary>開いている Game View の窓の絵を PNG へ書き、結果の文を返します。</summary>
        public static string SaveGameView(string path)
        {
            EditorWindow view = FindGameView();
            if (view == null)
            {
                throw new InvalidOperationException("No Game View is open.");
            }

            return SaveWindow(view, path);
        }

        /// <summary>窓の絵を PNG へ書き、結果の文(窓の種類・保存先・大きさ)を返します。</summary>
        public static string SaveWindow(EditorWindow window, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
                !string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("The window capture requires an absolute .png output path.", nameof(path));
            }

            Texture2D image = Capture(window);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, image.EncodeToPNG());
                return window.GetType().Name + " window capture saved: " + path + " size=" + image.width + "x" + image.height;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(image);
            }
        }

        /// <summary>
        /// 窓の絵を、画面と同じ向き(上が上)の <see cref="Texture2D"/> で返します。試験で画素を直接調べるときに使います。
        /// 返した絵は、呼び出し側が <see cref="UnityEngine.Object.DestroyImmediate(UnityEngine.Object)"/> で片付けます。
        /// </summary>
        public static Texture2D Capture(EditorWindow window)
        {
            if (window == null)
            {
                throw new ArgumentNullException(nameof(window));
            }

            object parent = typeof(EditorWindow).GetField("m_Parent", Flags)?.GetValue(window);
            MethodInfo grab = FindGrabMethod(parent?.GetType());
            if (parent == null || grab == null)
            {
                throw new InvalidOperationException("GUIView.GrabPixels is not available in this Unity version.");
            }

            // Inspector の窓を読むと、表示中でも隠れていても、D3D12 で Unity が落ちた
            // (2026-11-28 に 3 回。GfxDeviceD3D12Base::GrabIntoRenderTexture の中。原因は未解明)。
            // Scene View・Game View・Hierarchy・Omni Manager は撮れた。Inspector は読まずに止める。
            if (window.GetType().FullName == "UnityEditor.InspectorWindow")
            {
                throw new InvalidOperationException("Capturing the Inspector with GrabPixels crashes Unity on D3D12. Use an OS window capture instead.");
            }

            // 画面に出ていない窓(ドッキングした場所の裏のタブ)は、最後に描いた絵が無いことがあるので読まない。
            if (!IsShown(window, parent))
            {
                throw new InvalidOperationException(window.GetType().Name + " is not shown now (a hidden tab). Show it before capturing.");
            }

            float scale = EditorGUIUtility.pixelsPerPoint;
            int width = Mathf.Max(1, Mathf.RoundToInt(window.position.width * scale));
            int height = Mathf.Max(1, Mathf.RoundToInt(window.position.height * scale));
            var target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
            target.Create();
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture previous = RenderTexture.active;
            try
            {
                grab.Invoke(parent, new object[] { target, new Rect(0, 0, width, height) });
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                // 窓の描画は上下が逆に入るので、行を入れ替えて画面と同じ向きにする。
                Color32[] pixels = image.GetPixels32();
                var flipped = new Color32[pixels.Length];
                for (int row = 0; row < height; row++)
                {
                    Array.Copy(pixels, row * width, flipped, (height - 1 - row) * width, width);
                }

                image.SetPixels32(flipped);
                image.Apply();
                return image;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(image);
                throw;
            }
            finally
            {
                RenderTexture.active = previous;
                target.Release();
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        /// <summary>窓が、いま画面に出ているか(ドッキングした場所で、表のタブか)を返します。</summary>
        public static bool IsShown(EditorWindow window)
        {
            object parent = window == null ? null : typeof(EditorWindow).GetField("m_Parent", Flags)?.GetValue(window);
            return parent != null && IsShown(window, parent);
        }

        private static bool IsShown(EditorWindow window, object parent)
        {
            // HostView(DockArea を含む)の actualView が、表に出ている窓。
            PropertyInfo actualView = parent.GetType().GetProperty("actualView", Flags);
            return actualView != null && ReferenceEquals(actualView.GetValue(parent), window);
        }

        private static MethodInfo FindGrabMethod(Type viewType)
        {
            return viewType?.GetMethod("GrabPixels", Flags, null, new[] { typeof(RenderTexture), typeof(Rect) }, null);
        }
    }
}
