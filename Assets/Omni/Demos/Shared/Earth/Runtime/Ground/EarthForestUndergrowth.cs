using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.Earth{
    /// <summary>
    /// 森の下草(シダの株)。森の区画ごとに 1 つのメッシュを作り、トウヒの小枝の材質で描く(トウヒの小枝の絵はシダの葉に似ている)。
    /// 株は、根元から外へ傾けて先を少し垂らした小枝の板を数枚並べた形。
    /// 下草が 1 本も無く、木の間の地面が平らな色の面だけに見えた(2026-11-22、地上 1.7 m の画面)。
    /// (ブナの小枝の板を立てた若木も試したが、黄緑の細長い板が 1 枚光って見えるだけだったのでやめた。2026-11-22、ground-look-3)
    /// <para>
    /// 頂点の値は手続きの木と同じ形(ProceduralTreePass.hlsl): UV0 = 絵の座標、UV2 = 株の根元(区画の局所座標)と板の長さ、
    /// UV3 = (板に沿った位置 0〜1、位相、震えの重み、<see cref="CoverMarker"/>)。UV3.w が負なら下草で、シェーダーは消す距離を株の根元で測り、
    /// 幹の揺れと樹冠の陰を使わず、裏から見た面も上向きの側として照らす(区画のメッシュの物体の原点は区画の中心なので)。
    /// </para>
    /// 株の場所は区画の番号と株の番号だけで決める(決定論。区画を作り直しても同じ)。森の濃さ(<see cref="EarthGroundScatterModel.ForestDensity"/>)と、
    /// 約 <see cref="PatchMeters"/> m の塊のノイズで、株の多い所と無い所に分ける。木の根元の <see cref="TrunkClearance"/> m 以内には置かない。
    /// 数と大きさは推測を含む初期値。
    /// 限界: 株は木の影を受けない(影は地面にだけ落とす)。株ごとには水の上かを調べないので、湖と川の岸の近くで株が水に出ることがある。
    /// </summary>
    public static class EarthForestUndergrowth{
        /// <summary>
        /// 区画ごとに調べる株の候補の数(塊のノイズと森の濃さで間引く)。640 では、塊のノイズの値が 0.5 の近くに集まるので 1 区画に約 150 株(約 38 m² に 1 株)しか残らず、
        /// 地上 1.7 m の画面に 1 株しか見えなかった(2026-11-22、ground-look-2)。
        /// </summary>
        public const int Candidates=3000;
        /// <summary>森の濃さを求める格子の点の数(1 辺)。森の濃さは 1 回で地面の高さを 6 回読むので、株ごとには求めず、この格子の間を補う。</summary>
        public const int DensityGrid=5;
        /// <summary>株の多い所と無い所の塊の大きさ(m)。</summary>
        public const double PatchMeters=9;
        /// <summary>木の根元から離す距離(m)。</summary>
        public const double TrunkClearance=0.8;
        /// <summary>下草の印(UV3.w)。</summary>
        public const float CoverMarker=-1;

        /// <summary>区画の下草のメッシュの中身。主スレッドで使い回す。</summary>
        public sealed class MeshData{
            public readonly List<Vector3> Positions=new List<Vector3>();
            public readonly List<Vector3> Normals=new List<Vector3>();
            public readonly List<Vector4> Tangents=new List<Vector4>();
            public readonly List<Vector2> Uv=new List<Vector2>();
            public readonly List<Vector4> WindAnchor=new List<Vector4>();
            public readonly List<Vector4> WindParams=new List<Vector4>();
            public readonly List<int> Indices=new List<int>();
            public int Clumps;

            public void Clear(){
                this.Positions.Clear();this.Normals.Clear();this.Tangents.Clear();this.Uv.Clear();this.WindAnchor.Clear();this.WindParams.Clear();
                this.Indices.Clear();this.Clumps=0;
            }

            public Mesh ToMesh(string name){
                var mesh=new Mesh{name=name,hideFlags=HideFlags.DontSave};
                if(this.Positions.Count>65535){mesh.indexFormat=IndexFormat.UInt32;}
                mesh.SetVertices(this.Positions);
                mesh.SetNormals(this.Normals);
                mesh.SetTangents(this.Tangents);
                mesh.SetUVs(0,this.Uv);
                mesh.SetUVs(2,this.WindAnchor);
                mesh.SetUVs(3,this.WindParams);
                mesh.SetTriangles(this.Indices,0,true);
                // 風で揺れる分(数 cm)だけ外接箱を広げる
                Bounds bounds=mesh.bounds;
                bounds.Expand(0.5f);
                mesh.bounds=bounds;
                return mesh;
            }
        }

        /// <summary>
        /// 区画 key の下草を data へ詰める(先に空にする)。frame: 区画の置き方、trees: 区画の木(根元を避ける)、planetRadius: 惑星の半径(m)。
        /// </summary>
        public static void Build(EarthGroundScatterModel model,long key,EarthGroundScatterModel.Frame frame,IReadOnlyList<EarthGroundScatterModel.Rock> trees,double planetRadius,MeshData data){
            data.Clear();
            // 森の濃さの格子(区画の u, v を DensityGrid − 1 等分した点)
            const int g=DensityGrid;
            double[] grid=DensityScratch;
            bool any=false;
            for(int j=0;j<g;j++){
                for(int k=0;k<g;k++){
                    EarthGroundScatterModel.Direction(key,(double)k/(g-1),(double)j/(g-1),out double gx,out double gy,out double gz);
                    grid[j*g+k]=model.ForestDensity(gx,gy,gz);
                    any|=grid[j*g+k]>0;
                }
            }
            if(!any){return;}
            // 候補ごとの判定(塊のノイズ・濃さ・地面の高さ・幹との近さ)は互いに独立なので並行に求め、形は元の順に主スレッドで足す
            // (答えは 1 つずつ求めたときと同じ。森の近くで 1 区画 最大 12 ms、1 フレーム平均 約 3.3 ms かかっていた。2026-11-22)。
            // 地面の高さ(IThreadSafePlanetHeightProvider)と森の濃さの格子は、並行に読んでよい。
            bool[] accepted=AcceptScratch;Vector3[] feet=FootScratch,ups=UpScratch;
            System.Threading.Tasks.Parallel.For(0,Candidates,i=>{
                accepted[i]=false;
                uint n=(uint)i;
                double u=Unit(key,1000u+n),v=Unit(key,2000u+n);
                EarthGroundScatterModel.Direction(key,u,v,out double x,out double y,out double z);
                // 塊のノイズ(先に調べる。安い)。0.5 を中心に、半分ほどの場所だけ残す
                double patch=ValueNoise(x*planetRadius/PatchMeters,y*planetRadius/PatchMeters,z*planetRadius/PatchMeters);
                if(patch<0.48){return;}
                double density=Bilinear(grid,g,u,v);
                if(density<=0||Unit(key,3000u+n)>density*Smooth(0.48,0.62,patch)){return;}
                double r=planetRadius+model.GroundMeters(x,y,z);
                double bx=x*r,by=y*r,bz=z*r;
                if(NearTrunk(trees,bx,by,bz)){return;}
                Vector3 foot=frame.Local(bx,by,bz);
                // 株の上の向き(区画の局所。区画の中心からの球の曲がりの分だけ傾く)
                Vector3 up=frame.Local(bx+x,by+y,bz+z)-foot;
                up=up.sqrMagnitude>1e-8f?up.normalized:Vector3.up;
                feet[i]=foot;ups[i]=up;accepted[i]=true;
            });
            for(int i=0;i<Candidates;i++){
                if(!accepted[i]){continue;}
                AddFern(data,feet[i],ups[i],key,(uint)i);
                data.Clumps++;
            }
        }

        // 候補ごとの判定の結果の置き場(Build は主スレッドだけが呼ぶ。並行の間は、候補ごとに別の要素へ書く)
        private static readonly bool[] AcceptScratch=new bool[Candidates];
        private static readonly Vector3[] FootScratch=new Vector3[Candidates],UpScratch=new Vector3[Candidates];

        // 森の濃さの格子の置き場(主スレッドだけが使う)
        private static readonly double[] DensityScratch=new double[DensityGrid*DensityGrid];

        private static double Bilinear(double[] grid,int g,double u,double v){
            double fu=Math.Clamp(u,0,1)*(g-1),fv=Math.Clamp(v,0,1)*(g-1);
            int k=Math.Min((int)fu,g-2),j=Math.Min((int)fv,g-2);
            double tu=fu-k,tv=fv-j;
            double a=Lerp(grid[j*g+k],grid[j*g+k+1],tu),b=Lerp(grid[(j+1)*g+k],grid[(j+1)*g+k+1],tu);
            return Lerp(a,b,tv);
        }

        private static bool NearTrunk(IReadOnlyList<EarthGroundScatterModel.Rock> trees,double x,double y,double z){
            double limit=TrunkClearance*TrunkClearance;
            for(int i=0;i<trees.Count;i++){
                EarthGroundScatterModel.Rock t=trees[i];
                double dx=t.X-x,dy=t.Y-y,dz=t.Z-z;
                if(dx*dx+dy*dy+dz*dz<limit){return true;}
            }
            return false;
        }

        // シダの株 1 つ: 根元から外へ 25〜50 度傾けた板を 4〜6 枚、先を少し垂らす(38〜66 度と強い垂れでは、地面に平らに伏せた葉に見えた。ground-look-3)。
        private static void AddFern(MeshData data,Vector3 foot,Vector3 up,long key,uint n){
            Vector3 helper=Mathf.Abs(up.y)<0.9f?Vector3.up:Vector3.right;
            Vector3 e1=Vector3.Cross(up,helper).normalized;
            Vector3 e2=Vector3.Cross(up,e1);
            int fronds=4+(int)(Unit(key,5000u+n)*3);
            float size=0.45f+0.45f*(float)Unit(key,6000u+n);
            float turn=(float)(Unit(key,7000u+n)*Math.PI*2);
            const float droop=0.2f;
            for(int f=0;f<fronds;f++){
                uint m=n*8u+(uint)f;
                float azimuth=turn+f*Mathf.PI*2/fronds+0.5f*((float)Unit(key,8000u+m)-0.5f);
                Vector3 outward=e1*Mathf.Cos(azimuth)+e2*Mathf.Sin(azimuth);
                float tilt=(25f+25f*(float)Unit(key,9000u+m))*Mathf.Deg2Rad;
                float length=size*(0.8f+0.4f*(float)Unit(key,10000u+m));
                Vector3 direction=up*Mathf.Cos(tilt)+outward*Mathf.Sin(tilt);
                Vector3 side=Vector3.Cross(up,outward).normalized;
                // 根元は株の中心から少し外へ(全部の板が 1 点から出ると、根元が黒い点に見える)
                Vector3 start=foot+outward*0.04f-up*0.02f;
                float halfWidth=length*0.25f;
                float phase=(float)Unit(key,11000u+m);
                var anchor=new Vector4(foot.x,foot.y,foot.z,length);
                int first=data.Positions.Count;
                const int segments=2;
                for(int s=0;s<=segments;s++){
                    float t=(float)s/segments;
                    Vector3 center=start+direction*(length*t)-up*(droop*length*t*t);
                    // 板に沿った向き(曲がりの接線)と、面の向き(上寄りの側)
                    Vector3 along=(direction-up*(2*droop*t)).normalized;
                    Vector3 normal=Vector3.Cross(side,along).normalized;
                    if(Vector3.Dot(normal,up)<0){normal=-normal;}
                    var tangent=new Vector4(side.x,side.y,side.z,1);
                    var parameters=new Vector4(t,phase,0.6f*t,CoverMarker);
                    for(int edge=-1;edge<=1;edge+=2){
                        data.Positions.Add(center+side*(halfWidth*edge));
                        data.Normals.Add(normal);
                        data.Tangents.Add(tangent);
                        data.Uv.Add(new Vector2(edge<0?0:1,t*0.98f));
                        data.WindAnchor.Add(anchor);
                        data.WindParams.Add(parameters);
                    }
                }
                for(int s=0;s<segments;s++){
                    int a=first+s*2,b=a+1,c=a+2,d=a+3;
                    data.Indices.Add(a);data.Indices.Add(c);data.Indices.Add(b);
                    data.Indices.Add(b);data.Indices.Add(c);data.Indices.Add(d);
                }
            }
        }

        private static double Unit(long key,uint index)=>EarthGroundScatterModel.Unit(EarthGroundScatterModel.Mix(EarthGroundScatterModel.Mix(EarthGroundScatterModel.Mix((uint)(key&0xFFFFFFFFL)^0x5bd1e995u)^(uint)(key>>32))^index));

        private static double Smooth(double e0,double e1,double x){double t=Math.Clamp((x-e0)/(e1-e0),0,1);return t*t*(3-2*t);}

        // 0〜1 のなめらかなノイズ(整数の格子の点の乱数を 3 次でつなぐ)。座標は天体座標 ÷ 塊の大きさ(区画をまたいでも続く)。
        private static double ValueNoise(double x,double y,double z){
            double fx=Math.Floor(x),fy=Math.Floor(y),fz=Math.Floor(z);
            long ix=(long)fx,iy=(long)fy,iz=(long)fz;
            double tx=x-fx,ty=y-fy,tz=z-fz;
            tx=tx*tx*(3-2*tx);ty=ty*ty*(3-2*ty);tz=tz*tz*(3-2*tz);
            double Corner(long a,long b,long c)=>EarthGroundScatterModel.Unit(EarthGroundScatterModel.Mix(EarthGroundScatterModel.Mix(EarthGroundScatterModel.Mix((uint)a*0x27d4eb2du)^(uint)b*0x165667b1u)^(uint)c*0x9e3779b1u));
            double x00=Lerp(Corner(ix,iy,iz),Corner(ix+1,iy,iz),tx),x10=Lerp(Corner(ix,iy+1,iz),Corner(ix+1,iy+1,iz),tx);
            double x01=Lerp(Corner(ix,iy,iz+1),Corner(ix+1,iy,iz+1),tx),x11=Lerp(Corner(ix,iy+1,iz+1),Corner(ix+1,iy+1,iz+1),tx);
            return Lerp(Lerp(x00,x10,ty),Lerp(x01,x11,ty),tz);
        }

        private static double Lerp(double a,double b,double t)=>a+(b-a)*t;
    }
}
