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
        private static readonly string ShaderFolder="Assets/Omni/Demos/CosmicScale/Shaders";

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
        /// 画像のガイド（開発用の CosmicGuideLibrary）は 1024×1024 のまま、全て同じ寸法・形式・ミップの数で読み込まれること
        /// （配列のテクスチャへ複写する条件。取り込みの既定の最大サイズが 512 だったときは、作り直した 1024² のガイドが黙って半分になった）。
        /// ガイドが無い環境（配布物）では調べません。
        /// </summary>
        [Test]
        public void GuidesKeepTheirFullResolution(){
            var guides=new List<Texture2D>();
            CosmicGuideLibrary library=CosmicGuideLibrary.Find();
            if(library!=null){foreach(CosmicGuideLibrary.Entry entry in library.Entries){if(entry?.Guide!=null){guides.Add(entry.Guide);}}}
            if(guides.Count==0){Assert.Ignore("画像のガイドがありません（配布物の構成）。");}
            foreach(Texture2D guide in guides){
                Assert.That(guide.width,Is.EqualTo(1024),guide.name);
                Assert.That(guide.height,Is.EqualTo(1024),guide.name);
                Assert.That(guide.format,Is.EqualTo(guides[0].format),guide.name);
                Assert.That(guide.mipmapCount,Is.EqualTo(guides[0].mipmapCount),guide.name);
            }
        }

        /// <summary>
        /// 作り直しで既存のメッシュ資産へ書き写すとき（CosmicScaleSceneBuilder.SaveAsset）、UV の全ての次元と頂点の色が残ること。
        /// UV0 の 2 成分だけを写していたときは、印のメッシュが 2 回目の作り直しから 1 画素の点の集まりになっていました。
        /// </summary>
        [Test]
        public void CopiedMeshKeepsEveryVertexAttribute(){
            Mesh source=Omni.CosmicScale.Editor.CosmicScaleMeshBuilder.CreateProtonMarks("CopySource");
            var target=new Mesh();
            try{
                Omni.CosmicScale.Editor.CosmicScaleMeshBuilder.CopyMesh(source,target);
                Assert.That(target.vertexCount,Is.EqualTo(source.vertexCount));
                for(int channel=0;channel<3;channel++){
                    var attribute=UnityEngine.Rendering.VertexAttribute.TexCoord0+channel;
                    Assert.That(target.GetVertexAttributeDimension(attribute),Is.EqualTo(source.GetVertexAttributeDimension(attribute)),"UV"+channel+" の次元");
                    var expected=new List<Vector4>();var actual=new List<Vector4>();
                    source.GetUVs(channel,expected);target.GetUVs(channel,actual);
                    Assert.That(actual,Is.EqualTo(expected),"UV"+channel);
                }
                Assert.That(target.colors,Is.EqualTo(source.colors),"頂点の色");
                Assert.That(target.vertices,Is.EqualTo(source.vertices));
                Assert.That(target.normals,Is.EqualTo(source.normals));
            }finally{Object.DestroyImmediate(source);Object.DestroyImmediate(target);}
        }

        /// <summary>
        /// 星雲の星のメッシュ: 星の数の上限と同じ数の四角形（4 頂点）で、TEXCOORD0 = (角 x, 角 y, 星の番号, 0)。頂点の位置は使わない（0）ので、
        /// 境界は物体の球（直径 1）を包む箱にします（点の境界のままだと、星雲の中心が画面の外に出ると星ごと消える）。
        /// </summary>
        [Test]
        public void NebulaStarsMeshHasOneQuadPerStarSlot(){
            Mesh mesh=Omni.CosmicScale.Editor.CosmicScaleMeshBuilder.CreateNebulaStars("NebulaStarsTest");
            try{
                Assert.That(mesh.vertexCount,Is.EqualTo(CosmicVolumeAtlas.MaxStars*4));
                Assert.That(mesh.GetIndexCount(0),Is.EqualTo((uint)(CosmicVolumeAtlas.MaxStars*6)));
                var shape=new List<Vector4>();mesh.GetUVs(0,shape);
                for(int i=0;i<CosmicVolumeAtlas.MaxStars;i+=CosmicVolumeAtlas.MaxStars/16){
                    for(int corner=0;corner<4;corner++){
                        Vector4 value=shape[i*4+corner];
                        Assert.That(value.z,Is.EqualTo(i),"星の番号");
                        Assert.That(Mathf.Abs(value.x),Is.EqualTo(1f));Assert.That(Mathf.Abs(value.y),Is.EqualTo(1f));
                    }
                }
                Assert.That(mesh.bounds.size,Is.EqualTo(Vector3.one));
                Assert.That(mesh.bounds.center,Is.EqualTo(Vector3.zero));
            }finally{Object.DestroyImmediate(mesh);}
        }

        /// <summary>
        /// 鉄原子の印: 電子は K・L・M・N の殻に 2・8・14・2 個で、どの電子も自分の殻の半径の球面の上を回ります（回転の軸は単位で、電子ごとに違う。
        /// 2026-10-05 のユーザーの指示: 平面ではなく球の中を縦横無尽に。ただし半径はあるべき殻の位置）。印は 4 頂点で 1 つ。
        /// </summary>
        [Test]
        public void AtomMarksKeepEachElectronOnItsShell(){
            Mesh mesh=Omni.CosmicScale.Editor.CosmicScaleMeshBuilder.CreateAtomMarks("AtomMarksTest");
            try{
                var shape=new List<Vector4>();var motion=new List<Vector4>();var positions=new List<Vector3>();
                mesh.GetUVs(0,shape);mesh.GetUVs(1,motion);mesh.GetVertices(positions);
                Assert.That(mesh.vertexCount%4,Is.EqualTo(0));
                float[] shells={0.16f,0.26f,0.36f,0.46f};
                var counts=new int[shells.Length];
                var axes=new List<Vector3>();
                for(int v=0;v<mesh.vertexCount;v+=4){
                    if(Mathf.RoundToInt(shape[v].z)!=1){continue;}
                    int shell=System.Array.FindIndex(shells,r=>Mathf.Abs(r-motion[v].x)<1e-6f);
                    Assert.That(shell,Is.GreaterThanOrEqualTo(0),"電子の半径が殻の半径: "+motion[v].x);
                    counts[shell]++;
                    Assert.That(positions[v].magnitude,Is.EqualTo(1f).Within(1e-4f),"回転の軸は単位");
                    Assert.That(motion[v].y,Is.GreaterThan(0f),"電子は回る");
                    for(int c=1;c<4;c++){Assert.That(motion[v+c],Is.EqualTo(motion[v]));Assert.That(positions[v+c],Is.EqualTo(positions[v]));}
                    axes.Add(positions[v]);
                }
                Assert.That(counts,Is.EqualTo(new[]{2,8,14,2}));
                // 軸は電子ごとに違い、1 つの平面に揃いません（どの 2 つも同じ向きでない）。
                for(int i=0;i<axes.Count;i++){for(int j=i+1;j<axes.Count;j++){Assert.That(Mathf.Abs(Vector3.Dot(axes[i],axes[j])),Is.LessThan(0.9999f));}}
            }finally{Object.DestroyImmediate(mesh);}
        }
    }
}
