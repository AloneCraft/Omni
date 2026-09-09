using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif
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
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            EditorApplication.delayCall += RegenerateIfAlive;
        }
#endif
    }

    protected virtual void Start()
    {
        if (Application.isPlaying)
        {
            transform.SetParent(null, true);
        }
    }

#if UNITY_EDITOR
    protected virtual void OnValidate()
    {
        if (!Application.isPlaying)
        {
            EditorApplication.delayCall += RegenerateIfAlive;
        }
    }

    private void RegenerateIfAlive()
    {
        if (this != null)
        {
            Regenerate();
        }
    }
#endif

    /// <summary>Inspector変更やシーン読み込み後にSphere列を再同期します。</summary>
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
    /// Editor移行・テストが、UnityのOnEnable通知タイミングに依存せず現在設定を即時反映します。
    /// Inspectorボタン用ではなく、再生成の成否を呼び出し側で検証するための入口です。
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
