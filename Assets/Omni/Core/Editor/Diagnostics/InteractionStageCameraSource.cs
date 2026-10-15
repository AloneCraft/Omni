using Omni.Logical;
using UnityEngine;

namespace Omni.Editor.Diagnostics
{
    /// <summary>
    /// 段階受入の部品Scene（S00_StandardPrimitive、S01_LogicalNear）はRadialCameraを保存していません。
    /// 以前はRadialが記録された作業状態から始めたため、Scene切替時の自動付与で補われていましたが、
    /// 描画方式が標準の既定（<c>ProjectSettings/Omni/RenderingMode.json</c> が <c>Standard</c>）では付きません（UB-054）。
    /// Scene View設定の取得元が無いときだけ、保存されない形でメインカメラへ付けます。
    /// </summary>
    internal static class InteractionStageCameraSource
    {
        /// <summary>設定元のカメラを返します。RadialCameraを持つ候補が無ければメインカメラへ付けて再解決します。</summary>
        internal static Camera ResolveOrAttach()
        {
            Camera resolved = ActiveCameraResolver.Resolve();
            if (resolved != null)
            {
                return resolved;
            }

            Camera main = Camera.main;
            if (main == null || !main.isActiveAndEnabled)
            {
                return null;
            }

            if (!main.TryGetComponent(out RadialCamera radial))
            {
                radial = main.gameObject.AddComponent<RadialCamera>();
            }

            radial.hideFlags |= HideFlags.DontSaveInEditor;
            radial.enabled = true;
            return ActiveCameraResolver.Resolve();
        }
    }
}
