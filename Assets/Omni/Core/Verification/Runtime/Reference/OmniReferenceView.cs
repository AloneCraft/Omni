using System;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Omni.Verification.Reference
{
    /// <summary>
    /// 画面を分けて比べる検証 Scene の「正解の見本」の列です。<see cref="Source"/>(最新の列の Camera)と同じ位置・向き・画角から
    /// <see cref="SceneRoot"/> の下を CPU の double で描き(<see cref="OmniReferenceTracer"/>)、この Camera の前の板に貼って映します。
    /// この Camera は標準の Unity のまま(正投影)で、板だけを映します(Layer <see cref="Layer"/>)。
    /// 編集中に Camera が動いたら別のスレッドで描き直します。比較シーンでは初めから列と同じ解像度で描きます。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Camera))]
    [DefaultExecutionOrder(1100)]
    public sealed class OmniReferenceView : MonoBehaviour
    {
        /// <summary>見本の板だけを置く Layer。ほかの Camera はこの Layer を映しません。</summary>
        public const int Layer = 29;

        [Tooltip("見本と同じ視点にする、最新の列の Camera です。")]
        [SerializeField]
        private Camera m_Source;

        [Tooltip("見本に描く物の根です(Camera の祖先)。位置はこの根から double で測ります。")]
        [SerializeField]
        private Transform m_SceneRoot;

        [Tooltip("見本の絵を貼る板です(この Camera の子)。")]
        [SerializeField]
        private MeshRenderer m_Display;

        public Camera Source { get => m_Source; set => m_Source = value; }
        public Transform SceneRoot { get => m_SceneRoot; set => m_SceneRoot = value; }
        public MeshRenderer Display { get => m_Display; set => m_Display = value; }

        /// <summary>最後に貼った絵(撮影の比較に使う)。</summary>
        public OmniReferenceTracer.Image LastImage { get; private set; }

        /// <summary>最後に描いたときの、見本で再現していない物の説明。</summary>
        public string LastNotes { get; private set; } = string.Empty;

        private Texture2D m_Texture;
        private Material m_ReferenceMaterial;
        private Material m_FullscreenMaterial;
        private bool m_ProjectDecalColor;
        private bool m_FullResolutionOnly;
        private bool m_DisplayPostProcessing;
        private ReflectionProbe[] m_ReflectionProbes;
        private MaterialPropertyBlock m_Block;
        private Task<OmniReferenceTracer.Image> m_Job;
        private string m_JobKey, m_ShownKey;
        private bool m_JobFull, m_ShownFull;
        private static int s_SceneVersion;

        /// <summary>共通シーンの参照列を接続し、以前のサンプルの描画を切り離します。</summary>
        internal void Bind(Camera source, Transform sceneRoot, Material referenceMaterial = null, bool projectDecalColor = false,
            ReflectionProbe[] reflectionProbes = null, bool fullResolutionOnly = false, bool displayPostProcessing = false,
            Material fullscreenMaterial = null)
        {
            m_Source = source;
            m_SceneRoot = sceneRoot;
            m_ReferenceMaterial = referenceMaterial;
            m_FullscreenMaterial = fullscreenMaterial;
            m_ProjectDecalColor = projectDecalColor;
            m_ReflectionProbes = reflectionProbes;
            m_FullResolutionOnly = fullResolutionOnly;
            m_DisplayPostProcessing = displayPostProcessing;
            if (m_Job != null)
            {
                // ワーカーは取得済みのデータだけを使います。完了しても旧サンプルの画像を貼りません。
                _ = m_Job.ContinueWith(job => Debug.LogException(job.Exception),
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
                m_Job = null;
            }
            m_ShownKey = null;
            LastImage = null;
            LastNotes = string.Empty;
            if (m_Display != null) m_Display.SetPropertyBlock(null);
            if (m_Texture != null)
            {
                if (Application.isPlaying) Destroy(m_Texture);
                else DestroyImmediate(m_Texture);
                m_Texture = null;
            }
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update += Tick;
            UnityEditor.ObjectChangeEvents.changesPublished += OnChangesPublished;
#endif
            m_ShownKey = null;
        }

        private void OnDisable()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.update -= Tick;
            UnityEditor.ObjectChangeEvents.changesPublished -= OnChangesPublished;
#endif
        }

        private void OnDestroy()
        {
            if (m_Texture != null) DestroyImmediate(m_Texture);
        }

#if UNITY_EDITOR
        private static void OnChangesPublished(ref UnityEditor.ObjectChangeEventStream stream) => s_SceneVersion++;
#endif

        private void LateUpdate() => Tick();

        /// <summary>今の視点で、<paramref name="width"/>×<paramref name="height"/> の見本を描き終えるまで待って貼ります(撮影用)。</summary>
        public OmniReferenceTracer.Image RenderNow(int width, int height, bool captureMeshDepth = false)
        {
            if (m_Source == null || m_SceneRoot == null) throw new InvalidOperationException("正解の見本の Source と SceneRoot を設定してください。");
            m_Job?.Wait();
            m_Job = null;
            OmniReferenceScene scene = OmniReferenceScene.Capture(m_Source, m_SceneRoot, width / (float)height,
                m_ReferenceMaterial, m_ProjectDecalColor, m_ReflectionProbes, m_DisplayPostProcessing, m_FullscreenMaterial);
            LastNotes = string.Join("\n", scene.Notes);
            OmniReferenceTracer.Image image = OmniReferenceTracer.Render(scene, width, height,
                captureMeshDepth: captureMeshDepth);
            Show(image, width / (float)height);
            m_ShownKey = Key(width, height);
            m_ShownFull = true;
            return image;
        }

        private void Tick()
        {
            if (this == null || !isActiveAndEnabled || m_Source == null || m_SceneRoot == null || m_Display == null) return;
            Camera self = GetComponent<Camera>();
            if (m_Job != null)
            {
                if (!m_Job.IsCompleted) return;
                if (m_Job.IsFaulted)
                {
                    LastNotes = "見本を描けませんでした: " + m_Job.Exception?.GetBaseException().Message;
                    Debug.LogWarning(LastNotes, this);
                    m_ShownKey = m_JobKey;
                    m_ShownFull = true;
                }
                else
                {
                    Show(m_Job.Result, self.aspect);
                    m_ShownKey = m_JobKey;
                    m_ShownFull = m_JobFull;
                }
                m_Job = null;
            }
            int width = Math.Max(1, self.pixelWidth), height = Math.Max(1, self.pixelHeight);
            string key = Key(width, height);
            if (key == m_ShownKey && m_ShownFull) return;
            bool full = m_FullResolutionOnly || key == m_ShownKey;
            int divisor = full ? 1 : 4;
            OmniReferenceScene scene;
            try
            {
                scene = OmniReferenceScene.Capture(m_Source, m_SceneRoot, width / (float)height,
                    m_ReferenceMaterial, m_ProjectDecalColor, m_ReflectionProbes, m_DisplayPostProcessing, m_FullscreenMaterial);
            }
            catch (Exception exception)
            {
                LastNotes = "見本を描けませんでした: " + exception.Message;
                m_ShownKey = key;
                m_ShownFull = true;
                return;
            }
            LastNotes = string.Join("\n", scene.Notes);
            m_JobKey = key;
            m_JobFull = full;
            int w = Math.Max(1, width / divisor), h = Math.Max(1, height / divisor);
            m_Job = Task.Run(() => OmniReferenceTracer.Render(scene, w, h));
        }

        private string Key(int width, int height)
        {
            var key = new StringBuilder();
            key.Append(width).Append('x').Append(height).Append('|').Append(s_SceneVersion).Append('|').Append(m_Source.fieldOfView.ToString("R"))
                .Append('|').Append(m_Source.nearClipPlane.ToString("R")).Append('|').Append(m_Source.farClipPlane.ToString("R"));
            if (OmniReferenceScene.TryLevels(m_Source.transform, m_SceneRoot, out DLevel[] levels))
            {
                foreach (DLevel level in levels)
                    key.Append('|').Append(level.Translation).Append(level.Rotation.X.ToString("R")).Append(level.Rotation.Y.ToString("R"))
                        .Append(level.Rotation.Z.ToString("R")).Append(level.Rotation.W.ToString("R"));
            }
            return key.ToString();
        }

        private void Show(OmniReferenceTracer.Image image, float aspect)
        {
            LastImage = image;
            TextureFormat format = image.HdrPixels == null ? TextureFormat.RGBA32 : TextureFormat.RGBAFloat;
            if (m_Texture == null || m_Texture.width != image.Width || m_Texture.height != image.Height || m_Texture.format != format)
            {
                if (m_Texture != null) DestroyImmediate(m_Texture);
                m_Texture = new Texture2D(image.Width, image.Height, format, false, image.HdrPixels != null)
                {
                    name = "Omni Reference View",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                };
            }
            if (image.HdrPixels != null) m_Texture.SetPixelData(image.HdrPixels, 0);
            else m_Texture.SetPixelData(image.Pixels, 0);
            m_Texture.Apply(false, false);
            m_Block ??= new MaterialPropertyBlock();
            m_Display.GetPropertyBlock(m_Block);
            m_Block.SetTexture("_BaseMap", m_Texture);
            m_Block.SetTexture("_MainTex", m_Texture);
            m_Display.SetPropertyBlock(m_Block);
            FitDisplay(aspect);
        }

        /// <summary>板を、正投影の画面いっぱいの大きさにします。</summary>
        public void FitDisplay(float aspect)
        {
            if (m_Display == null) return;
            Camera self = GetComponent<Camera>();
            var scale = new Vector3(self.orthographicSize * 2f * aspect, self.orthographicSize * 2f, 1f);
            if ((m_Display.transform.localScale - scale).sqrMagnitude > 1e-10f) m_Display.transform.localScale = scale;
        }
    }
}
