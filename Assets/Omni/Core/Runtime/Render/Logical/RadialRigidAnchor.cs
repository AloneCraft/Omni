using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// 同じGameObjectのRendererを、中心アンカー基準のRadial剛体として描画します。
    /// </summary>
    /// <remarks>
    /// 頂点を追加したりTransformを移動したりせず、GPU側で中心をRadial写像し、
    /// ローカル形状には中心の接線倍率を等方適用します。
    /// </remarks>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Renderer))]
    public sealed class RadialRigidAnchor : MonoBehaviour, IRadialRigidAnchorProvider
    {
        private void OnEnable()
        {
            RadialGlobalRenderSystem.MarkDirty();
        }

        private void OnDisable()
        {
            RadialGlobalRenderSystem.MarkDirty();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            RadialGlobalRenderSystem.MarkDirty();
        }
#endif
    }
}
