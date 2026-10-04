using System.Collections.Generic;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// Shader Graph の Module Scene（<c>Functions/Shaders/Graphs</c>）の部品の参照を持ちます（生成器が置き、採点が使います）。
    /// 近い群（写像が恒等な線形半径の内側）と遠い群（写像が効く距離）に、同じ Material の球と板を置きます。
    /// </summary>
    public sealed class ShaderGraphModuleVerificationFixture : MonoBehaviour
    {
        [SerializeField] private string m_ShaderPath;
        [SerializeField] private Camera m_Camera;
        [SerializeField] private Renderer[] m_Near = new Renderer[0];
        [SerializeField] private Renderer[] m_Far = new Renderer[0];

        /// <summary>確かめる Shader Graph のパス。</summary>
        public string ShaderPath => m_ShaderPath;
        public Camera Camera => m_Camera;
        public IReadOnlyList<Renderer> Near => m_Near;
        public IReadOnlyList<Renderer> Far => m_Far;

        public void Configure(string shaderPath, Camera camera, Renderer[] near, Renderer[] far)
        {
            m_ShaderPath = shaderPath;
            m_Camera = camera;
            m_Near = near ?? new Renderer[0];
            m_Far = far ?? new Renderer[0];
        }

        /// <summary>近い群・遠い群の片方だけを表示します（Renderer の enabled だけを変えます）。</summary>
        public void Show(bool near, bool far)
        {
            foreach (Renderer renderer in m_Near) if (renderer != null) renderer.enabled = near;
            foreach (Renderer renderer in m_Far) if (renderer != null) renderer.enabled = far;
        }
    }
}
