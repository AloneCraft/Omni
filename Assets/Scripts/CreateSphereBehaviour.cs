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
        if (TryRegenerate(out string reason))
        {
            m_ConfigurationWarningLogged = false;
            return;
        }

        if (m_ConfigurationWarningLogged)
        {
            return;
        }

        m_ConfigurationWarningLogged = true;
        Debug.LogWarning($"{GetType().Name}: {reason}", this);
    }

    /// <summary>派生コンポーネント固有のSphere列同期を実行します。</summary>
    protected abstract bool TryRegenerate(out string reason);
}
