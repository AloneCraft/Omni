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
        private bool m_IsScrubbing;
        private float m_ScrubStartX;
        private Omni.Logical.Scalar m_ScrubStartValue;

        /// <summary>ラベルのドラッグ1pxあたりの変化量が、基準値(最小1)に対して占める割合です。</summary>
        internal const double ScrubRatioPerPixel=0.01;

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
            RegisterScrub();
            OmniNumericFieldStyle.RightAlign(this);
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
            if(!m_IsFocused&&!m_IsScrubbing)
            {
                ShowCompactValue();
            }
        }

        /// <summary>
        /// ラベルの左右ドラッグで値を変えます（DoubleFieldなどUnity標準の数値欄と同じ操作）。
        /// Shiftで10倍、Altで0.1倍です。値はScalarのまま加算し、floatへ落としません。
        /// </summary>
        private void RegisterScrub()
        {
            labelElement.AddToClassList("unity-base-field__label--with-dragger");
            labelElement.RegisterCallback<PointerDownEvent>(down=>
            {
                if(down.button!=0||!m_HasValue)
                {
                    return;
                }

                m_IsScrubbing=true;
                m_ScrubStartX=down.position.x;
                m_ScrubStartValue=m_Value;
                labelElement.CapturePointer(down.pointerId);
                down.StopPropagation();
            });
            labelElement.RegisterCallback<PointerMoveEvent>(move=>
            {
                if(!m_IsScrubbing||!labelElement.HasPointerCapture(move.pointerId))
                {
                    return;
                }

                double multiplier=move.shiftKey?10.0:(move.altKey?0.1:1.0);
                if(TryScrub(m_ScrubStartValue,move.position.x-m_ScrubStartX,multiplier,
                       m_AllowNegative,m_AllowZero,out Omni.Logical.Scalar scrubbed))
                {
                    m_Value=scrubbed;
                    ShowExactValue();
                    ValueChanged?.Invoke(scrubbed);
                }

                move.StopPropagation();
            });
            labelElement.RegisterCallback<PointerUpEvent>(up=>
            {
                if(!m_IsScrubbing)
                {
                    return;
                }

                m_IsScrubbing=false;
                labelElement.ReleasePointer(up.pointerId);
                if(!m_IsFocused)
                {
                    ShowCompactValue();
                }

                up.StopPropagation();
            });
            labelElement.RegisterCallback<PointerCaptureOutEvent>(_=>
            {
                if(m_IsScrubbing)
                {
                    m_IsScrubbing=false;
                    if(!m_IsFocused)
                    {
                        ShowCompactValue();
                    }
                }
            });
        }

        /// <summary>
        /// ドラッグ開始時の値と横方向のpx移動量から、ドラッグ後の値を求めます。
        /// 変化量は max(|開始値|, 1) × <see cref="ScrubRatioPerPixel"/> × px × 倍率 です。
        /// 0付近でも動けて、巨大値でも相対的に動きます。
        /// </summary>
        /// <returns>
        /// 結果を作れない場合はfalse。符号が許されないときは0へ、ゼロが許されないときは
        /// 変更なし(false)にします。
        /// </returns>
        internal static bool TryScrub(
            in Omni.Logical.Scalar start,double pixels,double multiplier,
            bool allowNegative,bool allowZero,out Omni.Logical.Scalar result)
        {
            result=start;
            if(!Omni.Logical.Scalar.TryFromDouble(pixels*multiplier*ScrubRatioPerPixel,out Omni.Logical.Scalar factor))
            {
                return false;
            }

            Omni.Logical.Scalar magnitude=start;
            if(start.IsNegative&&!Omni.Logical.Scalar.TryNegate(start,out magnitude))
            {
                return false;
            }

            Omni.Logical.Scalar basis=magnitude>Omni.Logical.Scalar.One?magnitude:Omni.Logical.Scalar.One;
            if(!Omni.Logical.Scalar.TryMultiply(basis,factor,out Omni.Logical.Scalar delta)||
               !Omni.Logical.Scalar.TryAdd(start,delta,out Omni.Logical.Scalar next))
            {
                return false;
            }

            if(next.IsNegative&&!allowNegative)
            {
                next=Omni.Logical.Scalar.Zero;
            }

            if(next.IsZero&&!allowZero)
            {
                return false;
            }

            result=next;
            return true;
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
