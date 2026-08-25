using Omni.Core;
using Omni.Localization;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor
{
    /// <summary>
    /// <see cref="OriginFocus"/>（<see cref="FloatOriginFocus"/>と
    /// <see cref="LogicalOriginFocus"/>の共通基底）のインスペクタです。<c>editorForChildClasses</c>
    /// を有効にしているため、両方の型で同じインスペクタが使われます。
    /// <para>
    /// 既定インスペクタは全フィールドを常に出しますが、Max Local Range は
    /// <see cref="LogicalFloatOriginMode.Threshold"/> のときしか読まれません
    /// （<see cref="OriginFocus"/> の <c>LateUpdate()</c> 参照。Continuous では
    /// <c>UpdateOriginContinuous</c> に Anchor Grid Size しか渡していません）。
    /// Continuous を選んでいる間も表示したままだと「変えても何も起きない」項目に見え、
    /// 原因の分からない混乱の元になるため、Threshold のときだけ表示します。
    /// </para>
    /// <para>
    /// Play中は検証用に、Origin・Revision・このFocusのローカルオフセットをライブ表示します。
    /// </para>
    /// </summary>
    [CustomEditor(typeof(OriginFocus), true)]
    [CanEditMultipleObjects]
    public sealed class LogicalFloatOriginFocusEditor : UnityEditor.Editor
    {
        private SerializedProperty m_Mode;
        private SerializedProperty m_MaxLocalRange;
        private SerializedProperty m_AnchorGridSize;

        private void OnEnable()
        {
            // targetが破棄済み(null)のままOnEnableが呼ばれることがあります
            // (InitialTransformが子Cubeをdestroy&再生成するタイミングなどで、
            // Inspectorが古い参照を持ったまま再生成されるケース)。
            // その場合serializedObjectへのアクセスがSerializedObjectNotCreatableExceptionを
            // 投げるため、先に弾きます。
            if (target == null)
            {
                return;
            }

            m_Mode = serializedObject.FindProperty("m_Mode");
            m_MaxLocalRange = serializedObject.FindProperty("m_MaxLocalRange");
            m_AnchorGridSize = serializedObject.FindProperty("m_AnchorGridSize");

            // Play中はOrigin/Revisionが毎フレーム変わり得るため、Inspectorを継続的に再描画します。
            EditorApplication.update += Repaint;
        }

        private void OnDisable()
        {
            EditorApplication.update -= Repaint;
        }

        public override void OnInspectorGUI()
        {
            if (target == null || m_Mode == null)
            {
                return;
            }

            serializedObject.Update();

            EditorGUILayout.PropertyField(m_Mode);

            // モードが混在していると「どれが有効か」を一意に決められないため、
            // その場合だけ Max Local Range も出しておきます。
            bool showMaxLocalRange = m_Mode.hasMultipleDifferentValues ||
                (LogicalFloatOriginMode)m_Mode.enumValueIndex == LogicalFloatOriginMode.Threshold;

            if (showMaxLocalRange)
            {
                EditorGUILayout.PropertyField(m_MaxLocalRange);
            }
            else
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "Max Local Range is not used in Continuous mode (since it follows the Anchor " +
                        "Grid Size grid point every frame, there is no concept of a distance threshold)."),
                    MessageType.None);
            }

            EditorGUILayout.PropertyField(m_AnchorGridSize);

            DrawPrecisionHelpBox();
            DrawLiveState();

            serializedObject.ApplyModifiedProperties();
        }

        /// <summary>
        /// Max Local Range が定める精度と、Anchor Grid Size が満たすべき2つの制約を表示します。
        /// </summary>
        private void DrawPrecisionHelpBox()
        {
            if (m_MaxLocalRange.hasMultipleDifferentValues || m_AnchorGridSize.hasMultipleDifferentValues)
            {
                return;
            }

            double maxLocalRange = m_MaxLocalRange.doubleValue;
            double anchorGridSize = m_AnchorGridSize.doubleValue;

            // fp32の仮数は24bitなので、|x| ∈ [2^e, 2^(e+1)) での1ulpは2^(e-23)。
            double epsilon = maxLocalRange * System.Math.Pow(2.0, -23.0);
            EditorGUILayout.HelpBox(
                OmniL10n.Tr(
                    "Worst-case position error ε ≈ {0:g3} Unity units at the Max Local Range = {1:g4} " +
                    "boundary.\n" +
                    "Anchor Grid Size must satisfy q ≤ 2×Max Local Range (convergence condition) and " +
                    "q ≥ 0.125 (rule of thumb for the lossless condition).",
                    epsilon, maxLocalRange),
                MessageType.Info);

            if (anchorGridSize > 2.0 * maxLocalRange || (anchorGridSize > 0.0 && anchorGridSize < 0.125))
            {
                EditorGUILayout.HelpBox(
                    OmniL10n.Tr(
                        "The current value is outside this constraint. Check the Console warning for details."),
                    MessageType.Warning);
            }
        }

        /// <summary>
        /// Play中のみ、検証用にOrigin・Revision・このFocusのローカルオフセットを表示します。
        /// </summary>
        private void DrawLiveState()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField(OmniL10n.Tr("Runtime State (Verification)"), EditorStyles.boldLabel);

            LogicalPosition3 origin = LogicalFloatOrigin.Origin;
            EditorGUILayout.LabelField("Origin", origin.ToExactString());
            EditorGUILayout.LabelField("Revision", LogicalFloatOrigin.Revision.ToString());

            if (targets.Length == 1)
            {
                var focus = (OriginFocus)target;
                Vector3 position = focus.transform.position;
                double maxComponent = math.max(
                    math.abs((double)position.x),
                    math.max(math.abs((double)position.y), math.abs((double)position.z)));
                EditorGUILayout.LabelField(
                    OmniL10n.Tr("Focus's Max Local Offset Component"), maxComponent.ToString("g6"));
            }
        }
    }
}
