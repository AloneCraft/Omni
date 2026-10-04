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

        /// <summary>箱を足します（面ごとに頂点を分けた平らな法線。UV の x が材質の番号、y が tag）。</summary>
        private static void AddBox(List<Vector3> vertices,List<Vector3> normals,List<Vector2> uvs,List<int> triangles,Vector3 center,Vector3 half,float material,float tag=0){
            void Face(Vector3 normal,Vector3 a,Vector3 b,Vector3 c,Vector3 e){
                // a→b→c の幾何法線（Unity の cross）が外向きになる巻き順にします。
                if(Vector3.Dot(Vector3.Cross(b-a,c-a),normal)<0){var t=b;b=e;e=t;}
                int i=vertices.Count;
                vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(e);
                for(int k=0;k<4;k++){normals.Add(normal);uvs.Add(new Vector2(material,tag));}
                triangles.Add(i);triangles.Add(i+1);triangles.Add(i+2);triangles.Add(i);triangles.Add(i+2);triangles.Add(i+3);
            }
            float x=half.x,y=half.y,z=half.z;
            Vector3 p(float sx,float sy,float sz)=>center+new Vector3(sx*x,sy*y,sz*z);
            Face(new Vector3(0,0,-1),p(-1,-1,-1),p(-1,1,-1),p(1,1,-1),p(1,-1,-1));
            Face(new Vector3(0,0,1),p(1,-1,1),p(1,1,1),p(-1,1,1),p(-1,-1,1));
            Face(new Vector3(-1,0,0),p(-1,-1,1),p(-1,1,1),p(-1,1,-1),p(-1,-1,-1));
            Face(new Vector3(1,0,0),p(1,-1,-1),p(1,1,-1),p(1,1,1),p(1,-1,1));
            Face(new Vector3(0,1,0),p(-1,1,-1),p(-1,1,1),p(1,1,1),p(1,1,-1));
            Face(new Vector3(0,-1,0),p(-1,-1,1),p(-1,-1,-1),p(1,-1,-1),p(1,-1,1));
        }

        private static Mesh BuildBoxMesh(string name,List<Vector3> vertices,List<Vector3> normals,List<Vector2> uvs,List<int> triangles,Bounds bounds){
            var mesh=new Mesh{name=name,indexFormat=vertices.Count>65000?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetUVs(0,uvs);mesh.SetTriangles(triangles,0);
            mesh.bounds=bounds;
            return mesh;
        }

        /// <summary>
        /// 集積回路のダイ: シリコンの本体（幅 1、厚み <see cref="CosmicCatalog.SlabThickness"/>、手前が -Z）の上に、実際の凸の形でシールリング（4 本の帯）、
        /// ボンディングパッド（各辺 9 個）、コアの区画（四分木に割った 0.38 → 0.19 → 0.095 の正方形、区画の間は隙間）を載せます。
        /// UV の x が材質の番号（0 シリコン、1 パッド、2 シールリング、3〜6 区画: SRAM・ロジック・アナログ・バス）、y が区画の薄膜の厚みの乱数
        /// （面の細かい配線の模様と色は <c>CosmicMicroSurface.hlsl</c> が作る）。
        /// </summary>
        public static Mesh CreateDie(string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            var random=new System.Random(7);
            void Box(float cx,float cy,float cz,float hx,float hy,float hz,float material,float tag=0)=>AddBox(v,n,uv,t,new Vector3(cx,cy,cz),new Vector3(hx,hy,hz),material,tag);
            float d=(float)CosmicCatalog.SlabThickness*0.5f;
            Box(0,0,0,0.5f,0.5f,d,0);
            const float ringCenter=0.4735f,ringHalf=0.0115f;
            Box(0,ringCenter,-d-0.003f,ringCenter+ringHalf,ringHalf,0.003f,2);Box(0,-ringCenter,-d-0.003f,ringCenter+ringHalf,ringHalf,0.003f,2);
            Box(ringCenter,0,-d-0.003f,ringHalf,ringCenter-ringHalf,0.003f,2);Box(-ringCenter,0,-d-0.003f,ringHalf,ringCenter-ringHalf,0.003f,2);
            for(int slot=-4;slot<=4;slot++){
                float c=slot*0.075f;
                Box(0.4235f,c,-d-0.005f,0.027f,0.027f,0.005f,1);Box(-0.4235f,c,-d-0.005f,0.027f,0.027f,0.005f,1);
                Box(c,0.4235f,-d-0.005f,0.027f,0.027f,0.005f,1);Box(c,-0.4235f,-d-0.005f,0.027f,0.027f,0.005f,1);
            }
            void Block(float cx,float cy,float size,int level){
                float stop=level==0?0.25f:level==1?0.4f:1f;
                if(level>=2||random.NextDouble()<stop){
                    int type=random.Next(4);float film=(float)random.NextDouble();float height=0.004f+0.006f*(float)random.NextDouble();
                    float half=size*0.5f-0.003f;
                    Box(cx,cy,-d-height*0.5f,half,half,height*0.5f,3+type,film);
                    return;
                }
                float q=size*0.25f;
                Block(cx-q,cy-q,size*0.5f,level+1);Block(cx+q,cy-q,size*0.5f,level+1);Block(cx-q,cy+q,size*0.5f,level+1);Block(cx+q,cy+q,size*0.5f,level+1);
            }
            foreach(float gx in new[]{-0.19f,0.19f}){foreach(float gy in new[]{-0.19f,0.19f}){Block(gx,gy,0.38f,0);}}
            return BuildBoxMesh(name,v,n,uv,t,new Bounds(new Vector3(0,0,-0.008f),new Vector3(1,1,d*2+0.03f)));
        }

        /// <summary>
        /// チップの断面（幅 1、高さ 1、奥行き 0.5）。手前（-Z）が断面で、下から: シリコンの基板、STI、Z 方向に走るフィン、フィンをまたぐゲート（X 方向）、
        /// コンタクト、9 層の銅配線（層が偶数なら Z 方向、奇数なら X 方向。上の層ほど太い）、層の間のビア。すべて箱の組み立てで、
        /// 配線の隙間は絶縁膜の壁（断面より少し奥）が見える。材質の番号は <see cref="CreateFinFet"/> と同じ。
        /// </summary>
        public static Mesh CreateChipTile(string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            var random=new System.Random(5);
            void Box(float cx,float cy,float cz,float hx,float hy,float hz,float material)=>AddBox(v,n,uv,t,new Vector3(cx,cy,cz),new Vector3(hx,hy,hz),material);
            float Rand()=>(float)random.NextDouble();
            Box(0,-0.37f,0,0.5f,0.13f,0.25f,10);
            Box(0,-0.205f,0,0.5f,0.035f,0.25f,2);
            for(int f=0;f<14;f++){Box(-0.46f+f*0.0708f,-0.18f,0,0.007f,0.06f,0.25f,0);}
            // 配線の層（偶数層 = Z 方向、奇数層 = X 方向）。
            const float metalStart=-0.06f,layerHeight=0.0622f;
            float[] wireLow=new float[9],wireHalf=new float[9];
            for(int k=0;k<9;k++){wireHalf[k]=0.011f+0.0025f*k;wireLow[k]=metalStart+k*layerHeight+0.008f;}
            // 絶縁膜の壁: 断面より少し奥から、最上層の配線の中ほどまで。
            float wallTop=wireLow[8]+wireHalf[8];
            Box(0,(-0.17f+wallTop)*0.5f,0.03f,0.5f,(wallTop+0.17f)*0.5f,0.22f,9);
            float[] rows={-0.222f,-0.1f,0.02f,0.14f};
            foreach(float zr in rows){
                float x=-0.5f+Rand()*0.04f;
                while(x<0.47f){
                    float len=Mathf.Min(0.10f+Rand()*0.2f,0.5f-x);
                    Box(x+len*0.5f,-0.11f,zr,len*0.5f,0.03f,0.022f,1);
                    Box(x+len*0.5f,-0.075f,zr,len*0.5f,0.008f,0.022f,6);
                    float gap=0.03f+Rand()*0.04f;
                    Box(x+len+gap*0.5f,-0.075f,zr,0.007f,0.05f,0.012f,4);
                    x+=len+gap;
                }
            }
            float[] bandRows={-0.215f,-0.095f,0.03f,0.155f};
            for(int k=0;k<9;k++){
                float centerY=wireLow[k]+wireHalf[k];
                float material=k%2==0?5:8;
                if(k%2==0){
                    float pitch=0.05f-0.0015f*k;
                    int count=(int)(1f/pitch);
                    for(int i=0;i<count;i++){
                        if(Rand()<0.12f){continue;}
                        Box(-0.5f+(i+0.5f)*pitch,centerY,0,pitch*0.3f,wireHalf[k],0.25f,material);
                    }
                }else{
                    foreach(float zr in bandRows){
                        float x=-0.5f+Rand()*0.05f;
                        while(x<0.48f){
                            float len=Mathf.Min(0.08f+Rand()*0.22f,0.5f-x);
                            Box(x+len*0.5f,centerY,zr,len*0.5f,wireHalf[k],0.018f+0.001f*k,material);
                            x+=len+0.025f+Rand()*0.04f;
                        }
                    }
                }
                if(k<8){
                    float yLow=wireLow[k]+2*wireHalf[k],yHigh=wireLow[k+1]+0.002f;
                    for(int i=0;i<14;i++){
                        float z=i<5?bandRows[0]:-0.25f+Rand()*0.5f;
                        Box(-0.46f+Rand()*0.92f,(yLow+yHigh)*0.5f,z,0.0065f,(yHigh-yLow)*0.5f,0.0065f,7);
                    }
                }
            }
            return BuildBoxMesh(name,v,n,uv,t,new Bounds(Vector3.zero,new Vector3(1,1.02f,0.5f)));
        }

        /// <summary>
        /// FinFET（フィン型トランジスター）: 絶縁膜の基板の上に、X 方向に走る 3 本のシリコンのフィン、両端のソース・ドレイン（エピタキシャル）、
        /// フィンをまたぐゲート（金属、窒化膜のキャップ、両脇のスペーサー）、ソース・ドレインとゲートの接点（タングステン）と最下層の銅配線。
        /// 幅（X）が 1。Y が上、手前（カメラ側）が -Z。UV の x が材質の番号（0 シリコンのフィン、1 ゲート、2 STI、3 ソース・ドレイン、4 コンタクト、5 配線（青）、
        /// 6 酸化膜（橙）、7 ビア、8 配線（紫）、9 絶縁膜、10 基板。色は SEM の疑似カラーの慣習、CosmicMicroSurface.hlsl 参照）。
        /// </summary>
        public static Mesh CreateFinFet(string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            void Box(float cx,float cy,float cz,float hx,float hy,float hz,float material)=>AddBox(v,n,uv,t,new Vector3(cx,cy,cz),new Vector3(hx,hy,hz),material);
            Box(0,-0.28f,0,0.5f,0.07f,0.38f,2);
            foreach(float fz in new[]{-0.2f,0f,0.2f}){Box(0,-0.1f,fz,0.5f,0.11f,0.035f,0);}
            Box(-0.39f,-0.1f,0,0.11f,0.13f,0.27f,3);Box(0.39f,-0.1f,0,0.11f,0.13f,0.27f,3);
            Box(0,-0.045f,0,0.1f,0.165f,0.3f,1);Box(0,0.13f,0,0.1f,0.03f,0.3f,6);
            Box(-0.115f,-0.03f,0,0.015f,0.15f,0.3f,6);Box(0.115f,-0.03f,0,0.015f,0.15f,0.3f,6);
            Box(-0.39f,0.1f,0,0.05f,0.1f,0.05f,4);Box(0.39f,0.1f,0,0.05f,0.1f,0.05f,4);
            Box(-0.39f,0.215f,0,0.07f,0.02f,0.2f,5);Box(0.39f,0.215f,0,0.07f,0.02f,0.2f,5);
            Box(0,0.22f,0.24f,0.04f,0.07f,0.04f,4);Box(0,0.3f,0.24f,0.1f,0.02f,0.05f,5);
            return BuildBoxMesh(name,v,n,uv,t,new Bounds(new Vector3(0,-0.015f,0),new Vector3(1,0.67f,0.76f)));
        }

        /// <summary>
        /// SRAM セルの配列: 絶縁膜の板（XY の面、手前が -Z）の上に、6 列 × 8 行のセル。各セルにフィン 4 本（X 方向）、ゲート 4 本（Y 方向）、接点 6 個、
        /// 全体にビット線（銅、Y 方向）が通る。突起は手前（-Z）へ。材質の番号は <see cref="CreateFinFet"/> と同じ。
        /// </summary>
        public static Mesh CreateSram(string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            void Box(float cx,float cy,float cz,float hx,float hy,float hz,float material)=>AddBox(v,n,uv,t,new Vector3(cx,cy,cz),new Vector3(hx,hy,hz),material);
            const int columns=6,rows=8;
            float cellX=1f/columns,cellY=1f/rows;
            Box(0,0,0.03f,0.5f,0.5f,0.03f,2);
            for(int cy=0;cy<rows;cy++){
                for(int cx=0;cx<columns;cx++){
                    float x0=-0.5f+(cx+0.5f)*cellX,y0=-0.5f+(cy+0.5f)*cellY;
                    foreach(float fy in new[]{-0.33f,-0.12f,0.12f,0.33f}){Box(x0,y0+fy*cellY,-0.01f,cellX*0.45f,cellY*0.04f,0.02f,0);}
                    foreach(float gx in new[]{-0.3f,-0.1f,0.1f,0.3f}){Box(x0+gx*cellX,y0,-0.035f,cellX*0.035f,cellY*0.46f,0.02f,1);}
                    foreach(float gx in new[]{-0.4f,0.0f,0.4f}){foreach(float fy in new[]{-0.22f,0.22f}){Box(x0+gx*cellX,y0+fy*cellY,-0.05f,cellX*0.03f,cellY*0.03f,0.02f,4);}}
                }
            }
            for(int cx=0;cx<=columns;cx++){Box(-0.5f+cx*cellX,0,-0.09f,cellX*0.05f,0.5f,0.02f,5);}
            // 上の層: 行の境目にワード線（紫、X 方向）と、ビット線との交点のビア（ティール）。
            for(int cy=0;cy<=rows;cy++){
                float y0=-0.5f+cy*cellY;
                Box(0,y0,-0.15f,0.5f,cellY*0.05f,0.02f,8);
                for(int cx=0;cx<=columns;cx++){Box(-0.5f+cx*cellX,y0,-0.12f,cellX*0.04f,cellY*0.04f,0.025f,7);}
            }
            return BuildBoxMesh(name,v,n,uv,t,new Bounds(new Vector3(0,0,-0.03f),new Vector3(1,1,0.2f)));
        }

        /// <summary>
        /// C60 フラーレン: 切頂二十面体の 60 頂点に原子の球、90 本の辺に結合の円柱（サッカーボールと同じ形）。幅 1 の中に収まります。
        /// 頂点は (0, ±1, ±3φ)、(±1, ±(2+φ), ±2φ)、(±φ, ±2, ±(2φ+1)) の偶置換（巡回置換）で、辺の長さは 2。
        /// UV の x は材質の番号（0 = 原子、1 = 結合）です。
        /// </summary>
        public static Mesh CreateFullerene(string name){
            double phi=(1+Math.Sqrt(5))/2;
            var points=new List<Vector3>();
            void AddPoint(double a,double b,double c){
                var p=new Vector3((float)a,(float)b,(float)c);
                foreach(Vector3 q in points){if((q-p).sqrMagnitude<1e-6f){return;}}
                points.Add(p);
            }
            void AddSigned(double a,double b,double c){
                foreach(int sa in new[]{-1,1}){foreach(int sb in new[]{-1,1}){foreach(int sc in new[]{-1,1}){
                    double x=a*sa,y=b*sb,z=c*sc;
                    AddPoint(x,y,z);AddPoint(y,z,x);AddPoint(z,x,y);
                }}}
            }
            AddSigned(0,1,3*phi);AddSigned(1,2+phi,2*phi);AddSigned(phi,2,2*phi+1);
            if(points.Count!=60){throw new InvalidOperationException("C60 の頂点数が 60 ではありません: "+points.Count);}
            float radius=0.40f/points[0].magnitude;
            for(int k=0;k<points.Count;k++){points[k]*=radius;}
            const float atomRadius=0.065f,bondRadius=0.022f;
            var vertices=new List<Vector3>();var normals=new List<Vector3>();var uvs=new List<Vector2>();var triangles=new List<int>();
            const int lon=16,lat=10;
            foreach(Vector3 center in points){
                int baseIndex=vertices.Count;
                for(int y=0;y<=lat;y++){
                    double latitude=((double)y/lat-0.5)*Math.PI;
                    for(int x=0;x<=lon;x++){
                        double longitude=(double)x/lon*2*Math.PI;
                        var unit=new Vector3((float)(Math.Cos(latitude)*Math.Cos(longitude)),(float)Math.Sin(latitude),(float)(Math.Cos(latitude)*Math.Sin(longitude)));
                        vertices.Add(center+unit*atomRadius);normals.Add(unit);uvs.Add(new Vector2(0,0));
                    }
                }
                for(int y=0;y<lat;y++){for(int x=0;x<lon;x++){
                    int current=baseIndex+y*(lon+1)+x,next=current+lon+1;
                    triangles.Add(current);triangles.Add(next);triangles.Add(current+1);
                    triangles.Add(current+1);triangles.Add(next);triangles.Add(next+1);
                }}
            }
            float edge=2*radius;
            const int sides=8;
            for(int a=0;a<points.Count;a++){for(int b=a+1;b<points.Count;b++){
                if(Mathf.Abs((points[a]-points[b]).magnitude-edge)>edge*0.01f){continue;}
                Vector3 axis=(points[b]-points[a]).normalized;
                Vector3 helper=Mathf.Abs(axis.y)<0.9f?Vector3.up:Vector3.right;
                Vector3 u=Vector3.Cross(axis,helper).normalized,v=Vector3.Cross(axis,u);
                int baseIndex=vertices.Count;
                for(int ring=0;ring<2;ring++){
                    Vector3 origin=ring==0?points[a]:points[b];
                    for(int s=0;s<=sides;s++){
                        double angle=(double)s/sides*2*Math.PI;
                        Vector3 normal=u*(float)Math.Cos(angle)+v*(float)Math.Sin(angle);
                        vertices.Add(origin+normal*bondRadius);normals.Add(normal);uvs.Add(new Vector2(1,0));
                    }
                }
                for(int s=0;s<sides;s++){
                    int i0=baseIndex+s,i1=baseIndex+s+1,j0=i0+sides+1,j1=i1+sides+1;
                    // 外向きの巻き（Unity の cross が外向き）になるよう、向きを検査して決めます。
                    Vector3 outward=normals[i0];
                    if(Vector3.Dot(Vector3.Cross(vertices[j0]-vertices[i0],vertices[i1]-vertices[i0]),outward)>=0){
                        triangles.Add(i0);triangles.Add(j0);triangles.Add(i1);triangles.Add(i1);triangles.Add(j0);triangles.Add(j1);
                    }else{
                        triangles.Add(i0);triangles.Add(i1);triangles.Add(j0);triangles.Add(i1);triangles.Add(j1);triangles.Add(j0);
                    }
                }
            }}
            var mesh=new Mesh{name=name,indexFormat=vertices.Count>65000?IndexFormat.UInt32:IndexFormat.UInt16};
            mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetUVs(0,uvs);mesh.SetTriangles(triangles,0);
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one);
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
