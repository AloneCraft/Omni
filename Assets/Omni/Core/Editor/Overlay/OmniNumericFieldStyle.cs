using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>Omniの数値入力欄に共通で適用する見た目です。</summary>
    internal static class OmniNumericFieldStyle
    {
        /// <summary>数値を右詰めで表示します。</summary>
        internal static void RightAlign(VisualElement field)
        {
            VisualElement input = field.Q(className: "unity-base-text-field__input");
            if (input != null)
            {
                input.style.unityTextAlign = TextAnchor.MiddleRight;
            }
        }
    }
}
