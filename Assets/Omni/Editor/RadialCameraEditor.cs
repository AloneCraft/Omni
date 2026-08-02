using System;
using Omni;
using ScaleSpace;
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
    /// <item><term>SmoothLinearLog</term><description>S·log2(1 + x/S) … S, V</description></item>
    /// <item><term>PureLog</term><description>S·log2(max(x, nearClip)/S) … S, nearClip, V</description></item>
    /// <item><term>ThresholdLinearLog</term><description>x&lt;=R: x, x&gt;R: R + S·log2(x/R) … S, R, V</description></item>
    /// </list>
    /// </summary>
    [CustomEditor(typeof(RadialCamera))]
    [CanEditMultipleObjects]
    public sealed class RadialCameraEditor : UnityEditor.Editor
    {
        private SerializedProperty m_Mode;
        private SerializedProperty m_OctaveStep;
        private SerializedProperty m_LinearRadius;
        private SerializedProperty m_NearClip;
        private SerializedProperty m_ViewScale;
        private SerializedProperty m_AutoViewScale;
        private SerializedProperty m_QuantumSize;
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

        private static readonly GUIContent k_NearClip = new GUIContent(
            "Near Clip",
            "Pure Logの対数計算に使用する最小距離です。この値未満の距離は、この値まで切り上げられます。");

        private static readonly GUIContent k_ViewScale = new GUIContent(
            "View Scale (V)",
            "論理世界の距離を描画単位へ変換する基準値です。描画空間の1単位が何メートルに相当するかを指定します。");

        private static readonly GUIContent k_AutoRadialScale = new GUIContent(
            "Auto Radial Scale",
            "Linear RadiusからOctave Stepを自動計算し、線形領域と対数領域を滑らかにつなぎます。");

        private static readonly GUIContent k_AutoViewScale = new GUIContent(
            "Auto View Scale",
            "実際に描画へ使用するView Scaleを自動計算します。無効時は手動のView Scaleを使用します。");

        private static readonly GUIContent k_QuantumSize = new GUIContent(
            "Quantum Size",
            "解像したい最小の論理距離（m）です。Camera の Near Clip Plane と組み合わせて " +
            "Effective View Scale を決めます。");

        private static readonly GUIContent k_DerivedOctaveStep = new GUIContent(
            "Octave Step (S) — 導出値",
            "Auto Radial Scale が有効なので S = R × ln2 で導出されています。" +
            "直接指定したい場合は Auto Radial Scale を外してください。");

        private static readonly GUIContent k_EffectiveViewScale = new GUIContent(
            "Effective View Scale — 導出値",
            "Quantum Size ÷ Camera の Near Clip Plane で導出されています。");

        private void OnEnable()
        {
            m_Mode = serializedObject.FindProperty("mode");
            m_OctaveStep = serializedObject.FindProperty("octaveStep");
            m_LinearRadius = serializedObject.FindProperty("linearRadius");
            m_NearClip = serializedObject.FindProperty("nearClip");
            m_ViewScale = serializedObject.FindProperty("viewScale");
            m_AutoViewScale = serializedObject.FindProperty("autoViewScale");
            m_QuantumSize = serializedObject.FindProperty("quantumSize");
            m_AutoRadialScale = serializedObject.FindProperty("autoRadialScale");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorGUILayout.PropertyField(m_Mode, k_Mode);
            var mode = (RadialMode)m_Mode.enumValueIndex;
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
            DrawViewScaleSection(mixedMode ? (RadialMode?)null : mode);

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>いま効いている写像の式と、モードの直感的な説明を出します。</summary>
        private static void DrawModeDescription(RadialMode mode)
        {
            string text = mode switch
            {
                RadialMode.ThresholdLinearLog =>
                    "Linear Radius以内は通常の線形距離で描画し、それより遠い距離だけを対数圧縮します。\n\n" +
                    "d ≤ R : d' = d\n" +
                    "d > R : d' = R + S × log2(d / R)\n\n" +
                    "Rは線形領域の半径、Sは距離が2倍になるごとに割り当てる描画空間の幅です。",
                RadialMode.PureLog =>
                    "カメラからの距離を全域で対数圧縮します。\n\n" +
                    "d' = S × log2(max(d, Near Clip) / S)\n\n" +
                    "Near Clip未満の距離は、対数計算上Near Clipまで切り上げられます。\n\n" +
                    "このNear ClipはUnity CameraのNear Clipping Planeではありません。" +
                    "Pure Logの距離変換に使用する下限値です。",
                RadialMode.SmoothLinearLog =>
                    "原点付近から滑らかに対数圧縮します。\n\n" +
                    "d' = S × log2(1 + d / S)\n\n" +
                    "明確な境界を持たず、近距離ではほぼ線形、遠距離では対数圧縮になります。",
                // RadialMode の全メンバーを上のケースで網羅している。ここに来るのは
                // シリアライズ済みの古い/無効な列挙値のみ（例: 過去に存在した Linear モード）。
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
                            : (float)ScaleSpaceRadialSettings.SeamlessRadialScale(m_LinearRadius.floatValue);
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

            // SmoothLinearLog / PureLog は R を読まず、S を直接使います。
            EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);
            if (!m_OctaveStep.hasMultipleDifferentValues)
            {
                DrawMiniHint("距離が2倍になるたびに使用する描画空間の幅です。");
            }
            WarnIfNotPositive(m_OctaveStep, "Octave Step");

            if (mode == RadialMode.PureLog)
            {
                EditorGUILayout.Space();
                EditorGUILayout.PropertyField(m_NearClip, k_NearClip);
                if (!m_NearClip.hasMultipleDifferentValues)
                {
                    DrawMiniHint(
                        "log(0)や原点付近での発散を防ぐため、対数変換へ渡す距離に下限を設定します。");
                }
                WarnIfNotPositive(m_NearClip, "Near Clip");

                EditorGUILayout.HelpBox(
                    "これはUnity CameraのNear Clipping Planeではありません。Pure Logの距離変換に" +
                    "使用する下限値です。Near Clip未満の物体を必ず切り捨てるのではなく、対数計算上の" +
                    "距離をNear Clipへ固定します。",
                    MessageType.Info);
            }
        }

        private void DrawAllFields()
        {
            EditorGUILayout.PropertyField(m_LinearRadius, k_LinearRadius);
            EditorGUILayout.PropertyField(m_AutoRadialScale, k_AutoRadialScale);
            EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);
            EditorGUILayout.PropertyField(m_NearClip, k_NearClip);
        }

        /// <summary>View Scale は全モード共通で効きます。<paramref name="mode"/> はモード混在時 null。</summary>
        private void DrawViewScaleSection(RadialMode? mode)
        {
            EditorGUILayout.PropertyField(m_AutoViewScale, k_AutoViewScale);
            if (!m_AutoViewScale.hasMultipleDifferentValues)
            {
                DrawMiniHint(
                    "有効時は自動計算されたEffective View Scaleを使用し、無効時は下のView Scale設定値を使用します。");
            }

            bool showingDerived = m_AutoViewScale.boolValue && !m_AutoViewScale.hasMultipleDifferentValues;

            if (showingDerived)
            {
                EditorGUILayout.PropertyField(m_QuantumSize, k_QuantumSize);
                WarnIfNotPositive(m_QuantumSize, "Quantum Size");

                if (!serializedObject.isEditingMultipleObjects)
                {
                    var driver = target as RadialCamera;
                    var camera = driver != null ? driver.GetComponent<Camera>() : null;

                    using (new EditorGUI.DisabledScope(true))
                    {
                        float effective = driver != null ? driver.EffectiveViewScale : 0f;
                        EditorGUILayout.FloatField(k_EffectiveViewScale, effective);
                    }

                    if (camera != null && camera.nearClipPlane <= 0f)
                    {
                        EditorGUILayout.HelpBox(
                            "Camera の Near Clip Plane が0以下のため、Effective View Scaleを自動計算できません。" +
                            "手動のView Scale設定値が使われています。",
                            MessageType.Warning);
                    }
                }
            }
            else
            {
                EditorGUILayout.PropertyField(m_ViewScale, k_ViewScale);
                if (!m_ViewScale.hasMultipleDifferentValues)
                {
                    DrawMiniHint(
                        "論理世界の何メートルを描画距離1として扱うかを指定します。たとえば1e-7なら100nmが" +
                        "描画距離1になります。最も近づきたい距離が、正規化後にNear Clipより十分大きくなる" +
                        "値を設定してください。");
                }
                WarnIfNotPositive(m_ViewScale, "View Scale");
            }

            if (serializedObject.isEditingMultipleObjects)
            {
                return;
            }

            double v = EffectiveV();

            if (mode is RadialMode.ThresholdLinearLog or RadialMode.PureLog)
            {
                EditorGUILayout.Space();
                DrawNearClipRelation(mode.Value, v);
            }

            if (!Mathf.Approximately((float)v, 1f))
            {
                EditorGUILayout.Space();
                DrawConversionSummary(mode, v);
            }
        }

        /// <summary>View ScaleとNear Clip（対数計算の下限、または実際のカメラ近クリップ面）の関係を示します。</summary>
        private void DrawNearClipRelation(RadialMode mode, double v)
        {
            string nearClipLabel;
            double nearClipValue;

            if (mode == RadialMode.PureLog)
            {
                nearClipLabel = "Near Clip";
                nearClipValue = m_NearClip.hasMultipleDifferentValues ? 0.0 : m_NearClip.floatValue;
            }
            else
            {
                var driver = target as RadialCamera;
                var camera = driver != null ? driver.GetComponent<Camera>() : null;
                nearClipLabel = "Camera Near Clip Plane";
                nearClipValue = camera != null ? camera.nearClipPlane : 0.0;
            }

            string body =
                "最も近づきたい論理距離が、正規化後に" + nearClipLabel + "より十分大きくなるように" +
                "View Scaleを設定します。\n\n" +
                "最小観察距離 / View Scale > " + nearClipLabel + "\n\n" +
                "論理Near距離 = " + nearClipLabel + " × View Scale";

            if (mode == RadialMode.ThresholdLinearLog)
            {
                body += "\n\n実際の描画クリッピングはUnity CameraのNear Clip Planeが担当します。" +
                    "Linear Radiusは線形領域の半径であり、クリッピング面そのものではありません。";
            }
            else
            {
                body += "\n\nPure Logでは、論理Near距離未満が必ず非表示になるわけではなく、" +
                    "対数計算上その距離へ固定されます。";
            }

            EditorGUILayout.HelpBox(body, MessageType.None);

            if (nearClipValue > 0.0)
            {
                double logicalNear = nearClipValue * v;
                EditorGUILayout.LabelField(
                    "論理Near距離 = " + FormatMeters(logicalNear),
                    EditorStyles.miniLabel);
            }
        }

        /// <summary>View Scale ≠ 1 のとき、各値が論理メートルでどの大きさになるかを示します。</summary>
        private void DrawConversionSummary(RadialMode? mode, double v)
        {
            string header =
                "View Scaleが1ではありません。Octave Step、Linear Radius、Near Clipは論理メートルではなく、" +
                "View Scaleで正規化された描画単位として解釈されます。\n\n" +
                "論理距離 = Inspectorの値 × View Scale";
            EditorGUILayout.HelpBox(header, MessageType.Info);

            switch (mode)
            {
                case RadialMode.ThresholdLinearLog:
                    if (!m_LinearRadius.hasMultipleDifferentValues)
                    {
                        double r = m_LinearRadius.floatValue;
                        EditorGUILayout.LabelField(
                            $"Linear Radius {FormatValue(r)}は、論理距離では{FormatMeters(r * v)}です。",
                            EditorStyles.miniLabel);
                    }

                    if (!m_AutoRadialScale.hasMultipleDifferentValues && !m_LinearRadius.hasMultipleDifferentValues)
                    {
                        double s = m_AutoRadialScale.boolValue
                            ? ScaleSpaceRadialSettings.SeamlessRadialScale(m_LinearRadius.floatValue)
                            : m_OctaveStep.floatValue;
                        EditorGUILayout.LabelField(
                            $"Octave Step {FormatValue(s)}は、論理距離相当では{FormatMeters(s * v)}です。",
                            EditorStyles.miniLabel);
                    }

                    break;

                case RadialMode.PureLog:
                    if (!m_OctaveStep.hasMultipleDifferentValues)
                    {
                        double s = m_OctaveStep.floatValue;
                        EditorGUILayout.LabelField(
                            $"Octave Step {FormatValue(s)}は、論理距離相当では{FormatMeters(s * v)}です。",
                            EditorStyles.miniLabel);
                    }

                    if (!m_NearClip.hasMultipleDifferentValues)
                    {
                        double n = m_NearClip.floatValue;
                        double logical = n * v;
                        EditorGUILayout.LabelField(
                            $"Near Clip {FormatValue(n)}は、論理距離では{FormatMeters(logical)}です。",
                            EditorStyles.miniLabel);
                        EditorGUILayout.LabelField(
                            $"{FormatMeters(logical)}未満の距離は、Pure Logの計算上{FormatMeters(logical)}として扱われます。",
                            EditorStyles.wordWrappedMiniLabel);
                    }

                    break;

                case RadialMode.SmoothLinearLog:
                    if (!m_OctaveStep.hasMultipleDifferentValues)
                    {
                        double s = m_OctaveStep.floatValue;
                        EditorGUILayout.LabelField(
                            $"Octave Step {FormatValue(s)}は、論理距離相当では{FormatMeters(s * v)}です。",
                            EditorStyles.miniLabel);
                    }

                    break;
            }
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

        private double EffectiveV()
        {
            var driver = target as RadialCamera;
            return driver != null ? driver.EffectiveViewScale : 1.0;
        }

        private static string FormatValue(double value)
        {
            return value.ToString("0.#######");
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
