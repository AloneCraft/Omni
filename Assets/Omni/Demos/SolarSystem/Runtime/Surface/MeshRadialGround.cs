using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;

namespace Omni.SolarSystem.Surface{
    public enum MeshGroundResult{Hit,Miss,Unavailable}

    /// <summary>閉合 edge を検査した body-fixed 三角形の最外 ray 交点候補。自己交差等は別途検証する。</summary>
    public sealed class MeshRadialGround{
                private readonly Double3[] vertices;
        private readonly int[] indices,order;
        private readonly Node[] nodes;
        private readonly double scale;
        private struct Node{public Double3 Min,Max;public int Start,Count,Left,Right;}
        private struct EdgeState{public int Count,Orientation;}
        public MeshRadialGround(Double3[] bodyFixedMeters,int[] triangles){
            if(bodyFixedMeters==null)throw new ArgumentNullException(nameof(bodyFixedMeters));
            if(triangles==null)throw new ArgumentNullException(nameof(triangles));
            if(bodyFixedMeters.Length<4||triangles.Length==0||triangles.Length%3!=0)throw new ArgumentException("Invalid mesh size.");
            double max=0;
            foreach(var v in bodyFixedMeters){if(!v.IsFinite)throw new ArgumentException("Non-finite vertex.");max=Math.Max(max,Math.Max(Math.Abs(v.X),Math.Max(Math.Abs(v.Y),Math.Abs(v.Z))));}
            if(!(max>0)||!double.IsFinite(max))throw new ArgumentException("Invalid mesh scale.");
            this.scale=max;this.vertices=new Double3[bodyFixedMeters.Length];
            var weld=new Dictionary<Double3,int>();int[] map=new int[bodyFixedMeters.Length];
            for(int i=0;i<map.Length;i++){
                var v=bodyFixedMeters[i];this.vertices[i]=new Double3(v.X/max,v.Y/max,v.Z/max);
                if(!this.vertices[i].IsFinite)throw new ArgumentException("Normalization failed.");
                if(!weld.TryGetValue(v,out int id)){id=weld.Count;weld.Add(v,id);}map[i]=id;
            }
            this.indices=(int[])triangles.Clone();var edges=new Dictionary<(int,int),EdgeState>();
            void AddEdge(int a,int b){
                a=map[a];b=map[b];if(a==b)throw new ArgumentException("Collapsed edge.");
                var key=a<b?(a,b):(b,a);edges.TryGetValue(key,out EdgeState state);state.Count++;state.Orientation+=a<b?1:-1;edges[key]=state;
            }
            for(int i=0;i<this.indices.Length;i+=3){
                int a=this.indices[i],b=this.indices[i+1],c=this.indices[i+2];
                if(a<0||b<0||c<0||a>=map.Length||b>=map.Length||c>=map.Length)throw new ArgumentException("Index out of range.");
                var cross=Double3.Cross(this.vertices[b]-this.vertices[a],this.vertices[c]-this.vertices[a]);
                if(!cross.IsFinite||!(cross.Length>0))throw new ArgumentException("Degenerate triangle.");
                AddEdge(a,b);AddEdge(b,c);AddEdge(c,a);
            }
            foreach(var e in edges.Values)if(e.Count!=2||e.Orientation!=0)throw new ArgumentException("Mesh has open, nonmanifold, or inconsistently oriented edges.");
            int count=this.indices.Length/3;this.order=new int[count];for(int i=0;i<count;i++)this.order[i]=i;
            var list=new List<Node>();
            int Build(int start,int length){
                var lo=new Double3(double.PositiveInfinity,double.PositiveInfinity,double.PositiveInfinity);var hi=new Double3(double.NegativeInfinity,double.NegativeInfinity,double.NegativeInfinity);
                for(int j=start;j<start+length;j++)for(int k=0;k<3;k++){var p=this.vertices[this.indices[this.order[j]*3+k]];lo=Min(lo,p);hi=Max(hi,p);}
                int node=list.Count;list.Add(default);
                if(length<=8){list[node]=new Node{Min=lo,Max=hi,Start=start,Count=length};return node;}
                var span=hi-lo;int axis=span.X>=span.Y&&span.X>=span.Z?0:span.Y>=span.Z?1:2;
                double Center(int tri){double value=0;for(int k=0;k<3;k++)value+=Component(this.vertices[this.indices[tri*3+k]],axis)/3;return value;}
                Array.Sort(this.order,start,length,Comparer<int>.Create((a,b)=>Center(a).CompareTo(Center(b))));
                int half=length/2,left=Build(start,half),right=Build(start+half,length-half);
                list[node]=new Node{Min=lo,Max=hi,Left=left,Right=right};return node;
            }
            Build(0,count);this.nodes=list.ToArray();
        }
        private static Double3 Min(Double3 a,Double3 b)=>new Double3(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Min(a.Z,b.Z));
        private static Double3 Max(Double3 a,Double3 b)=>new Double3(Math.Max(a.X,b.X),Math.Max(a.Y,b.Y),Math.Max(a.Z,b.Z));
        private static double Component(Double3 a,int axis)=>axis==0?a.X:axis==1?a.Y:a.Z;
        private static bool Intersects(Node n,Double3 d){
            double lo=0,hi=double.PositiveInfinity;
            for(int k=0;k<3;k++){
                double v=Component(d,k),a=Component(n.Min,k),b=Component(n.Max,k);
                if(v==0){if(a>0||b<0)return false;continue;}
                double x=a/v,y=b/v;if(x>y){double t=x;x=y;y=t;}lo=Math.Max(lo,RoundOut(x,false));hi=Math.Min(hi,RoundOut(y,true));if(lo>hi)return false;
            }
            return hi>=0;
        }
        // slab除算の丸めで辺上のrayをBVHから落とさないための隣接double値。
        private static double RoundOut(double value,bool upper){
            if(double.IsInfinity(value)){return value;}
            if(value==0){return upper?double.Epsilon:-double.Epsilon;}
            long bits=BitConverter.DoubleToInt64Bits(value);
            return BitConverter.Int64BitsToDouble(bits+((value>0)==upper?1:-1));
        }

        /// <summary>元三角形の最外交点。共有辺は両側で同じ2D辺式を使い、辺上を穴としない。</summary>
        public MeshGroundResult Sample(Double3 direction,out double radiusMeters){
            radiusMeters=0;if(!direction.IsFinite){return MeshGroundResult.Unavailable;}
            double m=Math.Max(Math.Abs(direction.X),Math.Max(Math.Abs(direction.Y),Math.Abs(direction.Z)));
            if(!(m>0)){return MeshGroundResult.Unavailable;}
            var d=new Double3(direction.X/m,direction.Y/m,direction.Z/m);double len=d.Length;
            if(!(len>0)||!double.IsFinite(len)){return MeshGroundResult.Unavailable;}d=d*(1/len);
            int kz=Math.Abs(d.X)>=Math.Abs(d.Y)&&Math.Abs(d.X)>=Math.Abs(d.Z)?0:Math.Abs(d.Y)>=Math.Abs(d.Z)?1:2;
            int kx=(kz+1)%3,ky=(kx+1)%3;
            if(Component(d,kz)<0){int swap=kx;kx=ky;ky=swap;}
            double sx=Component(d,kx)/Component(d,kz),sy=Component(d,ky)/Component(d,kz),sz=1/Component(d,kz);
            double best=0;bool invalid=false;
            void Visit(int id){
                Node node=this.nodes[id];if(!Intersects(node,d)){return;}
                if(node.Count==0){Visit(node.Left);Visit(node.Right);return;}
                for(int j=node.Start;j<node.Start+node.Count;j++){
                    int i=this.order[j]*3;var a=this.vertices[this.indices[i]];var b=this.vertices[this.indices[i+1]];var c=this.vertices[this.indices[i+2]];
                    double ax=Component(a,kx)-sx*Component(a,kz),ay=Component(a,ky)-sy*Component(a,kz);
                    double bx=Component(b,kx)-sx*Component(b,kz),by=Component(b,ky)-sy*Component(b,kz);
                    double cx=Component(c,kx)-sx*Component(c,kz),cy=Component(c,ky)-sy*Component(c,kz);
                    double u=bx*cy-by*cx,v=cx*ay-cy*ax,w=ax*by-ay*bx;
                    if((u<0||v<0||w<0)&&(u>0||v>0||w>0)){continue;}
                    double determinant=u+v+w;
                    // 閉じた有限meshの外面は隣接する非平行な面でも交わる。平行面は偽の交点を作らない。
                    if(determinant==0){continue;}
                    double distance=(u*Component(a,kz)+v*Component(b,kz)+w*Component(c,kz))*sz/determinant;
                    if(!double.IsFinite(distance)){invalid=true;continue;}
                    if(distance>best){best=distance;}
                }
            }
            Visit(0);
            if(invalid){return MeshGroundResult.Unavailable;}
            if(!(best>0)){return MeshGroundResult.Miss;}
            radiusMeters=best*this.scale;
            if(!double.IsFinite(radiusMeters)){radiusMeters=0;return MeshGroundResult.Unavailable;}
            return MeshGroundResult.Hit;
        }
    }
}
