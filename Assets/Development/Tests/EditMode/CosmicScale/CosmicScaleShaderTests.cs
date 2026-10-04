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
    }
}
