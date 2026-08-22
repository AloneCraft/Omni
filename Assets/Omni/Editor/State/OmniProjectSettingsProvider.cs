using System.Collections.Generic;
using System.Linq;
using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.State
{
    /// <summary>
    /// Project Settings > ScaleSpace のページです。
    /// Scale 固定小数点の精度構成（総ビット数・小数点位置）をここで決めます。
    /// <para>
    /// 「整数部と小数部を何ビットにするか」を直接聞くと、その数字が実際にどんな世界を
    /// 扱えるのか分からないまま入力することになります（128bit で小数部125 は範囲 ±4 m）。
    /// そこで上段では<b>扱いたい距離と欲しい分解能</b>を聞き、そこからビット配分を導出します。
    /// ビットそのものは下段に残してあり、適用されるのはそちらです（正本を二重に持たない）。
    /// </para>
    /// </summary>
    internal static class OmniProjectSettingsProvider
    {
        /// <summary>最大距離の目安。数値欄へ流し込むための選択肢です。</summary>
        private static readonly (string Label, double Metres)[] DistanceLandmarks =
        {
            ("観測可能な宇宙の直径", LogicalPrecisionRequirement.ObservableUniverseDiameter),
            ("銀河系の直径", 1.0e21),
            ("太陽系（海王星軌道）", 9.0e12),
            ("地球の直径", 1.3e7),
            ("街区", 1.0e3),
        };

        /// <summary>最小分解能の目安。</summary>
        private static readonly (string Label, double Metres)[] ResolutionLandmarks =
        {
            ("プランク長", LogicalPrecisionRequirement.PlanckLength),
            ("原子核", 1.0e-15),
            ("原子", 1.0e-10),
            ("ナノメートル", 1.0e-9),
            ("ミリメートル", 1.0e-3),
        };

        private static readonly GUIContent TotalBitsLabel =
            new("Total Bits", "Scale 型全体のビット数（符号ビットを含む）。64の倍数のみ。");

        // ── ビット割り当てバーのドラッグ用状態 ──────────────────────────
        private static int s_BarControlId;

        // ── バーの色 ──────────────────────────────────────────────────
        private static readonly Color SignBitColor = new(0.38f, 0.38f, 0.38f);
        private static readonly Color IntegerBitColor_Dark  = new(0.27f, 0.51f, 0.78f);
        private static readonly Color IntegerBitColor_Light = new(0.18f, 0.40f, 0.64f);
        private static readonly Color FracBitColor_Dark     = new(0.30f, 0.69f, 0.31f);
        private static readonly Color FracBitColor_Light    = new(0.20f, 0.55f, 0.22f);
        private static readonly Color HandleColor           = new(0.90f, 0.90f, 0.90f);
        private static readonly Color HandleGripColor       = new(0.55f, 0.55f, 0.55f);
        private static readonly Color BarBackground         = new(0.18f, 0.18f, 0.18f);

        [SettingsProvider]
        public static SettingsProvider Create()
        {
            return new SettingsProvider("Project/Omni", SettingsScope.Project)
            {
                label = "Omni",
                guiHandler = _ => DrawGui(),
                keywords = new HashSet<string>
                {
                    "Omni", "Fixed Point", "Precision",
                    "固定小数点", "精度", "ビット", "小数点", "分解能", "範囲",
                },
            };
        }

        private static void DrawGui()
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;

            DrawBitFields(settings);

            EditorGUILayout.Space();
            DrawRequirementCalculator(settings);

            EditorGUILayout.Space();
            DrawCameraPivotSection(settings);

            EditorGUILayout.Space();
            DrawFlightSection(settings);

            EditorGUILayout.Space();
            DrawApplyRow(settings);

            EditorGUILayout.Space();
            DrawEditModeOriginSection(settings);
        }

        private static void DrawCameraPivotSection(OmniEditorSettings settings)
        {
            EditorGUILayout.LabelField("Scene View 物理ピボット", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "対数(Radial) Scene Viewで、物理ピボットをUnity floatとして表現できる限界です。" +
                "移動距離の上限ではなく、これを超えると物理ピボットが原点へ固定されます。",
                MessageType.Info);

            settings.CameraPivotFloatLimit = EditorGUILayout.DoubleField(
                new GUIContent("Unity物理座標の安全域 (m)", "対数(Radial)モードでの限界です。標準モードは常に10,000mです。"),
                settings.CameraPivotFloatLimit);
        }

        /// <summary>Scene View独自ナビゲーション（自由飛行・ホイール接近）の速度設定です。</summary>
        private static void DrawFlightSection(OmniEditorSettings settings)
        {
            EditorGUILayout.LabelField("Scene View 独自ナビゲーション", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "自由飛行(RMB+WASD)の速度は完全手動です。距離や対象には依存しません。" +
                "ホイール単独は選択中の対象（無選択ならpivot）へ、表面までの残り距離に" +
                "比例して接近・後退します。",
                MessageType.Info);

            settings.FlightSpeedBase = EditorGUILayout.DoubleField(
                new GUIContent("飛行速度の基準 (m/s)", "速度段0のときの自由飛行速度です。"),
                settings.FlightSpeedBase);

            settings.FlightSpeedStepRatio = EditorGUILayout.DoubleField(
                new GUIContent("飛行速度の段比率", "RMB+ホイール1段あたりの倍率です。段数に上限はありません。"),
                settings.FlightSpeedStepRatio);

            settings.ApproachStepRatio = EditorGUILayout.DoubleField(
                new GUIContent("接近の距離比率", "ホイール1ノッチで残り距離を何倍にするかです。既定は1/0.7（30%詰める）。"),
                settings.ApproachStepRatio);

            settings.NavigationScrollStepThreshold = EditorGUILayout.DoubleField(
                new GUIContent("ホイール感度", "ホイールのdelta.yがこの値を跨ぐたびに1段進みます。"),
                settings.NavigationScrollStepThreshold);

            settings.NavigationScrollStepMaxPerEvent = EditorGUILayout.IntField(
                new GUIContent("1回で進む段数の上限", "ホイールの高速スピンで1フレームに桁違いの段数が進むのを防ぎます。"),
                settings.NavigationScrollStepMaxPerEvent);
        }

        /// <summary>
        /// Edit Mode での Float Origin リベースの閾値です。
        /// <para>
        /// この機能は現在<b>恒久的に無効</b>です（<see cref="Omni.Editor.EditModeOriginGuard"/>参照）。
        /// Edit Mode の遠方精度問題は Scene View ごとの固定小数点ピボットが既に解決しており、
        /// Originリベースは目的が重複するためです。以前ここにあった「Edit Mode でも有効にする」
        /// トグルは、Guardが値を読まないため何も起こらない<b>未配線の設定</b>だったので削除しました。
        /// </para>
        /// <para>
        /// 値自体は<see cref="Omni.Editor.SceneViewOriginFocus"/>が参照しており、将来Edit Mode
        /// リベースを正しく実装する場合に必要になるため残しています。
        /// </para>
        /// </summary>
        private static void DrawEditModeOriginSection(OmniEditorSettings settings)
        {
            EditorGUILayout.LabelField("Edit Mode Origin リベース（現在無効）", EditorStyles.boldLabel);

            EditorGUILayout.HelpBox(
                "Edit ModeのFloat Originリベースは恒久的に無効です。遠方座標での編集精度は" +
                "Scene Viewごとの固定小数点ピボットが（オブジェクトを動かさずに）解決しています。\n\n" +
                "有効化するには「保存・アセンブリリロード・Play Mode突入・Editor終了の4境界で" +
                "Originを0へ戻す」処理の実装が必要ですが、それは未実装です。無いまま有効化すると、" +
                "Origin非ゼロのまま保存されたシーンから正しい実座標を復元できなくなります。\n\n" +
                "以下の値は将来の実装に備えて残してあります。",
                MessageType.Info);

            using (new EditorGUI.DisabledScope(true))
            {
                settings.EditModeOriginMaxLocalRange = EditorGUILayout.DoubleField(
                    new GUIContent("Max Local Range", "この距離を超えるとリベースが実行されます。"),
                    settings.EditModeOriginMaxLocalRange);

                settings.EditModeOriginAnchorGridSize = EditorGUILayout.DoubleField(
                    new GUIContent("Anchor Grid Size", "リベース時のグリッドスナップサイズ（論理単位）。"),
                    settings.EditModeOriginAnchorGridSize);
            }
        }

        /// <summary>
        /// 「扱う最大距離」と「最小分解能」のドロップダウン。
        /// 現在の整数部ビット数・小数部ビット数に最も近いランドマークを表示し、
        /// 選択されたランドマークに応じてビット構成を更新します。
        /// ゲージをドラッグするとドロップダウンの選択が自動で切り替わります。
        /// </summary>
        private static void DrawRequirementCalculator(OmniEditorSettings settings)
        {
            int integerBits = settings.ScaleTotalBits - 1 - settings.ScaleFractionalBits;

            // ラベルとドロップダウンを横並び。ラベル幅は最大文字数に揃える。
            const float labelWidth = 80f;
            // ドロップダウンは最大の選択肢文字数（日本語は全角なのでおよそ2倍）に合わせる。
            string[] distNames = DistanceLandmarks
                .Select(l => $"{l.Label}（{Metres(l.Metres)}）")
                .ToArray();
            string[] resNames = ResolutionLandmarks
                .Select(l => $"{l.Label}（{Metres(l.Metres)}）")
                .ToArray();

            float maxDistWidth = MaxPopupWidth(distNames);
            float maxResWidth = MaxPopupWidth(resNames);
            float popupWidth = Mathf.Max(maxDistWidth, maxResWidth);

            int distIndex = BestLandmarkIndex(integerBits, DistanceLandmarks,
                LogicalPrecisionRequirement.RequiredIntegerBits);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("扱う最大距離", GUILayout.Width(labelWidth));
                int newDistIndex = EditorGUILayout.Popup(distIndex, distNames, GUILayout.Width(popupWidth));
                if (newDistIndex != distIndex)
                {
                    double dist = DistanceLandmarks[newDistIndex].Metres;
                    int reqIntBits = LogicalPrecisionRequirement.RequiredIntegerBits(dist);
                    int newTotalBits = ClampTotalBits(reqIntBits + 1 + settings.ScaleFractionalBits);
                    while (newTotalBits - 1 - settings.ScaleFractionalBits < reqIntBits &&
                           newTotalBits < 512)
                    {
                        newTotalBits = ClampTotalBits(newTotalBits + 64);
                    }

                    settings.ScaleTotalBits = newTotalBits;
                }
            }

            int resIndex = BestLandmarkIndex(settings.ScaleFractionalBits, ResolutionLandmarks,
                LogicalPrecisionRequirement.RequiredFractionalBits);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("最小分解能", GUILayout.Width(labelWidth));
                int newResIndex = EditorGUILayout.Popup(resIndex, resNames, GUILayout.Width(popupWidth));
                if (newResIndex != resIndex)
                {
                    double res = ResolutionLandmarks[newResIndex].Metres;
                    int reqFracBits = LogicalPrecisionRequirement.RequiredFractionalBits(res);
                    int newTotalBits = ClampTotalBits(reqFracBits + 1 + integerBits);
                    while (newTotalBits - 1 - integerBits < reqFracBits && newTotalBits < 512)
                    {
                        newTotalBits = ClampTotalBits(newTotalBits + 64);
                    }

                    settings.ScaleFractionalBits = Mathf.Min(reqFracBits, settings.ScaleTotalBits - 3);
                }
            }
        }

        private static float MaxPopupWidth(string[] items)
        {
            float max = 0f;
            GUIStyle tempStyle = new(GUI.skin.label);
            for (int i = 0; i < items.Length; i++)
            {
                float w = tempStyle.CalcSize(new GUIContent(items[i])).x;
                if (w > max) max = w;
            }

            // CalcSize はポップアップの余白を含まないためマージンを追加
            return max + 30f;
        }

        /// <summary>
        /// 現在のビット数に最も近いランドマークのインデックスを返します。
        /// </summary>
        private static int BestLandmarkIndex(
            int currentBits,
            (string Label, double Metres)[] landmarks,
            System.Func<double, int> metresToBits)
        {
            int best = 0;
            double bestDiff = double.MaxValue;
            for (int i = 0; i < landmarks.Length; i++)
            {
                int bitsForLandmark = metresToBits(landmarks[i].Metres);
                double diff = System.Math.Abs(bitsForLandmark - currentBits);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    best = i;
                }
            }

            return best;
        }

        /// <summary>
        /// 実際に適用されるビット値です。総ビット数と整数部/小数部の配分を
        /// 横向きドラッグバーで操作します。右端ハンドルで総ビット数変更、
        /// 中央ハンドルで整数部/小数部の比率を変更します。
        /// </summary>
        private static void DrawBitFields(OmniEditorSettings settings)
        {
            EditorGUILayout.LabelField("Logicalの固定小数の精度", EditorStyles.boldLabel);

            int totalBits = settings.ScaleTotalBits;
            int fractionalBits = settings.ScaleFractionalBits;
            DrawBitAllocationBar(ref totalBits, ref fractionalBits);

            if (totalBits != settings.ScaleTotalBits)
            {
                settings.ScaleTotalBits = totalBits;
                if (settings.ScaleFractionalBits > totalBits - 3)
                {
                    fractionalBits = Mathf.Max(1, totalBits - 3);
                }
            }

            settings.ScaleFractionalBits = fractionalBits;

            LogicalPrecisionSeverity severity = LogicalPrecisionValidation.Validate(
                settings.ScaleTotalBits, settings.ScaleFractionalBits, out string message);

            var messageStyle = new GUIStyle(GUI.skin.label)
            {
                wordWrap = true,
                normal = { textColor = Color.white },
            };
            EditorGUILayout.LabelField(message, messageStyle);
        }

        /// <summary>
        /// 512bit を最大幅とする固定スケールのバーです。
        /// バー幅は常に 512bit を表します。
        /// 総ビット数ハンドルは現在の totalBits 位置に表示されます。
        /// 目盛は 64bit 刻みでバーの下に表示します。
        /// </summary>
        private static void DrawBitAllocationBar(ref int totalBits, ref int fractionalBits)
        {
            const float barHeight = 28f;
            const float handleWidth = 10f;
            const float signWidthPx = 18f;
            const float minSegmentPx = 8f;
            const float rightPadding = 28f;
            const float rulerHeight = 18f;
            const int maxTotalBits = 512;

            int integerBits = totalBits - 1 - fractionalBits;

            Rect totalRect = EditorGUILayout.GetControlRect(false, barHeight + rulerHeight + 6f);
            float usableBarWidth = totalRect.width - rightPadding;

            // ── 背景バー ────────────────────────────────────────
            Rect barRect = new(totalRect.x, totalRect.y, usableBarWidth, barHeight);
            EditorGUI.DrawRect(barRect, BarBackground);

            // 符号ビット（固定幅）
            float signWidth = Mathf.Clamp(signWidthPx, signWidthPx, usableBarWidth * 0.12f);
            float contentWidth = usableBarWidth - signWidth; // 最大 511bit 分の描画幅

            // 現在の totalBits が占める描画幅
            float totalBitWidth = contentWidth * totalBits / maxTotalBits;
            float intWidth = Mathf.Max(minSegmentPx, totalBitWidth * (integerBits / (float)Mathf.Max(1, totalBits)));
            float fracWidth = Mathf.Max(minSegmentPx, totalBitWidth - intWidth);

            Rect signRect = new(barRect.x, barRect.y, signWidth, barHeight);
            EditorGUI.DrawRect(signRect, SignBitColor);

            Rect intRect = new(signRect.xMax, barRect.y, intWidth, barHeight);
            DrawStripedRect(intRect, IntegerBitColor_Dark, IntegerBitColor_Light, 6);

            Rect fracRect = new(intRect.xMax, barRect.y, fracWidth, barHeight);
            DrawStripedRect(fracRect, FracBitColor_Dark, FracBitColor_Light, 6);

            // 未使用領域（少し暗く）
            Rect unusedRect = new(signRect.xMax + totalBitWidth, barRect.y, contentWidth - totalBitWidth, barHeight);
            if (unusedRect.width > 0f)
            {
                EditorGUI.DrawRect(unusedRect, new Color(0.10f, 0.10f, 0.10f));
            }

            Event evt = Event.current;

            // ── 中央ハンドル（整数部と小数部の境界） ────────────
            Rect midHandleRect = new(intRect.xMax - handleWidth * 0.5f, barRect.y - 2f, handleWidth, barHeight + 4f);
            int midControlId = GUIUtility.GetControlID(FocusType.Passive);

            switch (evt.GetTypeForControl(midControlId))
            {
                case EventType.MouseDown:
                    if (midHandleRect.Contains(evt.mousePosition))
                    { GUIUtility.hotControl = midControlId; evt.Use(); }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == midControlId)
                    {
                        float fracRightX = signRect.xMax + totalBitWidth;
                        float mouseX = Mathf.Clamp(evt.mousePosition.x, signRect.xMax + minSegmentPx, fracRightX - minSegmentPx);
                        float newFracPixels = fracRightX - mouseX;
                        float ratio = newFracPixels / Mathf.Max(1f, totalBitWidth);
                        fractionalBits = Mathf.Clamp(Mathf.RoundToInt(ratio * totalBits), 1, totalBits - 3);
                        evt.Use(); GUI.changed = true;
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == midControlId)
                    { GUIUtility.hotControl = 0; evt.Use(); }
                    break;
            }

            DrawHandleVisual(midHandleRect);

            // ── 右端ハンドル（TotalBits 変更） ─────────────────
            // 中央ハンドルと同じ「マウス位置→ビット数」方式。
            // 目盛と同じ pixelsPerBit を使い、64の倍数へスナップする。
            float pixelsPerBit = contentWidth / maxTotalBits;
            float totalBitsEndX = signRect.xMax + totalBitWidth;
            Rect rightHandleRect = new(totalBitsEndX - handleWidth * 0.5f, barRect.y - 2f, handleWidth, barHeight + 4f);
            int rightControlId = GUIUtility.GetControlID(FocusType.Passive);

            switch (evt.GetTypeForControl(rightControlId))
            {
                case EventType.MouseDown:
                    if (rightHandleRect.Contains(evt.mousePosition))
                    { GUIUtility.hotControl = rightControlId; evt.Use(); }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == rightControlId)
                    {
                        float mouseX = Mathf.Clamp(evt.mousePosition.x, signRect.xMax + 10f, barRect.xMax);
                        float rawBits = (mouseX - signRect.xMax) / pixelsPerBit;
                        int snapped = Mathf.RoundToInt(rawBits / 64f) * 64;
                        totalBits = ClampTotalBits(snapped);
                        fractionalBits = Mathf.Min(fractionalBits, totalBits - 3);
                        evt.Use(); GUI.changed = true;
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == rightControlId)
                    { GUIUtility.hotControl = 0; evt.Use(); }
                    break;
            }

            DrawHandleVisual(rightHandleRect);

            // ── セグメントラベル（バー内） ──────────────────────
            GUIStyle barLabelStyle = new(GUI.skin.label)
            { alignment = TextAnchor.MiddleCenter, fontSize = 14, normal = { textColor = Color.white } };

            GUI.Label(signRect, "S", barLabelStyle);
            if (intWidth > 45f) GUI.Label(intRect, $"{integerBits}", barLabelStyle);
            if (fracWidth > 45f) GUI.Label(fracRect, $"{fractionalBits}", barLabelStyle);

            // ハンドルの右に総ビット数ラベル
            Rect totalLabelRect = new(rightHandleRect.xMax + 2f, barRect.y, 48f, barHeight);
            GUIStyle totalLabelStyle = new(GUI.skin.label)
            { alignment = TextAnchor.MiddleLeft, fontSize = 16, fontStyle = FontStyle.Bold,
              normal = { textColor = new Color(0.85f, 0.85f, 0.85f) } };
            GUI.Label(totalLabelRect, $"{totalBits}", totalLabelStyle);

            // ── 目盛（バー下） ──────────────────────────────────
            Rect rulerRect = new(barRect.x, barRect.yMax + 2f, usableBarWidth, rulerHeight);
            DrawRuler(rulerRect, signWidth, contentWidth, maxTotalBits, totalBits);

            // ── カーソル ──────────────────────────────────────
            EditorGUIUtility.AddCursorRect(midHandleRect, MouseCursor.ResizeHorizontal);
            EditorGUIUtility.AddCursorRect(rightHandleRect, MouseCursor.ResizeHorizontal);

            // ── ツールチップ ────────────────────────────────────
            if (midHandleRect.Contains(evt.mousePosition))
            {
                Rect tipRect = new(evt.mousePosition.x + 16f, evt.mousePosition.y - 30f, 200f, 44f);
                GUI.Label(new Rect(tipRect.x - 1, tipRect.y - 1, tipRect.width + 2, tipRect.height + 2),
                    "", EditorStyles.helpBox);
                GUI.Label(tipRect,
                    $"範囲 ±{Metres(LogicalPrecisionValidation.MaxMagnitude(totalBits, fractionalBits))}\n" +
                    $"分解能 {Metres(LogicalPrecisionValidation.Resolution(fractionalBits))}",
                    EditorStyles.miniLabel);
            }

            if (rightHandleRect.Contains(evt.mousePosition))
            {
                Rect tipRect = new(evt.mousePosition.x - 140f, evt.mousePosition.y - 22f, 140f, 22f);
                GUI.Label(new Rect(tipRect.x - 1, tipRect.y - 1, tipRect.width + 2, tipRect.height + 2),
                    "", EditorStyles.helpBox);
                GUI.Label(tipRect, "ドラッグで総ビット数\n64bit 単位", EditorStyles.miniLabel);
            }
        }

        /// <summary>
        /// バーの下に 64bit 刻みの目盛を描画します。
        /// </summary>
        private static void DrawRuler(Rect rulerRect, float signWidth, float contentWidth, int maxBits, int currentBits)
        {
            int[] ticks = { 64, 128, 192, 256, 320, 384, 448, 512 };

            GUIStyle tickTextStyle = new(GUI.skin.label)
            { alignment = TextAnchor.MiddleCenter, fontSize = 11,
              normal = { textColor = new Color(0.5f, 0.5f, 0.5f) } };

            float startX = rulerRect.x + signWidth;
            float pixelsPerBit = contentWidth / maxBits;

            foreach (int tick in ticks)
            {
                float x = startX + tick * pixelsPerBit;
                bool isCurrent = (currentBits == tick);

                // 縦の刻み線
                Rect line = new(x - 0.5f, rulerRect.y, 1f, 8f);
                EditorGUI.DrawRect(line, isCurrent ? new Color(0.7f, 0.7f, 0.7f) : new Color(0.3f, 0.3f, 0.3f));

                // 数値ラベル
                GUIStyle style = isCurrent
                    ? new GUIStyle(tickTextStyle) { normal = { textColor = new Color(0.85f, 0.85f, 0.85f) }, fontStyle = FontStyle.Bold }
                    : tickTextStyle;
                Rect labelRect = new(x - 18f, rulerRect.y + 6f, 36f, rulerRect.height - 6f);
                GUI.Label(labelRect, $"{tick}", style);
            }
        }

        private static int ClampTotalBits(int value)
        {
            int[] opts = LogicalPrecisionValidation.SupportedTotalBits;
            if (value <= opts[0]) return opts[0];
            if (value >= opts[opts.Length - 1]) return opts[opts.Length - 1];

            int best = opts[0];
            for (int i = 0; i < opts.Length; i++)
            {
                if (opts[i] >= value)
                {
                    if (System.Math.Abs(opts[i] - value) < System.Math.Abs(best - value))
                    {
                        best = opts[i];
                    }
                    break;
                }

                best = opts[i];
            }

            return best;
        }

        /// <summary>
        /// ハンドル（つまみ）の視覚を描画します。
        /// </summary>
        private static void DrawHandleVisual(Rect handleRect)
        {
            EditorGUI.DrawRect(handleRect, HandleColor);
            const float gripMargin = 3f;
            Rect grip1 = new(handleRect.x + 2f, handleRect.y + gripMargin, 2f, handleRect.height - gripMargin * 2f);
            Rect grip2 = new(handleRect.x + handleRect.width - 4f, handleRect.y + gripMargin, 2f, handleRect.height - gripMargin * 2f);
            EditorGUI.DrawRect(grip1, HandleGripColor);
            EditorGUI.DrawRect(grip2, HandleGripColor);
        }

        /// <summary>
        /// 矩形域を2色の交互ストライプで塗りつぶします（ディテールパターンと奥行きのため）。
        /// </summary>
        private static void DrawStripedRect(Rect rect, Color dark, Color light, float stripeWidth)
        {
            EditorGUI.DrawRect(rect, dark);
            float count = rect.width / (stripeWidth * 2f);
            for (int i = 0; i < Mathf.CeilToInt(count); i++)
            {
                float x = rect.x + i * stripeWidth * 2f + stripeWidth;
                float w = Mathf.Min(stripeWidth, rect.xMax - x);
                if (w > 0f)
                {
                    EditorGUI.DrawRect(new Rect(x, rect.y, w, rect.height), light);
                }
            }
        }

        private static void DrawApplyRow(OmniEditorSettings settings)
        {
            bool hasPendingChange = LogicalPrecisionApplier.HasPendingChange(
                settings.ScaleTotalBits, settings.ScaleFractionalBits);

            LogicalPrecisionSeverity severity = LogicalPrecisionValidation.Validate(
                settings.ScaleTotalBits, settings.ScaleFractionalBits, out _);

            if (hasPendingChange)
            {
                EditorGUILayout.HelpBox(
                    "この構成はまだ保存されていません。保存するとコードが生成され再コンパイルが走ります。",
                    MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(
                           !hasPendingChange || severity == LogicalPrecisionSeverity.Error))
                {
                    if (GUILayout.Button("保存", GUILayout.Width(60f)))
                    {
                        LogicalPrecisionApplier.Apply(
                            settings.ScaleTotalBits, settings.ScaleFractionalBits, interactive: true);
                    }
                }

                using (new EditorGUI.DisabledScope(!hasPendingChange))
                {
                    if (GUILayout.Button("取り消し", GUILayout.Width(60f)))
                    {
                        settings.ResetLogicalPrecisionToCompiled();
                    }
                }
            }

            GUIStyle footnoteStyle = new(GUI.skin.label)
            {
                wordWrap = true,
                fontSize = 9,
                normal = { textColor = Color.white },
            };
            EditorGUILayout.LabelField(
                "既存シーンの座標はシーンを開いたときに新しい構成へ自動変換されます。" +
                "変換を資産へ焼き込んで確定させるには " +
                "Tools > Omni > Migrate Logical Precision In All Assets を実行してください。",
                footnoteStyle,
                GUILayout.Height(30f));
        }

        /// <summary>
        /// 62 桁におよぶ値を扱うため、大きさに応じて指数表記へ切り替えます。
        /// </summary>
        private static string Metres(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return "表示範囲外";
            }

            double magnitude = System.Math.Abs(value);
            string text = magnitude != 0.0 && (magnitude < 1.0e-3 || magnitude >= 1.0e6)
                ? value.ToString("G4", System.Globalization.CultureInfo.InvariantCulture)
                : value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
            return $"{text} m";
        }

        private static MessageType ToMessageType(LogicalPrecisionSeverity severity)
        {
            switch (severity)
            {
                case LogicalPrecisionSeverity.Error: return MessageType.Error;
                case LogicalPrecisionSeverity.Warning: return MessageType.Warning;
                default: return MessageType.Info;
            }
        }
    }
}
