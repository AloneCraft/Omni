using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// ドラッグで選択・コピーできる読み取り専用ラベルです。
    /// </summary>
    /// <remarks>
    /// UI Toolkitの<see cref="Label"/>はテキスト選択に対応していません
    /// （<see cref="UnityEngine.UIElements.TextElement"/>の選択機能はUnity内部専用で、
    /// スクリプトからは呼べません）。選択に対応する<see cref="TextField"/>を読み取り専用にし、
    /// 見た目だけLabelへ寄せて代用します。
    /// </remarks>
    internal sealed class SelectableLabel : TextField
    {
        internal SelectableLabel(string text = "")
        {
            this.value = text;
            this.isReadOnly = true;
            this.multiline = true;
            this.style.whiteSpace = WhiteSpace.Normal;
            this.style.backgroundColor = Color.clear;
            this.style.borderTopWidth = 0f;
            this.style.borderBottomWidth = 0f;
            this.style.borderLeftWidth = 0f;
            this.style.borderRightWidth = 0f;
            this.style.marginLeft = 0f;
            this.style.marginRight = 0f;
            this.style.marginTop = 0f;
            this.style.marginBottom = 0f;
            this.style.paddingLeft = 0f;
            this.style.paddingRight = 0f;
            this.style.paddingTop = 0f;
            this.style.paddingBottom = 0f;

            // TextField内部の入力要素にも既定のパディング・枠線があり、外側だけリセットしても
            // Labelと見た目が揃わない。
            VisualElement input = this.Q(className: "unity-base-field__input");
            if (input != null)
            {
                input.style.whiteSpace = WhiteSpace.Normal;
                input.style.backgroundColor = Color.clear;
                input.style.borderTopWidth = 0f;
                input.style.borderBottomWidth = 0f;
                input.style.borderLeftWidth = 0f;
                input.style.borderRightWidth = 0f;
                input.style.paddingLeft = 0f;
                input.style.paddingRight = 0f;
                input.style.paddingTop = 0f;
                input.style.paddingBottom = 0f;
                input.style.marginLeft = 0f;
                input.style.marginRight = 0f;
            }
        }

        /// <summary>表示テキストです。<see cref="Label.text"/>と同じ感覚で使えます。</summary>
        internal new string text
        {
            get => this.value;
            set => this.SetValueWithoutNotify(value);
        }
    }
}
