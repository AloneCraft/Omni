using System;
using UnityEngine;

namespace Omni.Verification
{
    /// <summary>
    /// 検証Sceneの画面UI（UI Toolkitのパネルと、IMGUIの補助パネル）をまとめて隠す状態と、IMGUIパネルの置き場所です。
    /// 検証の対象を隠さないよう、UI Toolkitのパネルは左端、IMGUIの補助パネルは右端に寄せ、Hキーで全部を隠せます。
    /// </summary>
    public static class OmniVerificationUiVisibility
    {
        /// <summary>IMGUIの補助パネルの基準の高さです（UI Toolkitのパネルと同じ1280x720基準で拡大します）。</summary>
        public const float ReferenceHeight = 720f;

        /// <summary>画面の端からの余白です（基準の座標）。</summary>
        public const float Margin = 12f;

        /// <summary>全ての検証UIを隠しているならtrueです。</summary>
        public static bool Hidden { get; private set; }

        /// <summary>表示・非表示が変わったときに呼ばれます。</summary>
        public static event Action Changed;

        /// <summary>
        /// マウスが検証UIのパネル（またはタブ）の上にあるならtrueです。自由飛行の視点操作が、パネルの上で
        /// 始まらないようにするために使います（UI Toolkit の PointerEnter／Leave で更新）。
        /// </summary>
        public static bool PointerOverUi
        {
            get => OmniVerificationFlyCamera.PointerOverUi;
            internal set => OmniVerificationFlyCamera.PointerOverUi = value;
        }

        /// <summary>表示・非表示を設定します。</summary>
        public static void SetHidden(bool hidden)
        {
            if (Hidden == hidden)
            {
                return;
            }

            Hidden = hidden;
            Changed?.Invoke();
        }

        /// <summary>表示・非表示を切り替えます。</summary>
        public static void Toggle() => SetHidden(!Hidden);

        /// <summary>
        /// 列の見出しの下の長い説明を出しているならtrueです。既定は出さない(説明の文字が検証の絵を隠さないように)。
        /// パネルの「説明」ボタンか N キー(編集中は Game View の右下のボタン)で切り替えます。
        /// </summary>
        public static bool DetailsShown { get; private set; }

        /// <summary>長い説明の表示を設定します。</summary>
        public static void SetDetailsShown(bool shown)
        {
            if (DetailsShown == shown)
            {
                return;
            }
            DetailsShown = shown;
            Changed?.Invoke();
        }

        /// <summary>長い説明の表示を切り替えます。</summary>
        public static void ToggleDetails() => SetDetailsShown(!DetailsShown);

        /// <summary>IMGUIを、UI Toolkitのパネルと同じ大きさの比率で描くための拡大率です。</summary>
        public static float ImguiScale => Mathf.Max(1f, Screen.height / ReferenceHeight);

        /// <summary>
        /// IMGUIの補助パネルを右端に置くための領域を返し、<see cref="GUI.matrix"/>を拡大に設定します。
        /// <paramref name="top"/>は基準の座標での上端です。描き終えたら<see cref="EndImgui"/>を呼びます。
        /// 隠しているときはfalseを返します（何も描かないでください）。
        /// </summary>
        public static bool BeginRightImguiArea(float width, float height, float top, out Rect area)
        {
            area = default;
            if (Hidden)
            {
                return false;
            }

            float scale = ImguiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float screenWidth = Screen.width / scale;
            area = new Rect(screenWidth - width - Margin, top, width, height);
            return true;
        }

        /// <summary><see cref="BeginRightImguiArea"/>で変えた拡大を戻します。</summary>
        public static void EndImgui()
        {
            GUI.matrix = Matrix4x4.identity;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Hidden = false;
            Changed = null;
            PointerOverUi = false;
        }
    }
}
