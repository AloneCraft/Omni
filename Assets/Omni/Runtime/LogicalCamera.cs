using Omni.Localization;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// 非推奨のRuntimeコンポーネントです。実際に姿勢・投影を提供する公開APIは
    /// すべて呼び出し元ゼロで削除済みで、現在はシーン内の残存インスタンスを
    /// Editor側の検証（<c>OmniValidator</c>）が検出・警告し、
    /// Tools &gt; Omni &gt; Validate Logical Float Origin Migration
    /// （<c>LogicalFloatOriginMigration</c>）が除去するための移行検出対象として
    /// 型だけが残っています。新規に追加しないでください。
    /// </summary>
    [DisallowMultipleComponent]
    // 論理姿勢の記憶域は LogicalTransform 側にしか無く、無い場合は LogicalPosition が
    // 0 を返し setter は黙って捨てられます（投影も MPB へのワープ中心も 0 になる）。
    // LogicalTransform を伴わない LogicalCamera は意味を持たないため、Unity に強制させます。
    // ワープカーブの正本は RadialCamera 側にしかありません（RadialSettings 参照）。
    // 無いと既定設定へフォールバックし、対数圧縮が一切効かないまま等倍で描画されます。
    // エラーもログも出ないため「なぜかワープしない」という非常に気づきにくい状態になるので、
    // Unity に組み合わせを強制させます。
    [RequireComponent(typeof(LogicalTransform))]
    [RequireComponent(typeof(RadialCamera))]
    [AddComponentMenu("Omni/Logical Camera")]
    public sealed class LogicalCamera : MonoBehaviour
    {
        [SerializeField] private LogicalTransform m_LogicalTransform;

        private void OnValidate()
        {
            if (GetComponent<Camera>() == null)
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.delayCall += () =>
                {
                    if (this != null)
                    {
                        bool addCamera = UnityEditor.EditorUtility.DisplayDialog(
                            "LogicalCamera",
                            OmniL10n.Tr("A Camera component is required.\nAdd a Camera?"),
                            OmniL10n.Tr("OK (Add)"),
                            OmniL10n.Tr("Cancel"));
                        if (this != null)
                        {
                            if (addCamera)
                            {
                                gameObject.AddComponent<Camera>();
                            }
                            else
                            {
                                DestroyImmediate(this);
                            }
                        }
                    }
                };
#endif
                return;
            }

            EnsureLogicalTransform();
        }

        private void Reset()
        {
            m_LogicalTransform = GetComponent<LogicalTransform>();
        }

        private void EnsureLogicalTransform()
        {
            if (m_LogicalTransform == null)
            {
                m_LogicalTransform = GetComponent<LogicalTransform>();
            }
        }
    }
}
