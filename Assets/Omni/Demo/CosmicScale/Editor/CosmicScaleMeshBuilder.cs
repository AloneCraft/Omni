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
        /// 格子状の面を足します（columns × rows の頂点。UV の x が材質の番号、y が物体空間の Z 軸のまわりの回転の角速度（rad/s、0 で静止。
        /// CosmicOpaquePass の頂点関数が回す））。四角形ごとに、幾何法線（Unity の cross）が頂点の法線と同じ向きになる巻き順を選びます。
        /// </summary>
        private static void AddGrid(List<Vector3> vertices,List<Vector3> normals,List<Vector2> uvs,List<int> triangles,int columns,int rows,Func<int,int,(Vector3 position,Vector3 normal)> point,float material,float spin=0){
            int start=vertices.Count;
            for(int y=0;y<rows;y++){for(int x=0;x<columns;x++){var p=point(x,y);vertices.Add(p.position);normals.Add(p.normal.normalized);uvs.Add(new Vector2(material,spin));}}
            for(int y=0;y+1<rows;y++){
                for(int x=0;x+1<columns;x++){
                    int a=start+y*columns+x,b=a+1,c=a+columns+1,d=a+columns;
                    Vector3 normal=normals[a]+normals[b]+normals[c]+normals[d];
                    Vector3 geometric=Vector3.Cross(vertices[d]-vertices[a],vertices[b]-vertices[a])+Vector3.Cross(vertices[b]-vertices[c],vertices[d]-vertices[c]);
                    if(Vector3.Dot(geometric,normal)>=0){triangles.Add(a);triangles.Add(d);triangles.Add(b);triangles.Add(b);triangles.Add(d);triangles.Add(c);}
                    else{triangles.Add(a);triangles.Add(b);triangles.Add(d);triangles.Add(b);triangles.Add(c);triangles.Add(d);}
                }
            }
        }

        /// <summary>球を足します（緯度経度の格子）。spin は物体空間の Z 軸のまわりの回転の角速度（rad/s、<see cref="AddGrid"/>）。</summary>
        private static void AddSphere(List<Vector3> vertices,List<Vector3> normals,List<Vector2> uvs,List<int> triangles,Vector3 center,float radius,float material,int longitude=16,int latitude=10,float spin=0){
            AddGrid(vertices,normals,uvs,triangles,longitude+1,latitude+1,(x,y)=>{
                double lat=((double)y/latitude-0.5)*Math.PI,lon=(double)x/longitude*2*Math.PI;
                var unit=new Vector3((float)(Math.Cos(lat)*Math.Cos(lon)),(float)Math.Sin(lat),(float)(Math.Cos(lat)*Math.Sin(lon)));
                return (center+unit*radius,unit);
            },material,spin);
        }

        private static Mesh BuildMesh(string name,List<Vector3> vertices,List<Vector3> normals,List<Vector2> uvs,List<int> triangles){
            var mesh=new Mesh{name=name,indexFormat=vertices.Count>65000?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetUVs(0,uvs);mesh.SetTriangles(triangles,0);
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one);
            return mesh;
        }

        /// <summary>ゴルフボールのディンプルの数（球面フィボナッチ格子）、くぼみの角半径（rad）、深さ（半径に対する比）。シェーダーの COSMIC_GOLF_* と同じ値。</summary>
        public const int GolfDimples=336;
        public const double GolfDimpleAngle=0.092,GolfDimpleDepth=0.0117;

        /// <summary>球面フィボナッチ格子の index 番目の点（Y が軸）。シェーダーの CosmicFibonacciPoint と同じ式です。</summary>
        public static Vector3 FibonacciPoint(int index,int count){
            double z=1.0-(2.0*index+1.0)/count,r=Math.Sqrt(Math.Max(0,1-z*z)),phi=index*2.3999632;
            return new Vector3((float)(r*Math.Cos(phi)),(float)z,(float)(r*Math.Sin(phi)));
        }

        /// <summary>
        /// ゴルフボール（直径 1）: 面を実際に凹ませたディンプルを持つ球（2026-10-05 のユーザーの指示: 面の模様の陰影だけでは、近くで見るとぼけた陰影にしかならない）。
        /// 立方体の 6 面を facets × facets に分け、角度が等間隔になるよう球へ写し（どこでも間隔が同じ）、各頂点を最も近いディンプルの中心からの角度 t（角半径で割った値）で
        /// 半径 × (1 − 深さ × (1 − t²)²) へ下げます。法線は同じ式の傾きから解析的に求めます（くぼみの縁で傾き 0、なめらか）。
        /// </summary>
        public static Mesh CreateGolfBall(int facets,string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            var centers=new Vector3[GolfDimples];
            for(int i=0;i<GolfDimples;i++){centers[i]=FibonacciPoint(i,GolfDimples);}
            (Vector3 position,Vector3 normal) Surface(Vector3 q){
                Vector3 nearest=centers[0];float best=-2;
                foreach(Vector3 c in centers){float d=Vector3.Dot(q,c);if(d>best){best=d;nearest=c;}}
                double angle=Math.Acos(Math.Clamp(best,-1f,1f)),s=angle/GolfDimpleAngle;
                if(s>=1){return (q*0.5f,q);}
                double profile=(1-s*s)*(1-s*s);
                // 半径 r(θ) = 1 − D·(1 − s²)²、s = θ / A。dr/dθ = 4·D·s·(1 − s²) / A（中心から外へ高くなる）。法線は q − (dr/dθ)/r × 外向きの接線。
                double slope=4*GolfDimpleDepth*s*(1-s*s)/GolfDimpleAngle;
                double radius=1-GolfDimpleDepth*profile;
                Vector3 away=q-nearest*Vector3.Dot(q,nearest);
                Vector3 tangent=away.sqrMagnitude>1e-12f?away.normalized:Vector3.zero;
                return (q*(float)(0.5*radius),(q-tangent*(float)(slope/radius)).normalized);
            }
            Vector3[] axes={Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back};
            foreach(Vector3 axis in axes){
                Vector3 u=Mathf.Abs(axis.y)>0.5f?Vector3.right:Vector3.up;
                Vector3 w=Vector3.Cross(axis,u);
                u=Vector3.Cross(w,axis);
                AddGrid(v,n,uv,t,facets+1,facets+1,(x,y)=>{
                    double a=(x/(double)facets-0.5)*Math.PI*0.5,b=(y/(double)facets-0.5)*Math.PI*0.5;
                    Vector3 q=(axis+u*(float)Math.Tan(a)+w*(float)Math.Tan(b)).normalized;
                    return Surface(q);
                },0);
            }
            return BuildMesh(name,v,n,uv,t);
        }

        /// <summary>鉄原子の模型の電子が殻に沿って回る角速度（rad/s）。shell は内側から 0（K 殻）。内側の殻ほど速くします（図解の演出）。</summary>
        public static float ElectronSpin(int shell)=>1.2f/Mathf.Pow(shell+1,0.75f);

        /// <summary>
        /// 鉄原子の教科書の殻のモデル（直径 1、殻は XY の面）: K・L・M・N の殻の輪と、2・8・14・2 個の電子。UV の x が材質の番号（2 殻の輪、3 電子）。
        /// 電子は殻に沿って回ります（2026-10-05 のユーザーの指示。UV の y が角速度、内側の殻ほど速い <see cref="ElectronSpin"/>）。
        /// 原子核は実寸（原子の約 2.7 万分の 1。この段では 1 画素未満）なので描きません（2026-10-05 のユーザーの指示: 原子核と電子の距離は実際どおり大きく離す）。
        /// </summary>
        public static Mesh CreateBohrAtom(string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            float[] shells={0.16f,0.26f,0.36f,0.46f};
            int[] electrons={2,8,14,2};
            for(int k=0;k<shells.Length;k++){
                float radius=shells[k];
                const float tube=0.004f;
                AddGrid(v,n,uv,t,129,9,(x,y)=>{
                    double u=x/128.0*2*Math.PI,w=y/8.0*2*Math.PI;
                    var ring=new Vector3((float)Math.Cos(u),(float)Math.Sin(u),0);
                    var normal=ring*(float)Math.Cos(w)+new Vector3(0,0,(float)Math.Sin(w));
                    return (ring*radius+normal*tube,normal);
                },2);
                for(int e=0;e<electrons[k];e++){
                    double angle=2*Math.PI*e/electrons[k]+k*0.7;
                    AddSphere(v,n,uv,t,new Vector3((float)Math.Cos(angle),(float)Math.Sin(angle),0)*radius,0.016f,3,12,8,ElectronSpin(k));
                }
            }
            return BuildMesh(name,v,n,uv,t);
        }

        /// <summary>
        /// ヘモグロビンの図解（直径 1）: 正四面体の頂点の向きに 4 本のたんぱく質の鎖（α 2 本、β 2 本。凹凸のある球）、それぞれの外側に平たいヘムと中心の鉄。
        /// UV の x が材質の番号（0 α 鎖、1 β 鎖、2 ヘム、3 鉄）。
        /// </summary>
        public static Mesh CreateHemoglobin(string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            var random=new System.Random(13);
            Vector3[] corners={new Vector3(1,1,1),new Vector3(1,-1,-1),new Vector3(-1,1,-1),new Vector3(-1,-1,1)};
            for(int k=0;k<4;k++){
                Vector3 center=corners[k].normalized*0.2f;
                const float radius=0.2f;
                var bumps=new (Vector3 direction,float amplitude)[10];
                for(int b=0;b<bumps.Length;b++){
                    double z=random.NextDouble()*2-1,phi=random.NextDouble()*2*Math.PI,r=Math.Sqrt(1-z*z);
                    bumps[b]=(new Vector3((float)(r*Math.Cos(phi)),(float)z,(float)(r*Math.Sin(phi))),(float)(0.06+random.NextDouble()*0.08));
                }
                float Radius(Vector3 direction){
                    float sum=1;
                    foreach(var bump in bumps){sum+=bump.amplitude*Mathf.Exp(-(1-Vector3.Dot(direction,bump.direction))/0.12f);}
                    return radius*sum;
                }
                float Implicit(Vector3 p){float length=p.magnitude;return length-Radius(p/length);}
                AddGrid(v,n,uv,t,49,25,(x,y)=>{
                    double lat=(y/24.0-0.5)*Math.PI,lon=x/48.0*2*Math.PI;
                    var direction=new Vector3((float)(Math.Cos(lat)*Math.Cos(lon)),(float)Math.Sin(lat),(float)(Math.Cos(lat)*Math.Sin(lon)));
                    Vector3 local=direction*Radius(direction);
                    const float step=1e-3f;
                    var gradient=new Vector3(
                        Implicit(local+new Vector3(step,0,0))-Implicit(local-new Vector3(step,0,0)),
                        Implicit(local+new Vector3(0,step,0))-Implicit(local-new Vector3(0,step,0)),
                        Implicit(local+new Vector3(0,0,step))-Implicit(local-new Vector3(0,0,step)));
                    return (center+local,gradient);
                },k<2?0:1);
                // ヘム: 鎖の外側に半分埋まった平たい円盤（扁平な球）と、中心の鉄。
                Vector3 axis=corners[k].normalized;
                Vector3 tangent=Vector3.Cross(axis,Mathf.Abs(axis.y)<0.9f?Vector3.up:Vector3.right).normalized,bitangent=Vector3.Cross(axis,tangent);
                Vector3 hemeCenter=center+axis*0.17f;
                AddGrid(v,n,uv,t,25,13,(x,y)=>{
                    double lat=(y/12.0-0.5)*Math.PI,lon=x/24.0*2*Math.PI;
                    float cx=(float)(Math.Cos(lat)*Math.Cos(lon)),cy=(float)(Math.Cos(lat)*Math.Sin(lon)),cz=(float)Math.Sin(lat);
                    const float a=0.075f,c=0.018f;
                    Vector3 position=hemeCenter+tangent*(cx*a)+bitangent*(cy*a)+axis*(cz*c);
                    Vector3 normal=tangent*(cx/a)+bitangent*(cy/a)+axis*(cz/c);
                    return (position,normal);
                },2);
                AddSphere(v,n,uv,t,hemeCenter+axis*0.012f,0.022f,3,12,8);
            }
            return BuildMesh(name,v,n,uv,t);
        }

        /// <summary>
        /// 赤血球（直径 1、両面がくぼんだ円盤、円盤の面は XY）: 厚みは Evans と Fung（1972）の式 z = ±(R/2)·√(1 − x²)·(C0 + C1·x² + C2·x⁴)、
        /// x = r / R、R = 3.91 µm、C0 = 0.81 µm、C1 = 7.83 µm、C2 = −4.39 µm を直径 7.82 µm で割った値。法線は輪郭の傾きから求めます。
        /// </summary>
        public static Mesh CreateRedBloodCell(string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            const double diameter=7.82,c0=0.81,c1=7.83,c2=-4.39;
            double Half(double x)=>0.5*Math.Sqrt(Math.Max(0,1-x*x))*(c0+c1*x*x+c2*x*x*x*x)/diameter;
            double Slope(double x){
                x=Math.Min(x,0.9995);
                double root=Math.Sqrt(1-x*x),poly=c0+c1*x*x+c2*x*x*x*x;
                double dz=0.5*(-x/root*poly+root*(2*c1*x+4*c2*x*x*x))/diameter;
                return dz/0.5;
            }
            const int radial=40,segments=96;
            AddGrid(v,n,uv,t,segments+1,2*radial+1,(column,row)=>{
                double theta=column/(double)segments*2*Math.PI;
                bool top=row<=radial;
                double x=Math.Sin(Math.PI*0.5*(top?row:2*radial-row)/radial);
                double side=top?1:-1;
                double r=0.5*x,z=side*Half(x),slope=Slope(x);
                var position=new Vector3((float)(r*Math.Cos(theta)),(float)(r*Math.Sin(theta)),(float)z);
                var normal=new Vector3((float)(-slope*Math.Cos(theta)),(float)(-slope*Math.Sin(theta)),(float)side);
                return (position,normal);
            },0);
            return BuildMesh(name,v,n,uv,t);
        }

        /// <summary>
        /// 砂粒（石英の粒）の多面体。長軸 1 の楕円体を、ランダムな向きの平面で削り、角を丸めた形（すべて決定的、seed で形が決まる）。
        /// 半径 r(方向) は、楕円体と各平面までの距離の p ノルムによる滑らかな最小値で、法線は陰関数 |x| − r(x/|x|) の勾配です。
        /// 球の UV と同じ並びの頂点なので、球と同じ三角形の並びです。
        /// UV は CosmicMicroLit の規約（x = 部品の番号、y = 物体の Z 軸のまわりの角速度）で (0, 0) です（砂粒の色は UV を使わない）。
        /// 以前は球の UV（経度・緯度）を入れていたため、頂点関数が緯度 v（0〜1 rad/s）の速さで回し、時間とともに砂粒がねじれて
        /// 折れ重なって見えていました（2026-10-05）。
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
                    vertices[index]=position;normals[index]=gradient.normalized;uvs[index]=Vector2.zero;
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
