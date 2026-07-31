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
                    case IssueSeverity.Critical: return "重大";
                    case IssueSeverity.Error: return "エラー";
                    case IssueSeverity.Warning: return "警告";
                    case IssueSeverity.Information: return "情報";
                    default: return "不明";
                }
            }
        }
    }
}
