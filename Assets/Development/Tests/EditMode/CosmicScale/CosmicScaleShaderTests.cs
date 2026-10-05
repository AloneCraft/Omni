using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEditor.Rendering;

namespace Omni.CosmicScale.Tests{
    /// <summary>
    /// CosmicScale（と同じ include を使う CosmicHierarchy）の手書きシェーダーが、全ての Pass でコンパイルできること。
    /// 手書きシェーダーの誤りは取り込みでは出ず、描画したときに初めて（ピンクで）分かるので、共通の include を変えたらここで確かめます。
    /// </summary>
    public sealed class CosmicScaleShaderTests{
        private const string ShaderFolder="Assets/Omni/Demo/CosmicScale/Shaders";

        [Test]
        public void EveryCosmicShaderPassCompilesWithoutErrors(){
            string[] paths=AssetDatabase.FindAssets("t:Shader",new[]{ShaderFolder}).Select(AssetDatabase.GUIDToAssetPath).ToArray();
            Assert.That(paths,Is.Not.Empty);
            bool previousAsync=ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation=false;
            var failures=new List<string>();
            try{
                foreach(string path in paths){
                    var shader=AssetDatabase.LoadAssetAtPath<Shader>(path);
                    var material=new Material(shader);
                    try{
                        for(int pass=0;pass<material.passCount;pass++){ShaderUtil.CompilePass(material,pass,true);}
                        IEnumerable<string> errors=ShaderUtil.GetShaderMessages(shader)
                            .Where(message=>message.severity==ShaderCompilerMessageSeverity.Error)
                            .Select(message=>message.message+" ("+message.file+":"+message.line+")");
                        if(ShaderUtil.ShaderHasError(shader)){failures.Add(path+": "+string.Join(" | ",errors));}
                    }finally{Object.DestroyImmediate(material);}
                }
            }finally{ShaderUtil.allowAsyncCompilation=previousAsync;}
            Assert.That(failures,Is.Empty);
        }

        /// <summary>
        /// CosmicMicroLit の頂点関数は UV の y が 0 でない頂点を物体の Z 軸のまわりに角速度 UV.y で回すので、
        /// 回すのは鉄原子の電子（UV の x = 3）だけで、他の形のメッシュは UV の y がすべて 0 です。
        /// 砂粒のメッシュが UV に緯度（0〜1）を持っていたときは、時間とともに砂粒がねじれて折れ重なって見えていました。
        /// </summary>
        [Test]
        public void MicroMeshesSpinOnlyTheElectrons(){
            var paths=new[]{
                Omni.CosmicScale.Editor.CosmicScaleSceneBuilder.GolfBallMeshPath,Omni.CosmicScale.Editor.CosmicScaleSceneBuilder.BohrAtomMeshPath,
                Omni.CosmicScale.Editor.CosmicScaleSceneBuilder.HemoglobinMeshPath,Omni.CosmicScale.Editor.CosmicScaleSceneBuilder.RedBloodCellMeshPath,
                Omni.CosmicScale.Editor.CosmicScaleSceneBuilder.GrainMeshPath,
            };
            var failures=new List<string>();
            foreach(string path in paths){
                var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                Assert.That(mesh,Is.Not.Null,path);
                var uvs=new List<Vector2>();
                mesh.GetUVs(0,uvs);
                Assert.That(uvs.Count,Is.EqualTo(mesh.vertexCount),path);
                int spinning=0,electrons=0;
                foreach(Vector2 uv in uvs){
                    bool electron=path==Omni.CosmicScale.Editor.CosmicScaleSceneBuilder.BohrAtomMeshPath&&uv.x>2.5f;
                    if(electron){electrons++;if(!(uv.y>0)){failures.Add(path+": electron vertex without spin");break;}}
                    else if(uv.y!=0){spinning++;}
                }
                if(spinning>0){failures.Add(path+": "+spinning+" non-electron vertices with UV.y != 0");}
                if(path==Omni.CosmicScale.Editor.CosmicScaleSceneBuilder.BohrAtomMeshPath&&electrons==0){failures.Add(path+": no electron vertices");}
            }
            Assert.That(failures,Is.Empty);
        }
    }
}
