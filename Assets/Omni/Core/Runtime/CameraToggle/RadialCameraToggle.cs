using System;
using Omni.Localization;
using UnityEngine;
using UnityEngine.UIElements;
#if OMNI_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Omni
{
    /// <summary>
    /// Play中に <see cref="RadialCamera"/> の有効／無効を切り替え、同じ視点で標準描画と対数描画を
    /// 見比べるためのコンポーネントです。RadialCameraを持つCameraへ付けて使います。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 対数レンダリングへ切り替え済みのScene（Omni ManagerでRadial MaterialとRadialCameraを適用した
    /// 状態）を想定します。OFFではRadial Materialが恒等写像で描かれ、標準描画と同じ見た目になります。
    /// Radial非対応のMaterialはRadialCameraが有効な間は安全側で非表示になるため、標準Materialのままの
    /// Sceneでは先に対数レンダリングへ切り替えてください。
    /// </para>
    /// <para>
    /// 画面上のボタン（UI Toolkit）、キー（Input Systemがある場合、既定F8）、公開APIのどれからでも
    /// 切り替えられます。描画側は各Cameraの描画ごとに <c>RadialCamera.enabled</c> を読むため、
    /// このコンポーネントはenabledを書き換えるだけです。Edit Modeではボタンを作らず、Sceneへ保存される
    /// 値はPlay終了でUnityが元へ戻します。
    /// </para>
    /// </remarks>
    [AddComponentMenu("Omni/Radial Camera Toggle")]
    [DisallowMultipleComponent]
    public sealed class RadialCameraToggle : MonoBehaviour
    {
        [Tooltip("切り替えるRadialCameraです。空なら同じGameObjectのRadialCameraを使います。")]
        [SerializeField]
        private RadialCamera m_Target;

        [Tooltip("Play中に画面左上へ切替ボタンを表示します。")]
        [SerializeField]
        private bool m_ShowButton = true;

        [Tooltip("ボタンのUI Toolkitテーマです。既定でOmni同梱のRuntimeテーマを参照します。")]
        [SerializeField]
        private ThemeStyleSheet m_Theme;

        [Tooltip("他のUI Toolkit画面より手前に表示するための並び順です。")]
        [SerializeField]
        private int m_SortingOrder = 1000;

#if OMNI_INPUT_SYSTEM
        [Tooltip("押すたびに切り替えるキーです。Noneならキー操作を使いません。")]
        [SerializeField]
        private Key m_ToggleKey = Key.F8;
#endif

        private GameObject m_UiObject;
        private PanelSettings m_PanelSettings;
        private Button m_Button;

        /// <summary>対数描画の有効／無効が変わったときに、新しい状態で通知します。</summary>
        public event Action<bool> RadialEnabledChanged;

        /// <summary>切り替え対象のRadialCameraです。見つからなければnullです。</summary>
        public RadialCamera Target
        {
            get
            {
                if (this.m_Target == null)
                {
                    this.m_Target = this.GetComponent<RadialCamera>();
                }

                return this.m_Target;
            }
        }

        /// <summary>対象RadialCameraが有効（対数描画）ならtrueです。</summary>
        public bool RadialEnabled
        {
            get
            {
                RadialCamera target = this.Target;
                return target != null && target.enabled;
            }
        }

        /// <summary>対数描画の有効／無効を設定します。</summary>
        /// <param name="enabled">trueで対数描画、falseで標準描画。</param>
        /// <returns>対象RadialCameraがあり、指定状態にできた場合true。</returns>
        public bool SetRadialEnabled(bool enabled)
        {
            RadialCamera target = this.Target;
            if (target == null)
            {
                this.UpdateButton();
                return false;
            }

            if (target.enabled != enabled)
            {
                target.enabled = enabled;
                this.RadialEnabledChanged?.Invoke(enabled);
            }

            this.UpdateButton();
            return true;
        }

        /// <summary>対数描画と標準描画を入れ替えます。</summary>
        /// <returns>対象RadialCameraがあり、切り替えられた場合true。</returns>
        public bool Toggle()
        {
            return this.SetRadialEnabled(!this.RadialEnabled);
        }

        private void OnEnable()
        {
            if (this.m_ShowButton)
            {
                this.CreateButton();
            }
        }

        private void OnDisable()
        {
            this.DestroyButton();
        }

#if OMNI_INPUT_SYSTEM
        private void Update()
        {
            if (this.m_ToggleKey == Key.None)
            {
                return;
            }

            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard[this.m_ToggleKey].wasPressedThisFrame)
            {
                this.Toggle();
            }
        }
#endif

        private void CreateButton()
        {
            this.DestroyButton();
            this.m_PanelSettings = ScriptableObject.CreateInstance<PanelSettings>();
            this.m_PanelSettings.name = "Omni Radial Camera Toggle Panel";
            this.m_PanelSettings.hideFlags = HideFlags.DontSave;
            this.m_PanelSettings.themeStyleSheet = this.m_Theme;
            this.m_PanelSettings.sortingOrder = this.m_SortingOrder;
            this.m_PanelSettings.scaleMode = PanelScaleMode.ConstantPixelSize;

            this.m_UiObject = new GameObject("Omni Radial Camera Toggle UI")
            {
                hideFlags = HideFlags.DontSave
            };
            this.m_UiObject.transform.SetParent(this.transform, false);
            UIDocument document = this.m_UiObject.AddComponent<UIDocument>();
            document.panelSettings = this.m_PanelSettings;
            VisualElement root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;

            this.m_Button = new Button(() => this.Toggle());
            this.m_Button.name = "omni-radial-camera-toggle";
            this.m_Button.focusable = false;
            this.m_Button.tabIndex = -1;
            this.m_Button.style.position = Position.Absolute;
            this.m_Button.style.left = 12;
            this.m_Button.style.top = 12;
            this.m_Button.style.paddingLeft = 12;
            this.m_Button.style.paddingRight = 12;
            this.m_Button.style.paddingTop = 6;
            this.m_Button.style.paddingBottom = 6;
            this.m_Button.style.fontSize = 14;
            // 実行時に作るPanelではテーマのButton装飾が効かず、暗い背景で文字が見えなかったため、
            // 背景の明暗に関係なく読める見た目をテーマに頼らず指定します。
            this.m_Button.style.color = Color.white;
            this.m_Button.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f, 0.85f);
            this.m_Button.style.borderTopWidth = 1;
            this.m_Button.style.borderBottomWidth = 1;
            this.m_Button.style.borderLeftWidth = 1;
            this.m_Button.style.borderRightWidth = 1;
            Color border = new Color(1f, 1f, 1f, 0.4f);
            this.m_Button.style.borderTopColor = border;
            this.m_Button.style.borderBottomColor = border;
            this.m_Button.style.borderLeftColor = border;
            this.m_Button.style.borderRightColor = border;
            this.m_Button.style.borderTopLeftRadius = 4;
            this.m_Button.style.borderTopRightRadius = 4;
            this.m_Button.style.borderBottomLeftRadius = 4;
            this.m_Button.style.borderBottomRightRadius = 4;
            this.m_Button.tooltip = OmniL10n.Tr("Switch between logarithmic (Radial) rendering and standard rendering at the same viewpoint.");
            OmniHudTooltip.Attach(root, fontSize: 13);
            root.Add(this.m_Button);
            this.UpdateButton();
        }

        private void DestroyButton()
        {
            if (this.m_UiObject != null)
            {
                Destroy(this.m_UiObject);
                this.m_UiObject = null;
            }

            if (this.m_PanelSettings != null)
            {
                Destroy(this.m_PanelSettings);
                this.m_PanelSettings = null;
            }

            this.m_Button = null;
        }

        private void UpdateButton()
        {
            if (this.m_Button == null)
            {
                return;
            }

            if (this.Target == null)
            {
                this.m_Button.text = OmniL10n.Tr("RadialCamera not found");
                this.m_Button.SetEnabled(false);
                return;
            }

            this.m_Button.SetEnabled(true);
            if (this.RadialEnabled)
            {
                this.m_Button.text = OmniL10n.Tr("Logarithmic Rendering: ON");
            }
            else
            {
                this.m_Button.text = OmniL10n.Tr("Logarithmic Rendering: OFF");
            }
        }

        internal string ButtonTextForTests
        {
            get
            {
                if (this.m_Button == null)
                {
                    return null;
                }

                return this.m_Button.text;
            }
        }
    }
}
