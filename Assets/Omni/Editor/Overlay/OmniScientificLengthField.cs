using System;
using Omni.Core;
using UnityEditor;
using UnityEngine.UIElements;

namespace Omni.Editor.Overlay
{
    /// <summary>
    /// Omni Navigator／Settingsで使う、科学表記とSI接頭辞対応の高精度入力欄です。
    /// 非フォーカス時は短縮表示、編集時は完全精度表示に切り替えます。
    /// </summary>
    /// <remarks>
    /// このフィールドはScene ViewのLogical座標、Clipping Planes、実座標圏、フォールバック速度、
    /// 最小表面距離の編集に使います。値の正本は常にLogicalScalarで保持し、UI Toolkitの
    /// 250ms周期更新や遅延ChangeEventで丸めた表示文字列が保存値へ戻らないようにします。
    /// </remarks>
    internal sealed class OmniScientificLengthField : TextField
    {
        private readonly bool m_AllowNegative;
        private readonly bool m_AllowZero;
        private readonly string m_UnitSuffix;
        private Omni.Logical.Scalar m_Value;
        private bool m_HasValue;
        private bool m_IsFocused;

        /// <summary>解析成功時に確定したLogical値を通知します。</summary>
        internal event Action<Omni.Logical.Scalar> ValueChanged;

        /// <summary>最後に確定したLogical値です。</summary>
        internal Omni.Logical.Scalar Value => m_Value;

        /// <summary>
        /// 高精度測定値入力欄を作ります。
        /// </summary>
        /// <param name=label>UIに表示するラベル。</param>
        /// <param name=allowNegative>負数を許可するか。Logical座標ではtrue。</param>
        /// <param name=allowZero>ゼロを許可するか。Logical座標ではtrue。</param>
        /// <param name=unitSuffix>表示単位。長さはm、速度はm/s。</param>
        internal OmniScientificLengthField(
            string label,bool allowNegative,bool allowZero,string unitSuffix="m")
            : base(label)
        {
            m_AllowNegative=allowNegative;
            m_AllowZero=allowZero;
            m_UnitSuffix=unitSuffix;
            isDelayed=true;

            RegisterCallback<FocusInEvent>(_ =>
            {
                m_IsFocused=true;
                ShowExactValue();
            });
            RegisterCallback<ChangeEvent<string>>(change =>
            {
                if(OmniLengthFormat.TryParseOverlay(
                        change.newValue,m_AllowNegative,m_AllowZero,out Omni.Logical.Scalar parsed))
                {
                    m_Value=parsed;
                    m_HasValue=true;
                    ValueChanged?.Invoke(parsed);
                }
                else if(m_HasValue)
                {
                    ShowExactValue();
                }

                // isDelayed=trueではChangeEventがFocusOutの後に来るため、ここでの短縮は
                // ChangeEvent処理後に行われ、編集文字列を途中で壊しません。
                if(!m_IsFocused)
                {
                    ShowCompactValue();
                }
            });
            RegisterCallback<FocusOutEvent>(_ =>
            {
                m_IsFocused=false;
                // FocusOut→ChangeEventの順序をまたぐため、次のEditor更新でも短縮します。
                EditorApplication.delayCall+=ShowCompactValue;
            });
        }

        /// <summary>外部同期用に保存値を更新し、編集中でなければ短縮表示します。</summary>
        internal void SetValueWithoutNotify(in Omni.Logical.Scalar value)
        {
            m_Value=value;
            m_HasValue=true;
            if(!m_IsFocused)
            {
                ShowCompactValue();
            }
        }

        /// <summary>完全精度の値を表示します。</summary>
        private void ShowExactValue()
        {
            if(m_HasValue)
            {
                base.SetValueWithoutNotify(
                    OmniLengthFormat.FormatExactOverlay(m_Value,m_UnitSuffix));
            }
        }

        /// <summary>通常時の3桁科学表記を表示します。</summary>
        private void ShowCompactValue()
        {
            if(!m_IsFocused&&m_HasValue)
            {
                base.SetValueWithoutNotify(
                    OmniLengthFormat.FormatOverlay(m_Value,m_UnitSuffix));
            }
        }
    }
}
