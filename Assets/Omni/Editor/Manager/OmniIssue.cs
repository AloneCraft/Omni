using Omni.Localization;
using UnityEditor;

namespace Omni.Editor.Manager
{
    /// <summary>問題の重大度です。</summary>
    public enum IssueSeverity
    {
        Critical,
        Error,
        Warning,
        Information,
    }

    /// <summary>問題のカテゴリです。</summary>
    public enum IssueCategory
    {
        Camera,
        Material,
        Scene,
        Settings,
        Shader,
        RenderPipeline,
        Other,
    }

    /// <summary>
    /// Omni Manager が検出した単一の問題を表します。
    /// </summary>
    public class OmniIssue
    {
        public IssueSeverity Severity;
        public IssueCategory Category;
        public string Description;
        public string RecommendedFix;
        public string TargetAssetPath;
        public GlobalObjectId TargetObjectId;
        public bool IsFixable;
        public bool IsIgnored;

        public string SeverityLabel
        {
            get
            {
                switch (Severity)
                {
                    case IssueSeverity.Critical: return OmniL10n.Tr("Critical");
                    case IssueSeverity.Error: return OmniL10n.Tr("Error");
                    case IssueSeverity.Warning: return OmniL10n.Tr("Warning");
                    case IssueSeverity.Information: return OmniL10n.Tr("Information");
                    default: return OmniL10n.Tr("Unknown");
                }
            }
        }
    }
}
