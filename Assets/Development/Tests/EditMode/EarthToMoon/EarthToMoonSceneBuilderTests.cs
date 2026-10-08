using System;
using NUnit.Framework;
using Omni.EarthToMoon.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// EarthToMoonSceneBuilderの生成物を検証します。既存のメッシュ資産へ別の形を保存したら、読み込み済みのMeshのGPUの頂点バッファも新しい形でなければなりません
    /// (CPU側だけ更新されると、新しい索引と古い頂点で描かれ、塔のフィンが搭乗路をふさいだ)。
    /// 構造物の材質は、URPの材質の検証(LitShaderのValidateMaterial)を通しても変わらない必要があります
    /// (変わると読み込むたびに照明の発光が外れ、BRG sidecarも古いと判定されてPlayerのビルドが止まった)。
    /// </summary>
    public sealed class EarthToMoonSceneBuilderTests{
        private static readonly string TestMeshPath=EarthToMoonSceneBuilder.Folder+"/Meshes/SaveAssetGpuTest.asset";

        private static Mesh Fan(int count,float x){
            var vertices=new Vector3[count];var normals=new Vector3[count];var uv=new Vector2[count];
            for(int i=0;i<count;i++){
                float a=i*Mathf.PI*2/count;
                vertices[i]=new Vector3(x+Mathf.Cos(a),0,Mathf.Sin(a));normals[i]=Vector3.up;uv[i]=new Vector2(i,0);
            }
            var triangles=new int[(count-2)*3];
            for(int i=0;i<count-2;i++){triangles[i*3]=0;triangles[i*3+1]=i+2;triangles[i*3+2]=i+1;}
            var mesh=new Mesh{name="SaveAssetGpuTest"};
            mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetUVs(0,uv);mesh.SetTriangles(triangles,0);
            return mesh;
        }

        /// <summary>GPUの頂点バッファから位置を読み戻します(Meshの設定は変えません。変えると送り直されて食い違いが隠れるため)。</summary>
        private static Vector3[] GpuPositions(Mesh mesh){
            int stride=mesh.GetVertexBufferStride(0),offset=mesh.GetVertexAttributeOffset(VertexAttribute.Position);
            using(GraphicsBuffer buffer=mesh.GetVertexBuffer(0)){
                var bytes=new byte[buffer.count*buffer.stride];
                buffer.GetData(bytes);
                int count=bytes.Length/stride;
                var positions=new Vector3[count];
                for(int i=0;i<count;i++){
                    int at=i*stride+offset;
                    positions[i]=new Vector3(BitConverter.ToSingle(bytes,at),BitConverter.ToSingle(bytes,at+4),BitConverter.ToSingle(bytes,at+8));
                }
                return positions;
            }
        }

        [Test]
        public void SaveAsset(){
            AssetDatabase.DeleteAsset(TestMeshPath);
            try{
                {
                    //既存のメッシュ資産へ頂点数も位置も違う形を保存すると、同じ資産のGPUの頂点バッファも新しい形になる
                    Mesh saved=EarthToMoonSceneBuilder.SaveAsset(Fan(3,0),TestMeshPath);
                    Assert.That(GpuPositions(saved),Is.EqualTo(saved.vertices));
                    Mesh second=Fan(6,5);
                    Vector3[] expected=second.vertices;
                    Mesh result=EarthToMoonSceneBuilder.SaveAsset(second,TestMeshPath);
                    Assert.That(result,Is.SameAs(saved));
                    Assert.That(result.vertices,Is.EqualTo(expected));
                    Assert.That(GpuPositions(result),Is.EqualTo(expected));
                }
            }finally{
                AssetDatabase.DeleteAsset(TestMeshPath);
            }
        }

        [Test]
        public void Build(){
            // URPの材質の検証を、保存された材質の複製に当てます(資産は変えません)。
            Type type=Type.GetType("UnityEditor.Rendering.Universal.ShaderGUI.LitShader, Unity.RenderPipelines.Universal.Editor");
            Assert.That(type,Is.Not.Null);
            var gui=(ShaderGUI)Activator.CreateInstance(type);
            {
                //照明の材質は検証の後も発光する(GIフラグがNoneだと_EMISSIONが外れた)
                foreach(string name in new[]{"LightAmber","LightWhite"}){
                    var source=AssetDatabase.LoadAssetAtPath<Material>(EarthToMoonSceneBuilder.Folder+"/Materials/Structure_"+name+".mat");
                    Assert.That(source,Is.Not.Null,name);
                    var copy=new Material(source);
                    try{
                        gui.ValidateMaterial(copy);
                        Assert.That(copy.IsKeywordEnabled("_EMISSION"),Is.True,name);
                    }finally{
                        UnityEngine.Object.DestroyImmediate(copy);
                    }
                }
            }
            {
                //ガラスの色は検証で変わらない(_Colorは_BaseColorへ揃えられる)
                var glass=AssetDatabase.LoadAssetAtPath<Material>(EarthToMoonSceneBuilder.Folder+"/Materials/Structure_Glass.mat");
                Assert.That(glass,Is.Not.Null);
                var copy=new Material(glass);
                try{
                    gui.ValidateMaterial(copy);
                    Assert.That(copy.GetColor("_Color"),Is.EqualTo(glass.GetColor("_Color")));
                    Assert.That(copy.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT"),Is.True);
                }finally{
                    UnityEngine.Object.DestroyImmediate(copy);
                }
            }
        }
    }
}
