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

        /// <summary>検証 Scene のパネルの言語の切り替えで、表示言語を固定します。nullで既定(Editor は Omni の表示言語、Player は OS の言語)に戻します。</summary>
        internal static void SetJapanese(bool? japanese) => s_JapaneseOverride = japanese;

        /// <summary>言語の切り替えボタンの文字です(切り替え先を示す)。</summary>
        internal static string LanguageButton => Japanese ? "English に切り替え" : "日本語に切り替え";

        /// <summary>言語の切り替えボタンの説明です。</summary>
        internal static string LanguageHelp => Tr(
            "Switches the panel and the labels beside the samples between English and Japanese.",
            "パネルと、見本の横の説明文字の言語を、日本語と英語で切り替えます。");

        /// <summary>長い説明の切り替えボタンの文字です(押したときの動きを示す)。</summary>
        internal static string DetailsButton => OmniVerificationUiVisibility.DetailsShown
            ? Tr("Hide explanations (N)", "説明を隠す(N)")
            : Tr("Show explanations (N)", "説明を出す(N)");

        /// <summary>長い説明の切り替えボタンの説明です。</summary>
        internal static string DetailsHelp => Tr(
            "Shows or hides the long explanation of each column at the bottom of the column. Titles stay at the top edge so they do not cover the samples.",
            "列ごとの長い説明を、列の下端に出す・隠すを切り替えます。見出しは見本を隠さないよう画面の上端に出したままです。");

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

        // 「何が△△になるはず」。キーは RenderingRegressionDefaults の英語の期待文と同じ（変えたら両方を揃える）。
        private static readonly Dictionary<string, string> s_CaseExpectations = new Dictionary<string, string>
        {
            ["The intersection line of the crossing surfaces should sit at the computed position, with no gaps or steps."] =
                "交差する面の交線が、計算した位置にあり、途切れや段差が出ないはず。",
            ["A huge triangle should keep its correct depth and outline, with no holes or flicker."] =
                "巨大な三角形が、穴や点滅なしに、正しい深度と輪郭で描かれるはず。",
            ["The same surface drawn with coarse and fine subdivision should have the same depth."] =
                "同じ面を粗い分割と細かい分割で描いても、深度が一致するはず。",
            ["A long thin primitive should keep its depth along its full length while the camera moves sideways."] =
                "細長い形状が、カメラを横へ動かしても全長にわたって正しい深度のままのはず。",
            ["Surfaces crossing the eye, near, far and linear/log boundaries should stay at the expected screen position without jumps."] =
                "目・近・遠・線形/対数の境界をまたぐ面が、跳ばずに期待した画面位置に出るはず。",
            ["The ceiling and beam shadows should stay stable, with no flicker or light leaks, while the camera and caster move."] =
                "カメラと遮蔽物が動いても、天井と梁の影がちらつきや光漏れなく安定するはず。",
            ["Directional, point and spot shadows should each fall on the receiver in the right place and shape."] =
                "平行光・点光源・スポットの影が、それぞれ受け面の正しい位置と形に落ちるはず。",
            ["The shadow should show no seam or shift where the receiver crosses a cascade boundary."] =
                "受け面がカスケード境界をまたいでも、影に継ぎ目やずれが出ないはず。",
            ["The decal color should appear only on surfaces inside the projector volume and follow it as it sweeps."] =
                "Decalの色が、投影体積の内側の面にだけ出て、投影体積の動きに付いてくるはず。",
            ["The decal normal should change the lighting of the surface inside the projector and match the reference normal."] =
                "Decalの法線が、投影体積の内側の面の陰影を変え、基準の法線と一致するはず。",
            ["The values set in the decal material should show on the surface inside the projector."] =
                "Decalの材質に設定した値が、投影体積の内側の面に反映されるはず。",
            ["The depth and normal buffers should have the same object positions and outlines as the color image."] =
                "深度と法線のバッファが、色の画像と同じ物体の位置・輪郭になるはず。",
            ["Ambient occlusion should darken only creases and contact areas, with no halos around objects."] =
                "SSAOが、隅や接触部だけを暗くし、物体のまわりに輪が出ないはず。",
            ["The motion vectors should show the rotation while it rotates and be zero while it is stopped."] =
                "回転中はモーションベクトルが回転を示し、停止中はゼロになるはず。",
            ["The motion vectors should show the movement while it translates and be zero while it is stopped."] =
                "移動中はモーションベクトルが移動を示し、停止中はゼロになるはず。",
            ["Camera motion and object motion should each produce their own motion vectors, and a still object seen from the moving camera should still have vectors."] =
                "カメラの動きと物体の動きがそれぞれのモーションベクトルを作り、動くカメラから見た静止物にもベクトルが出るはず。",
            ["Switching the compression mode at run time should not produce a one-frame false motion vector."] =
                "実行中に圧縮のモードを切り替えても、その1コマだけの偽のモーションベクトルが出ないはず。",
            ["The alpha-clipped edge should be at the same place in the color, depth, normal, shadow and motion passes."] =
                "アルファクリップの縁が、色・深度・法線・影・モーションのどのパスでも同じ位置になるはず。",
            ["Transparent layers should stay sorted by distance from the camera while the camera passes through them."] =
                "カメラが半透明の層を通り抜けても、層がカメラからの距離順に並んだままのはず。",
            ["The light should reach exactly its range and fade out smoothly, by the physical distance."] =
                "ライトが物理的な距離で、範囲ちょうどまで届き、なめらかに消えるはず。",
            ["The lighting on the rotated, non-uniformly scaled surface should keep correct normals and tangents."] =
                "回転と不均一スケールをかけた面でも、法線と接線が正しいまま照明されるはず。",
            ["The reference object should look the same (same size on screen, same shading) at all six scales."] =
                "基準の物体が、6つのどのスケールでも同じ見た目（画面上の大きさと陰影）になるはず。",
            ["Objects nearer than the logical near limit should be clipped, and the rest should stay in place with no jump at the limit."] =
                "論理近距離より手前の物は切られ、それより奥は限界で跳ばずに同じ位置に留まるはず。",
            ["The rotated, non-uniformly scaled child should stay at the right place relative to its parent."] =
                "回転と不均一スケールをかけた子が、親に対して正しい位置に留まるはず。",
            ["A cloud of quads should be drawn around the anchor, each facing the camera, and keep its shape while the camera orbits."] =
                "アンカーのまわりに板の粒子の群れが、どれもカメラへ向いて描かれ、カメラを回しても形を保つはず。",
            ["Mesh particles should be drawn as solid, correctly shaded meshes while the camera orbits."] =
                "メッシュの粒子が、カメラを回しても中身の詰まった正しい陰影のメッシュとして描かれるはず。",
            ["Each strip should be drawn as one continuous ribbon that follows the sweeping emitter."] =
                "帯が、動く発生源に沿って途切れない1本のリボンとして描かれるはず。",
            ["Particles with the Shader Graph output should show the graph look, not pink or missing output."] =
                "Shader Graph出力の粒子が、ピンクや描画抜けではなく、Graphの見た目で描かれるはず。",
            ["The lit side of the Lit mesh particles should follow the orbiting light, and they should cast shadows onto receivers."] =
                "照明を受けるメッシュの粒子の明るい面が、回る光源に付いて動き、受け面があれば影を落とすはず。",
            ["The soft particle should be about half transparent where it is half the fade distance in front of the surface (green over blue about half and half)."] =
                "ソフトパーティクルが、受け面から薄める距離の半分だけ手前の所で、約半分の透明度（青の上の緑が半々）になるはず。",
            ["Moving particles should show motion vectors while they move and none while they stop."] =
                "動く粒子にはモーションベクトルが出て、止まると出なくなるはず。",
            ["Rewinding should reproduce the same particles from the same seed, and reused slots should not show old particles."] =
                "巻き戻すと同じseedから同じ粒子が再現され、再利用した枠に古い粒子が残らないはず。",
            ["Local-space particles should move with the emitter, world-space ones should stay behind, and both should have the same size."] =
                "ローカル空間の粒子は発生源と一緒に動き、ワールド空間の粒子は置き去りになり、大きさは同じになるはず。",
            ["When the Logical anchor jumps, the particles should keep their layout, with no jump or stretch."] =
                "論理アンカーが飛んでも、粒子の配置が保たれ、跳びや伸びが出ないはず。",
            ["Particles that leave the screen and come back should reappear whole, in the right draw order."] =
                "画面の外へ出て戻った粒子が、欠けずに正しい描画順で再び現れるはず。",
            ["The decal particle should paint its color only on the sphere surface and follow the projector sweep."] =
                "Decalの粒子が、球の表面にだけ色を載せ、投影の動きに付いてくるはず。",
            ["The objects driven by ECS through Omni BRG should look the same as the GameObject version: same position, size and shading."] =
                "ECSからOmni BRGで描いた物体が、GameObject版と同じ位置・大きさ・陰影になるはず。",
            ["The VFX driven by ECS should reproduce the MonoBehaviour version: the same particles at the same step, with history reset only when the generation changes."] =
                "ECSで動かしたVFXが、MonoBehaviour版と同じ粒子を同じコマで再現し、履歴は世代が変わったときだけ初期化されるはず。",
            ["The standard camera and the Omni camera should each draw their own picture, with no state leaking between them."] =
                "標準カメラとOmniカメラがそれぞれ自分の絵を描き、互いに状態が漏れないはず。",
            ["The RenderTexture camera should capture a correct picture of the scene, the same as the main camera sees."] =
                "RenderTextureのカメラが、主カメラから見えるのと同じ正しい絵を撮るはず。",
            ["Drawing with camera A, then B, then A again should give the same picture for A both times."] =
                "カメラA、B、Aの順に描いても、Aの絵が2回とも同じになるはず。",
            ["Turning Scene View exploration on and off should not move objects or change how they look."] =
                "Scene Viewの探索を入り切りしても、物体が動いたり見た目が変わったりしないはず。",
            ["The external observer should show the same scene from the observer position."] =
                "外部の観察者が、観察者の位置から同じSceneを映すはず。",
            ["Clicking an object with real OS input should select that object and draw its gizmo on it."] =
                "OSの実入力で物体をクリックすると、その物体が選択され、ギズモがその上に出るはず。",
            ["Each Scene View should keep its own state while you switch among them."] =
                "複数のScene Viewを切り替えても、それぞれの状態が保たれるはず。",
        };

        /// <summary>ケースの期待（「〇〇が△△になるはず」）を、実行環境の言語にして返します（対応が無ければ原文）。</summary>
        internal static string CaseExpectation(string english)
        {
            if (Japanese && english != null && s_CaseExpectations.TryGetValue(english, out string japanese))
            {
                return japanese;
            }

            return english ?? string.Empty;
        }

        internal static string ExpectationLabel => Tr("Expected", "期待");

        internal static string ParticleCountLabel => Tr("Particles", "粒子数");

        internal static string ParticleCountHelp =>
            Tr("Number of VFX particles. One particle is only a few pixels; the default differs per case so the expectation is visible.",
                "VFXの粒子の数です。1個では数画素の点にしか見えません。ケースごとの既定値は、期待が見える数にしてあります。");

        // ── Scene共通の操作パネル ────────────────────────────────────

        internal static string RadialHelp =>
            Tr("Switches between logarithmic (Radial) rendering and standard rendering. " +
                "In scenes with URP / Radial identity / Radial log columns, ON draws only the Radial log column; OFF shows every column. " +
                "Scenes far from the origin (outside the 10,000 m safe range) draw nothing with standard rendering.",
                "対数（Radial）描画と標準描画を切り替えます。URP／Radial identity／Radial log の列がある Scene では、" +
                "ON は Radial log の列だけが描かれ、OFF にすると全ての列が見えます。" +
                "原点から遠い Scene（安全域 1 万 m の外）は、標準描画では何も描かれません。");

        internal static string MotionHelp =>
            Tr("Moves the comparison objects back and forth (used to check motion vectors and moving objects).",
                "比較用の物体を往復させます（モーションベクトルや動く物体の確認に使います）。");

        internal static string MotionVectorsHelp =>
            Tr("Shows the velocity buffer on the whole screen (URP Rendering Debugger, development builds only). " +
               MotionVectorsLegendEnglish,
                "画面全体に速度バッファ（モーションベクトル）を出します（URP の Rendering Debugger。開発ビルドのみ）。" +
                MotionVectorsLegendJapanese);

        private const string MotionVectorsLegendEnglish =
            "Yellow = no motion. Redder = moving right, darker red = left; greener = up, darker green = down. " +
            "It saturates at 1% of the screen per frame.";

        private const string MotionVectorsLegendJapanese =
            "黄色＝動きなし。赤み＝右へ、暗い赤＝左へ、緑み＝上へ、暗い緑＝下へ。1コマで画面の1%動くと振り切ります。";

        internal static string MotionVectorsLegend =>
            Tr("Motion vectors: " + MotionVectorsLegendEnglish, "モーションベクトル: " + MotionVectorsLegendJapanese);

        internal static string BackHelp => Tr("Returns to the verification list.", "検証の一覧へ戻ります。");

        internal static string RestoreButton => Tr("≡ UI (H)", "≡ UI（H）");

        internal static string TabButton => Tr("≡ Controls", "≡ 操作");

        internal static string TabHelp =>
            Tr("Hover to open the verification controls. They fold again when the pointer leaves. Press H to hide or show all UI.",
                "マウスを乗せると検証の操作パネルが開き、離れると畳みます。H キーで全部のUIを隠す／出す、を切り替えます。");

        internal static string PinButton => Tr("Pin", "固定");

        internal static string PinnedButton => Tr("Pinned", "固定中");

        internal static string PinHelp =>
            Tr("Keeps the panel open. Press again to let it fold when the pointer leaves.",
                "パネルを開いたままにします。もう一度押すと、マウスが離れたら畳むようになります。");

        internal static string ResetViewButton => Tr("Reset view (Home)", "視点を戻す（Home）");

        internal static string ResetViewHelp =>
            Tr("Returns the camera to its pose at the start of Play (right-drag flight can leave it turned away from the subject).",
                "カメラを Play 開始時の姿勢へ戻します（右ドラッグの自由飛行で、検証の対象から向きがずれたときに使います）。");

        internal static string HideHint =>
            Tr("H: hide / show the UI. Home: reset the view. Right-drag + WASDQE: fly.",
                "H: UIを隠す／出す。Home: 視点を戻す。右ドラッグ＋WASDQE: 自由飛行。");

        // ── Edit Mode の Scene View オーバーレイ ──────────────────────

        // Scene 固有の操作ボタン（OmniVerificationSceneAction の Label）の英語と日本語の対です。
        private static readonly (string English, string Japanese)[] s_ActionLabels =
        {
            ("Bake Adaptive Probe Volumes", "APV をベイク"),
            ("Bake Legacy Light Probes", "従来の Light Probe をベイク"),
            ("Capture Adaptive Probe Volumes", "APV を撮影"),
            ("Capture Shared APV and Light Probe Comparison", "APV と Light Probe の比較を撮影"),
            ("Bake Lightmaps", "Lightmap をベイク"),
            ("Capture Lightmaps", "Lightmap を撮影"),
            ("Bake Reflection Probes", "Reflection Probe をベイク"),
            ("Capture Reflection Probes", "Reflection Probe を撮影"),
            ("Capture Terminal Lighting Comparison", "Terminal の照明の比較を撮影"),
            ("Capture Terminal Lighting Inputs", "Terminal の照明の入力を撮影"),
            ("Capture Module", "Module を撮影"),
            ("Capture", "撮影"),
            ("Open document", "文書を開く"),
            ("Capture and score", "撮影して採点"),
            ("Rebuild scene", "Scene を作り直す"),
            ("Toggle lens", "レンズ 切替"),
            ("Rebuild all modules", "Module を全て作り直す"),
            ("Toggle VFX / reference", "VFX ／参照 切替"),
            ("Toggle fog", "霧 切替"),
        };

        /// <summary>Scene 固有の操作ボタンの名前を、表示言語に合わせて返します（対が無ければそのまま）。</summary>
        internal static string ActionLabel(string label)
        {
            if (string.IsNullOrEmpty(label))
            {
                return label ?? string.Empty;
            }

            foreach ((string english, string japanese) in s_ActionLabels)
            {
                if (label == english || label == japanese)
                {
                    return Japanese ? japanese : english;
                }
            }

            return label;
        }

        internal static string OverlayTitle => Tr("Omni Verification", "Omni 検証");

        // ── ホバーで出す説明 ──────────────────────────────────────────

        private const string HelpPopupName = "omni-verification-help-popup";

        /// <summary>
        /// マウスを乗せたときに説明を出します。UI Toolkit の Runtime パネルでは <c>tooltip</c> が表示されないため、
        /// パネルの最上位に浮かせた Label を、対象の右（入らなければ下）に出し、画面内に収めます。
        /// </summary>
        internal static void AttachHelp(VisualElement target, string text)
        {
            if (target == null || string.IsNullOrEmpty(text))
            {
                return;
            }

            target.RegisterCallback<PointerEnterEvent>(_ => ShowHelp(target, text));
            target.RegisterCallback<PointerLeaveEvent>(_ => HideHelp(target));
            target.RegisterCallback<DetachFromPanelEvent>(_ => HideHelp(target));
        }

        /// <summary>表示中の説明の文字です。出ていなければnullです（テスト用）。</summary>
        internal static string VisibleHelpText(VisualElement anyElementInPanel)
        {
            VisualElement root = anyElementInPanel?.panel?.visualTree;
            Label popup = root?.Q<Label>(HelpPopupName);
            return popup != null && popup.style.display == DisplayStyle.Flex ? popup.text : null;
        }

        internal static void ShowHelp(VisualElement target, string text)
        {
            VisualElement root = target.panel?.visualTree;
            if (root == null)
            {
                return;
            }

            Label popup = root.Q<Label>(HelpPopupName);
            if (popup == null)
            {
                popup = new Label { name = HelpPopupName, pickingMode = PickingMode.Ignore };
                popup.style.position = Position.Absolute;
                popup.style.maxWidth = 380f;
                popup.style.whiteSpace = WhiteSpace.Normal;
                popup.style.color = TextColor;
                popup.style.fontSize = HelpFontSize + 1;
                popup.style.backgroundColor = new Color(0.02f, 0.03f, 0.05f, 0.97f);
                popup.style.paddingLeft = 10f;
                popup.style.paddingRight = 10f;
                popup.style.paddingTop = 8f;
                popup.style.paddingBottom = 8f;
                popup.style.borderTopWidth = 1f;
                popup.style.borderBottomWidth = 1f;
                popup.style.borderLeftWidth = 1f;
                popup.style.borderRightWidth = 1f;
                popup.style.borderTopColor = BorderColor;
                popup.style.borderBottomColor = BorderColor;
                popup.style.borderLeftColor = BorderColor;
                popup.style.borderRightColor = BorderColor;
                root.Add(popup);
            }

            popup.userData = target;
            popup.text = text;
            popup.style.display = DisplayStyle.Flex;
            popup.BringToFront();
            popup.style.transitionProperty = new List<StylePropertyName> { new StylePropertyName("opacity") };
            popup.style.transitionDuration = new List<TimeValue> { new TimeValue(0.12f, TimeUnit.Second) };
            popup.style.opacity = 0f;
            popup.schedule.Execute(() => popup.style.opacity = 1f).StartingIn(16);

            Rect bound = target.worldBound;
            float rootWidth = root.layout.width;
            float rootHeight = root.layout.height;
            float x = bound.xMax + 8f;
            float y = bound.yMin;
            if (float.IsNaN(rootWidth) || x + 380f > rootWidth)
            {
                x = Mathf.Max(8f, bound.xMin);
                y = bound.yMax + 4f;
            }

            popup.style.left = x;
            popup.style.top = y;
            // 高さは文字の折り返し後に決まるので、配置が決まってから画面の下端に収める。
            popup.schedule.Execute(() =>
            {
                float height = popup.layout.height;
                if (!float.IsNaN(height) && !float.IsNaN(rootHeight) && y + height > rootHeight - 8f)
                {
                    popup.style.top = Mathf.Max(8f, rootHeight - 8f - height);
                }
            });
        }

        internal static void HideHelp(VisualElement target)
        {
            VisualElement root = target.panel?.visualTree;
            Label popup = root?.Q<Label>(HelpPopupName);
            if (popup != null && ReferenceEquals(popup.userData, target))
            {
                popup.style.display = DisplayStyle.None;
            }
        }

        // ── ドロップダウンの一覧 ──────────────────────────────────────

        /// <summary>開いたドロップダウンの一覧を広げる幅です（基準の座標）。細い1列のパネルでも項目名を読めるようにします。</summary>
        internal const float DropdownOpenWidth = 600f;

        private const string DropdownOuterClass = "unity-base-dropdown__container-outer";
        private const string DropdownInnerClass = "unity-base-dropdown__container-inner";
        private const string DropdownItemClass = "unity-base-dropdown__item";
        private const string DropdownLabelClass = "unity-base-dropdown__label";
        private const string DropdownRootClass = "unity-base-dropdown";

        /// <summary>
        /// ドロップダウンを開いたときに、一覧を値の欄の幅から <see cref="DropdownOpenWidth"/> まで広げるアニメーションを付け、
        /// 暗い背景と大きめの文字にします。一覧は開くたびに UI Toolkit が作り直すので、開いた直後に整えます。
        /// </summary>
        internal static void EnhanceDropdown(DropdownField field)
        {
            if (field == null)
            {
                return;
            }

            void Schedule() => field.schedule.Execute(() => StyleOpenDropdown(field));
            field.RegisterCallback<PointerDownEvent>(_ => Schedule(), TrickleDown.TrickleDown);
            field.RegisterCallback<NavigationSubmitEvent>(_ => Schedule(), TrickleDown.TrickleDown);
        }

        /// <summary>開いているドロップダウンの一覧を整えます。一覧が無ければ何もしません（自動確認からも呼べます）。</summary>
        internal static bool StyleOpenDropdown(DropdownField field)
        {
            VisualElement root = field?.panel?.visualTree;
            VisualElement outer = root?.Q(className: DropdownOuterClass);
            if (outer == null)
            {
                return false;
            }

            float available = float.IsNaN(root.layout.width) ? DropdownOpenWidth : root.layout.width - outer.worldBound.xMin - 8f;
            float target = Mathf.Max(field.worldBound.width, Mathf.Min(DropdownOpenWidth, available));
            outer.style.transitionProperty = new List<StylePropertyName> { new StylePropertyName("width"), new StylePropertyName("opacity") };
            outer.style.transitionDuration = new List<TimeValue> { new TimeValue(0.16f, TimeUnit.Second), new TimeValue(0.16f, TimeUnit.Second) };
            outer.style.transitionTimingFunction = new List<EasingFunction> { new EasingFunction(EasingMode.EaseOut), new EasingFunction(EasingMode.EaseOut) };
            // UI Toolkit は一覧の幅を値の欄の幅に合わせ直すので、width に加えて minWidth でも広げる（minWidth が優先される）。
            outer.style.transitionProperty = new List<StylePropertyName>
                { new StylePropertyName("min-width"), new StylePropertyName("opacity") };
            outer.style.minWidth = field.worldBound.width;
            outer.style.opacity = 0.4f;
            // 次のフレームで目標の幅へ変えると、上の遷移で広がる。
            outer.schedule.Execute(() =>
            {
                outer.style.minWidth = target;
                outer.style.width = target;
                outer.style.opacity = 1f;
            }).StartingIn(16);

            VisualElement inner = outer.Q(className: DropdownInnerClass) ?? outer;
            inner.style.backgroundColor = new Color(0.08f, 0.1f, 0.14f, 0.99f);
            inner.style.borderTopColor = BorderColor;
            inner.style.borderBottomColor = BorderColor;
            inner.style.borderLeftColor = BorderColor;
            inner.style.borderRightColor = BorderColor;
            outer.Query<ScrollView>().ForEach(scroll => scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden);
            outer.Query(className: DropdownItemClass).ForEach(item => item.style.minHeight = 30f);
            outer.Query<TextElement>(className: DropdownLabelClass).ForEach(label =>
            {
                label.style.color = TextColor;
                label.style.fontSize = HelpFontSize + 2;
                label.style.whiteSpace = WhiteSpace.NoWrap;
            });
            return true;
        }

        /// <summary>このパネルでドロップダウンの一覧が開いているならtrueです。</summary>
        internal static bool HasOpenDropdown(VisualElement anyElementInPanel)
        {
            VisualElement root = anyElementInPanel?.panel?.visualTree;
            return root?.Q(className: DropdownRootClass) != null;
        }

        /// <summary>このパネルで開いているドロップダウンの一覧と、ホバーの説明を閉じます（UIを隠すとき）。</summary>
        internal static void ClosePopups(VisualElement anyElementInPanel)
        {
            VisualElement root = anyElementInPanel?.panel?.visualTree;
            if (root == null)
            {
                return;
            }

            Label popup = root.Q<Label>(HelpPopupName);
            if (popup != null)
            {
                popup.style.display = DisplayStyle.None;
            }

            root.Query(className: DropdownRootClass).ForEach(menu => menu.RemoveFromHierarchy());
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
                button.style.paddingTop = 6;
                button.style.paddingBottom = 6;
                button.style.paddingLeft = 10;
                button.style.paddingRight = 10;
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

                // 細い1列のパネルでも値の欄を広く取るため、見出しの幅を詰める。
                dropdown.labelElement.style.minWidth = 104;
                dropdown.labelElement.style.width = 104;
                dropdown.labelElement.style.whiteSpace = WhiteSpace.NoWrap;
                EnhanceDropdown(dropdown);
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
