using System.Collections.Generic;
using System.Linq;
using Omni.Core;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.State
{
    /// <summary>
    /// Project Settings > Omni のページです。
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
        /// <summary>
        /// 最大距離の目安。数値欄へ流し込むための選択肢です。
        /// OmniL10n.Trの結果を含むためstatic readonlyにせず、描画のたびに組み立てます
        /// （固定キャッシュすると言語切替に追随しません）。
        /// </summary>
        private static (string Label, double Metres)[] DistanceLandmarks => new[]
        {
            (OmniL10n.Tr("Diameter of the observable universe"), LogicalPrecisionRequirement.ObservableUniverseDiameter),
            (OmniL10n.Tr("Diameter of the Milky Way"), 1.0e21),
            (OmniL10n.Tr("Solar System (Neptune's orbit)"), 9.0e12),
            (OmniL10n.Tr("Diameter of Earth"), 1.3e7),
            (OmniL10n.Tr("A city block"), 1.0e3),
        };

        /// <summary>最小分解能の目安。</summary>
        private static (string Label, double Metres)[] ResolutionLandmarks => new[]
        {
            (OmniL10n.Tr("Planck length"), LogicalPrecisionRequirement.PlanckLength),
            (OmniL10n.Tr("Atomic nucleus"), 1.0e-15),
            (OmniL10n.Tr("Atom"), 1.0e-10),
            (OmniL10n.Tr("Nanometre"), 1.0e-9),
            (OmniL10n.Tr("Millimetre"), 1.0e-3),
        };

        private static GUIContent TotalBitsLabel => OmniL10n.TrContent(
            "Total Bits", "Total bit count of the Scale type (including the sign bit). Multiples of 64 only.");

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
                // 英語の語彙は常時、現在ロケールの訳語はTr()経由で追加する（同じ語ならHashSetが重複排除する）。
                keywords = new HashSet<string>
                {
                    "Omni", "Fixed Point", "Precision", "Bits", "Decimal point", "Resolution", "Range", "Language",
                    OmniL10n.Tr("Fixed Point"), OmniL10n.Tr("Precision"), OmniL10n.Tr("Bits"),
                    OmniL10n.Tr("Decimal point"), OmniL10n.Tr("Resolution"), OmniL10n.Tr("Range"),
                    OmniL10n.Tr("Language"),
                },
            };
        }

        private static void DrawGui()
        {
            OmniEditorSettings settings = OmniEditorSettings.instance;

            DrawLanguageSection(settings);

            EditorGUILayout.Space();
            DrawBitFields(settings);

            EditorGUILayout.Space();
            DrawRequirementCalculator(settings);

            EditorGUILayout.Space();
            DrawCameraPivotSection(settings);

            EditorGUILayout.Space();
            DrawApplyRow(settings);

            EditorGUILayout.Space();
            DrawEditModeOriginSection(settings);
        }

        /// <summary>
        /// Omni独自UIの表示言語です。「自動」はUnity Editorの言語設定に追従します。
        /// 選択肢は<see cref="OmniL10n.AvailableLocales"/>（"en"は常時、他は.poの存在から）です。
        /// </summary>
        private static void DrawLanguageSection(OmniEditorSettings settings)
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Language"), EditorStyles.boldLabel);

            IReadOnlyList<string> locales = OmniL10n.AvailableLocales;
            var options = new string[locales.Count + 1];
            options[0] = OmniL10n.Tr("Auto ({0})", OmniL10n.NativeLanguageName(OmniL10n.CurrentLocale));
            for (int i = 0; i < locales.Count; i++)
            {
                options[i + 1] = OmniL10n.NativeLanguageName(locales[i]);
            }

            int currentIndex = string.IsNullOrEmpty(settings.UiLanguage)
                ? 0
                : System.Math.Max(0, System.Array.IndexOf(
                    locales as string[] ?? locales.ToArray(), settings.UiLanguage) + 1);

            int newIndex = EditorGUILayout.Popup(
                OmniL10n.TrContent(
                    "Display Language",
                    "The display language for Omni's own UI. \"Auto\" follows the Unity Editor language setting."),
                currentIndex, options);

            if (newIndex != currentIndex)
            {
                settings.UiLanguage = newIndex == 0 ? string.Empty : locales[newIndex - 1];
            }
        }

        private static void DrawCameraPivotSection(OmniEditorSettings settings)
        {
            EditorGUILayout.LabelField(OmniL10n.Tr("Scene View Physical Pivot"), EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "In the logarithmic (Radial) Scene View, this is the limit of what the physical pivot " +
                    "can represent as a Unity float. It is not a limit on travel distance; beyond it the " +
                    "physical pivot is pinned to the origin."),
                MessageType.Info);

            settings.CameraPivotFloatLimit = EditorGUILayout.DoubleField(
                OmniL10n.TrContent(
                    "Real-space extent (viewpoint) (m)",
                    "The limit in logarithmic (Radial) mode. Standard mode is always 10,000m."),
                settings.CameraPivotFloatLimit);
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
            EditorGUILayout.LabelField(
                OmniL10n.Tr("Edit Mode Origin Rebase (currently disabled)"), EditorStyles.boldLabel);

            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "Edit Mode's Float Origin rebase is permanently disabled. Editing precision at " +
                    "far coordinates is already solved by the per-Scene-View fixed-point pivot (without " +
                    "moving objects).\n\n" +
                    "Enabling it would require implementing \"reset Origin to 0 at the four boundaries of " +
                    "save, assembly reload, entering Play Mode, and Editor exit,\" which is not implemented. " +
                    "Without that, scenes saved with a non-zero Origin can no longer recover correct " +
                    "real-space coordinates.\n\n" +
                    "The values below are kept for a future implementation."),
                MessageType.Info);

            using (new EditorGUI.DisabledScope(true))
            {
                settings.EditModeOriginMaxLocalRange = EditorGUILayout.DoubleField(
                    OmniL10n.TrContent("Max Local Range", "Rebase runs once this distance is exceeded."),
                    settings.EditModeOriginMaxLocalRange);

                settings.EditModeOriginAnchorGridSize = EditorGUILayout.DoubleField(
                    OmniL10n.TrContent(
                        "Anchor Grid Size", "The grid snap size (in logical units) used when rebasing."),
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

            string maxDistanceLabel = OmniL10n.Tr("Max distance to handle");
            string minResolutionLabel = OmniL10n.Tr("Minimum resolution");

            // ラベルとドロップダウンを横並び。ラベル幅は実測した最大文字数に揃える
            // （固定pxだと言語によって文字幅が大きく変わり、切れたり余ったりする）。
            float labelWidth = MaxPopupWidth(new[] { maxDistanceLabel, minResolutionLabel });
            string[] distNames = DistanceLandmarks
                .Select(l => OmniL10n.Tr("{0} ({1})", l.Label, Metres(l.Metres)))
                .ToArray();
            string[] resNames = ResolutionLandmarks
                .Select(l => OmniL10n.Tr("{0} ({1})", l.Label, Metres(l.Metres)))
                .ToArray();

            float maxDistWidth = MaxPopupWidth(distNames);
            float maxResWidth = MaxPopupWidth(resNames);
            float popupWidth = Mathf.Max(maxDistWidth, maxResWidth);

            int distIndex = BestLandmarkIndex(integerBits, DistanceLandmarks,
                LogicalPrecisionRequirement.RequiredIntegerBits);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(maxDistanceLabel, GUILayout.Width(labelWidth));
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
                EditorGUILayout.LabelField(minResolutionLabel, GUILayout.Width(labelWidth));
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
            EditorGUILayout.LabelField(OmniL10n.Tr("Logical Fixed-Point Precision"), EditorStyles.boldLabel);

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
                    OmniL10n.Tr(
                        "Range ±{0}\nResolution {1}",
                        Metres(LogicalPrecisionValidation.MaxMagnitude(totalBits, fractionalBits)),
                        Metres(LogicalPrecisionValidation.Resolution(fractionalBits))),
                    EditorStyles.miniLabel);
            }

            if (rightHandleRect.Contains(evt.mousePosition))
            {
                Rect tipRect = new(evt.mousePosition.x - 140f, evt.mousePosition.y - 22f, 140f, 22f);
                GUI.Label(new Rect(tipRect.x - 1, tipRect.y - 1, tipRect.width + 2, tipRect.height + 2),
                    "", EditorStyles.helpBox);
                GUI.Label(tipRect, OmniL10n.Tr("Drag for total bits\n64-bit steps"), EditorStyles.miniLabel);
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
                    OmniL10n.Tr(
                        "This configuration has not been saved yet. Saving generates code and triggers a recompile."),
                    MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(
                           !hasPendingChange || severity == LogicalPrecisionSeverity.Error))
                {
                    if (GUILayout.Button(OmniL10n.Tr("Save"), GUILayout.Width(80f)))
                    {
                        LogicalPrecisionApplier.Apply(
                            settings.ScaleTotalBits, settings.ScaleFractionalBits, interactive: true);
                    }
                }

                using (new EditorGUI.DisabledScope(!hasPendingChange))
                {
                    if (GUILayout.Button(OmniL10n.Tr("Revert"), GUILayout.Width(80f)))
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
                OmniL10n.Tr(
                    "Coordinates in existing scenes are automatically converted to the new configuration " +
                    "when the scene is opened. To bake the conversion into the assets and finalize it, run " +
                    "Tools > Omni > Migrate Logical Precision In All Assets."),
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
                return OmniL10n.Tr("Out of display range");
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
