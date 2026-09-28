using Omni.Lighting;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.BatchRendering
{
    /// <summary>
    /// <see cref="OmniLightProbeSpace"/> のInspectorに、Light Probe空間診断のValidateとFixを置きます。
    /// Validateは読むだけでSceneを変更しません。Fixは診断が一意に修復可能と証明した場合だけ、
    /// 確認後にUndo可能な1操作として行います。
    /// </summary>
    [CustomEditor(typeof(OmniLightProbeSpace))]
    internal sealed class OmniLightProbeSpaceEditor : UnityEditor.Editor
    {
        internal const string ValidateButtonName = "omni-light-probe-space-validate";
        internal const string ReportContainerName = "omni-light-probe-space-report";

        private VisualElement m_ReportContainer;

        public override VisualElement CreateInspectorGUI()
        {
            var root = new VisualElement();
            InspectorElement.FillDefaultInspector(root, serializedObject, this);

            var heading = new Label("Light Probe空間の検証");
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            heading.style.marginTop = 8.0f;
            heading.style.marginBottom = 4.0f;
            root.Add(heading);

            var validate = new Button(this.RefreshReport)
            {
                name = ValidateButtonName,
                text = "Validate",
                tooltip = "このSceneのBRG sample位置を焼成済みLight Probe範囲と比べます。Sceneは変更しません。"
            };
            validate.style.alignSelf = Align.FlexStart;
            root.Add(validate);

            this.m_ReportContainer = new VisualElement { name = ReportContainerName };
            this.m_ReportContainer.style.marginTop = 4.0f;
            root.Add(this.m_ReportContainer);
            return root;
        }

        /// <summary>対象Componentが属するSceneを診断します。Sceneは変更しません。</summary>
        internal static OmniLightProbeSpaceValidationReport Validate(OmniLightProbeSpace space)
        {
            if (space == null)
            {
                return null;
            }

            return OmniLightProbeSpaceValidator.AnalyzeScene(space.gameObject.scene);
        }

        private void RefreshReport()
        {
            if (this.m_ReportContainer == null)
            {
                return;
            }

            OmniLightProbeSpaceValidationReport report = Validate(this.target as OmniLightProbeSpace);
            OmniLightProbeSpaceReportView.Build(this.m_ReportContainer, report, this.AfterRepair);
        }

        private void AfterRepair(string notification)
        {
            this.RefreshReport();
            if (!string.IsNullOrEmpty(notification))
            {
                Debug.Log("[Omni][LightProbeSpace] " + notification);
            }
        }
    }
}
