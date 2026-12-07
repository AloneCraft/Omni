using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Asteria{
    /// <summary>
    /// 夜の通りの頂点の面の種類（材質 AsteriaStructure の Kind 3・y = 6。Shaders/Common/AsteriaStructurePass.hlsl の street の分岐が読む）。
    /// UV1.y（Tag）= 1 は発光（UV2.rgb = 放射輝度）、0 は面（UV2.a ≥ 1 なら UV2.rgb = 反射率、UV2.a − 1 = 粗さ。UV2.a = 0 なら材質の色と粗さ）、
    /// −1 はキットのトリムシートの外装（UV0 がシート上の座標。<see cref="AsteriaStreetMeshBuilder"/> ではなく AsteriaMeshKit が書く）、−2 はシート全体の平均（段 0 の建物の箱）。
    /// </summary>
    public readonly struct AsteriaStreetSurface{
        public readonly float Tag;
        public readonly Vector4 Extra;
        private AsteriaStreetSurface(float tag,Vector4 extra){this.Tag=tag;this.Extra=extra;}

        /// <summary>材質の色と粗さのまま（床・箱の壁）。</summary>
        public static readonly AsteriaStreetSurface Plain=new(0f,Vector4.zero);
        /// <summary>塗りの面（反射率 albedo はリニア、粗さ roughness）。</summary>
        public static AsteriaStreetSurface Paint(Vector3 albedo,float roughness)=>new(0f,new Vector4(albedo.x,albedo.y,albedo.z,1f+Mathf.Clamp01(roughness)));
        /// <summary>発光（放射輝度 radiance。線光源と同じ値）。</summary>
        public static AsteriaStreetSurface Emit(Vector3 radiance)=>new(1f,new Vector4(radiance.x,radiance.y,radiance.z,0f));
        /// <summary>トリムシートの外装の Tag（AsteriaMeshKit.Tag に入れる）。</summary>
        public const float TrimTag=-1f;
        /// <summary>トリムシート全体の平均の色と発光（段 0 の建物の箱で、建物の外装の様式が分からないときの代わり。Extra.xy = −1 が「帯を指定しない」の印）。</summary>
        public static readonly AsteriaStreetSurface TrimAverage=new(-2f,new Vector4(-1f,-1f,0f,0f));
        /// <summary>
        /// 段 0 の建物の箱: 壁は外装の壁の帯 wallBand、屋根（上向きの面）は屋根の帯 roofBand（<see cref="AsteriaKitFacade.Band"/>。建物の外装の様式 FacadeStyle.Wall・Roof）の、
        /// シート 1 周ぶんの平均の色と発光。遠景で段 1 の外装（壁の帯・屋根の帯）の平均の明るさと色に揃う（Extra.x = 壁の帯、Extra.y = 屋根の帯）。
        /// 帯が負（様式が分からない）ならシート全体の平均（<see cref="TrimAverage"/>）。
        /// </summary>
        public static AsteriaStreetSurface TrimAverageOf(int wallBand,int roofBand)=>wallBand<0||roofBand<0?TrimAverage:new(-2f,new Vector4(wallBand,roofBand,0f,0f));
    }

    /// <summary>
    /// 夜の通りの実行時のメッシュの組み立て（保存しない。座標は通りの局所 x = 東、y = 上、z = s = 北、m）。
    /// 面は <see cref="MaxEdge"/> 以下に分ける（Radial の写像は頂点ごとなので、長い辺は途中で形がずれる）。三角形の表は法線の側（Unity の約束）。
    /// </summary>
    public sealed class AsteriaStreetMeshBuilder{
        private readonly List<Vector3> positions=new(),normals=new();
        private readonly List<Vector2> uv=new(),part=new();
        private readonly List<Vector4> extra=new(),tangents=new();
        private readonly List<int> triangles=new();

        /// <summary>面の分割の最大の辺の長さ（m）。</summary>
        public float MaxEdge=8f;
        public int VertexCount=>this.positions.Count;
        public int TriangleCount=>this.triangles.Count/3;
        /// <summary>加えた三角形の最も長い辺（m。分割の検査用）。</summary>
        public float LongestEdge{get;private set;}

        public void Clear(){
            this.positions.Clear();this.normals.Clear();this.uv.Clear();this.part.Clear();this.extra.Clear();this.tangents.Clear();this.triangles.Clear();
            this.LongestEdge=0f;
        }

        /// <summary>平らな四角形（a→b→c→d の順に周る）。辺が MaxEdge 以下になるよう格子に分ける。UV0 は a からの長さ（m）。</summary>
        public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 normal,AsteriaStreetSurface surface){
            float lu=Mathf.Max(Vector3.Distance(a,b),Vector3.Distance(d,c)),lv=Mathf.Max(Vector3.Distance(a,d),Vector3.Distance(b,c));
            int nu=Mathf.Max(1,Mathf.CeilToInt(lu/this.MaxEdge-1e-4f)),nv=Mathf.Max(1,Mathf.CeilToInt(lv/this.MaxEdge-1e-4f));
            Vector3 n=normal.normalized;
            Vector3 u=b-a;u=u.sqrMagnitude>1e-12f?u.normalized:Vector3.right;
            var tangent=new Vector4(u.x,u.y,u.z,1f);
            int start=this.positions.Count;
            for(int j=0;j<=nv;j++){
                float fv=(float)j/nv;
                for(int i=0;i<=nu;i++){
                    float fu=(float)i/nu;
                    Vector3 p=Vector3.Lerp(Vector3.Lerp(a,b,fu),Vector3.Lerp(d,c,fu),fv);
                    this.positions.Add(p);this.normals.Add(n);this.uv.Add(new Vector2(fu*lu,fv*lv));
                    this.part.Add(new Vector2(0f,surface.Tag));this.extra.Add(surface.Extra);this.tangents.Add(tangent);
                }
            }
            for(int j=0;j<nv;j++){
                for(int i=0;i<nu;i++){
                    int p00=start+j*(nu+1)+i,p10=p00+1,p01=p00+nu+1,p11=p01+1;
                    this.Triangle(p00,p10,p01,n);
                    this.Triangle(p10,p11,p01,n);
                }
            }
        }

        /// <summary>
        /// 向きのある箱（中心 center、軸 axisX・axisY・axisZ は正規直交、大きさ size はそれぞれの軸の長さ）。
        /// open（軸の符号つきの向き。null なら閉じた 6 面）の外向きの面は作らない（壁や床に接する面）。
        /// </summary>
        public void Box(Vector3 center,Vector3 size,Vector3 axisX,Vector3 axisY,Vector3 axisZ,AsteriaStreetSurface surface,Vector3? open=null){
            Vector3 hx=axisX*(size.x*0.5f),hy=axisY*(size.y*0.5f),hz=axisZ*(size.z*0.5f);
            Vector3 P(int sx,int sy,int sz)=>center+hx*sx+hy*sy+hz*sz;
            void Face(Vector3 n,Vector3 a,Vector3 b,Vector3 c,Vector3 d){
                if(open.HasValue&&Vector3.Dot(n,open.Value)>0.5f){return;}
                this.Quad(a,b,c,d,n,surface);
            }
            Face(axisX,P(1,-1,-1),P(1,-1,1),P(1,1,1),P(1,1,-1));
            Face(-axisX,P(-1,-1,1),P(-1,-1,-1),P(-1,1,-1),P(-1,1,1));
            Face(axisY,P(-1,1,-1),P(1,1,-1),P(1,1,1),P(-1,1,1));
            Face(-axisY,P(-1,-1,1),P(1,-1,1),P(1,-1,-1),P(-1,-1,-1));
            Face(axisZ,P(1,-1,1),P(-1,-1,1),P(-1,1,1),P(1,1,1));
            Face(-axisZ,P(-1,-1,-1),P(1,-1,-1),P(1,1,-1),P(-1,1,-1));
        }

        /// <summary>局所の軸にそろえた箱。</summary>
        public void Box(Vector3 center,Vector3 size,AsteriaStreetSurface surface,Vector3? open=null)=>this.Box(center,size,Vector3.right,Vector3.up,Vector3.forward,surface,open);

        /// <summary>円柱（segments 角形。from から to へ、半径 radius）。caps が true なら両端を閉じる。側面は長さ方向に MaxEdge 以下へ分ける。</summary>
        public void Cylinder(Vector3 from,Vector3 to,float radius,int segments,AsteriaStreetSurface surface,bool caps=true){
            Vector3 axis=to-from;
            float length=axis.magnitude;
            if(length<1e-5f||radius<=0f||segments<3){return;}
            axis/=length;
            Vector3 side=Mathf.Abs(Vector3.Dot(axis,Vector3.up))<0.9f?Vector3.Cross(Vector3.up,axis).normalized:Vector3.Cross(Vector3.right,axis).normalized;
            Vector3 up=Vector3.Cross(axis,side);
            for(int k=0;k<segments;k++){
                float a0=2f*Mathf.PI*k/segments,a1=2f*Mathf.PI*(k+1)/segments;
                Vector3 d0=side*Mathf.Cos(a0)+up*Mathf.Sin(a0),d1=side*Mathf.Cos(a1)+up*Mathf.Sin(a1);
                Vector3 n=(d0+d1).normalized;
                this.Quad(from+d0*radius,from+d1*radius,to+d1*radius,to+d0*radius,n,surface);
            }
            if(!caps){return;}
            foreach((Vector3 c,Vector3 n) in new[]{(from,-axis),(to,axis)}){
                int start=this.positions.Count;
                Vector4 tangent=new Vector4(side.x,side.y,side.z,1f);
                for(int k=0;k<segments;k++){
                    float a=2f*Mathf.PI*k/segments;
                    this.positions.Add(c+(side*Mathf.Cos(a)+up*Mathf.Sin(a))*radius);this.normals.Add(n);this.uv.Add(Vector2.zero);
                    this.part.Add(new Vector2(0f,surface.Tag));this.extra.Add(surface.Extra);this.tangents.Add(tangent);
                }
                for(int k=1;k+1<segments;k++){this.Triangle(start,start+k,start+k+1,n);}
            }
        }

        /// <summary>メッシュにする（実行時のみ・保存しない）。</summary>
        public Mesh ToMesh(string name){
            var mesh=new Mesh{name=name,hideFlags=HideFlags.DontSave,indexFormat=IndexFormat.UInt32};
            mesh.SetVertices(this.positions);
            mesh.SetNormals(this.normals);
            mesh.SetUVs(0,this.uv);
            mesh.SetUVs(1,this.part);
            mesh.SetUVs(2,this.extra);
            mesh.SetTangents(this.tangents);
            mesh.SetTriangles(this.triangles,0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private void Triangle(int a,int b,int c,Vector3 normal){
            Vector3 pa=this.positions[a],pb=this.positions[b],pc=this.positions[c];
            bool front=Vector3.Dot(Vector3.Cross(pb-pa,pc-pa),normal)>=0f;
            if(front){this.triangles.Add(a);this.triangles.Add(b);this.triangles.Add(c);}
            else{this.triangles.Add(a);this.triangles.Add(c);this.triangles.Add(b);}
            float e=Mathf.Max(Vector3.Distance(pa,pb),Mathf.Max(Vector3.Distance(pb,pc),Vector3.Distance(pc,pa)));
            if(e>this.LongestEdge){this.LongestEdge=e;}
        }
    }

    /// <summary>
    /// 層 1 つのメッシュを、少しずつ（Prepare の時間の予算の中で）作る。項目（建物 1 棟・区画の片側の設備など）を順に足し、頂点が <see cref="SoftVertexLimit"/> を超えたら
    /// チャンク（1 つのメッシュ）に切る。メッシュ化（Mesh の作成と転送）は 1 回の <see cref="Step"/> に 1 つまで。
    /// トリムシートの外装の層は AsteriaMeshKit（<see cref="AsteriaKitFacade.AddBox"/>）、ほかは <see cref="AsteriaStreetMeshBuilder"/> に書く。
    /// </summary>
    public sealed class AsteriaStreetLayerBuild{
        /// <summary>チャンクの頂点の上限（計画書の予算）と、項目を足した後にチャンクを切る頂点の数（項目 1 つの頂点の最大は約 2,600 なので、上限を超えない）。</summary>
        public const int MaxChunkVertices=8192,SoftVertexLimit=5500;

        private readonly AsteriaStreetLayer layer;
        private readonly IReadOnlyList<AsteriaStreetItem> items;
        private readonly List<Mesh> chunks=new();
        private AsteriaStreetMeshBuilder builder;
        private AsteriaMeshKit kit;
        private int next;
        private bool pendingFlush;

        public AsteriaStreetLayerBuild(AsteriaStreetLayer layer,IReadOnlyList<AsteriaStreetItem> items){
            this.layer=layer;this.items=items??throw new ArgumentNullException(nameof(items));
        }

        public AsteriaStreetLayer Layer=>this.layer;
        /// <summary>すべての項目を足し、すべてのチャンクをメッシュにした。</summary>
        public bool Done{get;private set;}
        public IReadOnlyList<Mesh> Chunks=>this.chunks;
        public int Triangles{get;private set;}
        public long Bytes{get;private set;}
        /// <summary>チャンクの頂点の最大と、三角形の辺の最も長い値（m。トリムシートの外装は AsteriaMeshKit が分けるので数えない）。</summary>
        public int MaxChunkVertexCount{get;private set;}
        public float LongestEdge{get;private set;}
        public int ItemCount=>this.items.Count;
        public int ItemsDone=>this.next;

        /// <summary>1 つの作業（項目 1 つ・メッシュ化 1 回）にかかった時間の最長（ミリ秒。診断と予算の見積り）。</summary>
        public double MaxItemMilliseconds{get;private set;}
        public double MaxFlushMilliseconds{get;private set;}
        // 次の作業の見積り（ミリ秒）: 観測した時間の最大を、作業ごとに 0.9 倍ずつ緩める（重い項目の後に軽い項目が続けば見積りは下がる）
        private double itemEstimate,flushEstimate;

        /// <summary>
        /// 予算 budget の残り（ミリ秒）の中で進める。作業（項目 1 つ、またはチャンクのメッシュ化 1 回）は、見積りが残りに収まるときだけ始める
        /// （収まらなければ次のフレームへ。ただしフレームの最初の作業は必ず進める: <see cref="AsteriaStreetBudget.MayStart"/>）。メッシュ化した後は戻る。
        /// </summary>
        public void Step(AsteriaStreetBudget budget){
            if(this.Done){return;}
            while(true){
                if(this.pendingFlush||this.next>=this.items.Count){
                    if(this.VertexCount>0){
                        if(!budget.MayStart(this.flushEstimate)){return;}
                        double t0=budget.Used;
                        this.Flush();
                        double cost=budget.Used-t0;
                        this.MaxFlushMilliseconds=Math.Max(this.MaxFlushMilliseconds,cost);
                        this.flushEstimate=Math.Max(cost,this.flushEstimate*0.9);
                        budget.MarkWorked();
                    }
                    this.pendingFlush=false;
                    if(this.next>=this.items.Count&&this.VertexCount==0){this.Done=true;}
                    return;
                }
                if(!budget.MayStart(this.itemEstimate)){return;}
                double s0=budget.Used;
                AsteriaStreetItem item=this.items[this.next++];
                if(item.Trim!=null){
                    this.kit??=new AsteriaMeshKit{MaxEdge=AsteriaStreetLayout.BoxEdge,Tag=AsteriaStreetSurface.TrimTag};
                    item.Trim(this.kit);
                }else{
                    this.builder??=new AsteriaStreetMeshBuilder{MaxEdge=item.MaxEdge>0?item.MaxEdge:AsteriaStreetLayout.BoxEdge};
                    this.builder.MaxEdge=item.MaxEdge>0?item.MaxEdge:AsteriaStreetLayout.BoxEdge;
                    item.Build(this.builder);
                }
                double itemCost=budget.Used-s0;
                this.MaxItemMilliseconds=Math.Max(this.MaxItemMilliseconds,itemCost);
                this.itemEstimate=Math.Max(itemCost,this.itemEstimate*0.9);
                budget.MarkWorked();
                if(this.VertexCount>=SoftVertexLimit){this.pendingFlush=true;}
            }
        }

        /// <summary>全部を一度に作る（段 0 は最初の Tick から描けるよう、通りを置くときに作る）。</summary>
        public void Complete(){
            var unlimited=AsteriaStreetBudget.Unlimited();
            while(!this.Done){this.Step(unlimited);}
        }

        private int VertexCount=>(this.builder?.VertexCount??0)+(this.kit?.VertexCount??0);

        private void Flush(){
            string name="AsteriaStreet_"+this.layer+"_"+this.chunks.Count;
            if(this.kit!=null&&this.kit.VertexCount>0){this.Add(this.kit.Build(name+"t",0));this.kit=null;}
            if(this.builder!=null&&this.builder.VertexCount>0){
                if(this.builder.LongestEdge>this.LongestEdge){this.LongestEdge=this.builder.LongestEdge;}
                this.Add(this.builder.ToMesh(name));this.builder.Clear();
            }
        }

        private void Add(Mesh mesh){
            this.chunks.Add(mesh);
            int tris=(int)(mesh.GetIndexCount(0)/3);
            this.Triangles+=tris;
            this.Bytes+=(long)mesh.vertexCount*(12+12+8+8+16+16)+(long)mesh.GetIndexCount(0)*4;
            if(mesh.vertexCount>this.MaxChunkVertexCount){this.MaxChunkVertexCount=mesh.vertexCount;}
        }

        /// <summary>作ったメッシュを破棄して、最初から作り直せる状態へ戻す（手放すとき。描いていないこと）。</summary>
        public void Discard(){
            foreach(Mesh m in this.chunks){
                if(m==null){continue;}
                if(Application.isPlaying){UnityEngine.Object.Destroy(m);}else{UnityEngine.Object.DestroyImmediate(m);}
            }
            this.chunks.Clear();
            this.builder=null;this.kit=null;this.next=0;this.pendingFlush=false;this.Done=false;
            this.Triangles=0;this.Bytes=0;this.MaxChunkVertexCount=0;this.LongestEdge=0f;
        }
    }

    /// <summary>
    /// 通りの Prepare の時間の予算（1 フレーム 1 つ、通り全体で共有。計画書 E4 の設計の 4）。<see cref="BeginFrame"/> で残りを戻す。
    /// 各層の作成は、作業 1 つ（項目・メッシュ化・GameObject）の見積りが残りに収まるときだけ始める（<see cref="MayStart"/>）。
    /// 収まらない作業は次のフレームへ回すが、フレームの最初の作業だけは必ず始める（進み続ける保証。作業 1 つが予算より重いときは、その作業の分割が要る）。
    /// </summary>
    public sealed class AsteriaStreetBudget{
        private readonly System.Diagnostics.Stopwatch watch=new();
        private double limit;
        private bool unlimited;
        private bool worked;

        public AsteriaStreetBudget(double milliseconds){this.limit=milliseconds;}

        public static AsteriaStreetBudget Unlimited(){var b=new AsteriaStreetBudget(double.PositiveInfinity){unlimited=true};b.watch.Restart();return b;}

        /// <summary>1 フレームの予算（ミリ秒）。</summary>
        public double Limit{get=>this.limit;set=>this.limit=value;}
        /// <summary>このフレームに使った時間（ミリ秒）。</summary>
        public double Used=>this.watch.Elapsed.TotalMilliseconds;
        /// <summary>予算を使い切ったか。</summary>
        public bool Exhausted=>!this.unlimited&&this.Used>=this.limit;
        /// <summary>このフレームに作成の作業を 1 つ以上したか。</summary>
        public bool Worked=>this.worked;

        public void BeginFrame(){this.watch.Restart();this.worked=false;}

        /// <summary>見積り estimateMilliseconds の作業を始めてよいか（残りに収まる、またはこのフレームにまだ作業をしていない）。</summary>
        public bool MayStart(double estimateMilliseconds)=>this.unlimited||!this.worked||this.Used+estimateMilliseconds<=this.limit;

        /// <summary>作業を 1 つしたことを記録する。</summary>
        public void MarkWorked(){this.worked=true;}
    }
}
