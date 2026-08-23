using System;
using Omni;
using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// <see cref="RadialCamera"/> のインスペクタです。
    /// <para>
    /// 既定インスペクタは全フィールドを常に出しますが、<c>RadialWarp.hlsl</c> の各分岐が
    /// 実際に読む引数はモードごとに違います。使われない値を出しておくと
    /// 「変えても何も起きない」項目を触らせることになり、原因の分からない見た目の元になります。
    /// そこで<b>そのモードで実際に写像へ渡る項目だけ</b>を表示し、各項目の役割・値を変えたときの
    /// 効果・View Scale との換算を Tooltip と HelpBox で説明します。
    /// </para>
    /// <para>
    /// 表示可否・数式の根拠は <c>Assets/Omni/Runtime/Sharders/RadialWarp.hlsl</c> の
    /// <c>RadialWarp()</c> と <c>Assets/Omni/Runtime/Core/RadialProjectionMath.cs</c> の
    /// 各 TryMap* です。写像を変更したらこの表と HelpBox 文言も合わせて直してください。
    /// </para>
    /// <list type="table">
    /// <item><term>SmoothLinearLog</term><description>S·log2(1 + d·M/S) … S, M</description></item>
    /// <item><term>ThresholdLinearLog</term><description>d·M&lt;=R: d·M, d·M&gt;R: R + S·log2(d·M/R) … S, R, M</description></item>
    /// </list>
    /// Mは各曲線へ渡す前の論理距離に掛かる一様倍率（View Scale）です（M-inside）。
    /// S・Rは描画単位として解釈され、線形→対数の切り替わる論理距離は R/M・S/M とMに追従します。
    /// </summary>
    [CustomEditor(typeof(RadialCamera))]
    [CanEditMultipleObjects]
    public sealed class RadialCameraEditor : UnityEditor.Editor
    {
        private SerializedProperty m_Mode;
        private SerializedProperty m_OctaveStep;
        private SerializedProperty m_LinearRadius;
        private SerializedProperty m_NearClip;
        private SerializedProperty m_FarClip;
        private SerializedProperty m_AutoRadialScale;

        private static readonly GUIContent k_Mode = new GUIContent(
            "Mode",
            "距離を描画空間へ変換する方式を選択します。");

        private static readonly GUIContent k_OctaveStep = new GUIContent(
            "Octave Step (S)",
            "論理距離が2倍になるごとに、描画空間上で追加される距離です。" +
            "大きいほど遠景の圧縮が弱く、小さいほど強くなります。");

        private static readonly GUIContent k_LinearRadius = new GUIContent(
            "Linear Radius (R)",
            "通常の線形距離として描画する半径です。この距離を超えると対数圧縮が始まります。");

        private static readonly GUIContent k_AutoRadialScale = new GUIContent(
            "Auto Radial Scale",
            "Linear RadiusからOctave Stepを自動計算し、線形領域と対数領域を滑らかにつなぎます。");

        /// <summary>
        /// Omni Settingsオーバーレイの「Clipping Planes（論理）」UIと文言を共有します。
        /// 同じ概念（論理Near/Far）に別の説明文を書かないため、可視性をinternalへ上げています。
        /// </summary>
        internal static readonly GUIContent k_ClippingPlanes = new GUIContent(
            "Clipping Planes",
            "描く論理距離の範囲です。単位は論理メートルで、Camera の Clipping Planes（描画空間）とは別物です。");

        internal static readonly GUIContent k_NearClip = new GUIContent(
            "Near",
            "Camera の Near Clip 面が表す論理距離です。小さいほど近傍が拡大されます" +
            "（View Scale M = Camera の Near Clip Plane ÷ この値）。");

        internal static readonly GUIContent k_FarClip = new GUIContent(
            "Far",
            "描画する論理距離の上限です。ここより遠い対象はカリングされます。" +
            "対数圧縮は無限遠を有限の描画距離へ畳むため、上限を置かないと" +
            "「どこまで見えるか」が誰も指定していない内部値で決まってしまいます。");

        private static readonly GUIContent k_DerivedOctaveStep = new GUIContent(
            "Octave Step (S) — 導出値",
            "Auto Radial Scale が有効なので S = R × ln2 で導出されています。" +
            "直接指定したい場合は Auto Radial Scale を外してください。");

        private void OnEnable()
        {
            m_Mode = serializedObject.FindProperty("mode");
            m_OctaveStep = serializedObject.FindProperty("octaveStep");
            m_LinearRadius = serializedObject.FindProperty("linearRadius");
            m_NearClip = serializedObject.FindProperty("nearClip");
            m_FarClip = serializedObject.FindProperty("farClip");
            m_AutoRadialScale = serializedObject.FindProperty("autoRadialScale");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(m_Mode, k_Mode);
            var mode = (RadialMode)m_Mode.intValue;
            bool mixedMode = m_Mode.hasMultipleDifferentValues;

            EditorGUILayout.Space();

            if (mixedMode)
            {
                // モードが混在していると「どれが有効か」を一意に決められません。
                // 隠すと編集不能に見えるので、この場合だけ全部出します。
                EditorGUILayout.HelpBox(
                    "選択中のオブジェクトでモードが異なります。全項目を表示しています。",
                    MessageType.None);
                DrawAllFields();
            }
            else
            {
                DrawModeDescription(mode);
                EditorGUILayout.Space();
                DrawFieldsFor(mode);
            }

            EditorGUILayout.Space();
            DrawClippingPlanesSection();

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>いま効いている写像の式と、モードの直感的な説明を出します。</summary>
        private static void DrawModeDescription(RadialMode mode)
        {
            string text = mode switch
            {
                RadialMode.ThresholdLinearLog =>
                    "Linear Radius以内は通常の線形距離で描画し、それより遠い距離だけを対数圧縮します。\n\n" +
                    "d × M ≤ R : d' = d × M\n" +
                    "d × M > R : d' = R + S × log2(d × M / R)\n\n" +
                    "Rは線形領域の半径、Sは距離が2倍になるごとに割り当てる描画空間の幅、" +
                    "Mは曲線へ渡す前の論理距離に掛かる倍率（View Scale）です。" +
                    "S・Rは描画単位なので、線形域の論理的な広さは R / M となりMに追従します。",
                RadialMode.SmoothLinearLog =>
                    "原点付近から滑らかに対数圧縮します。\n\n" +
                    "d' = S × log2(1 + d × M / S)\n\n" +
                    "明確な境界を持たず、近距離ではほぼ線形、遠距離では対数圧縮になります。" +
                    "Sは描画単位なので、ほぼ線形とみなせる論理距離は S / M となりMに追従します。",
                // RadialMode の全メンバーを上のケースで網羅している。ここに来るのは
                // シリアライズ済みの古い/無効な列挙値のみ（例: 過去に存在した Linear モードや
                // PureLogモード。PureLogはd&lt;Sで符号反転する不具合のため削除済み）。
                _ =>
                    "未知のモード値です。Mode を選び直してください。",
            };
            EditorGUILayout.HelpBox(text, MessageType.None);
        }

        private void DrawFieldsFor(RadialMode mode)
        {
            if (mode == RadialMode.ThresholdLinearLog)
            {
                EditorGUILayout.PropertyField(m_LinearRadius, k_LinearRadius);
                if (!m_LinearRadius.hasMultipleDifferentValues)
                {
                    DrawMiniHint("この半径までは通常の距離関係を保ちます。");
                }
                WarnIfNotPositive(m_LinearRadius, "Linear Radius");

                EditorGUILayout.Space();
                EditorGUILayout.PropertyField(m_AutoRadialScale, k_AutoRadialScale);

                if (m_AutoRadialScale.boolValue && !m_AutoRadialScale.hasMultipleDifferentValues)
                {
                    EditorGUILayout.HelpBox(
                        "有効にすると、次の式でOctave Stepを計算します。\n\n" +
                        "S = R × ln(2)\n\n" +
                        "この値により、Linear Radiusの境界で線形領域と対数領域の傾きが一致します。",
                        MessageType.None);

                    // 導出値なので編集はさせませんが、実際に効いている S は見せます。
                    using (new EditorGUI.DisabledScope(true))
                    {
                        float derived = m_LinearRadius.hasMultipleDifferentValues
                            ? 0f
                            : (float)RadialSettings.SeamlessRadialScale(m_LinearRadius.floatValue);
                        EditorGUILayout.FloatField(k_DerivedOctaveStep, derived);
                    }
                }
                else
                {
                    if (!m_AutoRadialScale.hasMultipleDifferentValues)
                    {
                        EditorGUILayout.HelpBox(
                            "無効にするとOctave Stepを手動指定できます。遠景の圧縮率を独立して調整できますが、" +
                            "境界に見た目の折れが生じる可能性があります。",
                            MessageType.None);
                    }

                    EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);
                    if (!m_OctaveStep.hasMultipleDifferentValues)
                    {
                        DrawMiniHint("距離が2倍になるたびに使用する描画空間の幅です。");
                    }
                    WarnIfNotPositive(m_OctaveStep, "Octave Step");
                }

                return;
            }

            // SmoothLinearLog は R を読まず、S を直接使います。
            EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);
            if (!m_OctaveStep.hasMultipleDifferentValues)
            {
                DrawMiniHint("距離が2倍になるたびに使用する描画空間の幅です。");
            }
            WarnIfNotPositive(m_OctaveStep, "Octave Step");
        }

        private void DrawAllFields()
        {
            EditorGUILayout.PropertyField(m_LinearRadius, k_LinearRadius);
            EditorGUILayout.PropertyField(m_AutoRadialScale, k_AutoRadialScale);
            EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);
        }

        /// <summary>
        /// 描く論理距離の範囲（Near / Far）です。Unity Camera の Clipping Planes と同じ並びにします。
        /// </summary>
        /// <remarks>
        /// Unity Camera の Clipping Planes は「1つのラベルの下に Near / Far を縦に並べる」形なので、
        /// それに揃えます。行の分割は <see cref="Omni.Editor.LogicalTransformEditor"/> と同じ
        /// <c>EditorGUI.PrefixLabel</c> + <c>indentLevel = 0</c> + <c>labelWidth</c> 退避/復元の
        /// イディオムで行います。
        /// </remarks>
        private void DrawClippingPlanesSection()
        {
            DrawClippingPlaneRow(k_ClippingPlanes, k_NearClip, m_NearClip);
            DrawClippingPlaneRow(GUIContent.none, k_FarClip, m_FarClip);

            WarnIfNotPositiveDistance(m_NearClip, "Near");
            WarnIfNotPositiveDistance(m_FarClip, "Far");
            WarnIfFarNotBeyondNear();

            if (serializedObject.isEditingMultipleObjects)
            {
                return;
            }

            EditorGUILayout.Space();
            DrawViewScaleDiagnostics();
        }

        private static void DrawClippingPlaneRow(
            GUIContent prefix, GUIContent subLabel, SerializedProperty property)
        {
            Rect rowRect = EditorGUILayout.GetControlRect(true, EditorGUIUtility.singleLineHeight);
            Rect fieldRect = EditorGUI.PrefixLabel(rowRect, prefix);

            float savedLabelWidth = EditorGUIUtility.labelWidth;
            int savedIndentLevel = EditorGUI.indentLevel;

            // PrefixLabelで確保した矩形の中に描くので、追加のインデントは付けません。
            EditorGUI.indentLevel = 0;
            EditorGUIUtility.labelWidth = 34f;
            EditorGUI.PropertyField(fieldRect, property, subLabel);
            EditorGUIUtility.labelWidth = savedLabelWidth;
            EditorGUI.indentLevel = savedIndentLevel;
        }

        /// <summary>FarがNear以下だと描くべき範囲が消えるため、原因が分かる形で警告します。</summary>
        private void WarnIfFarNotBeyondNear()
        {
            if (m_NearClip.hasMultipleDifferentValues || m_FarClip.hasMultipleDifferentValues)
            {
                return;
            }

            if (m_FarClip.doubleValue > m_NearClip.doubleValue)
            {
                return;
            }

            EditorGUILayout.HelpBox(
                "Far は Near より大きくしてください。現在の設定では描画される論理距離の範囲が空です。",
                MessageType.Warning);
        }

        /// <summary>
        /// Fractional Bits・実効View Scale・論理Near Clipなど、実際に効いている値を一覧表示します。
        /// Mが巨大でも壊れないよう、生のMではなく必ずlog2(M)やTryUnmapDistance経由で表示します。
        /// </summary>
        private void DrawViewScaleDiagnostics()
        {
            var driver = target as RadialCamera;
            if (driver == null)
            {
                return;
            }

            var camera = driver.GetComponent<Camera>();
            RadialSettings settings = RadialSettings.FromDriver(driver);

            EditorGUILayout.LabelField("診断情報", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.LabelField("Fractional Bits", LogicalPrecision.FractionalBits.ToString());
                EditorGUILayout.LabelField(
                    "Minimum Fixed-Point Unit",
                    FormatMeters(Math.Pow(2.0, -LogicalPrecision.FractionalBits)));

                // View Scale は無次元の倍率なので、メートル表記にはしません。
                EditorGUILayout.LabelField("View Scale (M)", FormatScale(driver.EffectiveViewScale));
                EditorGUILayout.LabelField("log2(View Scale)", driver.EffectiveLog2ViewScale.ToString("0.######"));

                EditorGUILayout.LabelField(
                    "Camera Near Clip", camera != null ? FormatMeters(camera.nearClipPlane) : "-");
                EditorGUILayout.LabelField(
                    "Camera Far Clip", camera != null ? FormatMeters(camera.farClipPlane) : "-");

                // Camera の実クリップ面が論理距離で何mに当たるかです。ここが設定した
                // Near / Far と食い違っていると、設定より手前で切れます。
                DrawUnmappedDistance(settings, camera, camera != null ? camera.nearClipPlane : 0f,
                    "Camera Near Clip の論理距離");
                DrawUnmappedDistance(settings, camera, camera != null ? camera.farClipPlane : 0f,
                    "Camera Far Clip の論理距離");

                if (Omni.RadialGlobalRenderSystem.TryGetRadialFarRequirement(
                        driver, out float requiredRenderFar))
                {
                    EditorGUILayout.LabelField("Far に必要な描画 Far", FormatMeters(requiredRenderFar));
                }
                else
                {
                    EditorGUILayout.LabelField("Far に必要な描画 Far", "-（この設定では写像できません）");
                }

                EditorGUILayout.LabelField("Linear-to-Log 遷移距離 S", FormatMeters(driver.EffectiveRadialScale));
                EditorGUILayout.ObjectField("使用中の Camera", camera, typeof(Camera), true);
            }
        }

        private static void DrawUnmappedDistance(
            in RadialSettings settings, Camera camera, float mappedDistance, string label)
        {
            if (camera != null && settings.TryUnmapDistance(mappedDistance, out double logical))
            {
                EditorGUILayout.LabelField(label, FormatMeters(logical));
                return;
            }

            EditorGUILayout.LabelField(label, "-（この設定では逆写像できません）");
        }

        private static void DrawMiniHint(string text)
        {
            EditorGUILayout.LabelField(text, EditorStyles.wordWrappedMiniLabel);
        }

        private static void WarnIfNotPositive(SerializedProperty property, string label)
        {
            if (property.hasMultipleDifferentValues || property.floatValue > 0f)
            {
                return;
            }

            EditorGUILayout.HelpBox(
                $"{label} が0以下です。正の値でなければ写像が成立しません（既定値へ丸められて描画されます）。",
                MessageType.Warning);
        }

        /// <summary>
        /// double で保持する論理距離用の正値チェックです。
        /// </summary>
        /// <remarks>
        /// <see cref="SerializedProperty.floatValue"/> は double 実体を float へ落として返すため、
        /// 1e-40 のような float の正規化数を下回る正値を 0 と誤判定します。論理 Near は
        /// nm 以下まで下げる用途があるので、必ず doubleValue で判定します。
        /// </remarks>
        private static void WarnIfNotPositiveDistance(SerializedProperty property, string label)
        {
            if (property.hasMultipleDifferentValues || property.doubleValue > 0.0)
            {
                return;
            }

            EditorGUILayout.HelpBox(
                $"{label} が0以下です。正の値でなければ写像が成立しません（既定値へ丸められて描画されます）。",
                MessageType.Warning);
        }

        /// <summary>無次元の倍率（View Scale）を表示用に整形します。単位は付けません。</summary>
        private static string FormatScale(double scale)
        {
            if (double.IsNaN(scale) || double.IsInfinity(scale))
            {
                return "-";
            }

            double abs = Math.Abs(scale);
            if (abs != 0.0 && (abs < 1e-4 || abs >= 1e6))
            {
                return scale.ToString("0.####e+0");
            }

            return scale.ToString("0.########");
        }

        private static string FormatMeters(double meters)
        {
            if (double.IsNaN(meters) || double.IsInfinity(meters))
            {
                return "-";
            }

            double abs = Math.Abs(meters);
            if (abs != 0.0 && (abs < 1e-4 || abs >= 1e6))
            {
                return meters.ToString("0.####e+0") + "m";
            }

            string text = meters.ToString("0.########");
            if (text.Contains("."))
            {
                text = text.TrimEnd('0').TrimEnd('.');
            }

            return text + "m";
        }
    }
}
