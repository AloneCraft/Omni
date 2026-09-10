using UnityEngine;
/// <summary>
/// 具体的なSphere生成コンポーネントが共有するUnityライフサイクルです。
/// 継承先は非ジェネリックのため、Inspectorには各具体コンポーネント名だけが表示されます。
/// </summary>
public abstract class CreateSphereBehaviour : MonoBehaviour
{
    private bool m_ConfigurationWarningLogged;

    protected virtual void OnEnable()
    {
        Regenerate();
    }

    protected virtual void Start()
    {
        if (Application.isPlaying)
        {
            transform.SetParent(null, true);
        }
    }

    /// <summary>シーン読み込み、または明示的な生成操作でSphere列を再同期します。</summary>
    protected void Regenerate()
    {
        if (this.TryRegenerateNow(out string reason))
        {
            return;
        }

        if (m_ConfigurationWarningLogged)
        {
            return;
        }

        m_ConfigurationWarningLogged = true;
        Debug.LogWarning($"{GetType().Name}: {reason}", this);
    }

    /// <summary>
    /// Inspectorの生成ボタン、Editor移行、テストが、UnityのOnEnable通知タイミングに
    /// 依存せず現在設定を明示的に反映するための入口です。
    /// </summary>
    public bool TryRegenerateNow(out string reason)
    {
        bool succeeded = TryRegenerate(out reason);
        if (succeeded)
        {
            m_ConfigurationWarningLogged = false;
        }

        return succeeded;
    }

    /// <summary>派生コンポーネント固有のSphere列同期を実行します。</summary>
    protected abstract bool TryRegenerate(out string reason);
}
