using System;
using Omni;
using Omni.Core;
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
    /// <item><term>SmoothLinearLog</term><description>M·S·log2(1 + d/S) … S, M</description></item>
    /// <item><term>PureLog</term><description>M·S·log2(max(d, nearClip)/S) … S, nearClip, M</description></item>
    /// <item><term>ThresholdLinearLog</term><description>d&lt;=R: M·d, d&gt;R: M·(R + S·log2(d/R)) … S, R, M</description></item>
    /// </list>
    /// Mは各曲線が返す論理メートル基準の描画距離へ最後に掛かる一様倍率（View Scale）です。
    /// S・R・nearClipは常に論理メートルそのもので、Mを変えても変わりません。
    /// </summary>
    [CustomEditor(typeof(RadialCamera))]
    [CanEditMultipleObjects]
    public sealed class RadialCameraEditor : UnityEditor.Editor
    {
        private SerializedProperty m_Mode;
        private SerializedProperty m_OctaveStep;
        private SerializedProperty m_LinearRadius;
        private SerializedProperty m_NearClip;
        private SerializedProperty m_NearClipScale;
        private SerializedProperty m_ViewScaleMode;
        private SerializedProperty m_TargetRenderSizeMode;
        private SerializedProperty m_TargetRenderMetersPerQuantum;
        private SerializedProperty m_NearClipMultiplier;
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

        private static readonly GUIContent k_NearClipScale = new GUIContent(
            "Near Clip Scale",
            "Camera の Near Clip 距離に掛けると、その面が表す実際の(論理)距離になります。" +
            "小さいほど近傍が拡大されます（M = 1 / この値）。1で無変換。");

        private static readonly GUIContent k_AutoRadialScale = new GUIContent(
            "Auto Radial Scale",
            "Linear RadiusからOctave Stepを自動計算し、線形領域と対数領域を滑らかにつなぎます。");

        private static readonly GUIContent k_ViewScaleMode = new GUIContent(
            "View Scale Mode",
            "View Scale (M) を手動指定するか、Fractional Bitsから自動算出するかを選びます。");

        private static readonly GUIContent k_TargetRenderSizeMode = new GUIContent(
            "Target Render Size Mode",
            "Fractional Bits自動算出が使う目標値（Target Render Meters Per Quantum）を、" +
            "固定値にするかNear Clip基準にするかを選びます。");

        private static readonly GUIContent k_TargetRenderMetersPerQuantum = new GUIContent(
            "Target Render Meters Per Quantum",
            "固定小数点の最小単位（量子）を、描画空間で何メートルとして表示するかの目標値です。");

        private static readonly GUIContent k_NearClipMultiplier = new GUIContent(
            "Near Clip Multiplier",
            "Target Render Meters Per Quantum = Camera の Near Clip Plane × この値、で算出します。");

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
            m_NearClipScale = serializedObject.FindProperty("nearClipScale");
            m_ViewScaleMode = serializedObject.FindProperty("viewScaleMode");
            m_TargetRenderSizeMode = serializedObject.FindProperty("targetRenderSizeMode");
            m_TargetRenderMetersPerQuantum = serializedObject.FindProperty("targetRenderMetersPerQuantum");
            m_NearClipMultiplier = serializedObject.FindProperty("nearClipMultiplier");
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
                    "d ≤ R : d' = M × d\n" +
                    "d > R : d' = M × (R + S × log2(d / R))\n\n" +
                    "Rは線形領域の半径、Sは距離が2倍になるごとに割り当てる描画空間の幅、" +
                    "Mは最終的な描画距離に直接掛かる倍率（View Scale）です。" +
                    "S・Rは常に論理メートルそのもので、Mを変えても変わりません。",
                RadialMode.PureLog =>
                    "カメラからの距離を全域で対数圧縮します。\n\n" +
                    "d' = M × S × log2(max(d, Near Clip) / S)\n\n" +
                    "Near Clip未満の距離は、対数計算上Near Clipまで切り上げられます。\n\n" +
                    "このNear ClipはUnity CameraのNear Clipping Planeではありません。" +
                    "Pure Logの距離変換に使用する下限値です。S・Near Clipは常に論理メートルそのもので、" +
                    "Mを変えても変わりません。",
                RadialMode.SmoothLinearLog =>
                    "原点付近から滑らかに対数圧縮します。\n\n" +
                    "d' = M × S × log2(1 + d / S)\n\n" +
                    "明確な境界を持たず、近距離ではほぼ線形、遠距離では対数圧縮になります。" +
                    "Sは常に論理メートルそのもので、Mを変えても変わりません。",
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
            EditorGUILayout.LabelField("View Scale (M)", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(m_ViewScaleMode, k_ViewScaleMode);

            bool mixedViewScaleMode = m_ViewScaleMode.hasMultipleDifferentValues;
            var viewScaleMode = (ViewScaleMode)m_ViewScaleMode.enumValueIndex;

            if (mixedViewScaleMode)
            {
                EditorGUILayout.PropertyField(m_NearClipScale, k_NearClipScale);
                EditorGUILayout.PropertyField(m_TargetRenderSizeMode, k_TargetRenderSizeMode);
                EditorGUILayout.PropertyField(m_TargetRenderMetersPerQuantum, k_TargetRenderMetersPerQuantum);
                EditorGUILayout.PropertyField(m_NearClipMultiplier, k_NearClipMultiplier);
            }
            else if (viewScaleMode == ViewScaleMode.Manual)
            {
                EditorGUILayout.PropertyField(m_NearClipScale, k_NearClipScale);
                if (!m_NearClipScale.hasMultipleDifferentValues)
                {
                    DrawMiniHint("Near Clip距離に掛けると実際の(論理)距離になる値を指定します。M = 1/この値。1で無変換です。");
                }
                WarnIfNotPositive(m_NearClipScale, "Near Clip Scale");
            }
            else // FromFractionalBits
            {
                EditorGUILayout.PropertyField(m_TargetRenderSizeMode, k_TargetRenderSizeMode);
                var targetMode = (TargetRenderSizeMode)m_TargetRenderSizeMode.enumValueIndex;

                if (!m_TargetRenderSizeMode.hasMultipleDifferentValues &&
                    targetMode == TargetRenderSizeMode.FixedMeters)
                {
                    EditorGUILayout.PropertyField(m_TargetRenderMetersPerQuantum, k_TargetRenderMetersPerQuantum);
                    WarnIfNotPositive(m_TargetRenderMetersPerQuantum, "Target Render Meters Per Quantum");
                }
                else if (!m_TargetRenderSizeMode.hasMultipleDifferentValues)
                {
                    EditorGUILayout.PropertyField(m_NearClipMultiplier, k_NearClipMultiplier);
                    WarnIfNotPositive(m_NearClipMultiplier, "Near Clip Multiplier");
                }

                EditorGUILayout.HelpBox(
                    "M = Target Render Meters Per Quantum × 2^Fractional Bits\n\n" +
                    "固定小数点の最小単位（1量子）が、カメラ近傍で指定した描画メートルに" +
                    "相当するようMを自動算出します。",
                    MessageType.None);
            }

            if (serializedObject.isEditingMultipleObjects)
            {
                return;
            }

            EditorGUILayout.Space();
            DrawViewScaleDiagnostics(mode);
        }

        /// <summary>
        /// Fractional Bits・実効View Scale・論理Near Clipなど、実際に効いている値を一覧表示します。
        /// Mが巨大でも壊れないよう、生のMではなく必ずlog2(M)やTryUnmapDistance経由で表示します。
        /// </summary>
        private void DrawViewScaleDiagnostics(RadialMode? mode)
        {
            var driver = target as RadialCamera;
            if (driver == null)
            {
                return;
            }

            var camera = driver.GetComponent<Camera>();

            EditorGUILayout.LabelField("診断情報", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.LabelField("Fractional Bits", LogicalPrecision.FractionalBits.ToString());
                EditorGUILayout.LabelField(
                    "Minimum Fixed-Point Unit",
                    FormatMeters(Math.Pow(2.0, -LogicalPrecision.FractionalBits)));
                EditorGUILayout.LabelField(
                    "Target Render Meters Per Quantum",
                    FormatMeters(driver.EffectiveTargetRenderMetersPerQuantum));
                EditorGUILayout.LabelField("View Scale (M)", FormatMeters(driver.EffectiveViewScale));
                EditorGUILayout.LabelField("log2(View Scale)", driver.EffectiveLog2ViewScale.ToString("0.######"));
                EditorGUILayout.LabelField(
                    "Camera Near Clip", camera != null ? FormatMeters(camera.nearClipPlane) : "-");

                RadialSettings settings = RadialSettings.FromDriver(driver);
                if (camera != null && settings.TryUnmapDistance(camera.nearClipPlane, out double logicalNear))
                {
                    EditorGUILayout.LabelField("Logical Near Clip", FormatMeters(logicalNear));
                }
                else
                {
                    EditorGUILayout.LabelField("Logical Near Clip", "-（この設定では逆写像できません）");
                }

                EditorGUILayout.LabelField("Linear-to-Log 遷移距離 S", FormatMeters(driver.EffectiveRadialScale));
                EditorGUILayout.ObjectField("使用中の Camera", camera, typeof(Camera), true);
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
