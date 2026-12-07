using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Omni.Earth2.Tests{
    /// <summary>
    /// Earth2 の地表のシェーダー(色と光・海・高さの式。Earth2Terrain.shader と Earth2Height.hlsl・Earth2Surface.hlsl)が、
    /// エラー無しでコンパイルでき、地表の部品(Earth2TerrainPass)が名前で選ぶ 3 つの段を持ち、場面の材質が地球の画像を持つことを確かめる。
    /// </summary>
    public sealed class Earth2TerrainShaderTests{
        private const string ShaderPath="Assets/Omni/Demos/Earth2/Shaders/Earth2Terrain.shader";
        private const string MaterialPath="Assets/Omni/Demos/Earth2/Materials/Earth2Terrain.mat";

        [Test]
        public void TerrainShaderCompilesWithThePassesTheSurfaceUses(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            Assert.IsNotNull(shader,"地表のシェーダーが無い");
            Assert.AreEqual(Earth2Surface.TerrainShaderName,shader.name);
            foreach(var message in ShaderUtil.GetShaderMessages(shader)){
                Assert.AreNotEqual(UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error,message.severity,"シェーダーのエラー: "+message.message+" ("+message.file+":"+message.line+")");
            }
            Assert.IsFalse(ShaderUtil.ShaderHasError(shader),"シェーダーにエラーがある");
            var material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            try{
                foreach(string pass in new[]{"Earth2Color","Earth2Depth","Earth2DepthNormals"}){
                    Assert.GreaterOrEqual(material.FindPass(pass),0,"段が無い: "+pass);
                }
            }finally{Object.DestroyImmediate(material);}
        }

        [Test]
        public void SceneMaterialHasTheEarthImages(){
            var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            Assert.IsNotNull(material,"場面の材質が無い(build-earth2-scene)");
            foreach(string texture in new[]{"_BaseMap","_NightMap","_LandMask"}){
                Assert.IsNotNull(material.GetTexture(texture),"地球の画像が無い: "+texture);
            }
        }
    }
}
