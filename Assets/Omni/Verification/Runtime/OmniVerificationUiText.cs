using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.Verification
{
    /// <summary>
    /// 検証用のRuntime UI（Scene共通操作パネル、描画回帰パネル）の文言と見た目の共通部分です。
    /// 実行環境の言語が日本語なら日本語、それ以外は英語で表示し、各操作が何をするかを短い説明で示します。
    /// 暗い背景でも読めるよう、文字は明るい色にして、既定より大きくします。
    /// </summary>
    internal static class OmniVerificationUiText
    {
        /// <summary>文字の基準サイズです。UI Toolkitの既定（約12）より大きくします。</summary>
        internal const int BaseFontSize = 18;

        /// <summary>見出しの文字サイズです。</summary>
        internal const int TitleFontSize = 22;

        /// <summary>補足説明の文字サイズです。</summary>
        internal const int HelpFontSize = 15;

        internal static readonly Color TextColor = new Color(0.96f, 0.98f, 1.0f, 1f);
        internal static readonly Color HelpColor = new Color(0.72f, 0.86f, 1.0f, 1f);
        internal static readonly Color PanelColor = new Color(0.05f, 0.06f, 0.09f, 0.94f);
        internal static readonly Color ControlColor = new Color(0.16f, 0.2f, 0.28f, 1f);
        internal static readonly Color BorderColor = new Color(0.55f, 0.65f, 0.8f, 1f);

        private static bool? s_JapaneseOverride;

        /// <summary>日本語で表示するかを返します。Editorでは、Omniの表示言語（Editorの言語に追従）に合わせます。</summary>
        internal static bool Japanese
        {
            get
            {
                if (s_JapaneseOverride.HasValue)
                {
                    return s_JapaneseOverride.Value;
                }
#if UNITY_EDITOR
                return Omni.Localization.OmniL10n.CurrentLocale == "ja";
#else
                return Application.systemLanguage == SystemLanguage.Japanese;
#endif
            }
        }

        /// <summary>テストで言語を固定します。nullで解除します。</summary>
        internal static void SetJapaneseForTests(bool? japanese) => s_JapaneseOverride = japanese;

        internal static string Tr(string english, string japanese) => Japanese ? japanese : english;

        // ── 描画回帰パネル ────────────────────────────────────────────

        internal static string PanelTitle =>
            Tr("Omni Rendering Regression", "Omni 描画回帰テスト");

        internal static string CaseLabel => Tr("Case", "ケース");
        internal static string PresetLabel => Tr("Preset", "プリセット");
        internal static string ExecutionPathLabel => Tr("Execution Path", "実行経路");
        internal static string RendererLabel => Tr("Renderer", "レンダラー");
        internal static string DiagnosticMaskLabel => Tr("Diagnostic Mask", "診断マスク");

        internal static string CaseHelp =>
            Tr("What to verify. The prefix is the area (DEP depth, SHD shadow, VFX particles...).",
                "検証する項目です。先頭の英字は分野です（DEP=深度、SHD=影、VFX=パーティクルなど）。");

        internal static string PresetHelp =>
            Tr("Camera scale and near/far range. P-STD is the standard human scale.",
                "カメラのスケールと近距離・遠距離の範囲です。P-STDは標準（人間サイズ）です。");

        internal static string ExecutionPathHelp =>
            Tr("How the objects are created and drawn (GameObject, ECS, VFX Graph...).",
                "物体の作り方と描き方です（GameObject、ECS、VFX Graphなど）。");

        internal static string RendererHelp =>
            Tr("URP renderer to test. The result is compared between Forward and Forward+.",
                "検証するURPのレンダラーです。ForwardとForward+を比べて合否を決めます。");

        internal static string PlayHelp =>
            Tr("Play/Pause run the animation. Rewind goes to the start. Step advances one fixed frame.",
                "再生と一時停止はアニメーションを動かします。巻き戻しは最初へ戻し、コマ送りは固定の1コマ進めます。");

        internal static string AbHelp =>
            Tr("A / B switch the baseline and the candidate for comparison.",
                "A / B は比較の基準と候補を切り替えます。");

        internal static string CaptureHelp =>
            Tr("Capture saves the screen, depth and the Forward/Forward+ difference image, and scores the case.",
                "撮影は、画面・深度・Forward/Forward+の差分画像を保存し、合否を採点します。");

        internal static string DiagnosticMaskHelp =>
            Tr("Limits which render features are enabled, to find the cause of a difference.",
                "有効にする描画機能を絞ります。差の原因を探すときに使います。");

        internal static string Button(string key) => key switch
        {
            "Play" => Tr("Play", "再生"),
            "Pause" => Tr("Pause", "一時停止"),
            "Rewind" => Tr("Rewind", "巻き戻し"),
            "Step" => Tr("Step", "コマ送り"),
            "A" => Tr("A (baseline)", "A（基準）"),
            "B" => Tr("B (candidate)", "B（候補）"),
            "Capture" => Tr("Capture", "撮影"),
            _ => key,
        };

        internal static string RendererName(string enumName) => enumName switch
        {
            "Forward" => "Forward",
            "ForwardPlus" => "Forward+",
            _ => enumName,
        };

        internal static string ExecutionPathName(string enumName) => enumName switch
        {
            "GameObjectMonoBehaviour" => Tr("GameObject (MonoBehaviour)", "GameObject（MonoBehaviour）"),
            "EcsOmniBrg" => Tr("ECS to Omni BRG", "ECS → Omni BRG"),
            "VfxMonoBehaviour" => Tr("VFX Graph (MonoBehaviour)", "VFX Graph（MonoBehaviour）"),
            "EcsVfxHybrid" => Tr("ECS + VFX Graph hybrid", "ECS + VFX Graph の併用"),
            "EntitiesGraphics" => Tr("Entities Graphics", "Entities Graphics"),
            _ => enumName,
        };

        internal static string PresetName(string id) => id switch
        {
            "P-STD" => Tr("P-STD: standard (human scale)", "P-STD: 標準（人間サイズ）"),
            "P-NANO" => Tr("P-NANO: nano scale", "P-NANO: 極小スケール"),
            "P-MAX" => Tr("P-MAX: observable universe scale", "P-MAX: 観測可能な宇宙のスケール"),
            _ => id,
        };

        private static readonly Dictionary<string, string> s_CaseTitles = new Dictionary<string, string>
        {
            ["Intersecting surfaces"] = "交差する面",
            ["Huge triangle"] = "巨大な三角形",
            ["Subdivision comparison"] = "分割数の違いの比較",
            ["Long primitive"] = "細長い形状",
            ["Eye/Near/Far/Linear-Log boundaries"] = "目・近・遠の境界",
            ["Ceiling/beam shadow stability"] = "天井と梁の影の安定",
            ["Directional/Point/Spot shadows"] = "平行光・点光源・スポットの影",
            ["Cascade receiver boundary"] = "カスケード境界の受け面",
            ["Decal BaseColor"] = "Decalの色",
            ["Decal Normal"] = "Decalの法線",
            ["Decal material properties"] = "Decalの材質の値",
            ["DepthOnly/DepthNormals consistency"] = "深度と法線バッファの一致",
            ["SSAO depth and normals"] = "SSAOの深度と法線",
            ["Rotate/stop/rotate"] = "回転・停止・回転",
            ["Translate/stop"] = "移動・停止",
            ["Camera and object motion"] = "カメラと物体の動き",
            ["Runtime setting transition"] = "実行中の設定の切替",
            ["Alpha clip pass consistency"] = "アルファクリップの一致",
            ["Transparent sorting"] = "半透明の並び順",
            ["Light range and attenuation"] = "ライトの範囲と減衰",
            ["Normal/tangent/non-uniform scale"] = "法線・接線・不均一スケール",
            ["Six representative scales"] = "代表的な6つのスケール",
            ["Logical near limit"] = "論理近距離の限界",
            ["Hierarchy/rotation/non-uniform scale"] = "階層・回転・不均一スケール",
            ["Quad/Billboard"] = "板・ビルボード",
            ["Mesh particle"] = "メッシュのパーティクル",
            ["Particle strip"] = "パーティクルの帯",
            ["Shader Graph output"] = "Shader Graphの出力",
            ["Lit particle shadow"] = "照明を受けるパーティクルの影",
            ["Soft particle/depth fade"] = "ソフトパーティクル（深度で薄める）",
            ["Particle motion vectors"] = "パーティクルのモーションベクトル",
            ["Spawn/death/slot reuse"] = "発生・消滅・枠の再利用",
            ["Local/world simulation"] = "ローカル／ワールド空間の計算",
            ["Logical anchor change"] = "論理アンカーの変更",
            ["Off-screen recovery/culling/sorting"] = "画面外からの復帰・カリング・並び順",
            ["URP Lit Decal Particle"] = "URP Lit のDecalパーティクル",
            ["MonoBehaviour vs ECS to Omni BRG"] = "MonoBehaviourとECS→Omni BRGの比較",
            ["MonoBehaviour vs ECS VFX Hybrid"] = "MonoBehaviourとECS+VFXの比較",
            ["Standard and Omni camera coexistence"] = "標準カメラとOmniカメラの共存",
            ["RenderTexture camera"] = "RenderTextureのカメラ",
            ["Camera order and state leakage"] = "カメラの順序と状態の漏れ",
            ["Scene View exploration on/off"] = "Scene Viewの探索の有無",
            ["External observer"] = "外部の観察者",
            ["Selection/Picking/Gizmo"] = "選択・ピッキング・ギズモ",
            ["Multiple Scene Views"] = "複数のScene View",
        };

        /// <summary>ケースの題名を、実行環境の言語にして返します（対応が無ければ原文）。</summary>
        internal static string CaseTitle(string english)
        {
            if (Japanese && english != null && s_CaseTitles.TryGetValue(english, out string japanese))
            {
                return japanese;
            }

            return english ?? string.Empty;
        }

        // ── 共通の見た目 ──────────────────────────────────────────────

        /// <summary>
        /// 配下の全ての文字要素（Label、Button、ドロップダウンの表示、Toggleの文字）を、明るい色と指定サイズにします。
        /// 既定テーマは各要素へ個別の色を指定するため、親の色の継承だけでは暗いままになります。
        /// </summary>
        internal static void ApplyReadableTextStyle(VisualElement root, int fontSize)
        {
            if (root == null)
            {
                return;
            }

            root.Query<TextElement>().ForEach(element =>
            {
                element.style.color = TextColor;
                element.style.fontSize = fontSize;
                element.style.whiteSpace = WhiteSpace.Normal;
            });

            root.Query<Button>().ForEach(button =>
            {
                button.style.backgroundColor = ControlColor;
                button.style.borderTopColor = BorderColor;
                button.style.borderBottomColor = BorderColor;
                button.style.borderLeftColor = BorderColor;
                button.style.borderRightColor = BorderColor;
                button.style.paddingTop = 8;
                button.style.paddingBottom = 8;
                button.style.paddingLeft = 14;
                button.style.paddingRight = 14;
                button.style.marginRight = 6;
                button.style.marginTop = 4;
            });

            root.Query<DropdownField>().ForEach(dropdown =>
            {
                VisualElement input = dropdown.Q(className: "unity-base-popup-field__input");
                if (input != null)
                {
                    input.style.backgroundColor = ControlColor;
                    input.style.minHeight = 36;
                }
            });
        }

        /// <summary>操作の補足説明の行を作ります。</summary>
        internal static Label CreateHelpLabel(string text)
        {
            var label = new Label(text);
            label.style.color = HelpColor;
            label.style.fontSize = HelpFontSize;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginBottom = 8;
            label.pickingMode = PickingMode.Ignore;
            return label;
        }
    }
}
