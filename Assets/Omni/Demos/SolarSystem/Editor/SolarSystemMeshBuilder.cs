using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// SolarSystem デモの単位直径の天体球と土星の環のメッシュを作ります（SolarSystemSceneBuilder が Meshes/ へ保存）。
    /// 球の頂点と UV は暦の Mesh ローカル規約に合わせます: 経度 λ・緯度 φ の頂点 = 0.5·(cosφ cosλ, sinφ, cosφ sinλ)
    /// （X=本初子午線、Y=北極、Z=東経90°）、u=(λ+π)/2π（u=0.5 が経度0）、v=(φ+π/2)/π（v=1 が北極）。
    /// これは Tools/PrepareSolarSystemTextures.py が書き出す正距円筒テクスチャの規約と同じで、外から見て東が右になります。
    /// Radial 表示では頂点ごとに写像するため、巨大な球ほど分割を細かくしないと面が折れて見えます（DevelopmentDocs/UserBugHunt.md の既知の限界）。
    /// </summary>
    public static class SolarSystemMeshBuilder{
        public static Mesh CreateSphere(int longitudeSegments,int latitudeSegments,string name){
            if(longitudeSegments<3||latitudeSegments<2){throw new ArgumentException("分割数が小さすぎます。");}
            // 継ぎ目で u=0 と u=1 の両方が要るので、経度方向の頂点列を1本多く持ちます。
            int columns=longitudeSegments+1,rows=latitudeSegments+1;
            var vertices=new Vector3[columns*rows];var normals=new Vector3[vertices.Length];var uvs=new Vector2[vertices.Length];
            for(int y=0;y<rows;y++){
                double v=(double)y/latitudeSegments;
                double latitude=(v-0.5)*Math.PI;
                for(int x=0;x<columns;x++){
                    double u=(double)x/longitudeSegments;
                    double longitude=u*2*Math.PI-Math.PI;
                    var unit=new Vector3((float)(Math.Cos(latitude)*Math.Cos(longitude)),(float)Math.Sin(latitude),(float)(Math.Cos(latitude)*Math.Sin(longitude)));
                    int index=y*columns+x;
                    vertices[index]=unit*0.5f;normals[index]=unit;uvs[index]=new Vector2((float)u,(float)v);
                }
            }
            var triangles=new int[longitudeSegments*latitudeSegments*6];
            int t=0;
            for(int y=0;y<latitudeSegments;y++){
                for(int x=0;x<longitudeSegments;x++){
                    int current=y*columns+x,next=current+columns;
                    // 経度方向 e_u、緯度方向 e_v に対し cross(e_v, e_u) が外向きなので、この巻き順が表面です（Cull Back で外から見える）。
                    triangles[t++]=current;triangles[t++]=next;triangles[t++]=current+1;
                    triangles[t++]=current+1;triangles[t++]=next;triangles[t++]=next+1;
                }
            }
            var mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt32};
            mesh.vertices=vertices;mesh.normals=normals;mesh.uv=uvs;mesh.triangles=triangles;
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one);
            return mesh;
        }

        /// <summary>
        /// 赤道面（Mesh ローカルの XZ 面）の環。半径は単位直径の球に対する値（赤道半径 = 0.5）です。
        /// 上面と下面を別の三角形で持ち、それぞれ外側（±Y）を法線にします。u は内縁 0 → 外縁 1（環ストリップ画像の横方向）、v は周方向。
        /// 半径方向も分割するのは、Radial の頂点ごとの写像で大きな三角形が折れないようにするためです。
        /// </summary>
        public static Mesh CreateRing(double innerRadius,double outerRadius,int angularSegments,int radialSegments,string name){
            if(!(innerRadius>0&&outerRadius>innerRadius)||angularSegments<3||radialSegments<1){throw new ArgumentException("環の寸法が不正です。");}
            int columns=angularSegments+1,rows=radialSegments+1,layer=columns*rows;
            var vertices=new Vector3[layer*2];var normals=new Vector3[vertices.Length];var uvs=new Vector2[vertices.Length];
            for(int side=0;side<2;side++){
                float normalY=side==0?1:-1;
                for(int r=0;r<rows;r++){
                    double fraction=(double)r/radialSegments;
                    double radius=innerRadius+(outerRadius-innerRadius)*fraction;
                    for(int a=0;a<columns;a++){
                        double angle=(double)a/angularSegments*2*Math.PI;
                        int index=side*layer+r*columns+a;
                        vertices[index]=new Vector3((float)(radius*Math.Cos(angle)),0,(float)(radius*Math.Sin(angle)));
                        normals[index]=new Vector3(0,normalY,0);
                        uvs[index]=new Vector2((float)fraction,(float)a/angularSegments);
                    }
                }
            }
            var triangles=new int[angularSegments*radialSegments*12];
            int t=0;
            for(int side=0;side<2;side++){
                for(int r=0;r<radialSegments;r++){
                    for(int a=0;a<angularSegments;a++){
                        int current=side*layer+r*columns+a,outward=current+columns;
                        // 周方向 e_a、半径方向 e_r に対し cross(e_a, e_r) は +Y。三角形 (a,b,c) は cross(b−a, c−a) の向きが表なので、
                        // 上面は (current, current+1, outward)、下面はその逆順です。
                        if(side==0){
                            triangles[t++]=current;triangles[t++]=current+1;triangles[t++]=outward;
                            triangles[t++]=current+1;triangles[t++]=outward+1;triangles[t++]=outward;
                        }else{
                            triangles[t++]=current;triangles[t++]=outward;triangles[t++]=current+1;
                            triangles[t++]=current+1;triangles[t++]=outward;triangles[t++]=outward+1;
                        }
                    }
                }
            }
            var mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt32};
            mesh.vertices=vertices;mesh.normals=normals;mesh.uv=uvs;mesh.triangles=triangles;
            float extent=(float)(outerRadius*2);
            mesh.bounds=new Bounds(Vector3.zero,new Vector3(extent,0.001f,extent));
            return mesh;
        }

        /// <summary>
        /// Tools/PrepareSolarSystemSatellites.py が書く実形状のメッシュ（.mesh.bytes: "SSMESH1\0"、頂点数と三角形数、
        /// 位置・法線・UV の float32、索引 uint32）から Mesh を作ります。位置は Mesh ローカル（X=本初子午線、Y=北極、Z=東経90°）で各軸 ±0.5。
        /// </summary>
        public static Mesh CreateFromBytes(byte[] data,string name){
            if(data==null||data.Length<16||System.Text.Encoding.ASCII.GetString(data,0,7)!="SSMESH1"){throw new ArgumentException("実形状メッシュの形式が不正です: "+name);}
            int vertexCount=BitConverter.ToInt32(data,8),triangleCount=BitConverter.ToInt32(data,12);
            int offset=16;
            var positions=new Vector3[vertexCount];var normals=new Vector3[vertexCount];var uvs=new Vector2[vertexCount];
            for(int i=0;i<vertexCount;i++){positions[i]=new Vector3(BitConverter.ToSingle(data,offset),BitConverter.ToSingle(data,offset+4),BitConverter.ToSingle(data,offset+8));offset+=12;}
            for(int i=0;i<vertexCount;i++){normals[i]=new Vector3(BitConverter.ToSingle(data,offset),BitConverter.ToSingle(data,offset+4),BitConverter.ToSingle(data,offset+8));offset+=12;}
            for(int i=0;i<vertexCount;i++){uvs[i]=new Vector2(BitConverter.ToSingle(data,offset),BitConverter.ToSingle(data,offset+4));offset+=8;}
            var indices=new int[triangleCount*3];
            for(int i=0;i<indices.Length;i++){indices[i]=(int)BitConverter.ToUInt32(data,offset);offset+=4;}
            if(offset!=data.Length){throw new ArgumentException("実形状メッシュのサイズが一致しません: "+name);}
            var mesh=new Mesh{name=name,indexFormat=vertexCount>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
            mesh.SetVertices(positions);mesh.SetNormals(normals);mesh.SetUVs(0,uvs);mesh.SetIndices(indices,MeshTopology.Triangles,0,true);
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one);
            return mesh;
        }
    }
}
