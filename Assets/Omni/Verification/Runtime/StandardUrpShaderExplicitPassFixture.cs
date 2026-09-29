using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Verification
{
    /// <summary>
    /// Terrainの追加・Basemap生成など、通常のDrawObjects対象ではないPassを
    /// 検証Sceneから明示実行します。製品描画には使用しません。
    /// URP本来のShader、Radial恒等、Radial対数の3つを描きます。Radial恒等はOmni Materialを
    /// 恒等の値のMaterialPropertyBlockで描きます（Rendererを持たないためRadialIdentityWarpを付けられません）。
    /// </summary>
    [ExecuteAlways]
    public sealed class StandardUrpShaderExplicitPassFixture : MonoBehaviour
    {
        [SerializeField] private Mesh _mesh;
        [SerializeField] private Material _sourceMaterial;
        [SerializeField] private Material _omniMaterial;
        [SerializeField] private Vector3 _sourceLocalPosition;
        [SerializeField] private Vector3 _identityLocalPosition;
        [SerializeField] private Vector3 _omniLocalPosition;
        [SerializeField] private Vector3 _localScale=Vector3.one;
        [SerializeField] private int _passIndex;

        private static MaterialPropertyBlock s_IdentityBlock;

        private void OnEnable()
        {
            RenderPipelineManager.endCameraRendering+=OnEndCameraRendering;
        }

        private void OnDisable()
        {
            RenderPipelineManager.endCameraRendering-=OnEndCameraRendering;
        }

        public void Configure(
            Mesh mesh,Material sourceMaterial,Material omniMaterial,
            Vector3 sourceLocalPosition,Vector3 identityLocalPosition,Vector3 omniLocalPosition,
            Vector3 localScale,int passIndex)
        {
            _mesh=mesh;
            _sourceMaterial=sourceMaterial;
            _omniMaterial=omniMaterial;
            _sourceLocalPosition=sourceLocalPosition;
            _identityLocalPosition=identityLocalPosition;
            _omniLocalPosition=omniLocalPosition;
            _localScale=localScale;
            _passIndex=passIndex;
        }

        private void OnEndCameraRendering(
            ScriptableRenderContext context,Camera camera)
        {
            if(!isActiveAndEnabled||camera==null||_mesh==null||
               _sourceMaterial==null||_omniMaterial==null)
            {
                return;
            }

            CommandBuffer command=CommandBufferPool.Get(
                "Omni Standard URP Explicit Pass Verification");
            try
            {
                Populate(command,camera);
                context.ExecuteCommandBuffer(command);
            }
            finally
            {
                CommandBufferPool.Release(command);
            }
        }

        public void DrawNow(Camera camera,RenderTexture target)
        {
            if(!isActiveAndEnabled||camera==null||target==null||_mesh==null||
               _sourceMaterial==null||_omniMaterial==null)
            {
                return;
            }
            CommandBuffer command=CommandBufferPool.Get(
                "Omni Standard URP Explicit Pass Capture");
            try
            {
                command.SetRenderTarget(target);
                Populate(command,camera);
                Graphics.ExecuteCommandBuffer(command);
            }
            finally
            {
                CommandBufferPool.Release(command);
            }
        }

        private void Populate(CommandBuffer command,Camera camera)
        {
            command.SetViewProjectionMatrices(
                camera.worldToCameraMatrix,camera.projectionMatrix);
            command.DrawMesh(
                _mesh,GetMatrix(_sourceLocalPosition),_sourceMaterial,0,_passIndex);
            if(s_IdentityBlock==null)
            {
                s_IdentityBlock=new MaterialPropertyBlock();
            }
            s_IdentityBlock.Clear();
            RadialGlobalRenderSystem.WriteIdentityWarpParameters(s_IdentityBlock);
            RadialGlobalRenderSystem.ClearRadialTransformParameters(s_IdentityBlock);
            command.DrawMesh(
                _mesh,GetMatrix(_identityLocalPosition),_omniMaterial,0,_passIndex,s_IdentityBlock);
            command.DrawMesh(
                _mesh,GetMatrix(_omniLocalPosition),_omniMaterial,0,_passIndex);
        }

        private Matrix4x4 GetMatrix(Vector3 localPosition)
        {
            return transform.localToWorldMatrix*
                Matrix4x4.TRS(localPosition,Quaternion.identity,_localScale);
        }
    }
}
