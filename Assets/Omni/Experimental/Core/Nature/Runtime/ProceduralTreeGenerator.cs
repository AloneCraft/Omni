using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.ProceduralTree{
    /// <summary>
    /// 木の 1 つのボーン(物体空間の位置。回転は持たない)。親は <see cref="Parent"/>(根は −1)。
    /// 枝のボーンは <see cref="Length"/>(枝の長さ、幹は 0)、<see cref="Phase"/>(揺れの位相 0〜1)、<see cref="Direction"/>(枝の水平の向き)を持つ。
    /// </summary>
    public readonly struct ProceduralTreeBone{
        public readonly string Name;
        public readonly int Parent;
        public readonly Vector3 Position;
        public readonly float Length,Phase;
        public readonly Vector3 Direction;
        public ProceduralTreeBone(string name,int parent,Vector3 position,float length=0,float phase=0,Vector3 direction=default){
            this.Name=name;this.Parent=parent;this.Position=position;this.Length=length;this.Phase=phase;this.Direction=direction;
        }
    }

    /// <summary>
    /// 生成した木のメッシュの中身(物体空間。Y が上、根元が原点)。submesh 0 = 樹皮(幹と枝)、1 = 小枝の板。
    /// 揺れの値(シェーダーとボーンの風が同じ式で使う):
    /// <see cref="WindAnchor"/> = 揺れの支点(枝の付け根。幹は原点)と枝の長さ(幹は 0)、
    /// <see cref="WindParams"/> = (枝に沿った位置 0〜1、枝の位相 0〜1、小枝の震えの重み 0〜1、樹冠の奥の深さ 0〜1)。
    /// 樹冠の奥の深さは揺れには使わない(葉の陰の近似。<see cref="ProceduralTreeGenerator.ComputeCrownDepth"/>)。
    /// </summary>
    public sealed class ProceduralTreeMeshData{
        public readonly List<Vector3> Positions=new List<Vector3>();
        public readonly List<Vector3> Normals=new List<Vector3>();
        public readonly List<Vector4> Tangents=new List<Vector4>();
        public readonly List<Vector2> Uv=new List<Vector2>();
        public readonly List<Vector4> WindAnchor=new List<Vector4>();
        public readonly List<Vector4> WindParams=new List<Vector4>();
        /// <summary>(ボーン A、ボーン B、A の重み、0)。B の重みは 1 − A。</summary>
        public readonly List<Vector4> BoneWeights=new List<Vector4>();
        public readonly List<int> BarkIndices=new List<int>();
        public readonly List<int> SprayIndices=new List<int>();
        public readonly List<ProceduralTreeBone> Bones=new List<ProceduralTreeBone>();
        public float Height;
        public int BranchCount,SprayCount;

        /// <summary>Unity のメッシュにする。withBones = true でボーンの重みと bindpose を入れる(ベイク用)。</summary>
        public Mesh ToMesh(string name,bool withBones){
            var mesh=new Mesh{name=name};
            if(this.Positions.Count>65535){mesh.indexFormat=IndexFormat.UInt32;}
            mesh.SetVertices(this.Positions);
            mesh.SetNormals(this.Normals);
            mesh.SetTangents(this.Tangents);
            mesh.SetUVs(0,this.Uv);
            mesh.SetUVs(2,this.WindAnchor);
            mesh.SetUVs(3,this.WindParams);
            mesh.subMeshCount=2;
            mesh.SetTriangles(this.BarkIndices,0,false);
            mesh.SetTriangles(this.SprayIndices,1,false);
            if(withBones){
                var weights=new BoneWeight[this.Positions.Count];
                for(int i=0;i<weights.Length;i++){
                    Vector4 w=this.BoneWeights[i];
                    weights[i]=new BoneWeight{boneIndex0=(int)w.x,weight0=w.z,boneIndex1=(int)w.y,weight1=1-w.z};
                }
                mesh.boneWeights=weights;
                var bindposes=new Matrix4x4[this.Bones.Count];
                for(int i=0;i<bindposes.Length;i++){bindposes[i]=Matrix4x4.Translate(-this.Bones[i].Position);}
                mesh.bindposes=bindposes;
            }
            mesh.RecalculateBounds();
            // 揺れで少しはみ出す分
            Bounds bounds=mesh.bounds;bounds.Expand(this.Height*0.1f);mesh.bounds=bounds;
            return mesh;
        }
    }

    /// <summary>
    /// パラメーター(<see cref="ProceduralTreeSpecies"/>)と種から、木のメッシュの中身を作る。決定論(同じ引数で同じ結果。乱数は自前の xorshift)。
    /// 形(トウヒ): 幹は先細りの多角柱。枝は幹のまわりに輪で出て、垂れ下がり、先が少し反る。枝に沿って、針の房の絵を貼る「V 字に折った板」を並べる。
    /// </summary>
    public static partial class ProceduralTreeGenerator{
        /// <summary>ボーンにする幹の節の数。</summary>
        public const int TrunkBones=6;
        private const float GoldenAngle=2.39996323f;

        public static ProceduralTreeMeshData Generate(ProceduralTreeSpecies species,int seed){
            if(species==null){throw new ArgumentNullException(nameof(species));}
            var data=new ProceduralTreeMeshData{Height=species.height};
            var random=new Random((uint)seed*0x9E3779B9u^0x7A3C51E1u);
            float trunkPhase=random.Next01();
            if(species.form==ProceduralTreeForm.Broadleaf){
                GenerateBroadleaf(data,species,ref random,trunkPhase);
                ComputeCrownDepth(data);
                return data;
            }
            Vector2 bendDirection=random.OnCircle();
            float bendPhase=random.Range(0,6.283f);
            // 幹の中心線(高さ y での横ずれ)
            Vector3 Center(float y){
                float t=y/species.height;
                float offset=species.trunkBend*species.height*Mathf.Sin(t*2.6f+bendPhase)*t;
                return new Vector3(bendDirection.x*offset,y,bendDirection.y*offset);
            }
            float TrunkRadius(float y){
                float t=Mathf.Clamp01(y/species.height);
                float r=Mathf.Lerp(species.trunkBaseRadius,species.trunkTopRadius,Mathf.Pow(t,0.85f));
                return r*(1+(species.rootFlare-1)*Mathf.Exp(-y/0.45f));
            }
            // 幹のボーン
            for(int k=0;k<TrunkBones;k++){
                float y=species.height*k/TrunkBones;
                data.Bones.Add(new ProceduralTreeBone("Trunk"+k,k-1,Center(y)));
            }
            AddTrunk(data,species,Center,TrunkRadius,trunkPhase);

            // 枝
            float crownStart=species.height*species.crownBase;
            float crownHeight=species.height-crownStart;
            int whorl=0;
            for(float y=crownStart;y<species.height-0.15f;y+=species.whorlSpacing,whorl++){
                float baseAzimuth=whorl*GoldenAngle;
                for(int j=0;j<species.branchesPerWhorl;j++){
                    float wy=Mathf.Min(y+random.Range(-0.12f,0.12f)*species.whorlSpacing,species.height-0.1f);
                    float azimuth=baseAzimuth+j*6.2831853f/species.branchesPerWhorl+random.Range(-0.3f,0.3f)*species.branchJitter;
                    AddBranch(data,species,ref random,Center,TrunkRadius,wy,azimuth,1f,true,crownStart,crownHeight);
                }
                for(int m=0;m<species.branchesBetweenWhorls;m++){
                    float by=y+species.whorlSpacing*(m+1)/(species.branchesBetweenWhorls+1);
                    if(by>=species.height-0.15f){break;}
                    AddBranch(data,species,ref random,Center,TrunkRadius,by,random.Range(0,6.2831853f),0.45f,false,crownStart,crownHeight);
                }
            }
            // 幹の頂の小枝
            Vector3 top=Center(species.height);
            for(int i=0;i<species.leaderSprays;i++){
                float a=i*6.2831853f/Mathf.Max(1,species.leaderSprays)+random.Range(-0.4f,0.4f);
                var outward=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                Vector3 start=top-Vector3.up*(species.sprayLength*(0.4f+0.3f*i/Mathf.Max(1,species.leaderSprays)));
                Vector3 direction=(Vector3.up*1.6f+outward).normalized;
                AddSpray(data,species,start,start+direction*species.sprayLength*0.8f,species.sprayHalfWidth*0.35f,
                    Vector3.zero,0,0,0.9f,trunkPhase,TrunkWeights(species.height),outward);
            }
            ComputeCrownDepth(data);
            return data;
        }

        /// <summary>樹冠の深さを測る高さの刻み(m)。</summary>
        private const float CrownSlab=0.5f;

        /// <summary>
        /// 頂点ごとの「樹冠の奥の深さ」(0 = 外側、1 = 幹の軸)を <see cref="ProceduralTreeMeshData.WindParams"/> の w に入れる。
        /// 樹冠の外側は、高さ <see cref="CrownSlab"/> m ごとに小枝の板がいちばん遠くまで張り出す、幹の軸(物体の Y 軸)からの距離(上下の刻みとなめらかにつなぐ)。
        /// 深さ = 1 − 軸からの距離 ÷ 外側の距離。小枝の無い高さ(樹冠の下の幹)は 0。
        /// 葉の陰の近似: 本物の木では、樹冠の中の幹と枝は外側の葉に遮られて暗い。影を描かない代わりに、シェーダーがこの値で暗くする。
        /// 古い資産(この値が無い)では 0 なので、暗くしない。
        /// </summary>
        public static void ComputeCrownDepth(ProceduralTreeMeshData data){
            int slabs=Mathf.Max(1,Mathf.CeilToInt(data.Height*1.2f/CrownSlab)+1);
            var reach=new float[slabs];
            int Slab(float y)=>Mathf.Clamp(Mathf.FloorToInt(y/CrownSlab),0,slabs-1);
            float Radial(Vector3 p)=>Mathf.Sqrt(p.x*p.x+p.z*p.z);
            foreach(int index in data.SprayIndices){
                Vector3 p=data.Positions[index];
                int s=Slab(p.y);
                reach[s]=Mathf.Max(reach[s],Radial(p));
            }
            // 刻みの間をなめらかに(上下 2 刻みの最大。外側の小枝が少ない刻みで、急に深さが変わらない)
            var smooth=new float[slabs];
            for(int s=0;s<slabs;s++){
                float r=0;
                for(int k=-2;k<=2;k++){int t=s+k;if(t>=0&&t<slabs){r=Mathf.Max(r,reach[t]*(1-0.15f*Mathf.Abs(k)));}}
                smooth[s]=r;
            }
            for(int i=0;i<data.Positions.Count;i++){
                Vector3 p=data.Positions[i];
                float outer=smooth[Slab(p.y)];
                float depth=outer>0.3f?Mathf.Clamp01(1-Radial(p)/outer):0;
                Vector4 w=data.WindParams[i];
                w.w=depth;
                data.WindParams[i]=w;
            }
        }

        // 幹の高さ y のボーンの重み(隣り合う 2 つの幹の節の間を線形に)。height は幹の節を並べる高さの範囲。
        private static Vector4 TrunkWeightsAt(float y,float height){
            float f=Mathf.Clamp(y/height*TrunkBones,0,TrunkBones-1);
            int a=Mathf.Min((int)f,TrunkBones-1);
            int b=Mathf.Min(a+1,TrunkBones-1);
            return new Vector4(a,b,1-(f-a),0);
        }
        private static Vector4 TrunkWeights(float y)=>new Vector4(TrunkBones-1,TrunkBones-1,1,0);

        private static void AddTrunk(ProceduralTreeMeshData data,ProceduralTreeSpecies species,Func<float,Vector3> center,Func<float,float> radius,float phase){
            int sides=species.trunkSides,segments=species.trunkSegments;
            int start=data.Positions.Count;
            float circumference=6.2831853f*species.trunkBaseRadius;
            for(int i=0;i<=segments;i++){
                // 根元を細かく(張り出しの曲がり)
                float t=Mathf.Pow((float)i/segments,1.3f);
                float y=t*species.height;
                Vector3 c=center(y);
                Vector3 next=center(Mathf.Min(y+0.1f,species.height));
                Vector3 axis=next-c;
                // 最後の輪(y = 高さ)は next が c と同じ位置になり、軸が長さ 0 になる。接線(軸と半径の外積)も 0 になり、シェーダーの方向の変換が NaN を出して、
                // ブルームが周りへ広げ、てっぺんの細い幹の所に白いにじみと黒い縦の線が出た(2026-11-20)。そのときは 1 つ手前の輪からの向きにする。
                if(axis.sqrMagnitude<1e-10f){axis=c-center(Mathf.Max(y-0.1f,0f));}
                axis=axis.normalized;
                float r=radius(y);
                for(int j=0;j<=sides;j++){
                    float a=6.2831853f*j/sides;
                    var radial=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                    radial=(radial-axis*Vector3.Dot(radial,axis)).normalized;
                    data.Positions.Add(c+radial*r);
                    data.Normals.Add(radial);
                    Vector3 tangent=Vector3.Cross(axis,radial).normalized;
                    data.Tangents.Add(new Vector4(tangent.x,tangent.y,tangent.z,1));
                    data.Uv.Add(new Vector2((float)j/sides,y/circumference));
                    data.WindAnchor.Add(Vector4.zero);
                    data.WindParams.Add(new Vector4(0,phase,0,0));
                    data.BoneWeights.Add(TrunkWeightsAt(y,species.height));
                }
            }
            for(int i=0;i<segments;i++){
                for(int j=0;j<sides;j++){
                    int a=start+i*(sides+1)+j,b=a+1,c=a+sides+1,d=c+1;
                    data.BarkIndices.Add(a);data.BarkIndices.Add(c);data.BarkIndices.Add(b);
                    data.BarkIndices.Add(b);data.BarkIndices.Add(c);data.BarkIndices.Add(d);
                }
            }
        }

        private static void AddBranch(ProceduralTreeMeshData data,ProceduralTreeSpecies species,ref Random random,Func<float,Vector3> center,Func<float,float> trunkRadius,
            float y,float azimuth,float lengthScale,bool ownBone,float crownStart,float crownHeight){
            float t=Mathf.Clamp01((y-crownStart)/crownHeight);
            float length=Mathf.Lerp(species.topBranchLength,species.bottomBranchLength,Mathf.Pow(1-t,species.crownShape))*lengthScale;
            length*=1+random.Range(-0.25f,0.25f)*species.branchJitter;
            if(length<0.05f){return;}
            var horizontal=new Vector3(Mathf.Cos(azimuth),0,Mathf.Sin(azimuth));
            // 下の枝は水平より少し下向き、頂に近い枝ほど上を向く
            float angle=Mathf.Lerp(species.branchAngle,species.topBranchAngle,Mathf.Pow(t,1.2f))+random.Range(-8f,8f)*species.branchJitter;
            float radians=angle*Mathf.Deg2Rad;
            Vector3 direction=(Vector3.up*Mathf.Cos(radians)+horizontal*Mathf.Sin(radians)).normalized;
            Vector3 anchor=center(y)+horizontal*trunkRadius(y)*0.8f;
            float droop=species.branchDroop*(0.5f+0.5f*(1-t))*length;
            float tipUp=species.branchTipUp*length;
            Vector3 Point(float s)=>anchor+direction*(s*length)+Vector3.down*(droop*s*s)+Vector3.up*(tipUp*s*s*s);
            float phase=random.Next01();
            Vector4 weights;
            if(ownBone){
                int bone=data.Bones.Count;
                Vector4 parent=TrunkWeightsAt(y,species.height);
                data.Bones.Add(new ProceduralTreeBone("Branch"+data.BranchCount,(int)(parent.z>=0.5f?parent.x:parent.y),anchor,length,phase,horizontal));
                weights=new Vector4(bone,bone,1,0);
            }else{
                weights=TrunkWeightsAt(y,species.height);
            }
            data.BranchCount++;
            var windAnchor=new Vector4(anchor.x,anchor.y,anchor.z,length);
            // 枝の管
            float baseRadius=Mathf.Max(0.006f,species.branchRadiusRatio*species.trunkBaseRadius*Mathf.Sqrt(length/species.bottomBranchLength));
            if(length>0.8f){
                int sides=species.branchSides,segments=species.branchSegments;
                int start=data.Positions.Count;
                for(int i=0;i<=segments;i++){
                    float s=(float)i/segments;
                    Vector3 p=Point(s);
                    Vector3 axis=(Point(Mathf.Min(s+0.02f,1))-Point(Mathf.Max(s-0.02f,0))).normalized;
                    Vector3 side=Vector3.Cross(axis,Vector3.up).normalized;
                    Vector3 up=Vector3.Cross(side,axis);
                    float r=Mathf.Lerp(baseRadius,0.003f,s);
                    for(int j=0;j<=sides;j++){
                        float a=6.2831853f*j/sides;
                        Vector3 radial=side*Mathf.Cos(a)+up*Mathf.Sin(a);
                        data.Positions.Add(p+radial*r);
                        data.Normals.Add(radial);
                        data.Tangents.Add(new Vector4(axis.x,axis.y,axis.z,1));
                        data.Uv.Add(new Vector2((float)j/sides*0.25f,s*length/(6.2831853f*species.trunkBaseRadius)));
                        data.WindAnchor.Add(windAnchor);
                        data.WindParams.Add(new Vector4(s,phase,0,0));
                        data.BoneWeights.Add(weights);
                    }
                }
                for(int i=0;i<segments;i++){
                    for(int j=0;j<sides;j++){
                        int a=start+i*(sides+1)+j,b=a+1,c=a+sides+1,d=c+1;
                        data.BarkIndices.Add(a);data.BarkIndices.Add(c);data.BarkIndices.Add(b);
                        data.BarkIndices.Add(b);data.BarkIndices.Add(c);data.BarkIndices.Add(d);
                    }
                }
            }
            // 小枝の板: 付け根の少し先から枝先の少し先まで
            float step=species.sprayLength*species.sprayOverlap;
            float firstS=Mathf.Min(0.12f,0.5f);
            int count=Mathf.Max(1,Mathf.CeilToInt((length*(1-firstS))/step));
            Vector3 outward=horizontal;
            // 枝の左右の向き(水平)
            Vector3 lateral=Vector3.Cross(Vector3.up,horizontal).normalized;
            float sideAngle=species.sideSprayAngle*Mathf.Deg2Rad;
            // 下の枝ほど、小枝が垂れ下がる(櫛の形)
            float hanging=species.hangingSprays*Mathf.Clamp01(1.2f-1.6f*t);
            for(int i=0;i<count;i++){
                float s0=firstS+(1-firstS)*i/count;
                float s1=Mathf.Min(s0+species.sprayLength/length,1.08f);
                // 枝の根元ほど小枝は長く、先ほど短い。短い枝は全体に狭い。
                float width=species.sprayHalfWidth*Mathf.Clamp(length/2f,0.35f,1f)*(1-0.55f*s0)*(1+random.Range(-0.15f,0.15f));
                AddSpray(data,species,Point(s0),Point(s1),width,windAnchor,s0,Mathf.Min(s1,1),1,phase,weights,outward,random.Range(-12f,12f));
                // 左右へ斜め前向きに出る小枝(2 次の枝)
                float side=species.sideSprayLength*Mathf.Clamp(length/2.5f,0.3f,1f)*(1-0.7f*s0);
                if(side>0.15f){
                    Vector3 axis=(Point(Mathf.Min(s0+0.05f,1))-Point(s0)).normalized;
                    for(int f=-1;f<=1;f+=2){
                        Vector3 dir=(axis*Mathf.Cos(sideAngle)+lateral*(f*Mathf.Sin(sideAngle))+Vector3.down*0.25f).normalized;
                        float len=side*(1+random.Range(-0.2f,0.2f));
                        Vector3 start=Point(s0);
                        AddSpray(data,species,start,start+dir*len,width,windAnchor,s0,Mathf.Min(s0+len/length,1),1,phase,weights,outward,random.Range(-20f,20f));
                    }
                }
                // 垂れ下がる小枝
                if(hanging>0&&random.Next01()<hanging){
                    Vector3 start=Point(Mathf.Min(s0+0.5f*species.sprayLength/length,1));
                    Vector3 dir=(Vector3.down*0.9f+horizontal*0.25f+lateral*random.Range(-0.3f,0.3f)).normalized;
                    float len=species.hangingLength*(0.6f+0.6f*random.Next01())*(1-0.5f*s0);
                    AddSpray(data,species,start,start+dir*len,width*0.6f,windAnchor,s0,s0,1,phase,weights,outward,random.Range(-30f,30f));
                }
            }
        }

        // 小枝の板: 中心線(start → end)の左右に、垂れた翼を持つ V 字の板(6 頂点、4 三角形)。
        // 絵は、中心(u = 0.5)に茎が通り、左右(u = 0、1)へ針が広がる。法線は翼の面の向きと、幹から外向きの向きを混ぜる(ふんわりした陰影)。
        private static void AddSpray(ProceduralTreeMeshData data,ProceduralTreeSpecies species,Vector3 start,Vector3 end,float halfWidth,
            Vector4 windAnchor,float along0,float along1,float flutter,float phase,Vector4 weights,Vector3 outward,float rollDegrees=0){
            Vector3 axis=end-start;
            float length=axis.magnitude;
            if(length<1e-4f){return;}
            axis/=length;
            Vector3 side=Vector3.Cross(Vector3.up,axis);
            if(side.sqrMagnitude<1e-6f){side=Vector3.Cross(Vector3.forward,axis);}
            side.Normalize();
            Vector3 up=Vector3.Cross(axis,side).normalized;
            if(up.y<0){up=-up;side=-side;}
            float roll=rollDegrees*Mathf.Deg2Rad;
            Vector3 rolledSide=side*Mathf.Cos(roll)+up*Mathf.Sin(roll);
            Vector3 rolledUp=Vector3.Cross(axis,rolledSide).normalized;
            if(rolledUp.y<0){rolledUp=-rolledUp;}
            float droop=species.sprayDroop*Mathf.Deg2Rad;
            Vector3 left=(-rolledSide*Mathf.Cos(droop)-rolledUp*Mathf.Sin(droop))*halfWidth;
            Vector3 right=(rolledSide*Mathf.Cos(droop)-rolledUp*Mathf.Sin(droop))*halfWidth;
            Vector3 bent=(outward*0.7f+Vector3.up*0.5f).normalized;
            Vector3 leftNormal=Vector3.Cross(axis,left).normalized;if(leftNormal.y<0){leftNormal=-leftNormal;}
            Vector3 rightNormal=Vector3.Cross(right,axis).normalized;if(rightNormal.y<0){rightNormal=-rightNormal;}
            int i0=data.Positions.Count;
            void Vertex(Vector3 p,Vector3 face,Vector2 uv,float along,float flutterWeight){
                data.Positions.Add(p);
                data.Normals.Add((face*0.45f+bent*0.55f).normalized);
                data.Tangents.Add(new Vector4(rolledSide.x,rolledSide.y,rolledSide.z,1));
                data.Uv.Add(uv);
                data.WindAnchor.Add(windAnchor);
                data.WindParams.Add(new Vector4(along,phase,flutterWeight*flutter,0));
                data.BoneWeights.Add(weights);
            }
            Vertex(start,rolledUp,new Vector2(0.5f,0),along0,0.2f);
            Vertex(end,rolledUp,new Vector2(0.5f,1),along1,0.5f);
            Vertex(start+left,leftNormal,new Vector2(0,0),along0,1);
            Vertex(end+left*0.6f,leftNormal,new Vector2(0,1),along1,1);
            Vertex(start+right,rightNormal,new Vector2(1,0),along0,1);
            Vertex(end+right*0.6f,rightNormal,new Vector2(1,1),along1,1);
            int cs=i0,ce=i0+1,ls=i0+2,le=i0+3,rs=i0+4,re=i0+5;
            data.SprayIndices.AddRange(new[]{cs,ls,le, cs,le,ce, cs,ce,re, cs,re,rs});
            data.SprayCount++;
        }

        /// <summary>決定論の乱数(xorshift32)。</summary>
        private struct Random{
            private uint state;
            public Random(uint seed){this.state=seed==0?0x6D2B79F5u:seed;for(int i=0;i<4;i++){this.NextUInt();}}
            public uint NextUInt(){uint x=this.state;x^=x<<13;x^=x>>17;x^=x<<5;this.state=x;return x;}
            public float Next01()=>(this.NextUInt()>>8)*(1f/16777216f);
            public float Range(float a,float b)=>a+(b-a)*this.Next01();
            public Vector2 OnCircle(){float a=this.Range(0,6.2831853f);return new Vector2(Mathf.Cos(a),Mathf.Sin(a));}
            public Vector3 InSphere(){
                for(int i=0;i<8;i++){var v=new Vector3(this.Range(-1,1),this.Range(-1,1),this.Range(-1,1));if(v.sqrMagnitude<=1){return v;}}
                return Vector3.zero;
            }
        }
    }
}
