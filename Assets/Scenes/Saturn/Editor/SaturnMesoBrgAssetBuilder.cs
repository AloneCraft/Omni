using System;
using Omni.Localization;
using UnityEditor;
using UnityEngine;

namespace Omni.Saturn.Editor{
    /// <summary>
    /// BRG専用のMeso粒子MeshとMaterialを再生成します。
    /// <para>
    /// 生成先は<c>Assets/Omni/Generated/Saturn</c>で、Authoring SoTである
    /// <c>Assets/Scenes/Saturn/Definitions</c>を変更しません。専用shaderが未importの間は
    /// Materialを作らず、呼び出し側が明示的にMacroOnlyへ縮退できるようにします。
    /// </para>
    /// </summary>
    public static class SaturnMesoBrgAssetBuilder{
        internal const string GeneratedRoot="Assets/Omni/Generated/Saturn";
        internal const string MeshFolder=GeneratedRoot+"/Meshes";
        internal const string MaterialFolder=GeneratedRoot+"/Materials";
        internal const string ParticleQuadPath=MeshFolder+"/SaturnMesoParticleQuad.asset";
        internal const string MaterialPath=MaterialFolder+"/SaturnMesoBrg.mat";
        internal const string ShaderName="Omni/Radial/BRG Particle";

        /// <summary>
        /// Meso BRG用の派生MeshとMaterialを生成または読み込みます。
        /// </summary>
        /// <param name="particleQuad">粒子1枚を描く単位Quad。</param>
        /// <param name="material">DOTS Instancing対応Material。shader未導入時はnull。</param>
        /// <param name="reason">Materialを使えない理由。成功時は空文字列。</param>
        /// <returns>専用Materialまで準備できた場合はtrueです。</returns>
        internal static bool TryBuildAll(out Mesh particleQuad,out Material material,out string reason){
            particleQuad=LoadOrCreateParticleQuad();
            Shader shader=Shader.Find(ShaderName);
            if(shader==null){
                material=null;
                reason=OmniL10n.Tr("The BRG-only shader is not imported: {0}",ShaderName);
                return false;
            }

            SaturnAssetUtility.EnsureFolder(MaterialFolder);
            material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if(material==null){
                material=new Material(shader){name="SaturnMesoBrg"};
                AssetDatabase.CreateAsset(material,MaterialPath);
            }else if(material.shader!=shader){
                material.shader=shader;
                EditorUtility.SetDirty(material);
            }

            AssetDatabase.SaveAssets();
            reason=string.Empty;
            return true;
        }

        /// <summary>BRG instance用の原点中心Quadを生成します。</summary>
        /// <returns>単位幅・単位高の粒子Quad。</returns>
        public static Mesh CreateParticleQuad(){
            var mesh=new Mesh{name="SaturnMesoParticleQuad"};
            mesh.vertices=new[]{
                new Vector3(-0.5f,-0.5f,0.0f),
                new Vector3(0.5f,-0.5f,0.0f),
                new Vector3(0.5f,0.5f,0.0f),
                new Vector3(-0.5f,0.5f,0.0f),
            };
            mesh.normals=new[]{Vector3.forward,Vector3.forward,Vector3.forward,Vector3.forward};
            mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};
            mesh.triangles=new[]{0,1,2,0,2,3};
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh LoadOrCreateParticleQuad(){
            SaturnAssetUtility.EnsureFolder(MeshFolder);
            Mesh mesh=AssetDatabase.LoadAssetAtPath<Mesh>(ParticleQuadPath);
            if(mesh!=null){
                return mesh;
            }

            Mesh created=CreateParticleQuad();
            SaturnAssetUtility.SaveMeshKeepingGuid(created,ParticleQuadPath);
            mesh=AssetDatabase.LoadAssetAtPath<Mesh>(ParticleQuadPath);
            if(mesh==null){
                throw new InvalidOperationException(OmniL10n.Tr("Could not save the Saturn Meso Quad: {0}",ParticleQuadPath));
            }

            return mesh;
        }
    }
}
