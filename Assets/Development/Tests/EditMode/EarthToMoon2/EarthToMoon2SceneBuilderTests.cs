using System;
using NUnit.Framework;
using Omni.EarthToMoon2.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// EarthToMoon2SceneBuilderの生成物の保存を検証します。既存のメッシュ資産へ別の形を保存したら、読み込み済みのMeshのGPUの頂点バッファも新しい形でなければなりません
    /// (CPU側だけ更新されると、新しい索引と古い頂点で描かれ、塔のフィンが搭乗路をふさいだ)。
    /// </summary>
    public sealed class EarthToMoon2SceneBuilderTests{
        private const string TestMeshPath=EarthToMoon2SceneBuilder.Folder+"/Meshes/SaveAssetGpuTest.asset";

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
                    Mesh saved=EarthToMoon2SceneBuilder.SaveAsset(Fan(3,0),TestMeshPath);
                    Assert.That(GpuPositions(saved),Is.EqualTo(saved.vertices));
                    Mesh second=Fan(6,5);
                    Vector3[] expected=second.vertices;
                    Mesh result=EarthToMoon2SceneBuilder.SaveAsset(second,TestMeshPath);
                    Assert.That(result,Is.SameAs(saved));
                    Assert.That(result.vertices,Is.EqualTo(expected));
                    Assert.That(GpuPositions(result),Is.EqualTo(expected));
                }
            }finally{
                AssetDatabase.DeleteAsset(TestMeshPath);
            }
        }
    }
}
