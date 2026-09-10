using UnityEngine;
/// <summary>
/// 具体的なSphere生成コンポーネントが共有するUnityライフサイクルです。
/// 継承先は非ジェネリックのため、Inspectorには各具体コンポーネント名だけが表示されます。
/// </summary>
public abstract class CreateSphereBehaviour : MonoBehaviour
{
    protected virtual void Start()
    {
        if (Application.isPlaying)
        {
            this.DetachFromParentPreservingWorld();
        }
    }

    /// <summary>
    /// CameraCombinationVerificationのRootをカメラから外し、論理ワールド姿勢を保持します。
    /// UnityのworldPositionStaysだけではLogicalTransformの正本は更新されません。
    /// </summary>
    protected bool DetachFromParentPreservingWorld()
    {
        if (this.transform.parent == null) return true;
        if (!this.TryGetComponent(out Omni.Logical.Transform logical))
        {
            this.transform.SetParent(null, true);
            return true;
        }

        if (!logical.TryGetWorldTrs(out var position, out var rotation, out var scale))
        {
            Debug.LogError("[Omni] Sphere列の論理ワールド姿勢を取得できないため、親解除を中止しました。", this);
            return false;
        }

        Transform previousParent = this.transform.parent;
        int siblingIndex = this.transform.GetSiblingIndex();
        var localPosition = logical.LocalPosition;
        var localRotation = logical.LocalRotation;
        var localScale = logical.LocalScale;
        this.transform.SetParent(null, false);
        if (logical.SetWorld(position, rotation, scale))
        {
            logical.SyncUnityTransform();
            return true;
        }

        this.transform.SetParent(previousParent, false);
        this.transform.SetSiblingIndex(siblingIndex);
        logical.LocalPosition = localPosition;
        logical.LocalRotation = localRotation;
        logical.LocalScale = localScale;
        logical.SyncUnityTransform();
        Debug.LogError("[Omni] Sphere列の論理ワールド姿勢を維持できないため、親解除を取り消しました。", this);
        return false;
    }
    /// <summary>
    /// Inspectorの生成ボタン、Editor移行、テストが、UnityのOnEnable通知タイミングに
    /// 依存せず現在設定を明示的に反映するための入口です。
    /// </summary>
    public bool TryRegenerateNow(out string reason)
    {
        return TryRegenerate(out reason);
    }

    /// <summary>派生コンポーネント固有のSphere列同期を実行します。</summary>
    protected abstract bool TryRegenerate(out string reason);
}
