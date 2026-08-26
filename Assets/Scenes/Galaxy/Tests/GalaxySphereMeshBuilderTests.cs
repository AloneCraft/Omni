using NUnit.Framework;
using Omni.Galaxy.Editor;
using UnityEngine;

namespace Omni.Galaxy.Tests{
    /// <summary>
    /// 生成する球・リングメッシュの形を検証します。
    /// 半径0.5（直径1m）の規約が崩れると、LogicalTransformのスケールへ実直径を
    /// そのまま入れている配置がすべて狂います。
    /// </summary>
    public class GalaxySphereMeshBuilder{
        [Test,Category("Unit")]public void CreateUvSphere(){
            Mesh mesh=Omni.Galaxy.Editor.GalaxySphereMeshBuilder.CreateUvSphere(64,32,"TestSphere");
            try{
                {
                    //頂点数が (経度+1)*(緯度+1) であるテスト。継ぎ目のため経度方向は1列多い
                    Assert.AreEqual(65*33,mesh.vertexCount);
                }
                {
                    //全頂点が半径0.5の球面上にあるテスト
                    Vector3[] vertices=mesh.vertices;
                    for(int i=0;i<vertices.Length;i++){
                        Assert.AreEqual(0.5f,vertices[i].magnitude,1e-4f,$"頂点{i}が球面から外れています");
                    }
                }
                {
                    //法線が正規化されており、外向きであるテスト
                    Vector3[] vertices=mesh.vertices;
                    Vector3[] normals=mesh.normals;
                    for(int i=0;i<normals.Length;i++){
                        Assert.AreEqual(1.0f,normals[i].magnitude,1e-4f);
                        Assert.Greater(Vector3.Dot(normals[i],vertices[i].normalized),0.99f);
                    }
                }
                {
                    //UVが0〜1に収まるテスト。正距円筒図法のテクスチャを正しく貼るため
                    Vector2[] uvs=mesh.uv;
                    for(int i=0;i<uvs.Length;i++){
                        Assert.GreaterOrEqual(uvs[i].x,0.0f);
                        Assert.LessOrEqual(uvs[i].x,1.0f);
                        Assert.GreaterOrEqual(uvs[i].y,0.0f);
                        Assert.LessOrEqual(uvs[i].y,1.0f);
                    }
                }
                {
                    // 球を外側から見たときに地表が左右反転しないU方向を固定します。
                    // 赤道では頂点列が +Z→+X→-Z→-X→+Z の順に並びます。
                    const int LongitudeSegments=64;
                    const int LatitudeSegments=32;
                    int columns=LongitudeSegments+1;
                    int equatorStart=(LatitudeSegments/2)*columns;
                    Vector2[] uvs=mesh.uv;

                    Assert.AreEqual(0.75f,uvs[equatorStart+LongitudeSegments/4].x,1e-6f);
                    Assert.AreEqual(0.25f,uvs[equatorStart+LongitudeSegments*3/4].x,1e-6f);
                    Assert.AreEqual(0.5f,uvs[equatorStart+LongitudeSegments/2].x,1e-6f);
                    Assert.AreEqual(1.0f,uvs[equatorStart].x,1e-6f);
                    Assert.AreEqual(0.0f,uvs[equatorStart+LongitudeSegments].x,1e-6f);
                }
                {
                    //三角形数が 経度*緯度*2 であるテスト
                    Assert.AreEqual(64*32*6,mesh.triangles.Length);
                }
                {
                    //巻き順が外向きであるテスト。頂点法線(球面上の位置そのもの)ではなく、
                    //三角形自体の幾何学的な外積で判定します。ここが逆だとCull Backの
                    //シェーダーで裏返って見え、頂点法線だけを見るテストでは検出できません
                    //（このテストが無いまま巻き順が逆のまま気づかず、Play modeで初めて
                    //天体が崩れて見える形で発覚したことがあります）。
                    int[] triangles=mesh.triangles;
                    Vector3[] vertices=mesh.vertices;
                    int sampleCount=0;
                    for(int i=0;i<triangles.Length;i+=3){
                        Vector3 a=vertices[triangles[i]];
                        Vector3 b=vertices[triangles[i+1]];
                        Vector3 c=vertices[triangles[i+2]];
                        Vector3 faceNormal=Vector3.Cross(b-a,c-a);
                        Vector3 outward=(a+b+c)/3.0f;
                        if(faceNormal.sqrMagnitude<1e-12f){
                            continue;
                        }

                        Assert.Greater(Vector3.Dot(faceNormal,outward),0.0f,
                            $"三角形{i/3}の巻き順が内向きです（外積が中心から離れる向きになっていません）");
                        sampleCount++;
                    }

                    Assert.Greater(sampleCount,0,"退化していない三角形が1つも見つかりませんでした");
                }
                {
                    //バウンドが直径1mであるテスト
                    Assert.AreEqual(0.5f,mesh.bounds.extents.x,1e-3f);
                    Assert.AreEqual(0.5f,mesh.bounds.extents.y,1e-3f);
                    Assert.AreEqual(0.5f,mesh.bounds.extents.z,1e-3f);
                }
            }finally{
                Object.DestroyImmediate(mesh);
            }
        }

        [Test,Category("Unit")]public void CreateRing(){
            Mesh mesh=Omni.Galaxy.Editor.GalaxySphereMeshBuilder.CreateRing("TestRing");
            try{
                {
                    //環が平面（Y=0）であるテスト
                    Vector3[] vertices=mesh.vertices;
                    for(int i=0;i<vertices.Length;i++){
                        Assert.AreEqual(0.0f,vertices[i].y,1e-5f);
                    }
                }
                {
                    //半径がカタログの内縁〜外縁の範囲に収まるテスト。
                    //ローカル半径は「親スケール＝直径」基準なので、比の半分になる
                    float inner=(float)(Omni.Galaxy.GalaxyBodyCatalog.SaturnRingInnerRadiusRatio*0.5);
                    float outer=(float)(Omni.Galaxy.GalaxyBodyCatalog.SaturnRingOuterRadiusRatio*0.5);
                    Vector3[] vertices=mesh.vertices;
                    for(int i=0;i<vertices.Length;i++){
                        float radius=new Vector2(vertices[i].x,vertices[i].z).magnitude;
                        Assert.GreaterOrEqual(radius,inner-1e-3f);
                        Assert.LessOrEqual(radius,outer+1e-3f);
                    }
                }
                {
                    //表と裏の両面を持つテスト。片面だと環を下から見たとき消えてしまう
                    Vector3[] normals=mesh.normals;
                    bool hasUp=false;
                    bool hasDown=false;
                    for(int i=0;i<normals.Length;i++){
                        if(normals[i].y>0.5f){
                            hasUp=true;
                        }

                        if(normals[i].y<-0.5f){
                            hasDown=true;
                        }
                    }

                    Assert.IsTrue(hasUp,"表面の法線がありません");
                    Assert.IsTrue(hasDown,"裏面の法線がありません");
                }
                {
                    //三角形の総数が両面ぶんあるテスト
                    Assert.AreEqual(256*8*6*2,mesh.triangles.Length);
                }
                {
                    //各三角形の巻き順が、その頂点に割り当てられた法線(表側+Y/裏側-Y)と
                    //一致しているテスト。表裏で法線が逆なので、球のテストのように
                    //中心からの方向とは比較できず、頂点法線そのものと比較します。
                    int[] triangles=mesh.triangles;
                    Vector3[] vertices=mesh.vertices;
                    Vector3[] normals=mesh.normals;
                    int sampleCount=0;
                    for(int i=0;i<triangles.Length;i+=3){
                        int ia=triangles[i];
                        int ib=triangles[i+1];
                        int ic=triangles[i+2];
                        Vector3 faceNormal=Vector3.Cross(vertices[ib]-vertices[ia],vertices[ic]-vertices[ia]);
                        if(faceNormal.sqrMagnitude<1e-12f){
                            continue;
                        }

                        Vector3 assignedNormal=normals[ia];
                        Assert.Greater(Vector3.Dot(faceNormal,assignedNormal),0.0f,
                            $"三角形{i/3}の巻き順が割り当てられた法線({assignedNormal})と逆向きです");
                        sampleCount++;
                    }

                    Assert.Greater(sampleCount,0,"退化していない三角形が1つも見つかりませんでした");
                }
            }finally{
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
