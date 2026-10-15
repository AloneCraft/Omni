using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>集光板 1 枚。位置は主星の中心から（天体座標の軸。m）。板の上面は主星の向き（法線 = −位置の単位ベクトル）。</summary>
    public readonly struct AsteriaCollector{
        public readonly double X,Y,Z;
        /// <summary>六角形の対辺の距離（m）、大きさの段（0..BucketCount−1）、割れているか、法線まわりの回転（ラジアン）。</summary>
        public readonly double FlatToFlat;
        public readonly int Bucket;
        public readonly bool Broken;
        public readonly float Roll;
        public AsteriaCollector(double x,double y,double z,double flatToFlat,int bucket,bool broken,float roll){
            this.X=x;this.Y=y;this.Z=z;this.FlatToFlat=flatToFlat;this.Bucket=bucket;this.Broken=broken;this.Roll=roll;
        }
        public double Distance=>Math.Sqrt(this.X*this.X+this.Y*this.Y+this.Z*this.Z);
        /// <summary>主星へ向かう単位ベクトル（板の上面の法線）。</summary>
        public Vector3 Normal{get{double d=this.Distance;return new Vector3((float)(-this.X/d),(float)(-this.Y/d),(float)(-this.Z/d));}}
    }

    /// <summary>
    /// スウォーム（主星を囲む集光板。寸法表 swarm）。4,000 個を seed から決める（決定論）: 3 つの帯（内側・外側の距離 AU、軌道の傾きと昇交点）から、
    /// 帯・距離・軌道上の位置を一様に選び、六角形の対辺は対数一様 10〜100 km、70% が割れている。板の厚さは 300 m、セルは 2,000 m。
    /// 主星の位置は、惑星から見た主星の向き × 惑星の軌道半長軸（1.48 AU）。位置は静的（元期の配置）で、板は主星のまわりを回らない。
    /// </summary>
    public sealed class AsteriaSwarmModel{
        /// <summary>大きさの段の数（対数で等分した 8 段。段ごとに 1 つのメッシュを共有する）。</summary>
        public const int BucketCount=8;
        /// <summary>六角形を分けた正三角形 1 つの 1 辺の細分の上限。</summary>
        public const int MaximumSubdivision=14;

        private readonly AsteriaCollector[] collectors;

        public AsteriaSwarmModel(AsteriaWorld world){
            if(world==null){throw new ArgumentNullException(nameof(world));}
            AsteriaNode swarm=world.Node("swarm");
            double au=world.Node("constants").Number("astronomicalUnit");
            int count=(int)swarm.Number("count");
            AsteriaNode flat=swarm.Child("collectorFlatToFlat");
            this.MinimumSize=flat.Number("min");this.MaximumSize=flat.Number("max");
            this.Thickness=swarm.Number("collectorThickness");
            this.CellSize=swarm.Number("collectorCellSize");
            this.BrokenFraction=swarm.Number("brokenFraction");
            IReadOnlyList<AsteriaNode> bands=swarm.Children("bands");
            if(count<=0||bands.Count==0||!(this.MinimumSize>0)||!(this.MaximumSize>this.MinimumSize)){throw new FormatException("寸法表の swarm が不正です。");}
            uint seed=world.Seed^0x5A3Fu;
            this.collectors=new AsteriaCollector[count];
            for(int i=0;i<count;i++){
                AsteriaNode band=bands[(int)(Hash(seed,(uint)i,1)%(uint)bands.Count)];
                double r=(band.Number("innerAU")+(band.Number("outerAU")-band.Number("innerAU"))*Unit(Hash(seed,(uint)i,2)))*au;
                double theta=Unit(Hash(seed,(uint)i,3))*2*Math.PI;
                // 軌道面の中の位置 → 傾き（X 軸まわり）→ 昇交点（Z 軸まわり）
                double px=r*Math.Cos(theta),py=r*Math.Sin(theta);
                double inc=band.Number("inclinationDeg")*Math.PI/180,node=band.Number("ascendingNodeDeg")*Math.PI/180;
                double x1=px,y1=py*Math.Cos(inc),z1=py*Math.Sin(inc);
                double x=x1*Math.Cos(node)-y1*Math.Sin(node),y=x1*Math.Sin(node)+y1*Math.Cos(node),z=z1;
                double u=Unit(Hash(seed,(uint)i,4));
                double size=this.MinimumSize*Math.Pow(this.MaximumSize/this.MinimumSize,u);
                int bucket=Math.Min(BucketCount-1,(int)(u*BucketCount));
                bool broken=Unit(Hash(seed,(uint)i,5))<this.BrokenFraction;
                float roll=(float)(Unit(Hash(seed,(uint)i,6))*2*Math.PI);
                this.collectors[i]=new AsteriaCollector(x,y,z,size,bucket,broken,roll);
            }
            this.PlanetOrbitRadius=world.Node("planet").Child("orbit").Child("semiMajorAxisAU").Number("value")*au;
        }

        public IReadOnlyList<AsteriaCollector> Collectors=>this.collectors;
        public double MinimumSize{get;}
        public double MaximumSize{get;}
        public double Thickness{get;}
        public double CellSize{get;}
        public double BrokenFraction{get;}
        /// <summary>惑星の軌道半長軸（m）。主星は、惑星から見た主星の向きに、この距離にある。</summary>
        public double PlanetOrbitRadius{get;}

        /// <summary>段 bucket の六角形の対辺（m）。その段の対数の中央の大きさ。</summary>
        public double BucketSize(int bucket)=>this.MinimumSize*Math.Pow(this.MaximumSize/this.MinimumSize,(bucket+0.5)/BucketCount);

        /// <summary>最も大きく割れている集光板の番号（物語の A3 で近くから見せる。割れている板の最大の対辺。無ければ −1）。</summary>
        public int LargestBrokenIndex(){
            int best=-1;
            for(int i=0;i<this.collectors.Length;i++){
                if(this.collectors[i].Broken&&(best<0||this.collectors[i].FlatToFlat>this.collectors[best].FlatToFlat)){best=i;}
            }
            return best;
        }

        /// <summary>
        /// 板のメッシュ（局所座標: 上面の法線が +Y、板は XZ 平面。UV0 は XZ の位置（m。セルの目地を描く）、UV1.x は部位（9 = 上面、10 = 下面と側面）、UV1.y は割れた板なら 1）。
        /// 六角形（対辺 flatToFlat）を 6 つの正三角形に分け、各三角形をセル（CellSize）の大きさの小さな三角形へ細分する。割れた板は、小さな三角形を乱数（meshSeed）で約 35% 欠く。
        /// 上面と下面（反対向き）を作り、割れていない板は側面（厚さ Thickness）も作る。
        /// </summary>
        public Mesh BuildPlateMesh(double flatToFlat,bool broken,uint meshSeed){
            double circumradius=flatToFlat/Math.Sqrt(3);
            // 細分はセルの大きさ（2 km）まで。ただし 100 km の板でも三角形が増えすぎないよう、1 辺 14 分割までにする（割れた板の穴の細かさの上限）
            int n=Math.Clamp((int)Math.Round(circumradius/this.CellSize),1,MaximumSubdivision);
            float halfThickness=(float)(this.Thickness*0.5);
            var vertices=new List<Vector3>();
            var uvs=new List<Vector2>();
            var parts=new List<Vector2>();
            var triangles=new List<int>();
            void Triangle(Vector3 a,Vector3 b,Vector3 c,float part,float flag){
                int start=vertices.Count;
                foreach(Vector3 v in new[]{a,b,c}){vertices.Add(v);uvs.Add(new Vector2(v.x,v.z));parts.Add(new Vector2(part,flag));}
                triangles.Add(start);triangles.Add(start+1);triangles.Add(start+2);
            }
            float flagValue=broken?1f:0f;
            uint counter=0;
            for(int h=0;h<6;h++){
                double a0=h*Math.PI/3,a1=(h+1)*Math.PI/3;
                Vector2 c0=Vector2.zero,c1=new((float)(circumradius*Math.Cos(a0)),(float)(circumradius*Math.Sin(a0))),c2=new((float)(circumradius*Math.Cos(a1)),(float)(circumradius*Math.Sin(a1)));
                // 三角形 (c0, c1, c2) を n×n に細分: 点 (i, j) = c0 + (c1−c0) i/n + (c2−c0) j/n（i + j ≤ n）
                Vector2 P(int i,int j)=>c0+(c1-c0)*((float)i/n)+(c2-c0)*((float)j/n);
                for(int i=0;i<n;i++){
                    for(int j=0;j<n-i;j++){
                        // 上向きの小三角形 (i,j),(i+1,j),(i,j+1) と、下向き (i+1,j),(i+1,j+1)… は (i+1,j),(i,j+1),(i+1,j+1)（i + j + 1 < n のとき）
                        foreach(int kind in new[]{0,1}){
                            if(kind==1&&i+j+1>=n){continue;}
                            Vector2 p,q,r;
                            if(kind==0){p=P(i,j);q=P(i+1,j);r=P(i,j+1);}
                            else{p=P(i+1,j);q=P(i+1,j+1);r=P(i,j+1);}
                            counter++;
                            if(broken&&Unit(Hash(meshSeed,counter,7))<0.35){continue;}
                            // 上面: 法線 +Y（上から見て反時計回りが表。Unity は時計回りが表なので、巻き方を逆にする）
                            var top=new[]{new Vector3(p.x,halfThickness,p.y),new Vector3(r.x,halfThickness,r.y),new Vector3(q.x,halfThickness,q.y)};
                            Triangle(top[0],top[1],top[2],9f,flagValue);
                            Triangle(new Vector3(p.x,-halfThickness,p.y),new Vector3(q.x,-halfThickness,q.y),new Vector3(r.x,-halfThickness,r.y),10f,flagValue);
                        }
                    }
                }
                if(!broken){
                    // 側面（六角形の辺 c1→c2）
                    Vector3 s0=new(c1.x,halfThickness,c1.y),s1=new(c2.x,halfThickness,c2.y),b0=new(c1.x,-halfThickness,c1.y),b1=new(c2.x,-halfThickness,c2.y);
                    Triangle(s0,s1,b0,10f,0f);
                    Triangle(s1,b1,b0,10f,0f);
                }
            }
            var mesh=new Mesh{name="AsteriaCollector"+(broken?"Broken":"Intact")+Math.Round(flatToFlat),hideFlags=HideFlags.DontSave,indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
            mesh.SetVertices(vertices);
            mesh.SetUVs(0,uvs);
            mesh.SetUVs(1,parts);
            mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static uint Hash(uint seed,uint index,uint salt)=>AsteriaHash.Hash4(seed,index,salt,0x5AB1u);
        private static double Unit(uint h)=>AsteriaHash.Unit(h);
    }
}
