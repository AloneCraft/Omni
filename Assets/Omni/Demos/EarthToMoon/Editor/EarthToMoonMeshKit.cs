using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using V=UnityEngine.Vector3;
using Q=UnityEngine.Quaternion;

namespace Omni.EarthToMoon.Editor{
    /// <summary>
    /// EarthToMoonの構造物(地上アンカー、クライマー、軌道施設)を組み立てる、ローポリの手続きメッシュ生成器。
    /// 面ごとに法線を分けたフラットシェーディングで、UVは面内の実寸メートル(材質側で1/タイル長を掛ける)です。
    /// 材質スロットごとにサブメッシュを分け、1つのRendererで複数材質を描きます。座標は構造物ローカルのメートルです。
    /// </summary>
    internal sealed class EarthToMoonMeshKit{
        private readonly List<V> m_Vertices=new List<V>();
        private readonly List<V> m_Normals=new List<V>();
        private readonly List<Vector2> m_Uv=new List<Vector2>();
        private readonly List<int>[] m_Slots;

        /// <param name="slots">材質スロット数。Rendererのmaterials配列と同じ順番です。</param>
        public EarthToMoonMeshKit(int slots){
            this.m_Slots=new List<int>[slots];
            for(int i=0;i<slots;i++){this.m_Slots[i]=new List<int>();}
        }
        /// <summary>頂点ごとの部品番号(Box・Prism・Cylinder・Ring・Beam・Hexaが1つの部品)。同一平面の重なりの解消(SeparateCoplanar)で、部品ごとに少しだけ膨らませるために持ちます。</summary>
        private readonly List<int> m_VertexPart=new List<int>();
        private int m_Part=-1,m_PartDepth;
        public int VertexCount=>this.m_Vertices.Count;
        /// <summary>1つの部品(閉じた立体)の始まりです。入れ子は同じ部品に数えます。Quad・Triを直接並べて立体にする呼び出し側は、前後でBegin/Endを呼びます。</summary>
        public void Begin(){if(this.m_PartDepth==0){this.m_Part++;}this.m_PartDepth++;}
        public void End(){this.m_PartDepth--;}
        /// <summary>以降に追加する面のUV倍率。材質のタイル長より細かい模様にしたい小物(キャビン等)で1より大きくします。</summary>
        public float UvScale=1;

        /// <summary>四角形を1面追加します。outwardは表側の向きの目安で、頂点順と逆なら自動で反転します。</summary>
        public void Quad(int slot,V a,V b,V c,V d,V outward){
            V normal=V.Cross(b-a,c-a);
            if(normal.sqrMagnitude<1e-12f){normal=V.Cross(c-a,d-a);}
            if(V.Dot(normal,outward)<0){V t=b;b=d;d=t;normal=-normal;}
            normal.Normalize();
            V uAxis=(b-a).normalized;if(uAxis.sqrMagnitude<1e-12f){uAxis=(c-b).normalized;}
            V vAxis=V.Cross(normal,uAxis).normalized;
            int start=this.m_Vertices.Count;
            this.Begin();
            foreach(V p in new[]{a,b,c,d}){
                this.m_Vertices.Add(p);this.m_Normals.Add(normal);this.m_VertexPart.Add(this.m_Part);
                // 絶対座標を面内へ投影したUV。同一平面の隣接面でも模様が連続します。
                this.m_Uv.Add(new Vector2(V.Dot(p,uAxis),V.Dot(p,vAxis))*this.UvScale);
            }
            List<int> list=this.m_Slots[slot];
            list.Add(start);list.Add(start+1);list.Add(start+2);list.Add(start);list.Add(start+2);list.Add(start+3);
            this.End();
        }
        /// <summary>三角形を1面追加します。</summary>
        public void Tri(int slot,V a,V b,V c,V outward){
            V normal=V.Cross(b-a,c-a);
            if(V.Dot(normal,outward)<0){V t=b;b=c;c=t;normal=-normal;}
            normal.Normalize();
            V uAxis=(b-a).normalized,vAxis=V.Cross(normal,uAxis).normalized;
            int start=this.m_Vertices.Count;
            this.Begin();
            foreach(V p in new[]{a,b,c}){this.m_Vertices.Add(p);this.m_Normals.Add(normal);this.m_VertexPart.Add(this.m_Part);this.m_Uv.Add(new Vector2(V.Dot(p,uAxis),V.Dot(p,vAxis))*this.UvScale);}
            List<int> list=this.m_Slots[slot];
            list.Add(start);list.Add(start+1);list.Add(start+2);
            this.End();
        }

        /// <summary>中心・寸法・回転を指定した直方体(6面)。</summary>
        public void Box(int slot,V center,V size,Q rotation){
            this.Begin();
            V h=size*0.5f;
            V X=rotation*new V(h.x,0,0),Y=rotation*new V(0,h.y,0),Z=rotation*new V(0,0,h.z);
            V[] c={center-X-Y-Z,center+X-Y-Z,center+X+Y-Z,center-X+Y-Z,center-X-Y+Z,center+X-Y+Z,center+X+Y+Z,center-X+Y+Z};
            this.Quad(slot,c[0],c[1],c[2],c[3],-Z);
            this.Quad(slot,c[5],c[4],c[7],c[6],Z);
            this.Quad(slot,c[4],c[0],c[3],c[7],-X);
            this.Quad(slot,c[1],c[5],c[6],c[2],X);
            this.Quad(slot,c[3],c[2],c[6],c[7],Y);
            this.Quad(slot,c[4],c[5],c[1],c[0],-Y);
            this.End();
        }
        public void Box(int slot,V center,V size){this.Box(slot,center,size,Q.identity);}

        /// <summary>2点を結ぶ角材。upは断面の上方向の目安です。</summary>
        public void Beam(int slot,V a,V b,float width,float height,V up){
            V axis=b-a;float length=axis.magnitude;if(length<1e-4f){return;}
            V forward=axis/length;
            if(Mathf.Abs(V.Dot(forward,up.normalized))>0.98f){
                if(Mathf.Abs(forward.y)<0.9f){up=V.up;}else{up=V.right;}
            }
            Q rotation=Q.LookRotation(forward,up);
            this.Box(slot,(a+b)*0.5f,new V(width,height,length),rotation);
        }

        /// <summary>
        /// 底面中心から上へ伸びる多角柱(錐台)。sides角形、下半径rBottom・上半径rTop、角度offset(度)。
        /// 側面は面ごとに平らで、上下の蓋は必要な場合だけ作ります。
        /// </summary>
        public void Prism(int slot,V bottom,int sides,float rBottom,float rTop,float height,float offsetDegrees,bool capTop,bool capBottom){
            this.Begin();
            V top=bottom+V.up*height;
            for(int i=0;i<sides;i++){
                float a0=(offsetDegrees+360f*i/sides)*Mathf.Deg2Rad,a1=(offsetDegrees+360f*(i+1)/sides)*Mathf.Deg2Rad;
                V d0=new V(Mathf.Cos(a0),0,Mathf.Sin(a0)),d1=new V(Mathf.Cos(a1),0,Mathf.Sin(a1));
                V outward=(d0+d1).normalized;
                this.Quad(slot,bottom+d0*rBottom,bottom+d1*rBottom,top+d1*rTop,top+d0*rTop,outward);
                if(capTop&&rTop>0){this.Tri(slot,top,top+d0*rTop,top+d1*rTop,V.up);}
                if(capBottom&&rBottom>0){this.Tri(slot,bottom,bottom+d0*rBottom,bottom+d1*rBottom,V.down);}
            }
            this.End();
        }

        /// <summary>任意軸の多角柱(配管・車輪・柱)。軸の始点aから終点bまで、半径r、sides角形、両端の蓋あり。</summary>
        public void Cylinder(int slot,V a,V b,float r,int sides){
            this.Begin();
            V axis=(b-a).normalized;
            V reference=V.right;if(Mathf.Abs(axis.y)<0.9f){reference=V.up;}
            V side=V.Cross(axis,reference).normalized;
            V other=V.Cross(axis,side);
            for(int i=0;i<sides;i++){
                float t0=2*Mathf.PI*i/sides,t1=2*Mathf.PI*(i+1)/sides;
                V d0=side*Mathf.Cos(t0)+other*Mathf.Sin(t0),d1=side*Mathf.Cos(t1)+other*Mathf.Sin(t1);
                this.Quad(slot,a+d0*r,a+d1*r,b+d1*r,b+d0*r,(d0+d1).normalized);
                this.Tri(slot,a,a+d1*r,a+d0*r,-axis);
                this.Tri(slot,b,b+d0*r,b+d1*r,axis);
            }
            this.End();
        }

        /// <summary>
        /// 水平の多角リング(段・帯・土台)。内径rIn〜外径rOut、高さy0〜y1。gapCenter(度)の±gapHalf(度)に掛かる区画は作らず、切れ目の端面を閉じます。
        /// </summary>
        public void Ring(int slot,V center,int sides,float rIn,float rOut,float y0,float y1,float offsetDegrees,float gapCenter,float gapHalf){
            this.Begin();
            for(int i=0;i<sides;i++){
                float deg0=offsetDegrees+360f*i/sides,deg1=offsetDegrees+360f*(i+1)/sides;
                bool gap0=InGap(deg0,gapCenter,gapHalf),gap1=InGap(deg1,gapCenter,gapHalf);
                if(gapHalf>0&&(gap0||gap1||InGap((deg0+deg1)*0.5f,gapCenter,gapHalf))){
                    if(!gap0&&gap1){this.RingEnd(slot,center,deg0,rIn,rOut,y0,y1,1);}
                    if(gap0&&!gap1){this.RingEnd(slot,center,deg1,rIn,rOut,y0,y1,-1);}
                    continue;
                }
                float a0=deg0*Mathf.Deg2Rad,a1=deg1*Mathf.Deg2Rad;
                V d0=new V(Mathf.Cos(a0),0,Mathf.Sin(a0)),d1=new V(Mathf.Cos(a1),0,Mathf.Sin(a1));
                V lo=center+V.up*y0,hi=center+V.up*y1;
                V outward=(d0+d1).normalized;
                this.Quad(slot,lo+d0*rOut,lo+d1*rOut,hi+d1*rOut,hi+d0*rOut,outward);
                if(rIn>0){this.Quad(slot,lo+d0*rIn,lo+d1*rIn,hi+d1*rIn,hi+d0*rIn,-outward);}
                this.Quad(slot,hi+d0*rIn,hi+d1*rIn,hi+d1*rOut,hi+d0*rOut,V.up);
                this.Quad(slot,lo+d0*rIn,lo+d1*rIn,lo+d1*rOut,lo+d0*rOut,V.down);
            }
            this.End();
        }
        private void RingEnd(int slot,V center,float degrees,float rIn,float rOut,float y0,float y1,float sign){
            float a=degrees*Mathf.Deg2Rad;V d=new V(Mathf.Cos(a),0,Mathf.Sin(a));V tangent=new V(-d.z,0,d.x)*sign;
            V lo=center+V.up*y0,hi=center+V.up*y1;
            this.Quad(slot,lo+d*rIn,lo+d*rOut,hi+d*rOut,hi+d*rIn,tangent);
        }
        private static bool InGap(float degrees,float center,float half){
            if(half<=0){return false;}
            float delta=Mathf.DeltaAngle(degrees,center);
            return Mathf.Abs(delta)<half;
        }

        /// <summary>
        /// 2点間の箱形トラス。断面の幅width・高さheight、弦材chord角、斜材brace角、パネル長panel。
        /// 4本の弦材、パネル境界の枠、各面の斜材(交互)で構成します。
        /// </summary>
        public void Truss(int slot,V a,V b,float width,float height,float panel,float chord,float brace,V up){
            V axis=b-a;float length=axis.magnitude;if(length<1e-3f){return;}
            V forward=axis/length;
            V right=V.Cross(up,forward).normalized;if(right.sqrMagnitude<1e-6f){right=V.Cross(V.right,forward).normalized;}
            V upward=V.Cross(forward,right).normalized;
            V[] corner={right*(width*0.5f)+upward*(height*0.5f),-right*(width*0.5f)+upward*(height*0.5f),-right*(width*0.5f)-upward*(height*0.5f),right*(width*0.5f)-upward*(height*0.5f)};
            for(int i=0;i<4;i++){this.Beam(slot,a+corner[i],b+corner[i],chord,chord,upward);}
            int panels=Mathf.Max(1,Mathf.RoundToInt(length/panel));
            for(int p=0;p<=panels;p++){
                V at=a+forward*(length*p/panels);
                for(int i=0;i<4;i++){this.Beam(slot,at+corner[i],at+corner[(i+1)%4],brace,brace,forward);}
                if(p==panels){break;}
                V next=a+forward*(length*(p+1)/panels);
                for(int i=0;i<4;i++){
                    int j=(i+1)%4;
                    if(p%2==0){this.Beam(slot,at+corner[i],next+corner[j],brace,brace,forward);}
                    else{this.Beam(slot,at+corner[j],next+corner[i],brace,brace,forward);}
                }
            }
        }

        /// <summary>
        /// 使われた材質スロットだけをサブメッシュにしたMeshを作ります(空のサブメッシュは作りません)。
        /// usedSlotsはサブメッシュ順の材質スロット番号です。頂点数が65535を超える場合は32bit indexにします。
        /// </summary>
        public Mesh Build(string name,out int[] usedSlots){return this.Build(name,0,out usedSlots);}

        /// <summary>
        /// maxEdge(m)が正なら、各三角形を辺がmaxEdge以下になるよう一様に細分化してから作ります。
        /// Radialの頂点ごとの圧縮で地表と同じ曲がり方をさせる大きな構造物(基礎・塔・アーム)に使います。
        /// </summary>
        public Mesh Build(string name,float maxEdge,out int[] usedSlots){
            this.SeparateCoplanar();
            if(maxEdge>0){this.Subdivide(maxEdge);}
            var used=new List<int>();
            for(int i=0;i<this.m_Slots.Length;i++){if(this.m_Slots[i].Count>0){used.Add(i);}}
            usedSlots=used.ToArray();
            var mesh=new Mesh{name=name};
            if(this.m_Vertices.Count>65535){mesh.indexFormat=IndexFormat.UInt32;}
            mesh.SetVertices(this.m_Vertices);mesh.SetNormals(this.m_Normals);mesh.SetUVs(0,this.m_Uv);
            mesh.subMeshCount=used.Count;
            for(int i=0;i<used.Count;i++){mesh.SetTriangles(this.m_Slots[used[i]],i,false);}
            mesh.RecalculateBounds();mesh.RecalculateTangents();
            return mesh;
        }


        /// <summary>最後のBuildで、同一平面の重なりを解消するために膨らませた部品の数と、最大の段数です(診断用)。</summary>
        public int SeparatedParts{get;private set;}
        public int SeparationRanks{get;private set;}
        /// <summary>膨らませる量の1段(m)。メッシュの大きさに比例し、近距離のキャビンは2mm、地上の巨大構造は最大5cmです。</summary>
        public float SeparationStep{get;private set;}

        /// <summary>
        /// 同じ向きの面が同一平面で重なる(Z-fighting)部品の組を探し、部品ごとに外向きへ段数×SeparationStepだけ膨らませて平面をずらします。
        /// 面が重なる組では部品番号が大きいほうを高い段にするので、重なった面は常に同じ側が前に出ます(見た目の形は最大数cmしか変わりません)。
        /// 面の位置の差が0.1mm以下の組だけを対象にします(隙間が既に数mmある組は触りません)。部品が1つの面を持たない(Quad・Triを単独で置いた)ときは、その面ごとに1部品です。
        /// </summary>
        private void SeparateCoplanar(){
            this.SeparatedParts=0;this.SeparationRanks=0;this.SeparationStep=0;
            if(this.m_Vertices.Count==0||this.m_VertexPart.Count!=this.m_Vertices.Count){return;}
            var triangles=new List<int>();
            foreach(List<int> list in this.m_Slots){triangles.AddRange(list);}
            int count=triangles.Count/3;if(count<2){return;}
            var normals=new V[count];var offsets=new float[count];var part=new int[count];var lo=new V[count];var hi=new V[count];
            V min=new V(float.MaxValue,float.MaxValue,float.MaxValue),max=-min;
            var groups=new Dictionary<(int,int,int),List<int>>();
            for(int i=0;i<count;i++){
                V a=this.m_Vertices[triangles[i*3]],b=this.m_Vertices[triangles[i*3+1]],c=this.m_Vertices[triangles[i*3+2]];
                min=V.Min(min,V.Min(a,V.Min(b,c)));max=V.Max(max,V.Max(a,V.Max(b,c)));
                V cross=V.Cross(b-a,c-a);part[i]=this.m_VertexPart[triangles[i*3]];
                lo[i]=V.Min(a,V.Min(b,c));hi[i]=V.Max(a,V.Max(b,c));
                if(cross.sqrMagnitude<1e-14f){normals[i]=V.zero;continue;}
                V n=cross.normalized;normals[i]=n;offsets[i]=V.Dot(n,a);
                var key=(Mathf.RoundToInt(n.x*1000),Mathf.RoundToInt(n.y*1000),Mathf.RoundToInt(n.z*1000));
                if(!groups.TryGetValue(key,out List<int> group)){group=new List<int>();groups[key]=group;}
                group.Add(i);
            }
            V size=max-min;float extent=Mathf.Max(size.x,Mathf.Max(size.y,size.z));
            float step=Mathf.Clamp(extent*1e-4f,0.002f,0.05f);
            // 重なる組(a<b、bが勝つ)。
            var lower=new Dictionary<int,HashSet<int>>();
            const float coplanar=1e-4f,touch=1e-4f;
            var projected=new float[12];
            foreach(List<int> group in groups.Values){
                group.Sort((x,y)=>offsets[x].CompareTo(offsets[y]));
                for(int x=0;x<group.Count;x++){
                    int i=group[x];
                    for(int y=x+1;y<group.Count&&offsets[group[y]]-offsets[i]<=coplanar;y++){
                        int j=group[y];
                        if(part[i]==part[j]){continue;}
                        if(lo[i].x>hi[j].x+touch||lo[j].x>hi[i].x+touch||lo[i].y>hi[j].y+touch||lo[j].y>hi[i].y+touch||lo[i].z>hi[j].z+touch||lo[j].z>hi[i].z+touch){continue;}
                        if(!this.CoplanarTrianglesOverlap(triangles,i,j,normals[i],projected)){continue;}
                        int a=Mathf.Min(part[i],part[j]),b=Mathf.Max(part[i],part[j]);
                        if(!lower.TryGetValue(b,out HashSet<int> set)){set=new HashSet<int>();lower[b]=set;}
                        set.Add(a);
                    }
                }
            }
            if(lower.Count==0){return;}
            // 段数: 重なる相手のうち番号が小さいものより常に1段高く(最長経路)。
            var rank=new Dictionary<int,int>();var order=new List<int>(lower.Keys);order.Sort();
            int maxRank=0;
            foreach(int b in order){
                int r=0;foreach(int a in lower[b]){if(rank.TryGetValue(a,out int ra)&&ra+1>r){r=ra+1;}else if(r<1){r=1;}}
                rank[b]=r;if(r>maxRank){maxRank=r;}
            }
            // 部品ごとに、各頂点を(接する面すべてへ delta ずつ外へ)動かします。接する面の法線から最小二乗で変位を解きます。
            var vertexOfPart=new Dictionary<int,List<int>>();
            for(int v=0;v<this.m_Vertices.Count;v++){
                int p=this.m_VertexPart[v];if(!rank.ContainsKey(p)){continue;}
                if(!vertexOfPart.TryGetValue(p,out List<int> list)){list=new List<int>();vertexOfPart[p]=list;}
                list.Add(v);
            }
            var moved=new V[this.m_Vertices.Count];
            foreach(var pair in vertexOfPart){
                float delta=rank[pair.Key]*step;
                var accum=new Dictionary<(int,int,int),float[]>();
                foreach(int v in pair.Value){
                    V pos=this.m_Vertices[v],n=this.m_Normals[v];
                    var key=(Mathf.RoundToInt(pos.x*1e4f),Mathf.RoundToInt(pos.y*1e4f),Mathf.RoundToInt(pos.z*1e4f));
                    if(!accum.TryGetValue(key,out float[] m)){m=new float[9];accum[key]=m;}
                    m[0]+=n.x*n.x;m[1]+=n.x*n.y;m[2]+=n.x*n.z;m[3]+=n.y*n.y;m[4]+=n.y*n.z;m[5]+=n.z*n.z;m[6]+=n.x;m[7]+=n.y;m[8]+=n.z;
                }
                foreach(int v in pair.Value){
                    V pos=this.m_Vertices[v];
                    var key=(Mathf.RoundToInt(pos.x*1e4f),Mathf.RoundToInt(pos.y*1e4f),Mathf.RoundToInt(pos.z*1e4f));
                    float[] m=accum[key];
                    this.m_Vertices[v]=pos+SolveOffset(m,delta);
                }
            }
            this.SeparatedParts=rank.Count;this.SeparationRanks=maxRank;this.SeparationStep=step;
        }

        /// <summary>(sum n nT + 1e-4 I) d = delta * sum n を解きます(全ての面について d・n≈delta)。</summary>
        private static V SolveOffset(float[] m,float delta){
            float a=m[0]+1e-4f,b=m[1],c=m[2],d=m[3]+1e-4f,e=m[4],f=m[5]+1e-4f;
            V rhs=new V(m[6],m[7],m[8])*delta;
            float det=a*(d*f-e*e)-b*(b*f-e*c)+c*(b*e-d*c);
            if(Mathf.Abs(det)<1e-12f){return V.zero;}
            float x=rhs.x*(d*f-e*e)-b*(rhs.y*f-e*rhs.z)+c*(rhs.y*e-d*rhs.z);
            float y=a*(rhs.y*f-e*rhs.z)-rhs.x*(b*f-e*c)+c*(b*rhs.z-rhs.y*c);
            float z=a*(d*rhs.z-rhs.y*e)-b*(b*rhs.z-rhs.y*c)+rhs.x*(b*e-d*c);
            return new V(x,y,z)/det;
        }

        /// <summary>ほぼ同一平面上の2つの三角形が、0.1mm以上の幅で面積を共有するか(分離軸判定)。</summary>
        private bool CoplanarTrianglesOverlap(List<int> triangles,int i,int j,V n,float[] projected){
            V u=V.Cross(n,Mathf.Abs(n.y)<0.9f?V.up:V.right).normalized,w=V.Cross(n,u);
            for(int k=0;k<3;k++){
                V pa=this.m_Vertices[triangles[i*3+k]],pb=this.m_Vertices[triangles[j*3+k]];
                projected[k*2]=V.Dot(pa,u);projected[k*2+1]=V.Dot(pa,w);projected[6+k*2]=V.Dot(pb,u);projected[6+k*2+1]=V.Dot(pb,w);
            }
            const float tolerance=1e-4f;
            for(int pass=0;pass<2;pass++){
                int o=pass*6;
                for(int k=0;k<3;k++){
                    int k1=(k+1)%3;
                    float ex=projected[o+k1*2]-projected[o+k*2],ey=projected[o+k1*2+1]-projected[o+k*2+1];
                    float ax=-ey,ay=ex;float len=Mathf.Sqrt(ax*ax+ay*ay);if(len<1e-9f){continue;}ax/=len;ay/=len;
                    float minA=float.MaxValue,maxA=float.MinValue,minB=float.MaxValue,maxB=float.MinValue;
                    for(int m=0;m<3;m++){
                        float da=projected[m*2]*ax+projected[m*2+1]*ay,db=projected[6+m*2]*ax+projected[6+m*2+1]*ay;
                        if(da<minA){minA=da;}if(da>maxA){maxA=da;}if(db<minB){minB=db;}if(db>maxB){maxB=db;}
                    }
                    if(maxA<=minB+tolerance||maxB<=minA+tolerance){return false;}
                }
            }
            return true;
        }

        private void Subdivide(float maxEdge){
            var vertices=new List<V>(this.m_Vertices);var normals=new List<V>(this.m_Normals);var uv=new List<Vector2>(this.m_Uv);
            this.m_Vertices.Clear();this.m_Normals.Clear();this.m_Uv.Clear();
            for(int slot=0;slot<this.m_Slots.Length;slot++){
                List<int> source=this.m_Slots[slot];var target=new List<int>();
                for(int t=0;t<source.Count;t+=3){
                    int ia=source[t],ib=source[t+1],ic=source[t+2];
                    float longest=Mathf.Max((vertices[ia]-vertices[ib]).magnitude,Mathf.Max((vertices[ib]-vertices[ic]).magnitude,(vertices[ic]-vertices[ia]).magnitude));
                    int n=Mathf.Clamp(Mathf.CeilToInt(longest/maxEdge),1,64);
                    // 重心座標の格子(i,j)で一様に分割します。頂点は三角形ごとに持ち、フラットな法線を保ちます。
                    int baseIndex=this.m_Vertices.Count;
                    for(int i=0;i<=n;i++){
                        for(int j=0;j<=n-i;j++){
                            float u=(float)i/n,v=(float)j/n,w=1-u-v;
                            this.m_Vertices.Add(vertices[ia]*w+vertices[ib]*u+vertices[ic]*v);
                            this.m_Normals.Add(normals[ia]);
                            this.m_Uv.Add(uv[ia]*w+uv[ib]*u+uv[ic]*v);
                        }
                    }
                    int Index(int i,int j){return baseIndex+i*(n+1)-i*(i-1)/2+j;}
                    for(int i=0;i<n;i++){
                        for(int j=0;j<n-i;j++){
                            target.Add(Index(i,j));target.Add(Index(i+1,j));target.Add(Index(i,j+1));
                            if(j<n-i-1){target.Add(Index(i+1,j));target.Add(Index(i+1,j+1));target.Add(Index(i,j+1));}
                        }
                    }
                }
                this.m_Slots[slot]=target;
            }
        }
    }
}
