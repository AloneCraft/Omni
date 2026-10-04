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
        /// ダイの表面の区画を実際の凸の形で載せた板（幅 1 = X、高さ 2 × halfY、厚み thickness、手前が -Z）。blocks は区画（材質の番号 3 SRAM、4 ロジック、
        /// 5 アナログ・電源・演算、6 バス・入出力、7 配線の帯）、ring が真なら縁にシールリング（材質 2）。区画の高さと薄膜の乱数（UV の y）は seed で決まります。
        /// 面の細かい配線の模様と色は <c>CosmicMicroSurface.hlsl</c> の <c>CosmicDieTop</c> が作ります。
        /// </summary>
        private static Mesh CreateFloorplan(string name,float halfY,float thickness,IEnumerable<(float x0,float y0,float x1,float y1,int material)> blocks,bool ring,int seed){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            var random=new System.Random(seed);
            void Box(float cx,float cy,float cz,float hx,float hy,float hz,float material,float tag=0)=>AddBox(v,n,uv,t,new Vector3(cx,cy,cz),new Vector3(hx,hy,hz),material,tag);
            float d=thickness*0.5f;
            Box(0,0,0,0.5f,halfY,d,0);
            if(ring){
                const float w=0.006f,inset=0.012f;
                Box(0,halfY-inset,-d-0.002f,0.5f-inset+w,w,0.002f,2);Box(0,-halfY+inset,-d-0.002f,0.5f-inset+w,w,0.002f,2);
                Box(0.5f-inset,0,-d-0.002f,w,halfY-inset-w,0.002f,2);Box(-0.5f+inset,0,-d-0.002f,w,halfY-inset-w,0.002f,2);
            }
            foreach(var block in blocks){
                float height=block.material==7?0.010f:0.003f+0.004f*(float)random.NextDouble();
                float hx=(block.x1-block.x0)*0.5f-0.003f,hy=(block.y1-block.y0)*0.5f-0.003f;
                if(hx<=0||hy<=0){continue;}
                Box((block.x0+block.x1)*0.5f,(block.y0+block.y1)*0.5f,-d-height*0.5f,hx,hy,height*0.5f,block.material,(float)random.NextDouble());
            }
            return BuildBoxMesh(name,v,n,uv,t,new Bounds(new Vector3(0,0,-0.006f),new Vector3(1,halfY*2,thickness+0.03f)));
        }

        /// <summary>
        /// SRAM の区画（L2 キャッシュの一部、幅 1）: 4 × 4 個の SRAM セルの配列、その間の行を選ぶ回路（中央の縦の帯）と、列の読み出しの回路（配列の間の横の帯）、
        /// 上を通る電源の配線の帯。
        /// </summary>
        public static Mesh CreateSramMacro(string name){
            var blocks=new List<(float,float,float,float,int)>();
            float[] columns={-0.46f,-0.25f,0.04f,0.25f};
            for(int row=0;row<4;row++){
                float y0=-0.46f+row*0.235f,y1=y0+0.19f;
                foreach(float x0 in columns){blocks.Add((x0,y0,x0+0.21f,y1,3));}
                blocks.Add((-0.035f,y0,0.035f,y1,4));
                if(row<3){blocks.Add((-0.46f,y1+0.005f,-0.04f,y1+0.04f,6));blocks.Add((0.04f,y1+0.005f,0.46f,y1+0.04f,6));}
            }
            for(int k=0;k<9;k++){float x=-0.4f+k*0.1f;blocks.Add((x-0.004f,-0.48f,x+0.004f,0.48f,7));}
            return CreateFloorplan(name,0.5f,0.12f,blocks,false,29);
        }

        /// <summary>
        /// CPU コア（Zen 4、L2 キャッシュを含む。幅 1）: L2 キャッシュ（右）、演算器・浮動小数点・ロード／ストア・命令の解読と予測・L1 キャッシュ（左）の区画。
        /// 区画の配置はおおよそで、実際の回路の配置図の再現ではありません。
        /// </summary>
        public static Mesh CreateCore(string name){
            var blocks=new List<(float,float,float,float,int)>{
                (0.22f,-0.48f,0.48f,0.48f,3),(0.16f,-0.48f,0.21f,0.48f,4),
                (-0.48f,0.12f,-0.12f,0.48f,5),(-0.10f,0.12f,0.14f,0.48f,4),
                (-0.10f,-0.12f,0.14f,0.10f,3),(-0.48f,-0.12f,-0.12f,0.10f,6),
                (-0.48f,-0.48f,-0.24f,-0.14f,3),(-0.22f,-0.48f,-0.04f,-0.14f,4),(-0.02f,-0.48f,0.14f,-0.14f,3),
            };
            for(int k=0;k<5;k++){float y=-0.4f+k*0.2f;blocks.Add((-0.48f,y-0.003f,0.14f,y+0.003f,7));}
            return CreateFloorplan(name,0.5f,0.12f,blocks,false,31);
        }

        /// <summary>
        /// CPU チップレット（Zen 4 の CCD、長辺 1、短辺 0.66）: 上下 2 列に 4 個ずつの CPU コア（演算の区画と L2 キャッシュ）、その間の L3 キャッシュの帯、
        /// 左端の入出力（I/O ダイへの接続）、縁のシールリング。配置はおおよそです。
        /// </summary>
        public static Mesh CreateCcd(string name){
            var blocks=new List<(float,float,float,float,int)>();
            for(int c=0;c<4;c++){
                float x0=-0.43f+c*0.225f,x1=x0+0.21f;
                blocks.Add((x0,0.15f,x1,0.30f,4));blocks.Add((x0,0.10f,x1,0.145f,3));
                blocks.Add((x0,-0.30f,x1,-0.15f,4));blocks.Add((x0,-0.145f,x1,-0.10f,3));
                blocks.Add((x0,0.005f,x1,0.095f,3));blocks.Add((x0,-0.095f,x1,-0.005f,3));
            }
            blocks.Add((-0.475f,-0.30f,-0.44f,0.30f,6));
            return CreateFloorplan(name,0.33f,0.14f,blocks,true,37);
        }

        /// <summary>
        /// AMD EPYC 9004 のパッケージ（長辺 1 = 75.4 mm、短辺 0.955 = 72 mm）: 有機基板（材質 0）、中央の I/O ダイ（約 397 mm²）と、その左右に 2 列 × 3 段ずつの
        /// 12 個の CPU チップレット（材質 1、ダイの裏面）、上下の縁のチップコンデンサー（材質 2）。ふた（ヒートスプレッダー）は外した状態です。
        /// </summary>
        public static Mesh CreateEpyc(string name){
            var v=new List<Vector3>();var n=new List<Vector3>();var uv=new List<Vector2>();var t=new List<int>();
            void Box(float cx,float cy,float cz,float hx,float hy,float hz,float material)=>AddBox(v,n,uv,t,new Vector3(cx,cy,cz),new Vector3(hx,hy,hz),material);
            const float halfY=0.4775f,d=0.02f,die=0.004f;
            Box(0,0,0,0.5f,halfY,d,0);
            Box(0,0,-d-die,0.163f,0.107f,die,1);
            foreach(float x in new[]{-0.40f,-0.26f,0.26f,0.40f}){foreach(float y in new[]{-0.3f,0f,0.3f}){Box(x,y,-d-die,0.0458f,0.069f,die,1);}}
            for(int i=0;i<25;i++){
                float x=-0.45f+i*0.0375f;
                Box(x,0.43f,-d-0.003f,0.008f,0.004f,0.003f,2);Box(x,-0.43f,-d-0.003f,0.008f,0.004f,0.003f,2);
            }
            return BuildBoxMesh(name,v,n,uv,t,new Bounds(new Vector3(0,0,-0.004f),new Vector3(1,halfY*2,d*2+0.02f)));
        }

        /// <summary>
        /// 回路の一区画の断面（幅 1、高さ 1、奥行き 0.5）。手前（-Z）が断面で、下から: シリコンの基板、STI、Z 方向に走るフィン、フィンをまたぐゲート（X 方向）、
        /// コンタクト、9 層の銅配線（層が偶数なら Z 方向、奇数なら X 方向。上の層ほど太い）、層の間のビア。すべて箱の組み立てで、
        /// 配線の隙間は絶縁膜の壁（断面より少し奥）が見える。材質の番号は <see cref="CreateFinFet"/> と同じ。
        /// </summary>
        public static Mesh CreateCircuitSlice(string name){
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
