using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Development.DotsRadial
{
    /// <summary>負荷軸と経路制約を同時に表示するUI Toolkit HUDです。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UIDocument))]
    public sealed class DotsRadialHudController : MonoBehaviour
    {
        [SerializeField] private DotsRadialBootstrap threeDimensional;
        [SerializeField] private DotsRadial2DBootstrap twoDimensional;
        [SerializeField] private StyleSheet styleSheet;

        private UIDocument m_Document;
        private Label m_Title;
        private Label m_Stats;
        private Label m_Status;
        private float m_NextRefresh;

        private void OnEnable()
        {
            m_Document = GetComponent<UIDocument>();
            if (styleSheet != null &&
                !m_Document.rootVisualElement.styleSheets.Contains(styleSheet))
            {
                m_Document.rootVisualElement.styleSheets.Add(styleSheet);
            }
            BindUi();
        }

        private void Update()
        {
            if (Time.unscaledTime < m_NextRefresh)
            {
                return;
            }

            m_NextRefresh = Time.unscaledTime + 0.25f;
            RefreshLabels();
        }

        /// <summary>Scene生成器が対象bootstrapを設定します。</summary>
        public void Configure(
            DotsRadialBootstrap threeDimensionalBootstrap,
            DotsRadial2DBootstrap twoDimensionalBootstrap,
            StyleSheet sampleStyleSheet)
        {
            threeDimensional = threeDimensionalBootstrap;
            twoDimensional = twoDimensionalBootstrap;
            styleSheet = sampleStyleSheet;
        }

        private void BindUi()
        {
            VisualElement root = m_Document.rootVisualElement;
            m_Title = root.Q<Label>("title");
            m_Stats = root.Q<Label>("stats");
            m_Status = root.Q<Label>("status");
            bool showLoadControls = threeDimensional != null;
            SetDisplayed(root.Q<VisualElement>("load-label"), showLoadControls);
            SetDisplayed(root.Q<VisualElement>("load-row"), showLoadControls);
            SetDisplayed(root.Q<VisualElement>("update-label"), showLoadControls);
            SetDisplayed(root.Q<VisualElement>("update-row"), showLoadControls);
            BindButton(root, "gallery", () => SetPreset(DotsRadialLoadPreset.Gallery));
            BindButton(root, "load-4096", () => SetPreset(DotsRadialLoadPreset.ResearchWing));
            BindButton(root, "load-16384", () => SetPreset(DotsRadialLoadPreset.OrbitalField));
            BindButton(root, "load-65536", () => SetPreset(DotsRadialLoadPreset.SurveyStress));
            BindButton(root, "update-0", () => SetUpdateRatio(0f));
            BindButton(root, "update-1", () => SetUpdateRatio(0.01f));
            BindButton(root, "update-10", () => SetUpdateRatio(0.1f));
            BindButton(root, "update-100", () => SetUpdateRatio(1f));
            RefreshLabels();
        }

        private static void SetDisplayed(VisualElement element, bool displayed)
        {
            if (element != null)
            {
                element.style.display = displayed
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }
        }

        private static void BindButton(
            VisualElement root,
            string name,
            Action callback)
        {
            Button button = root.Q<Button>(name);
            if (button != null)
            {
                button.clicked += callback;
            }
        }

        private void SetPreset(DotsRadialLoadPreset preset)
        {
            if (threeDimensional != null)
            {
                threeDimensional.SetLoadPreset(preset);
            }

            RefreshLabels();
        }

        private void SetUpdateRatio(float ratio)
        {
            if (threeDimensional != null)
            {
                threeDimensional.SetUpdateRatio(ratio);
            }

            RefreshLabels();
        }

        private void RefreshLabels()
        {
            if (m_Title != null)
            {
                m_Title.text = threeDimensional != null
                    ? "DOTS RADIAL RESEARCH BASE"
                    : twoDimensional != null
                        ? "DOTS RADIAL 2D LABORATORY"
                        : "DOTS RADIAL SAMPLE";
            }

            if (m_Stats != null)
            {
                if (threeDimensional != null)
                {
                    m_Stats.text =
                        $"3D / Forward+  •  EG {threeDimensional.EntitiesGraphicsShaderEntityCount}/6" +
                        $"  •  explicit {threeDimensional.ExplicitShaderEntityCount}/11" +
                        $"  •  shaders {threeDimensional.ShaderEntityCount}/17\n" +
                        $"load {threeDimensional.LoadEntityCount:N0}" +
                        $"  •  total {threeDimensional.EntityCount:N0}" +
                        $"  •  update {threeDimensional.UpdateRatio:P0}";
                }
                else if (twoDimensional != null)
                {
                    m_Stats.text =
                        "Entity-owned Renderer2D adapter" +
                        $"  •  shaders {twoDimensional.EntityCount}/5\n" +
                        "Editor observation  •  Player Fail Closed";
                }
            }

            if (m_Status != null)
            {
                string error = threeDimensional != null
                    ? threeDimensional.LastError
                    : twoDimensional != null
                        ? twoDimensional.LastError
                        : string.Empty;
                m_Status.text = string.IsNullOrEmpty(error)
                    ? threeDimensional != null
                        ? "BRGの優位性は仮定しません。Entity数・material種類・更新率を別々に計測します。"
                        : "色を出す4 Shaderを表示。Sprite-MaskはColorMask 0なので4番目の空き枠が正常です。PlayerはFail Closedです。"
                    : "FAIL CLOSED: " + error;
            }
        }
    }
}
