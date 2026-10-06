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
        private static void AddGrid(List<Vector3> vertices,List<Vector3> normals,List<Vector2> uvs,List<int> triangles,int columns,int rows,Func<int,int,(Vector3 position,Vector3 normal)> point,float material){
            int start=vertices.Count;
            for(int y=0;y<rows;y++){for(int x=0;x<columns;x++){var p=point(x,y);vertices.Add(p.position);normals.Add(p.normal.normalized);uvs.Add(new Vector2(material,0));}}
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

        /// <summary>球を足します（緯度経度の格子）。</summary>
        private static void AddSphere(List<Vector3> vertices,List<Vector3> normals,List<Vector2> uvs,List<int> triangles,Vector3 center,float radius,float material,int longitude=16,int latitude=10){
            AddGrid(vertices,normals,uvs,triangles,longitude+1,latitude+1,(x,y)=>{
                double lat=((double)y/latitude-0.5)*Math.PI,lon=(double)x/longitude*2*Math.PI;
                var unit=new Vector3((float)(Math.Cos(lat)*Math.Cos(lon)),(float)Math.Sin(lat),(float)(Math.Cos(lat)*Math.Sin(lon)));
                return (center+unit*radius,unit);
            },material);
        }

        /// <summary>
        /// 土星の環の俯瞰用の平らな円環（物体の y = 0 の面、直径 1 の座標: 半径 = 土星の半径の倍数 ÷ 2）。内縁から外縁まで動径を細かく分け
        /// （対数圧縮の写像でなめらかに写るように）、法線は +y。両面描画のシェーダーで使います。
        /// </summary>
        public static Mesh CreateRingDisk(double innerRadii,double outerRadii,int segments,int rings,string name){
            if(segments<8||rings<2||!(outerRadii>innerRadii&&innerRadii>0)){throw new ArgumentException("円環の分割数または半径が不正です。");}
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            for(int r=0;r<=rings;r++){
                double radius=innerRadii+(outerRadii-innerRadii)*r/rings;
                for(int s=0;s<=segments;s++){
                    double a=2*Math.PI*s/segments;
                    v.Add(new Vector3((float)(Math.Cos(a)*radius*0.5),0,(float)(Math.Sin(a)*radius*0.5)));n.Add(Vector3.up);uv.Add(new Vector2((float)r/rings,(float)s/segments));
                }
            }
            int columns=segments+1;
            for(int r=0;r<rings;r++){
                for(int s=0;s<segments;s++){
                    int a=r*columns+s,b=a+1,c=a+columns+1,d=a+columns;
                    t.Add(a);t.Add(d);t.Add(b);t.Add(b);t.Add(d);t.Add(c);
                }
            }
            Mesh mesh=BuildMesh(name,v,n,uv,t);
            float extent=(float)outerRadii;
            mesh.bounds=new Bounds(Vector3.zero,new Vector3(extent,0.01f,extent));
            return mesh;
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

        /// <summary>鉄原子の印の電子が殻の球面の上を回る角速度（rad/s）。shell は内側から 0（K 殻）。内側の殻ほど速くします（図解の演出）。</summary>
        public static float ElectronSpin(int shell)=>1.2f/Mathf.Pow(shell+1,0.75f);

        /// <summary>核子の球（直径 1）。UV は (0, 0)。</summary>
        public static Mesh CreateNucleon(string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            // 陽子の段では画面の高さほどに写るので、輪郭の多角形が 1 画素未満になる分割（経度 96 × 緯度 64）にします。
            AddSphere(v,n,uv,t,Vector3.zero,0.5f,0,96,64);
            return BuildMesh(name,v,n,uv,t);
        }

        /// <summary>
        /// 鉄 56 の原子核の模型（直径 1 = カタログの原子核の直径）: <see cref="CosmicNucleusModel"/> の核子の球のうち、陽子の段の 1 個を除く 55 個。
        /// UV の x が 0 陽子、1 中性子（y は 0）。陽子の段の陽子は陽子の段の物が同じ位置に描きます。
        /// </summary>
        public static Mesh CreateNucleus(string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            double unit=CosmicCatalog.Find("FeNucleus").DiameterMeters;
            float radius=(float)(CosmicNucleusModel.NucleonRadiusMeters/unit);
            for(int i=0;i<CosmicNucleusModel.NucleonCount;i++){
                if(i==CosmicNucleusModel.StageProtonIndex){continue;}
                CosmicVector p=CosmicNucleusModel.Positions[i]*(1.0/unit);
                // 陽子の段では隣の核子も画面いっぱいに近く写るので、輪郭の多角形が見えない分割（経度 64 × 緯度 40。24 × 16 では角ばって見えた）にします。
                AddSphere(v,n,uv,t,new Vector3((float)p.X,(float)p.Y,(float)p.Z),radius,CosmicNucleusModel.IsProton(i)?0:1,64,40);
            }
            return BuildMesh(name,v,n,uv,t);
        }

        /// <summary>
        /// 「印」のメッシュ（CosmicMicroMarks.hlsl の頂点の規約）。1 つの印は 4 頂点の四角形で、点は画面上で一定の画素の大きさ、
        /// 線の区間は画素の幅で、頂点関数が広げます。POSITION（点・回転の軸・区間の始め）、NORMAL（区間の終わり）、
        /// TEXCOORD0（角または (端, 側)、種類、画素の大きさ）、TEXCOORD1（半径・角速度・位相、または半径・角の範囲）、TEXCOORD2（表示の条件）、COLOR（明るさを含む色）。
        /// </summary>
        private sealed class MarksBuilder{
            private readonly List<Vector3> m_Positions=new(),m_Normals=new();
            private readonly List<Vector4> m_Shape=new(),m_Motion=new(),m_Fade=new();
            private readonly List<Color> m_Colors=new();
            private readonly List<int> m_Triangles=new();
            private static readonly Vector2[] s_PointCorners={new(-1,-1),new(1,-1),new(1,1),new(-1,1)};
            private static readonly Vector2[] s_SegmentCorners={new(0,-1),new(1,-1),new(1,1),new(0,1)};

            public void Point(Vector3 position,int kind,float radiusPixels,Vector4 motion,Vector4 fade,Color color)=>this.Quad(position,Vector3.zero,s_PointCorners,kind,radiusPixels,motion,fade,color);
            public void Segment(Vector3 start,Vector3 end,int kind,float widthPixels,Vector4 motion,Vector4 fade,Color color)=>this.Quad(start,end,s_SegmentCorners,kind,widthPixels*0.5f,motion,fade,color);

            private void Quad(Vector3 position,Vector3 normal,Vector2[] corners,int kind,float size,Vector4 motion,Vector4 fade,Color color){
                int first=this.m_Positions.Count;
                foreach(Vector2 corner in corners){
                    this.m_Positions.Add(position);this.m_Normals.Add(normal);
                    this.m_Shape.Add(new Vector4(corner.x,corner.y,kind,size));this.m_Motion.Add(motion);this.m_Fade.Add(fade);this.m_Colors.Add(color);
                }
                this.m_Triangles.AddRange(new[]{first,first+1,first+2,first,first+2,first+3});
            }

            public Mesh Build(string name){
                var mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt32};
                mesh.SetVertices(this.m_Positions);mesh.SetNormals(this.m_Normals);
                mesh.SetUVs(0,this.m_Shape);mesh.SetUVs(1,this.m_Motion);mesh.SetUVs(2,this.m_Fade);mesh.SetColors(this.m_Colors);
                mesh.SetTriangles(this.m_Triangles,0);
                // 点は頂点関数で動き・広がるので、物体（直径 1）を包む箱にします。
                mesh.bounds=new Bounds(Vector3.zero,Vector3.one*1.2f);
                return mesh;
            }
        }

        /// <summary>
        /// 星雲の星のメッシュ（CosmicNebulaStars.hlsl の頂点の規約）: <see cref="CosmicVolumeAtlas.MaxStars"/> 個の四角形。TEXCOORD0 = (角 x, 角 y, 星の番号, 0)。
        /// 星の位置・明るさは実行時に global のテクスチャ（CosmicVolumeAtlas、開発用の星の一覧から作る）から読むので、メッシュは画像のデータを持ちません
        /// （配布物に含めてよい）。頂点の位置は使わないので 0、境界は物体の球（直径 1）を包む箱です。
        /// </summary>
        public static Mesh CreateNebulaStars(string name){
            int quads=CosmicVolumeAtlas.MaxStars;
            var positions=new Vector3[quads*4];
            var shape=new List<Vector4>(quads*4);
            var triangles=new int[quads*6];
            Vector2[] corners={new(-1,-1),new(1,-1),new(1,1),new(-1,1)};
            for(int i=0;i<quads;i++){
                foreach(Vector2 corner in corners){shape.Add(new Vector4(corner.x,corner.y,i,0));}
                int first=i*4,t=i*6;
                triangles[t]=first;triangles[t+1]=first+1;triangles[t+2]=first+2;triangles[t+3]=first;triangles[t+4]=first+2;triangles[t+5]=first+3;
            }
            var mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt32};
            mesh.SetVertices(positions);mesh.SetUVs(0,shape);mesh.SetTriangles(triangles,0);
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one);
            return mesh;
        }

        /// <summary>
        /// 鉄原子の印（直径 1）: K・L・M・N の殻（半径 0.16、0.26、0.36、0.46）に電子 2・8・14・2 個。電子は大きさが測れないので画面上で半径 4 画素の光る点で描き、
        /// 電子ごとに違う軸のまわりを、殻の球面の上で回ります（2026-10-05 のユーザーの指示: 平面ではなく球の中を縦横無尽に。半径はあるべき殻の位置）。
        /// 殻は、中心を通りカメラに向いた平面の円（殻の球の輪郭）を 1.4 画素の線で描きます。原子核（実寸。原子の約 2.7 万分の 1）が 1.5〜3 画素より小さく
        /// 写るときは、中心に光る点を出します（2026-10-05 のユーザーの判断。近づくと原子核の模型が実寸で見える）。
        /// </summary>
        public static Mesh CreateAtomMarks(string name){
            var marks=new MarksBuilder();
            float[] shells={0.16f,0.26f,0.36f,0.46f};
            int[] electrons={2,8,14,2};
            var random=new System.Random(26);
            // 明るさは 1.6 前後まで（HDR の大きな値はブルームで画面の広い範囲をにじませる。3.2 では陽子の段がピンクの雲になった）。
            var electron=new Color(0.7f,1.1f,1.7f,1);
            var shell=new Color(0.45f,0.56f,0.72f,1);
            for(int k=0;k<shells.Length;k++){
                for(int e=0;e<electrons[k];e++){
                    double z=random.NextDouble()*2-1,phi=random.NextDouble()*2*Math.PI,r=Math.Sqrt(1-z*z);
                    var axis=new Vector3((float)(r*Math.Cos(phi)),(float)z,(float)(r*Math.Sin(phi)));
                    float phase=(float)(2*Math.PI*e/electrons[k]+random.NextDouble());
                    marks.Point(axis,1,4f,new Vector4(shells[k],ElectronSpin(k),phase,0),Vector4.zero,electron);
                }
                const int segments=128;
                for(int s=0;s<segments;s++){
                    marks.Segment(Vector3.zero,Vector3.zero,2,1.4f,new Vector4(shells[k],(float)(2*Math.PI*s/segments),(float)(2*Math.PI*(s+1)/segments),0),Vector4.zero,shell);
                }
            }
            float nucleus=(float)(CosmicCatalog.Find("FeNucleus").RadiusMeters/CosmicCatalog.Find("FeAtom").DiameterMeters);
            marks.Point(Vector3.zero,0,4f,Vector4.zero,new Vector4(nucleus,3f,1.5f,0),new Color(1.7f,0.85f,0.5f,1));
            return marks.Build(name);
        }

        /// <summary>
        /// 陽子の印（直径 1）: 3 個のクォーク（アップ 2 個、ダウン 1 個。色荷の赤・緑・青）を画面上で半径 8 画素の光る点で、u = 0 のカメラに向いた三角形に置き、
        /// グルーオンを波打つ 1.6 画素の線で結びます（2026-10-05 のユーザーの判断: 半透明の球と 3 個のクォーク）。陽子の玉の上に重ねて描き、
        /// 陽子が見かけの半径 25〜60 画素より小さい段（原子核の模型の中の 1 個に見えるとき）では出しません。
        /// </summary>
        public static Mesh CreateProtonMarks(string name){
            var marks=new MarksBuilder();
            Quaternion view=Quaternion.Euler((float)CosmicShot.PitchDegrees,(float)CosmicShot.BaseYawDegrees,0);
            Quaternion local=Quaternion.Inverse(CosmicLayout.OrientationOf(CosmicCatalog.Find("Proton")))*view;
            Vector3 right=local*Vector3.right,up=local*Vector3.up,toward=local*Vector3.back;
            var quarks=new Vector3[3];
            for(int i=0;i<3;i++){
                double angle=Math.PI/2+2*Math.PI*i/3;
                quarks[i]=(right*(float)Math.Cos(angle)+up*(float)Math.Sin(angle))*0.2f+toward*0.05f;
            }
            // 明るさはブルームで陽子の玉を覆わない 1.6 前後まで。
            Color[] colors={new Color(1.6f,0.35f,0.3f,1),new Color(0.35f,1.5f,0.45f,1),new Color(0.45f,0.6f,1.7f,1)};
            var gluon=new Color(1.3f,1.0f,0.35f,1);
            for(int i=0;i<3;i++){
                Vector3 a=quarks[i],b=quarks[(i+1)%3];
                Vector3 side=Vector3.Cross(b-a,toward).normalized;
                const int segments=32;
                Vector3 previous=a;
                for(int s=1;s<=segments;s++){
                    float t=(float)s/segments;
                    Vector3 point=Vector3.Lerp(a,b,t)+side*(0.022f*Mathf.Sin(6*Mathf.PI*t)*Mathf.Sin(Mathf.PI*t));
                    marks.Segment(previous,point,3,1.6f,Vector4.zero,Vector4.zero,gluon);
                    previous=point;
                }
            }
            for(int i=0;i<3;i++){marks.Point(quarks[i],0,8f,Vector4.zero,Vector4.zero,colors[i]);}
            return marks.Build(name);
        }

        /// <summary>
        /// 中性子星の磁力線の印（CosmicMicroMarks の種類 4: 磁軸と一緒に回る線の区間）。座標は星の半径 = 1、磁軸 = +Y の磁軸の座標で、頂点関数が
        /// 磁軸の傾きと表示上の自転で回し、材質の _CosmicP0.x 倍して物体の座標にします。双極子の磁力線 r = L sin²θ（θ は磁軸からの角）を、
        /// 磁軸のまわりの <paramref name="azimuths"/> 方向に、表面（r = 1）から表面まで描きます（閉じたループ）。open の L は磁極の近くから外へ出る線で、
        /// 半径 <paramref name="openReach"/> までで止めます。accretion の L は降着円盤の内縁から磁極へ落ちる流れ（暖色の太い線、0 なら無し）。
        /// 実際には見えない磁場を図示する演出です（2026-10-06 のユーザーの判断）。
        /// </summary>
        public static Mesh CreateFieldLines(string name,float[] closed,float[] open,float openReach,int azimuths,float accretion,int accretionAzimuths){
            var marks=new MarksBuilder();
            var line=new Color(0.35f,0.68f,1.15f,1);
            var stream=new Color(1.45f,0.82f,0.42f,1);
            void Loop(float l,float azimuth,float thetaFrom,float thetaTo,int segments,float width,Color color){
                Vector3 previous=Vector3.zero;
                for(int s=0;s<=segments;s++){
                    float theta=Mathf.Lerp(thetaFrom,thetaTo,(float)s/segments);
                    float sin=Mathf.Sin(theta),r=l*sin*sin;
                    var point=new Vector3(r*sin*Mathf.Cos(azimuth),r*Mathf.Cos(theta),r*sin*Mathf.Sin(azimuth));
                    if(s>0){marks.Segment(previous,point,4,width,Vector4.zero,Vector4.zero,color);}
                    previous=point;
                }
            }
            for(int a=0;a<azimuths;a++){
                float azimuth=2*Mathf.PI*a/azimuths;
                foreach(float l in closed){
                    float foot=Mathf.Asin(Mathf.Sqrt(1f/l));
                    Loop(l,azimuth,foot,Mathf.PI-foot,48,1.4f,line);
                }
                foreach(float l in open){
                    float foot=Mathf.Asin(Mathf.Sqrt(1f/l)),reach=Mathf.Asin(Mathf.Sqrt(Mathf.Min(openReach/l,1f)));
                    Loop(l,azimuth,foot,reach,24,1.2f,line*0.8f);
                    Loop(l,azimuth,Mathf.PI-reach,Mathf.PI-foot,24,1.2f,line*0.8f);
                }
            }
            if(accretion>1f){
                float foot=Mathf.Asin(Mathf.Sqrt(1f/accretion));
                for(int a=0;a<accretionAzimuths;a++){
                    Loop(accretion,2*Mathf.PI*(a+0.5f)/accretionAzimuths,foot,Mathf.PI-foot,48,2.2f,stream);
                }
            }
            Mesh mesh=marks.Build(name);
            // 頂点は星の半径の座標（頂点関数で物体の座標へ縮める）なので、境界は物体の座標で線の届く範囲を包む箱にします
            // （物体の半径 0.5 は星の半径 4.5 以上（PSR J0740+6620）、線は星の半径 9 まで = 物体の 1.0 まで包む）。
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one*2.2f);
            return mesh;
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
        /// （EarthToMoon で観測）ため、Mesh の API で写します。位置・法線・全ての UV（元の次元のまま）・頂点の色・接線・添字・境界を写します。
        /// </summary>
        internal static void CopyMesh(Mesh source,Mesh target){
            target.Clear();
            target.name=source.name;target.indexFormat=source.indexFormat;
            target.SetVertices(source.vertices);target.SetNormals(source.normals);
            // UV と頂点の色は、元の次元のまま全て写します（印のメッシュは UV 0〜2 が 4 成分で色を持つ。UV0 の 2 成分だけを写していたときは、
            // 作り直すたびに印の種類と画素の大きさ・動き・色が消え、1 画素の点になっていた）。
            for(int channel=0;channel<8;channel++){
                var attribute=VertexAttribute.TexCoord0+channel;
                if(!source.HasVertexAttribute(attribute)){continue;}
                var uv=new List<Vector4>();source.GetUVs(channel,uv);
                switch(source.GetVertexAttributeDimension(attribute)){
                    case 1:case 2:target.SetUVs(channel,uv.ConvertAll(v=>(Vector2)v));break;
                    case 3:target.SetUVs(channel,uv.ConvertAll(v=>(Vector3)v));break;
                    default:target.SetUVs(channel,uv);break;
                }
            }
            if(source.HasVertexAttribute(VertexAttribute.Color)){target.SetColors(source.colors);}
            if(source.HasVertexAttribute(VertexAttribute.Tangent)){target.SetTangents(source.tangents);}
            target.subMeshCount=source.subMeshCount;
            for(int i=0;i<source.subMeshCount;i++){target.SetIndices(source.GetIndices(i),source.GetTopology(i),i,true,(int)source.GetBaseVertex(i));}
            target.bounds=source.bounds;
            target.UploadMeshData(false);
        }
    }
}
