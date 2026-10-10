using System;
using Omni;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 保存済みTMP診断ラベルをScene読込後だけ製品と同じ非保存Rigid Anchor状態へ戻します。
/// </summary>
/// <remarks>
/// 診断Sceneへラベルを保存するには生成時のDontSaveInEditorを一度外す必要があります。
/// そのままではBRG対象になり、CameraCombinationVerificationのLegacy精密経路を再現できません。
/// 本Componentは最初のUpdateで一度だけフラグを戻し、再走査を要求します。
/// </remarks>
[ExecuteAlways]
public sealed class TmpRadialDiagnosticBootstrap : MonoBehaviour
{
    [SerializeField]
    private bool m_ArmOnSceneLoad;

    private bool m_Applied;

    /// <summary>Builderが保存前に、次回Scene読込時の適用を予約します。</summary>
    public void ArmOnSceneLoad()
    {
        this.m_ArmOnSceneLoad = true;
    }

    /// <summary>診断用Scene open入口から初期化順に依存せず同期適用します。</summary>
    public void ApplyNow()
    {
        this.m_Applied = false;
        this.ApplyOnce();
    }

    private void OnEnable()
    {
        this.m_Applied = false;
#if UNITY_EDITOR
        // 静止したEdit ModeではExecuteAlways.Updateが保証されないため、Scene読込後の
        // Editor更新境界で一度だけ適用する。Builder中に追加された時点では未Armなので、
        // Sceneを保存する前のラベルをDontSaveへ変えてしまうこともない。
        UnityEditor.EditorApplication.delayCall += this.ApplyIfAlive;
#endif
    }

    private void Update()
    {
        this.ApplyOnce();
    }

#if UNITY_EDITOR
    private void ApplyIfAlive()
    {
        if (this != null)
        {
            this.ApplyOnce();
        }
    }
#endif

    private void ApplyOnce()
    {
        if (!this.m_ArmOnSceneLoad || this.m_Applied)
        {
            return;
        }

        this.m_Applied = true;
        MonoBehaviour[] behaviours = this.GetComponentsInChildren<MonoBehaviour>(true);
        for (int index = 0; index < behaviours.Length; index++)
        {
            MonoBehaviour behaviour = behaviours[index];
            if (behaviour == null ||
                !string.Equals(
                    behaviour.GetType().FullName,
                    "TMPro.TextMeshPro",
                    StringComparison.Ordinal))
            {
                continue;
            }

            GameObject label = behaviour.gameObject;
            label.hideFlags |= HideFlags.DontSaveInEditor;
            MeshRenderer renderer = label.GetComponent<MeshRenderer>();
            if (renderer == null)
            {
                continue;
            }

            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            // SphereLabelBillboardがRegistry Handleを所有します。一時Register/Unregisterは、
            // 重複排除で返った本登録Handleまで解除するため禁止します。
            SphereLabelBillboard billboard = label.GetComponent<SphereLabelBillboard>();
            billboard?.RefreshBatchRegistration();
            RadialGlobalRenderSystem.SetRigidAnchorWarp(renderer, true);
        }

        RadialGlobalRenderSystem.MarkDirty();
    }
}
