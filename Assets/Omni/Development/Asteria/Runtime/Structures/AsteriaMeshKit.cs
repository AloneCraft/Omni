using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>構造物の部位（頂点の UV1.x に入れ、AsteriaStructure シェーダーが見た目を変える）。</summary>
    public enum AsteriaPart{
        /// <summary>壁面（明るい石と金属のパネル、夜は窓の灯り）。</summary>
        Structure=0,
        /// <summary>縦の稜線・支え（暗い金属）。</summary>
        Dark=1,
        /// <summary>段の縁・尖塔の先（金。夜は灯る）。</summary>
        Gold=2,
        /// <summary>床・広場の壁・大通り（明るい舗装）。</summary>
        Light=3,
        /// <summary>垂れ幕（布と文字）。</summary>
        Banner=4,
        /// <summary>都市の公園・回廊（銀緑）。</summary>
        Park=5,
        /// <summary>都市の運河（深い青の水面）。</summary>
        Water=6,
        /// <summary>地面の岩（Tag が石の色調 0..1。粗い灰褐色）。</summary>
        Rock=7,
        /// <summary>地面の遺跡（Tag が風化の度合い 0..1。砂色の石材と目地）。</summary>
        Ruin=8,
        // 9・10 はスウォームの集光板（AsteriaSwarmModel が UV1.x に直接入れる）。
        /// <summary>着陸艇の船体（白いセラミックのパネル）。</summary>
        LanderHull=11,
        /// <summary>着陸艇の窓（暗いガラス。空を映す）。</summary>
        LanderGlass=12,
        /// <summary>着陸艇の脚・ノズル・姿勢制御の装置（暗い金属）。</summary>
        LanderDark=13,
        /// <summary>着陸艇の機首の耐熱材（大気突入で赤く光る。光り方は _AsteriaLanderGlow.x）。</summary>
        LanderHeat=14,
        /// <summary>着陸艇の噴射（発光だけ。強さは _AsteriaLanderGlow.y。UV0.y が噴射の根元からの長さ m）。</summary>
        LanderPlume=15,
    }

    /// <summary>
    /// 名所などの構造物の実行時のメッシュを組み立てます（保存しない）。座標はメートルで、局所座標の X = 東、Y = 上、Z = 北。
    /// 形の語彙（面取りした角柱、箱、三角の支え、同心円の壁、押し出し）は設計図のスクリプト（仕様/Asteria/blender/sheetlib.py）と同じです。
    /// 面は MaxEdge 以下に分割します（Radial の対数圧縮は頂点ごとなので、長い辺は途中で形がずれる）。
    /// UV0 は面の上の長さ（m）、UV1.x は部位（AsteriaPart）、UV1.y は付加の値（Tag）。三角形の表は外向きの法線から決めます（Unity の約束）。
    /// UV2 は都市の建物の壁の値（足元からの高さ m、路地の狭さ、建物の種、灯りの色温度の寄せ）。ほかの形は 0 です（暗くせず、ばらつきなし）。
    /// </summary>
    public sealed class AsteriaMeshKit{
        private readonly List<Vector3> vertices=new();
        private readonly List<Vector3> normals=new();
        private readonly List<Vector2> uvs=new();
        private readonly List<Vector2> parts=new();
        private readonly List<Vector4> extras=new();
        // 接線（xyz は UV0.x（長さ方向）の向き、w は UV0.y（幅方向）への符号）。機械の表面の法線に使う（Asteria の構造シェーダーの TANGENT）。
        private readonly List<Vector4> tangents=new();
        private readonly List<int> triangles=new();

        /// <summary>面の分割の最大の辺の長さ（m）。</summary>
        public float MaxEdge=200;
        /// <summary>これから加える頂点の UV1.y（部位の付加の値。使い方は材質の種類ごとに決める）。</summary>
        public float Tag;
        /// <summary>
        /// これから加える頂点の UV2: (頂点の y − OcclusionGround, Occlusion, Seed, Warmth)。Occlusion は地面近くの暗さの強さ（路地が狭いほど 1、0 なら暗くしない）、
        /// Seed は建物の種 [0, 1)（窓の灯りのばらつき）、Warmth は窓の灯りの色温度の寄せ（0 = 2700 K、1 = 5000 K）。
        /// </summary>
        public float Occlusion,OcclusionGround,Seed,Warmth;
        /// <summary>null でなければ、これから加える頂点の UV0 を（面の上の長さでなく）この値にする（部材ごとに模様の位相を揃えたいとき）。</summary>
        public Vector2? UvOverride;
        public int VertexCount=>this.vertices.Count;

        /// <summary>
        /// 平らな四角形（a→b→c→d の順に周る）を、辺が MaxEdge 以下になるよう格子に分けて加えます。outward は面の外向き。
        /// UV0 は a からの長さ（u = a→b の向き、v = a→d の向き）。
        /// </summary>
        public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 outward,AsteriaPart part){
            float lu=Mathf.Max(Vector3.Distance(a,b),Vector3.Distance(d,c)),lv=Mathf.Max(Vector3.Distance(a,d),Vector3.Distance(b,c));
            int nu=Mathf.Max(1,Mathf.CeilToInt(lu/this.MaxEdge)),nv=Mathf.Max(1,Mathf.CeilToInt(lv/this.MaxEdge));
            Vector3 normal=outward.normalized;
            // 接線は UV0.x の向き（a→b）。符号は、接線と法線の外積が UV0.y の向き（a→d）と同じなら +1（機械の法線の向きに使う）
            Vector3 uDirection=b-a;
            uDirection=uDirection.sqrMagnitude>1e-12f?uDirection.normalized:Vector3.right;
            float tangentSign=Vector3.Dot(Vector3.Cross(normal,uDirection),d-a)>=0f?1f:-1f;
            Vector4 tangent=new Vector4(uDirection.x,uDirection.y,uDirection.z,tangentSign);
            int start=this.vertices.Count;
            for(int j=0;j<=nv;j++){
                float fv=(float)j/nv;
                for(int i=0;i<=nu;i++){
                    float fu=(float)i/nu;
                    Vector3 p=Vector3.Lerp(Vector3.Lerp(a,b,fu),Vector3.Lerp(d,c,fu),fv);
                    this.Add(p,normal,new Vector2(fu*lu,fv*lv),part,tangent);
                }
            }
            for(int j=0;j<nv;j++){
                for(int i=0;i<nu;i++){
                    int p00=start+j*(nu+1)+i,p10=p00+1,p01=p00+nu+1,p11=p01+1;
                    this.Triangle(p00,p10,p01,normal);
                    this.Triangle(p10,p11,p01,normal);
                }
            }
        }

        /// <summary>
        /// <see cref="Quad"/> と同じ分割で、頂点の UV0 を 4 隅の UV の双線形補間にした四角形（キットのトリムシートの外装用。UV は面の上の長さではなく、シート上の座標）。
        /// uvA・uvB・uvC・uvD は a・b・c・d の UV0。
        /// </summary>
        public void QuadUv(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector2 uvA,Vector2 uvB,Vector2 uvC,Vector2 uvD,Vector3 outward,AsteriaPart part){
            float lu=Mathf.Max(Vector3.Distance(a,b),Vector3.Distance(d,c)),lv=Mathf.Max(Vector3.Distance(a,d),Vector3.Distance(b,c));
            int nu=Mathf.Max(1,Mathf.CeilToInt(lu/this.MaxEdge)),nv=Mathf.Max(1,Mathf.CeilToInt(lv/this.MaxEdge));
            Vector3 normal=outward.normalized;
            Vector3 uDirection=b-a;
            uDirection=uDirection.sqrMagnitude>1e-12f?uDirection.normalized:Vector3.right;
            float tangentSign=Vector3.Dot(Vector3.Cross(normal,uDirection),d-a)>=0f?1f:-1f;
            Vector4 tangent=new Vector4(uDirection.x,uDirection.y,uDirection.z,tangentSign);
            int start=this.vertices.Count;
            Vector2 saved=Vector2.zero;
            bool hadOverride=this.UvOverride.HasValue;
            if(hadOverride){saved=this.UvOverride.Value;}
            try{
                for(int j=0;j<=nv;j++){
                    float fv=(float)j/nv;
                    for(int i=0;i<=nu;i++){
                        float fu=(float)i/nu;
                        Vector3 p=Vector3.Lerp(Vector3.Lerp(a,b,fu),Vector3.Lerp(d,c,fu),fv);
                        this.UvOverride=Vector2.Lerp(Vector2.Lerp(uvA,uvB,fu),Vector2.Lerp(uvD,uvC,fu),fv);
                        this.Add(p,normal,Vector2.zero,part,tangent);
                    }
                }
            }finally{this.UvOverride=hadOverride?saved:(Vector2?)null;}
            for(int j=0;j<nv;j++){
                for(int i=0;i<nu;i++){
                    int p00=start+j*(nu+1)+i,p10=p00+1,p01=p00+nu+1,p11=p01+1;
                    this.Triangle(p00,p10,p01,normal);
                    this.Triangle(p10,p11,p01,normal);
                }
            }
        }

        /// <summary>凸な多角形の蓋（ring は周回順）。中心へ向かう同心の輪に分けて、辺を MaxEdge 以下にします。</summary>
        public void Cap(IReadOnlyList<Vector3> ring,Vector3 outward,AsteriaPart part){
            Vector3 center=Vector3.zero;
            foreach(Vector3 p in ring){center+=p;}
            center/=ring.Count;
            float radius=0;
            foreach(Vector3 p in ring){radius=Mathf.Max(radius,Vector3.Distance(p,center));}
            int steps=Mathf.Max(1,Mathf.CeilToInt(radius/this.MaxEdge));
            for(int s=0;s<steps;s++){
                float t0=(float)s/steps,t1=(float)(s+1)/steps;
                for(int k=0;k<ring.Count;k++){
                    Vector3 a=Vector3.Lerp(ring[k],center,t0),b=Vector3.Lerp(ring[(k+1)%ring.Count],center,t0);
                    Vector3 c=Vector3.Lerp(ring[(k+1)%ring.Count],center,t1),d=Vector3.Lerp(ring[k],center,t1);
                    if(s==steps-1){this.Polygon(new[]{a,b,c},outward,part);}
                    else{this.Quad(a,b,c,d,outward,part);}
                }
            }
        }

        /// <summary>小さな三角形（分割しない）。</summary>
        public void Polygon(IReadOnlyList<Vector3> points,Vector3 outward,AsteriaPart part){
            Vector3 normal=outward.normalized;
            int start=this.vertices.Count;
            Vector3 along=points.Count>1?points[1]-points[0]:Vector3.zero;
            Vector4 tangent=along.sqrMagnitude>1e-12f?new Vector4(along.normalized.x,along.normalized.y,along.normalized.z,1f):new Vector4(1f,0f,0f,1f);
            foreach(Vector3 p in points){this.Add(p,normal,new Vector2(p.x+p.z,p.y),part,tangent);}
            for(int k=1;k+1<points.Count;k++){this.Triangle(start,start+k,start+k+1,normal);}
        }

        /// <summary>同じ点数の 2 つの輪（周回順）を側面で結び、必要なら両端を蓋で閉じます。外向きは輪の中心から離れる向き。</summary>
        public void Loft(IReadOnlyList<Vector3> bottom,IReadOnlyList<Vector3> top,AsteriaPart part,bool capBottom=true,bool capTop=true){
            if(bottom.Count!=top.Count){throw new ArgumentException("輪の点の数が違います。");}
            Vector3 center=Vector3.zero;
            foreach(Vector3 p in bottom){center+=p;}
            foreach(Vector3 p in top){center+=p;}
            center/=bottom.Count+top.Count;
            int n=bottom.Count;
            for(int k=0;k<n;k++){
                Vector3 a=bottom[k],b=bottom[(k+1)%n],c=top[(k+1)%n],d=top[k];
                Vector3 mid=(a+b+c+d)*0.25f;
                Vector3 normal=Vector3.Cross(b-a,d-a);
                if(Vector3.Dot(normal,mid-center)<0){normal=-normal;}
                if(normal.sqrMagnitude<1e-12f){continue;}
                this.Quad(a,b,c,d,normal,part);
            }
            Vector3 axis=Average(top)-Average(bottom);
            if(capBottom){this.Cap(bottom,-axis,part);}
            if(capTop){this.Cap(top,axis,part);}
        }

        /// <summary>
        /// 底面の大きさ size0（x, z）から上面 size1 へ細る角柱（設計図の frustum）。chamfer は角の面取りの割合（0〜0.45、0 で四角）。
        /// </summary>
        public void Frustum(Vector2 centerXZ,float y0,float y1,Vector2 size0,Vector2 size1,AsteriaPart part,float chamfer=0){
            this.Loft(Ring(centerXZ,y0,size0,chamfer),Ring(centerXZ,y1,size1,chamfer),part);
        }

        /// <summary>中心と大きさの箱。</summary>
        public void Box(Vector3 center,Vector3 size,AsteriaPart part){
            float h=size.y*0.5f;
            this.Frustum(new Vector2(center.x,center.z),center.y-h,center.y+h,new Vector2(size.x,size.z),new Vector2(size.x,size.z),part);
        }

        /// <summary>地面に立つ箱（側面は sidePart、上面は topPart、底面は作らない）。中心と大きさは局所座標の軸にそろえます。</summary>
        public void Block(Vector3 center,Vector3 size,AsteriaPart sidePart,AsteriaPart topPart){
            Vector3 h=size*0.5f;
            var p000=center+new Vector3(-h.x,-h.y,-h.z);var p100=center+new Vector3(h.x,-h.y,-h.z);
            var p110=center+new Vector3(h.x,-h.y,h.z);var p010=center+new Vector3(-h.x,-h.y,h.z);
            var p001=center+new Vector3(-h.x,h.y,-h.z);var p101=center+new Vector3(h.x,h.y,-h.z);
            var p111=center+new Vector3(h.x,h.y,h.z);var p011=center+new Vector3(-h.x,h.y,h.z);
            this.Quad(p000,p100,p101,p001,Vector3.back,sidePart);
            this.Quad(p100,p110,p111,p101,Vector3.right,sidePart);
            this.Quad(p110,p010,p011,p111,Vector3.forward,sidePart);
            this.Quad(p010,p000,p001,p011,Vector3.left,sidePart);
            this.Quad(p001,p101,p111,p011,Vector3.up,topPart);
        }

        /// <summary>
        /// 局所座標の軸にそろえた箱から、外向きが open の向きの面だけを除いたもの（5 面）。基材の表面に貼る部材の、基材に接する面を作らないために使う
        /// （Box は両端の蓋を同心の輪で細かく分けるので、長い部材では三角形が何倍にもなる）。open は ±X・±Y・±Z のいずれか。
        /// </summary>
        public void Beam(Vector3 center,Vector3 size,Vector3 open,AsteriaPart part){
            Vector3 h=size*0.5f;
            var p000=center+new Vector3(-h.x,-h.y,-h.z);var p100=center+new Vector3(h.x,-h.y,-h.z);
            var p110=center+new Vector3(h.x,-h.y,h.z);var p010=center+new Vector3(-h.x,-h.y,h.z);
            var p001=center+new Vector3(-h.x,h.y,-h.z);var p101=center+new Vector3(h.x,h.y,-h.z);
            var p111=center+new Vector3(h.x,h.y,h.z);var p011=center+new Vector3(-h.x,h.y,h.z);
            bool Skip(Vector3 normal)=>Vector3.Dot(normal,open)>0.5f;
            if(!Skip(Vector3.back)){this.Quad(p000,p100,p101,p001,Vector3.back,part);}
            if(!Skip(Vector3.right)){this.Quad(p100,p110,p111,p101,Vector3.right,part);}
            if(!Skip(Vector3.forward)){this.Quad(p110,p010,p011,p111,Vector3.forward,part);}
            if(!Skip(Vector3.left)){this.Quad(p010,p000,p001,p011,Vector3.left,part);}
            if(!Skip(Vector3.up)){this.Quad(p001,p101,p111,p011,Vector3.up,part);}
            if(!Skip(Vector3.down)){this.Quad(p000,p010,p110,p100,Vector3.down,part);}
        }

        /// <summary>同心円の壁（内径 rIn、外径 rOut、高さ y0〜y1、segments 分割）。</summary>
        public void Annulus(Vector2 centerXZ,float rIn,float rOut,float y0,float y1,int segments,AsteriaPart part){
            for(int k=0;k<segments;k++){
                float a0=2*Mathf.PI*k/segments,a1=2*Mathf.PI*(k+1)/segments;
                Vector3 Dir(float a)=>new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                Vector3 c=new Vector3(centerXZ.x,0,centerXZ.y);
                Vector3 i0=c+Dir(a0)*rIn,i1=c+Dir(a1)*rIn,o0=c+Dir(a0)*rOut,o1=c+Dir(a1)*rOut;
                Vector3 up=Vector3.up*y1,down=Vector3.up*y0;
                Vector3 mid=Dir((a0+a1)*0.5f);
                this.Quad(o0+down,o1+down,o1+up,o0+up,mid,part);
                this.Quad(i1+down,i0+down,i0+up,i1+up,-mid,part);
                this.Quad(i0+up,o0+up,o1+up,i1+up,Vector3.up,part);
            }
        }

        /// <summary>2 次元の断面（u = 横、v = 上）を from から to まで押し出します（設計図の prism）。</summary>
        public void Prism(IReadOnlyList<Vector2> profile,Vector3 from,Vector3 to,AsteriaPart part){
            Vector3 axis=(to-from).normalized;
            Vector3 side=Vector3.Cross(Vector3.up,axis).normalized;
            Vector3 up=Vector3.Cross(axis,side).normalized;
            var r0=new Vector3[profile.Count];
            var r1=new Vector3[profile.Count];
            for(int k=0;k<profile.Count;k++){
                Vector3 offset=side*profile[k].x+up*profile[k].y;
                r0[k]=from+offset;r1[k]=to+offset;
            }
            this.Loft(r0,r1,part);
        }

        /// <summary>円柱（segments 角形）。</summary>
        public void Cylinder(Vector3 bottomCenter,float radius,float height,int segments,AsteriaPart part){
            var r0=new Vector3[segments];
            var r1=new Vector3[segments];
            for(int k=0;k<segments;k++){
                float a=2*Mathf.PI*k/segments;
                var d=new Vector3(Mathf.Cos(a)*radius,0,Mathf.Sin(a)*radius);
                r0[k]=bottomCenter+d;r1[k]=bottomCenter+d+Vector3.up*height;
            }
            this.Loft(r0,r1,part);
        }

        /// <summary>
        /// メッシュにします。curvatureRadius が正なら、地表の丸みに合わせて頂点を下げます（y −= 水平距離² / 2R）。
        /// 半径 30 km の広場では端で約 70 m 下がります。
        /// </summary>
        public Mesh Build(string name,double curvatureRadius){
            var positions=new List<Vector3>(this.vertices);
            if(curvatureRadius>0){
                for(int i=0;i<positions.Count;i++){
                    Vector3 p=positions[i];
                    double d2=(double)p.x*p.x+(double)p.z*p.z;
                    positions[i]=new Vector3(p.x,(float)(p.y-d2/(2*curvatureRadius)),p.z);
                }
            }
            var mesh=new Mesh{name=name,hideFlags=HideFlags.DontSave,indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.SetVertices(positions);
            mesh.SetNormals(this.normals);
            mesh.SetUVs(0,this.uvs);
            mesh.SetUVs(1,this.parts);
            mesh.SetUVs(2,this.extras);
            mesh.SetTangents(this.tangents);
            mesh.SetTriangles(this.triangles,0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>面取りした長方形の輪（周回順。面取りなしは 4 点、ありは 8 点）。設計図の frustum と同じ並び。</summary>
        public static Vector3[] Ring(Vector2 centerXZ,float y,Vector2 size,float chamfer){
            float hx=size.x*0.5f,hz=size.y*0.5f;
            Vector2[] pts;
            if(chamfer<=0){pts=new[]{new Vector2(hx,hz),new Vector2(-hx,hz),new Vector2(-hx,-hz),new Vector2(hx,-hz)};}
            else{
                float cx=size.x*chamfer,cz=size.y*chamfer;
                pts=new[]{new Vector2(hx,hz-cz),new Vector2(hx-cx,hz),new Vector2(-hx+cx,hz),new Vector2(-hx,hz-cz),
                    new Vector2(-hx,-hz+cz),new Vector2(-hx+cx,-hz),new Vector2(hx-cx,-hz),new Vector2(hx,-hz+cz)};
            }
            var ring=new Vector3[pts.Length];
            for(int k=0;k<pts.Length;k++){ring[k]=new Vector3(centerXZ.x+pts[k].x,y,centerXZ.y+pts[k].y);}
            return ring;
        }

        private void Add(Vector3 position,Vector3 normal,Vector2 uv,AsteriaPart part,Vector4 tangent){
            this.tangents.Add(tangent);
            this.vertices.Add(position);
            this.normals.Add(normal);
            this.uvs.Add(this.UvOverride??uv);
            this.parts.Add(new Vector2((float)part,this.Tag));
            this.extras.Add(new Vector4(position.y-this.OcclusionGround,this.Occlusion,this.Seed,this.Warmth));
        }

        private void Triangle(int a,int b,int c,Vector3 outward){
            Vector3 face=Vector3.Cross(this.vertices[b]-this.vertices[a],this.vertices[c]-this.vertices[a]);
            if(Vector3.Dot(face,outward)>=0){this.triangles.Add(a);this.triangles.Add(b);this.triangles.Add(c);}
            else{this.triangles.Add(a);this.triangles.Add(c);this.triangles.Add(b);}
        }

        private static Vector3 Average(IReadOnlyList<Vector3> points){
            Vector3 sum=Vector3.zero;
            foreach(Vector3 p in points){sum+=p;}
            return sum/points.Count;
        }
    }
}
