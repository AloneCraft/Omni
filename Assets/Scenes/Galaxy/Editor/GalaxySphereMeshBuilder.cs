using System;
using UnityEditor;
using UnityEngine;

namespace Omni.Galaxy.Editor{
    /// <summary>
    /// Galaxyデモ用の高分割球メッシュとリング（環）メッシュを生成します。
    /// <para>
    /// Unity組み込みのSphereは約515頂点しかなく、対数(Radial)レンダリングでは
    /// 巨大な球ほど頂点間の異方性の差が広がって面が折れて見えます。この破綻は
    /// 分割数を上げるほど目立たなくなるため、デモ用に専用メッシュを持ちます。
    /// </para>
    /// <para>
    /// 半径0.5（直径1m）で作るのは既存の規約に合わせるためです。こうしておくと
    /// LogicalTransformのScaleへ実直径をそのまま入れられます。
    /// </para>
    /// </summary>
    internal static class GalaxySphereMeshBuilder{
        internal const string MeshFolder="Assets/Scenes/Galaxy/Meshes";
        internal const string StandardSpherePath=MeshFolder+"/GalaxySphere_512x256.asset";
        internal const string HighSpherePath=MeshFolder+"/GalaxySphere_1024x512.asset";
        internal const string RingPath=MeshFolder+"/GalaxyRing.asset";

        /// <summary>通常の天体に使う分割数（経度方向）。</summary>
        private const int StandardLongitudeSegments=512;

        /// <summary>通常の天体に使う分割数（緯度方向）。</summary>
        private const int StandardLatitudeSegments=256;

        /// <summary>太陽など特に巨大な天体に使う分割数（経度方向）。</summary>
        private const int HighLongitudeSegments=1024;

        /// <summary>太陽など特に巨大な天体に使う分割数（緯度方向）。</summary>
        private const int HighLatitudeSegments=512;

        [MenuItem("Tools/Omni/Galaxy/Rebuild Meshes")]
        internal static void RebuildAndSave(){
            BuildAll();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Galaxy] 球・リングメッシュを生成しました。");
        }

        /// <summary>
        /// 共有球だけを再保存します。環・Scene・Materialには触れず、既存アセットのGUIDを保持します。
        /// </summary>
        [MenuItem("Tools/Omni/Galaxy/Rebuild Sphere Meshes")]
        internal static void RebuildSpheresAndSave(){
            GalaxyAssetUtility.EnsureFolder(MeshFolder);
            SaveMesh(CreateUvSphere(StandardLongitudeSegments,StandardLatitudeSegments,"GalaxySphere_512x256"),StandardSpherePath);
            SaveMesh(CreateUvSphere(HighLongitudeSegments,HighLatitudeSegments,"GalaxySphere_1024x512"),HighSpherePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Galaxy] 共有球メッシュを再生成しました。");
        }

        /// <summary>
        /// 全メッシュを生成してアセットとして保存します。
        /// </summary>
        internal static void BuildAll(){
            GalaxyAssetUtility.EnsureFolder(MeshFolder);
            SaveMesh(CreateUvSphere(StandardLongitudeSegments,StandardLatitudeSegments,"GalaxySphere_512x256"),StandardSpherePath);
            SaveMesh(CreateUvSphere(HighLongitudeSegments,HighLatitudeSegments,"GalaxySphere_1024x512"),HighSpherePath);
            SaveMesh(CreateRing("GalaxyRing"),RingPath);
        }

        /// <summary>
        /// 正距円筒図法のUVを持つUVスフィアを作ります。既存の8Kテクスチャ群は
        /// すべて正距円筒図法なので、外側から見た東西が反転しない向きへUを合わせ、
        /// v=(緯度+π/2)/π で貼ります。
        /// </summary>
        /// <param name="longitudeSegments">経度方向の分割数。</param>
        /// <param name="latitudeSegments">緯度方向の分割数。</param>
        /// <param name="name">メッシュ名。</param>
        internal static Mesh CreateUvSphere(int longitudeSegments,int latitudeSegments,string name){
            if(longitudeSegments<3||latitudeSegments<2){
                throw new ArgumentException("分割数が小さすぎます。");
            }

            // 経度方向は継ぎ目でUVが0と1の両方を必要とするため、頂点列を1本余分に持ちます
            // （共有すると継ぎ目の1列だけテクスチャが全周ぶん逆走して縞になります）。
            int columns=longitudeSegments+1;
            int rows=latitudeSegments+1;
            int vertexCount=columns*rows;

            var vertices=new Vector3[vertexCount];
            var normals=new Vector3[vertexCount];
            var uvs=new Vector2[vertexCount];

            for(int y=0;y<rows;y++){
                float v=(float)y/latitudeSegments;
                // 緯度は南極(-π/2)から北極(+π/2)へ。v=0が南極になります。
                float latitude=(v-0.5f)*Mathf.PI;
                float cosLat=Mathf.Cos(latitude);
                float sinLat=Mathf.Sin(latitude);

                for(int x=0;x<columns;x++){
                    float u=(float)x/longitudeSegments;
                    float longitude=u*Mathf.PI*2.0f;
                    float cosLon=Mathf.Cos(longitude);
                    float sinLon=Mathf.Sin(longitude);

                    var unit=new Vector3(cosLat*sinLon,sinLat,cosLat*cosLon);
                    int index=y*columns+x;
                    vertices[index]=unit*0.5f;
                    normals[index]=unit;
                    // この頂点配置では経度が増える向きと、球を外側から見た画像上の
                    // U増加方向が逆になります。地表が左右反転しないようUだけ反転します。
                    uvs[index]=new Vector2(1.0f-u,v);
                }
            }

            var triangles=new int[longitudeSegments*latitudeSegments*6];
            int triangleIndex=0;
            for(int y=0;y<latitudeSegments;y++){
                for(int x=0;x<longitudeSegments;x++){
                    int current=y*columns+x;
                    int next=current+columns;

                    // current+1方向(経度が進む向き)をe_u、next方向(緯度が進む向き)をe_vとすると、
                    // cross(e_u,e_v)が外向き法線と一致する巻き順はこちらです
                    // （逆順だと外積が内向きになり、Cull Backで裏返って見えます）。
                    triangles[triangleIndex++]=current;
                    triangles[triangleIndex++]=current+1;
                    triangles[triangleIndex++]=next;

                    triangles[triangleIndex++]=current+1;
                    triangles[triangleIndex++]=next+1;
                    triangles[triangleIndex++]=next;
                }
            }

            var mesh=new Mesh();
            mesh.name=name;
            // 13万頂点級になるため16bit索引では足りません。
            mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices=vertices;
            mesh.normals=normals;
            mesh.uv=uvs;
            mesh.triangles=triangles;
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        /// <summary>
        /// 土星の環に使う円環（アヌラス）メッシュを作ります。
        /// <para>
        /// 表裏の両面を最初からジオメトリとして持たせます。片面だけだと環を
        /// 下から見たときに消えてしまい、周回カットが成立しないためです。
        /// </para>
        /// <para>
        /// 半径は「親のスケール（＝土星の直径）を1としたローカル値」です。
        /// 環の実半径は土星半径の1.24〜2.27倍なので、直径基準ではその半分になります。
        /// </para>
        /// </summary>
        /// <param name="name">メッシュ名。</param>
        internal static Mesh CreateRing(string name){
            const int RadialSegments=256;
            const int WidthSegments=8;

            float innerRadius=(float)(GalaxyBodyCatalog.SaturnRingInnerRadiusRatio*0.5);
            float outerRadius=(float)(GalaxyBodyCatalog.SaturnRingOuterRadiusRatio*0.5);

            int columns=RadialSegments+1;
            int rows=WidthSegments+1;
            int oneSideVertexCount=columns*rows;
            int vertexCount=oneSideVertexCount*2;

            var vertices=new Vector3[vertexCount];
            var normals=new Vector3[vertexCount];
            var uvs=new Vector2[vertexCount];

            for(int side=0;side<2;side++){
                float normalSign=1.0f;
                if(side==1){
                    normalSign=-1.0f;
                }

                for(int w=0;w<rows;w++){
                    float t=(float)w/WidthSegments;
                    float radius=Mathf.Lerp(innerRadius,outerRadius,t);

                    for(int r=0;r<columns;r++){
                        float angle=(float)r/RadialSegments*Mathf.PI*2.0f;
                        int index=side*oneSideVertexCount+w*columns+r;
                        vertices[index]=new Vector3(Mathf.Cos(angle)*radius,0.0f,Mathf.Sin(angle)*radius);
                        normals[index]=new Vector3(0.0f,normalSign,0.0f);
                        // 環のテクスチャは半径方向1本のストリップなので、uに半径比を割り当てます。
                        uvs[index]=new Vector2(t,0.5f);
                    }
                }
            }

            var triangles=new int[RadialSegments*WidthSegments*6*2];
            int triangleIndex=0;
            for(int side=0;side<2;side++){
                int offset=side*oneSideVertexCount;
                for(int w=0;w<WidthSegments;w++){
                    for(int r=0;r<RadialSegments;r++){
                        int current=offset+w*columns+r;
                        int next=current+columns;

                        // current+1方向(角度が進む向き)をe_r、next方向(半径が進む向き)をe_wとすると、
                        // cross(e_r,e_w)は+Y、cross(e_w,e_r)は-Yになります。side0は法線+Y
                        // (normalSign=1)なのでcross(e_r,e_w)を、side1は法線-Yなのでその逆を選びます。
                        if(side==0){
                            triangles[triangleIndex++]=current;
                            triangles[triangleIndex++]=current+1;
                            triangles[triangleIndex++]=next;

                            triangles[triangleIndex++]=current+1;
                            triangles[triangleIndex++]=next+1;
                            triangles[triangleIndex++]=next;
                        }else{
                            triangles[triangleIndex++]=current;
                            triangles[triangleIndex++]=next;
                            triangles[triangleIndex++]=current+1;

                            triangles[triangleIndex++]=current+1;
                            triangles[triangleIndex++]=next;
                            triangles[triangleIndex++]=next+1;
                        }
                    }
                }
            }

            var mesh=new Mesh();
            mesh.name=name;
            mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices=vertices;
            mesh.normals=normals;
            mesh.uv=uvs;
            mesh.triangles=triangles;
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        /// <summary>
        /// メッシュをアセットとして保存します。既存があればGUIDを保つため中身だけ差し替えます。
        /// </summary>
        /// <param name="mesh">保存するメッシュ。</param>
        /// <param name="path">保存先のアセットパス。</param>
        private static void SaveMesh(Mesh mesh,string path){
            Mesh existing=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(existing==null){
                AssetDatabase.CreateAsset(mesh,path);
                return;
            }

            // 既存アセットを消して作り直すとGUIDが変わり、参照している
            // マテリアル・シーン・プレハブがすべて切れます。中身だけ入れ替えます。
            existing.Clear();
            existing.indexFormat=mesh.indexFormat;
            existing.vertices=mesh.vertices;
            existing.normals=mesh.normals;
            existing.uv=mesh.uv;
            existing.triangles=mesh.triangles;
            existing.RecalculateBounds();
            existing.RecalculateTangents();
            EditorUtility.SetDirty(existing);
            UnityEngine.Object.DestroyImmediate(mesh);
        }
    }
}
