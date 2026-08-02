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
    /// そこで<b>そのモードで実際に写像へ渡る項目だけ</b>を表示します。
    /// </para>
    /// <para>
    /// 表示可否の根拠は <c>Assets/Omni/Runtime/Sharders/RadialWarp.hlsl</c> の分岐そのものです。
    /// 写像を変更したらこの表も合わせて直してください。
    /// </para>
    /// <list type="table">
    /// <item><term>SmoothLinearLog</term><description>S·log2(1 + x/S) … S, V</description></item>
    /// <item><term>PureLog</term><description>S·log2(max(x, nearClip)/S) … S, nearClip, V</description></item>
    /// <item><term>ThresholdLinearLog</term><description>x&lt;=R: x, x&gt;R: R + S·log2(x/R) … S, R, V</description></item>
    /// <item><term>Linear</term><description>rel/V … V のみ</description></item>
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

        private static readonly GUIContent k_OctaveStep = new GUIContent(
            "Octave Step (S)",
            "距離が 2 倍になるごとに描画距離が何単位伸びるかです。" +
            "log2 が土台なので 1 オクターブ（＝距離 2 倍）あたりの歩幅になります。\n\n" +
            "単位は描画単位です。View Scale で正規化された後の空間で解釈されるため、" +
            "View Scale が 1 以外のときは論理メートルと一致しません。");

        private static readonly GUIContent k_LinearRadius = new GUIContent(
            "Linear Radius (R)",
            "この距離までは 1:1 で描き、これを超えた分だけ対数圧縮します。");

        private static readonly GUIContent k_NearClip = new GUIContent(
            "Near Clip",
            "PureLog の最小距離です。log2(0) の発散を避けるための床で、" +
            "これより近い点はこの距離として扱われます。Camera の Near Clip Plane とは別物です。");

        private static readonly GUIContent k_ViewScale = new GUIContent(
            "View Scale (V)",
            "描画 1 単位あたりの論理メートルです。1 で等倍。\n\n" +
            "小さくすると近傍が 1/V 倍に拡大されるため、Camera の Near Clip を下げずに" +
            "ミクロな対象を描けます。深度精度に直結します。");

        private static readonly GUIContent k_AutoRadialScale = new GUIContent(
            "Auto Radial Scale",
            "S を R から自動導出します（S = R·ln2）。\n\n" +
            "この関係を満たすと境界 d=R で線形域と対数域の傾きが一致し、継ぎ目が消えます。" +
            "外すと遠景への描画空間の割り当てを R と独立に決められますが、R で折れ目が出ます。");

        private static readonly GUIContent k_AutoViewScale = new GUIContent(
            "Auto View Scale",
            "見える最小の論理距離（Quantum Size）から V を逆算します。" +
            "V = Quantum Size / Camera.nearClipPlane。");

        private static readonly GUIContent k_QuantumSize = new GUIContent(
            "Quantum Size",
            "解像したい最小の論理距離（m）です。Camera の Near Clip Plane と組み合わせて V を決めます。");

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

            EditorGUILayout.PropertyField(m_Mode);
            var mode = (RadialMode)m_Mode.enumValueIndex;
            bool mixedMode = m_Mode.hasMultipleDifferentValues;

            EditorGUILayout.Space();
            DrawFormula(mode, mixedMode);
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
                DrawFieldsFor(mode);
            }

            EditorGUILayout.Space();
            DrawViewScaleSection();

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>いま効いている写像の式を出します。どの項目が使われるかの根拠になります。</summary>
        private static void DrawFormula(RadialMode mode, bool mixed)
        {
            if (mixed) return;

            string formula;
            switch (mode)
            {
                case RadialMode.SmoothLinearLog:
                    formula = "d' = S · log2(1 + d/S)\n近距離も圧縮されます（原点付近の倍率は 1/ln2 ≒ 1.44）。";
                    break;
                case RadialMode.PureLog:
                    formula = "d' = S · log2(max(d, Near Clip) / S)\n全域が対数です。Near Clip が下限の床になります。";
                    break;
                case RadialMode.ThresholdLinearLog:
                    formula = "d ≤ R : d' = d\nd > R : d' = R + S · log2(d/R)\nR までは 1:1、その先だけ圧縮します。";
                    break;
                default:
                    formula = "d' = d / V\n圧縮しません。View Scale だけが効きます。";
                    break;
            }
            EditorGUILayout.HelpBox(formula, MessageType.None);
        }

        private void DrawFieldsFor(RadialMode mode)
        {
            if (mode == RadialMode.Linear)
            {
                // Linear は rel/V を返すだけで、S も R も Near Clip も読みません。
                return;
            }

            if (mode == RadialMode.ThresholdLinearLog)
            {
                EditorGUILayout.PropertyField(m_LinearRadius, k_LinearRadius);
                EditorGUILayout.PropertyField(m_AutoRadialScale, k_AutoRadialScale);

                if (m_AutoRadialScale.boolValue && !m_AutoRadialScale.hasMultipleDifferentValues)
                {
                    // 導出値なので編集はさせませんが、実際に効いている S は見せます。
                    using (new EditorGUI.DisabledScope(true))
                    {
                        float derived = m_LinearRadius.hasMultipleDifferentValues
                            ? 0f
                            : (float)ScaleSpaceRadialSettings.SeamlessRadialScale(m_LinearRadius.floatValue);
                        EditorGUILayout.FloatField(
                            new GUIContent("Octave Step (S) — 導出値",
                                "Auto Radial Scale が有効なので S = R · ln2 で導出されています。" +
                                "直接指定したい場合は Auto Radial Scale を外してください。"),
                            derived);
                    }
                }
                else
                {
                    EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);
                }
                return;
            }

            // SmoothLinearLog / PureLog は R を読まず、S を直接使います。
            EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);

            if (mode == RadialMode.PureLog)
            {
                EditorGUILayout.PropertyField(m_NearClip, k_NearClip);
            }
        }

        private void DrawAllFields()
        {
            EditorGUILayout.PropertyField(m_LinearRadius, k_LinearRadius);
            EditorGUILayout.PropertyField(m_AutoRadialScale, k_AutoRadialScale);
            EditorGUILayout.PropertyField(m_OctaveStep, k_OctaveStep);
            EditorGUILayout.PropertyField(m_NearClip, k_NearClip);
        }

        /// <summary>View Scale は全モード共通で効きます。</summary>
        private void DrawViewScaleSection()
        {
            EditorGUILayout.PropertyField(m_AutoViewScale, k_AutoViewScale);

            if (m_AutoViewScale.boolValue && !m_AutoViewScale.hasMultipleDifferentValues)
            {
                EditorGUILayout.PropertyField(m_QuantumSize, k_QuantumSize);

                using (new EditorGUI.DisabledScope(true))
                {
                    var driver = target as RadialCamera;
                    float effective = driver != null ? driver.EffectiveViewScale : 0f;
                    EditorGUILayout.FloatField(
                        new GUIContent("View Scale (V) — 導出値",
                            "Quantum Size / Camera.nearClipPlane で導出されています。"),
                        effective);
                }
            }
            else
            {
                EditorGUILayout.PropertyField(m_ViewScale, k_ViewScale);
            }

            if (!serializedObject.isEditingMultipleObjects && !Mathf.Approximately(EffectiveV(), 1f))
            {
                // 単位の食い違いは実際に混乱しやすいので、V≠1 のときだけ明示します。
                EditorGUILayout.HelpBox(
                    "View Scale が 1 ではありません。Octave Step / Linear Radius / Near Clip は " +
                    "V で正規化された描画単位で解釈されるため、論理メートルとは一致しません。",
                    MessageType.Info);
            }
        }

        private float EffectiveV()
        {
            var driver = target as RadialCamera;
            return driver != null ? driver.EffectiveViewScale : 1f;
        }
    }
}
