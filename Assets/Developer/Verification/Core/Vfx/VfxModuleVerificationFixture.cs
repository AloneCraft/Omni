using System.Collections.Generic;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.Verification.Vfx
{
    /// <summary>
    /// VFX の出力の Module Scene の部品の参照を持ちます（生成器が置き、採点と Scene の操作が使います）。
    /// <para>
    /// 近い群は VFX と参照メッシュを並べ、遠い群（写像が効く距離）は同じ場所に重ねます。
    /// 採点は表示を切り替えて片方ずつ撮ります（<see cref="SetDisplay"/>）。
    /// </para>
    /// </summary>
    public sealed class VfxModuleVerificationFixture : MonoBehaviour
    {
        /// <summary>撮るときに表示するもの。</summary>
        public enum Display
        {
            All,
            NearVfx,
            FarVfx,
            FarReference,
            /// <summary>VFX も参照メッシュも隠し、受け面などの周りの物だけを表示する（VFX が描いた画素を数える土台）。</summary>
            None,
        }

        [SerializeField] private string m_Module;
        [SerializeField] private Camera m_Camera;
        [SerializeField] private VisualEffect m_NearEffect;
        [SerializeField] private VisualEffect m_FarEffect;
        [SerializeField] private Renderer[] m_NearReference = new Renderer[0];
        [SerializeField] private Renderer[] m_FarReference = new Renderer[0];
        [SerializeField] private Renderer[] m_Environment = new Renderer[0];
        [SerializeField] private bool m_FogEnabled;

        public string Module => m_Module;
        public Camera Camera => m_Camera;
        public VisualEffect NearEffect => m_NearEffect;
        public VisualEffect FarEffect => m_FarEffect;
        public IReadOnlyList<Renderer> NearReference => m_NearReference;
        public IReadOnlyList<Renderer> FarReference => m_FarReference;

        /// <summary>受け面や影を落とす板など、VFX でも参照でもない物（どの撮影でも表示したまま）。</summary>
        public IReadOnlyList<Renderer> Environment => m_Environment;

        public VfxModuleDefinition Definition => VfxModuleDefinitions.Find(m_Module);

        public void Configure(string module, Camera camera, VisualEffect nearEffect, VisualEffect farEffect,
            Renderer[] nearReference, Renderer[] farReference, Renderer[] environment)
        {
            m_Module = module;
            m_Camera = camera;
            m_NearEffect = nearEffect;
            m_FarEffect = farEffect;
            m_NearReference = nearReference ?? new Renderer[0];
            m_FarReference = farReference ?? new Renderer[0];
            m_Environment = environment ?? new Renderer[0];
        }

        /// <summary>表示を切り替えます（Renderer の enabled だけを変え、Scene の保存内容は変えない操作として使います）。</summary>
        public void SetDisplay(Display display)
        {
            SetEffect(m_NearEffect, display == Display.All || display == Display.NearVfx);
            SetEffect(m_FarEffect, display == Display.All || display == Display.FarVfx);
            SetRenderers(m_NearReference, display == Display.All);
            SetRenderers(m_FarReference, display == Display.FarReference);
        }

        /// <summary>粒子を作り直し、決まった時間だけ進めます（撮影の前に、毎回同じ状態にするため）。</summary>
        public void PrepareDeterministic()
        {
            foreach (VisualEffect effect in new[] { m_NearEffect, m_FarEffect })
            {
                if (effect == null) continue;
                effect.Reinit();
                effect.Simulate(1f / 60f, 10);
            }
        }

        /// <summary>霧を切り替えます（線形の霧。近い群と遠い群の両方に掛かる距離）。</summary>
        public bool FogEnabled
        {
            get => m_FogEnabled;
            set
            {
                m_FogEnabled = value;
                ApplyFog();
            }
        }

        private void ApplyFog()
        {
            RenderSettings.fog = m_FogEnabled;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 4f;
            RenderSettings.fogEndDistance = 600f;
            RenderSettings.fogColor = new Color(0.35f, 0.38f, 0.45f, 1f);
        }

        private static void SetEffect(VisualEffect effect, bool visible)
        {
            if (effect == null) return;
            if (effect.TryGetComponent(out Renderer renderer)) renderer.enabled = visible;
        }

        private static void SetRenderers(Renderer[] renderers, bool visible)
        {
            foreach (Renderer renderer in renderers)
            {
                if (renderer != null) renderer.enabled = visible;
            }
        }
    }
}
