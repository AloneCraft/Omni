using Omni;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Manager
{
    /// <summary>
    /// 「よくある疑問と既知の挙動」（<c>Documentation/KnownBehaviours.md</c>）を開きます。
    /// 不具合かもしれないと感じやすい挙動の説明の入口で、Manager の通知と診断ウィンドウから開きます。
    /// </summary>
    internal static class OmniKnownBehaviorsGuide
    {
        internal static string RelativePath => "Documentation/KnownBehaviours.md";

        internal static void Open()
        {
            string path = OmniProductPaths.Combine(RelativePath);
            Object guide = AssetDatabase.LoadAssetAtPath<Object>(path);
            if (guide == null)
            {
                Debug.LogWarning("[Omni] Known behaviours guide was not found: " + path);
                return;
            }

            AssetDatabase.OpenAsset(guide);
        }
    }
}
