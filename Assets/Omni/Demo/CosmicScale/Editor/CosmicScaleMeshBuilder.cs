using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.CosmicScale.Editor{
    /// <summary>
    /// CosmicScale の単位直径の球（CosmicScaleSceneBuilder が Meshes/ へ保存）。頂点と UV は SolarSystemMeshBuilder と同じ規約です:
    /// 経度 λ・緯度 φ の頂点 = 0.5·(cosφ cosλ, sinφ, cosφ sinλ)、u=(λ+π)/2π（u=0.5 が経度0）、v=(φ+π/2)/π（v=1 が北極）。
    /// 正距円筒の地球・月の画像の規約と同じで、外から見て東が右になります。デモどうしはコードを共有しないため複製です。
    /// Radial 表示では頂点ごとに写像するため、巨大な球ほど分割を細かくしないと面が折れて見えます。
    /// </summary>
    public static class CosmicScaleMeshBuilder{
        public static Mesh CreateSphere(int longitudeSegments,int latitudeSegments,string name){
            if(longitudeSegments<3||latitudeSegments<2){throw new ArgumentException("分割数が小さすぎます。");}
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
        /// 集積回路のダイの薄い四角形（幅 1、奥行き = thickness）。上面（カメラ側）は -Z の面で、UV は 0..1。面ごとに頂点を分けた平らな法線です。
        /// </summary>
        public static Mesh CreateSlab(float thickness,string name){
            float h=0.5f,d=thickness*0.5f;
            var vertices=new List<Vector3>();var normals=new List<Vector3>();var uvs=new List<Vector2>();var triangles=new List<int>();
            void Face(Vector3 normal,Vector3 a,Vector3 b,Vector3 c,Vector3 e){
                // a→b→c の順の三角形の幾何法線（Unity の cross）が外向きになる巻き順にします。
                if(Vector3.Dot(Vector3.Cross(b-a,c-a),normal)<0){var t=b;b=e;e=t;}
                int i=vertices.Count;
                vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(e);
                for(int k=0;k<4;k++){normals.Add(normal);}
                uvs.Add(new Vector2(0,0));uvs.Add(new Vector2(0,1));uvs.Add(new Vector2(1,1));uvs.Add(new Vector2(1,0));
                triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);triangles.Add(i);triangles.Add(i+2);triangles.Add(i+3);
            }
            // 4 頂点は (-x,-y)、(-x,+y)、(+x,+y)、(+x,-y) の順（面ごとに軸を入れ替える）。
            Face(new Vector3(0,0,-1),new Vector3(-h,-h,-d),new Vector3(-h,h,-d),new Vector3(h,h,-d),new Vector3(h,-h,-d));
            Face(new Vector3(0,0,1),new Vector3(h,-h,d),new Vector3(h,h,d),new Vector3(-h,h,d),new Vector3(-h,-h,d));
            Face(new Vector3(-1,0,0),new Vector3(-h,-h,d),new Vector3(-h,h,d),new Vector3(-h,h,-d),new Vector3(-h,-h,-d));
            Face(new Vector3(1,0,0),new Vector3(h,-h,-d),new Vector3(h,h,-d),new Vector3(h,h,d),new Vector3(h,-h,d));
            Face(new Vector3(0,1,0),new Vector3(-h,h,-d),new Vector3(-h,h,d),new Vector3(h,h,d),new Vector3(h,h,-d));
            Face(new Vector3(0,-1,0),new Vector3(-h,-h,d),new Vector3(-h,-h,-d),new Vector3(h,-h,-d),new Vector3(h,-h,d));
            var mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt16};
            mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetUVs(0,uvs);mesh.SetTriangles(triangles,0);
            mesh.bounds=new Bounds(Vector3.zero,new Vector3(1,1,thickness));
            return mesh;
        }

        /// <summary>
        /// 砂粒（石英の粒）の多面体。長軸 1 の楕円体を、ランダムな向きの平面で削り、角を丸めた形（すべて決定的、seed で形が決まる）。
        /// 半径 r(方向) は、楕円体と各平面までの距離の p ノルムによる滑らかな最小値で、法線は陰関数 |x| − r(x/|x|) の勾配です。
        /// 球の UV と同じ並びの頂点なので、球と同じ三角形の並びです。
        /// </summary>
        public static Mesh CreateGrain(int seed,int longitudeSegments,int latitudeSegments,string name){
            var random=new System.Random(seed);
            const int planeCount=14;const double smoothness=16;
            var planes=new Vector3[planeCount];var offsets=new double[planeCount];
            for(int k=0;k<planeCount;k++){
                double z=random.NextDouble()*2-1,phi=random.NextDouble()*2*Math.PI,r=Math.Sqrt(1-z*z);
                planes[k]=new Vector3((float)(r*Math.Cos(phi)),(float)z,(float)(r*Math.Sin(phi)));
                offsets[k]=0.27+random.NextDouble()*0.1;
            }
            double Radius(Vector3 direction){
                // 長軸 0.5、他は 0.38、0.30 の楕円体。
                double ellipsoid=1.0/Math.Sqrt(Math.Pow(direction.x/0.5,2)+Math.Pow(direction.y/0.38,2)+Math.Pow(direction.z/0.30,2));
                double sum=Math.Pow(ellipsoid,-smoothness);
                for(int k=0;k<planeCount;k++){
                    double facing=Vector3.Dot(planes[k],direction);
                    if(facing>1e-4){sum+=Math.Pow(offsets[k]/facing,-smoothness);}
                }
                return Math.Pow(sum,-1.0/smoothness);
            }
            Vector3 Point(Vector3 direction)=>direction.normalized*(float)Radius(direction.normalized);
            double Implicit(Vector3 x){double length=x.magnitude;return length-Radius(x/(float)length);}
            int columns=longitudeSegments+1,rows=latitudeSegments+1;
            var vertices=new Vector3[columns*rows];var normals=new Vector3[vertices.Length];var uvs=new Vector2[vertices.Length];
            const double step=1e-4;
            for(int y=0;y<rows;y++){
                double v=(double)y/latitudeSegments;
                double latitude=(v-0.5)*Math.PI;
                for(int x=0;x<columns;x++){
                    double u=(double)x/longitudeSegments;
                    double longitude=u*2*Math.PI-Math.PI;
                    var direction=new Vector3((float)(Math.Cos(latitude)*Math.Cos(longitude)),(float)Math.Sin(latitude),(float)(Math.Cos(latitude)*Math.Sin(longitude)));
                    int index=y*columns+x;
                    Vector3 position=Point(direction);
                    var gradient=new Vector3(
                        (float)(Implicit(position+new Vector3((float)step,0,0))-Implicit(position-new Vector3((float)step,0,0))),
                        (float)(Implicit(position+new Vector3(0,(float)step,0))-Implicit(position-new Vector3(0,(float)step,0))),
                        (float)(Implicit(position+new Vector3(0,0,(float)step))-Implicit(position-new Vector3(0,0,(float)step))));
                    vertices[index]=position;normals[index]=gradient.normalized;uvs[index]=new Vector2((float)u,(float)v);
                }
            }
            var triangles=new int[longitudeSegments*latitudeSegments*6];
            int t=0;
            for(int y=0;y<latitudeSegments;y++){
                for(int x=0;x<longitudeSegments;x++){
                    int current=y*columns+x,next=current+columns;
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
        /// 生成したメッシュを既存のメッシュ資産へ写します。EditorUtility.CopySerialized は読み込み済みメッシュの GPU バッファを送り直さない
        /// （EarthToMoon で観測）ため、Mesh の API で写します。位置・法線・UV0 だけを扱います。
        /// </summary>
        internal static void CopyMesh(Mesh source,Mesh target){
            target.Clear();
            target.name=source.name;target.indexFormat=source.indexFormat;
            target.SetVertices(source.vertices);target.SetNormals(source.normals);
            var uv=new List<Vector2>();source.GetUVs(0,uv);target.SetUVs(0,uv);
            target.subMeshCount=source.subMeshCount;
            for(int i=0;i<source.subMeshCount;i++){target.SetIndices(source.GetIndices(i),source.GetTopology(i),i,true,(int)source.GetBaseVertex(i));}
            target.bounds=source.bounds;
            target.UploadMeshData(false);
        }
    }
}
