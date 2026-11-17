using System;
using UnityEngine;

namespace Omni.ProceduralTree{
    /// <summary>
    /// 広葉樹の形(<see cref="ProceduralTreeForm.Broadleaf"/>): 幹は分かれ目(<see cref="ProceduralTreeSpecies.forkHeight"/>)で主枝に分かれ、
    /// 枝は自分の長さに沿って子の枝を出す(<see cref="ProceduralTreeSpecies.branchLevels"/> 段まで)。枝先は樹冠の楕円体に収める。
    /// 最後の 2 段の細い枝に、葉の房(十字に組んだ 2 枚の板)を付ける。
    /// 揺れ: 主枝(と分かれ目より下の枝)ごとに支点と位相を持ち、その子孫は同じ支点で揺れる(ボーンも主枝ごと)。
    /// </summary>
    public static partial class ProceduralTreeGenerator{
        private struct BroadleafContext{
            public ProceduralTreeSpecies Species;
            public Vector3 CrownCenter,CrownRadii;
            public Vector4 Weights;
            public Vector4 WindAnchor;
            public float Phase,Extent;
        }

        private static void GenerateBroadleaf(ProceduralTreeMeshData data,ProceduralTreeSpecies species,ref Random random,float trunkPhase){
            float height=species.height;
            float forkY=height*species.forkHeight;
            Vector2 bendDirection=random.OnCircle();
            float bendPhase=random.Range(0,6.283f);
            Vector3 Center(float y){
                float t=y/Mathf.Max(forkY,0.1f);
                float offset=species.trunkBend*height*Mathf.Sin(t*2.2f+bendPhase)*t;
                return new Vector3(bendDirection.x*offset,y,bendDirection.y*offset);
            }
            float TrunkRadius(float y){
                float t=Mathf.Clamp01(y/Mathf.Max(forkY,0.1f));
                return species.trunkBaseRadius*(1-0.3f*t)*(1+(species.rootFlare-1)*Mathf.Exp(-y/0.45f));
            }
            // 幹のボーン(分かれ目までに並べる)
            for(int k=0;k<TrunkBones;k++){data.Bones.Add(new ProceduralTreeBone("Trunk"+k,k-1,Center(forkY*k/(TrunkBones-1))));}
            float trunkTop=forkY+TrunkRadius(forkY)*2;
            AddTube(data,species,s=>Center(s*trunkTop),s=>TrunkRadius(s*trunkTop),trunkTop,species.trunkSides,species.trunkSegments,
                (s,p)=>Vector4.zero,(s,p)=>new Vector4(0,trunkPhase,0,0),(s,p)=>TrunkWeightsAt(p.y,forkY),6.2831853f*species.trunkBaseRadius);

            var context=new BroadleafContext{
                Species=species,
                CrownCenter=new Vector3(0,(forkY*0.8f+height)*0.5f,0),
                CrownRadii=new Vector3(species.crownWidth*0.5f,(height-forkY*0.8f)*0.5f,species.crownWidth*0.5f),
            };
            // 主枝
            Vector3 fork=Center(forkY);
            float leaderRadius=TrunkRadius(forkY)*0.85f/Mathf.Sqrt(species.leaders);
            float baseAzimuth=random.Range(0,6.283f);
            for(int i=0;i<species.leaders;i++){
                float azimuth=baseAzimuth+i*6.2831853f/species.leaders+random.Range(-0.3f,0.3f);
                var horizontal=new Vector3(Mathf.Cos(azimuth),0,Mathf.Sin(azimuth));
                // 1 本だけなら真上へ(主幹がそのまま伸びる)
                float angle=(species.leaders==1?2f:species.leaderAngle+random.Range(-8f,8f))*Mathf.Deg2Rad;
                Vector3 direction=(Vector3.up*Mathf.Cos(angle)+horizontal*Mathf.Sin(angle)).normalized;
                float length=(height-forkY)*(0.8f+random.Range(-0.1f,0.1f));
                StartBranch(data,ref random,ref context,fork,direction,length,leaderRadius,forkY);
            }
            // 分かれ目より下の枝
            for(int i=0;i<species.lowerBranches;i++){
                float y=forkY*(0.55f+0.4f*(i+random.Next01())/Mathf.Max(1,species.lowerBranches));
                float azimuth=random.Range(0,6.2831853f);
                var horizontal=new Vector3(Mathf.Cos(azimuth),0,Mathf.Sin(azimuth));
                float angle=(55f+random.Range(-10f,10f))*Mathf.Deg2Rad;
                Vector3 direction=(Vector3.up*Mathf.Cos(angle)+horizontal*Mathf.Sin(angle)).normalized;
                float length=species.crownWidth*0.45f*(0.7f+0.3f*random.Next01());
                StartBranch(data,ref random,ref context,Center(y)+horizontal*TrunkRadius(y)*0.7f,direction,length,TrunkRadius(y)*0.35f,forkY);
            }
        }

        // 主枝(1 段目)を始める: ボーンと揺れの支点を決めて、枝を再帰で作る
        private static void StartBranch(ProceduralTreeMeshData data,ref Random random,ref BroadleafContext context,Vector3 start,Vector3 direction,float length,float radius,float forkY){
            int bone=data.Bones.Count;
            Vector4 parent=TrunkWeightsAt(start.y,forkY);
            float phase=random.Next01();
            var horizontal=new Vector3(direction.x,0,direction.z);
            horizontal=horizontal.sqrMagnitude>1e-6f?horizontal.normalized:Vector3.right;
            data.Bones.Add(new ProceduralTreeBone("Branch"+data.BranchCount,(int)(parent.z>=0.5f?parent.x:parent.y),start,length,phase,horizontal));
            context.Weights=new Vector4(bone,bone,1,0);
            context.WindAnchor=new Vector4(start.x,start.y,start.z,length);
            context.Phase=phase;
            context.Extent=length*1.4f;
            Branch(data,ref random,ref context,start,direction,length,radius,1);
        }

        private static void Branch(ProceduralTreeMeshData data,ref Random random,ref BroadleafContext context,Vector3 start,Vector3 direction,float length,float radius,int level){
            ProceduralTreeSpecies species=context.Species;
            data.BranchCount++;
            float up=species.branchUpCurve*length*0.3f;
            float droop=species.twigDroop*length*(level>=species.branchLevels?0.8f:0.25f*level);
            Vector3 Point(float s)=>start+direction*(s*length)+Vector3.up*(up*s*s)+Vector3.down*(droop*s*s);
            Vector3 anchor=context.WindAnchor;
            float extent=context.Extent;
            float phase=context.Phase;
            Vector4 weights=context.Weights;
            Vector4 windAnchor=context.WindAnchor;
            if(radius>0.006f&&length>0.25f){
                int segments=Mathf.Clamp(Mathf.CeilToInt(length*1.5f),3,8);
                int sides=level<=1?6:(level==2?5:4);
                AddTube(data,species,Point,s=>Mathf.Lerp(radius,radius*0.25f,s)+0.002f,length,sides,segments,
                    (s,p)=>windAnchor,(s,p)=>new Vector4(Mathf.Clamp01(Vector3.Distance(p,anchor)/extent),phase,0,0),(s,p)=>weights,
                    6.2831853f*species.trunkBaseRadius);
            }
            // 子の枝
            if(level<species.branchLevels){
                int count=Mathf.Max(level==1?2:1,Mathf.FloorToInt(length*species.childrenPerMeter*(level==1?1f:0.8f)));
                float azimuth=random.Range(0,6.283f);
                for(int i=0;i<count;i++){
                    float s=0.22f+0.73f*(i+random.Next01())/count;
                    Vector3 at=Point(s);
                    Vector3 tangent=(Point(Mathf.Min(s+0.02f,1))-Point(Mathf.Max(s-0.02f,0))).normalized;
                    azimuth+=GoldenAngle;
                    Vector3 side=Perpendicular(tangent,azimuth);
                    float angle=(species.childAngle+random.Range(-10f,10f))*Mathf.Deg2Rad;
                    Vector3 childDirection=(tangent*Mathf.Cos(angle)+side*Mathf.Sin(angle)+Vector3.up*(0.25f*species.branchUpCurve)).normalized;
                    float childLength=(1-s)*length*species.childLengthRatio*(0.8f+0.4f*random.Next01())+0.3f;
                    childLength=FitCrown(context,at,childDirection,childLength);
                    if(childLength<0.15f){continue;}
                    float childRadius=Mathf.Lerp(radius,radius*0.25f,s)*0.75f*Mathf.Sqrt(Mathf.Clamp01(childLength/Mathf.Max(length*(1-s),1e-3f)));
                    Branch(data,ref random,ref context,at,childDirection,childLength,childRadius,level+1);
                    // 再帰で書き換わらないように戻す
                    context.WindAnchor=windAnchor;context.Phase=phase;context.Weights=weights;context.Extent=extent;
                }
            }
            // 葉の房: 最後の 2 段の枝に
            if(level>=species.branchLevels-1){
                int clusters=Mathf.Max(1,Mathf.RoundToInt(length*species.leafClustersPerMeter*(level==species.branchLevels?1f:0.5f)));
                for(int i=0;i<clusters;i++){
                    float s=0.3f+0.7f*(i+random.Next01())/clusters;
                    Vector3 p=Point(s)+random.InSphere()*species.leafClusterSize*0.25f;
                    AddLeafCluster(data,ref random,context,p,species.leafClusterSize*(0.8f+0.4f*random.Next01()),windAnchor,anchor,extent,phase,weights);
                }
                // 枝先にも
                AddLeafCluster(data,ref random,context,Point(1),species.leafClusterSize,windAnchor,anchor,extent,phase,weights);
            }
        }

        // 子の枝の長さを、枝先が樹冠の楕円体に収まるよう縮める(何度か半分に分けて探す)
        private static float FitCrown(BroadleafContext context,Vector3 start,Vector3 direction,float length){
            bool Inside(Vector3 p){
                Vector3 d=p-context.CrownCenter;
                d.x/=context.CrownRadii.x;d.y/=context.CrownRadii.y;d.z/=context.CrownRadii.z;
                return d.sqrMagnitude<=1f;
            }
            if(Inside(start+direction*length)){return length;}
            if(!Inside(start)){return length*0.3f;}
            float low=0,high=length;
            for(int i=0;i<6;i++){float mid=(low+high)*0.5f;if(Inside(start+direction*mid)){low=mid;}else{high=mid;}}
            return low;
        }

        // tangent に垂直な向きを、方位 azimuth で回して返す
        private static Vector3 Perpendicular(Vector3 tangent,float azimuth){
            Vector3 a=Mathf.Abs(tangent.y)<0.9f?Vector3.up:Vector3.right;
            Vector3 u=Vector3.Cross(tangent,a).normalized;
            Vector3 v=Vector3.Cross(tangent,u);
            return u*Mathf.Cos(azimuth)+v*Mathf.Sin(azimuth);
        }

        // 葉の房: 十字に組んだ 2 枚の板(それぞれ 4 頂点)。絵は縦長(下 v = 0 が付け根)。法線は樹冠の中心から外向き(ふんわりした陰影)。
        private static void AddLeafCluster(ProceduralTreeMeshData data,ref Random random,BroadleafContext context,Vector3 center,float size,
            Vector4 windAnchor,Vector3 anchor,float extent,float phase,Vector4 weights){
            Vector3 outward=(center-context.CrownCenter);
            outward.y*=0.6f;
            outward=(outward.normalized+Vector3.up*0.4f).normalized;
            // 房の向き: 外向きに少し垂れる。縦の軸のまわりをばらつかせる
            Vector3 axis=(outward+Vector3.down*0.3f+random.InSphere()*0.5f).normalized;
            Vector3 across=Vector3.Cross(axis,Vector3.up);
            if(across.sqrMagnitude<1e-4f){across=Vector3.right;}
            across.Normalize();
            Vector3 third=Vector3.Cross(axis,across).normalized;
            float along=Mathf.Clamp01(Vector3.Distance(center,anchor)/extent);
            Vector3 baseCenter=center-axis*size*0.5f;
            for(int q=0;q<2;q++){
                Vector3 w=(q==0?across:third)*size*0.3f;
                Vector3 l=axis*size;
                Vector3 face=Vector3.Cross(l,w).normalized;
                if(Vector3.Dot(face,outward)<0){face=-face;}
                int i0=data.Positions.Count;
                Vector3[] corners={baseCenter-w,baseCenter+w,baseCenter+l+w,baseCenter+l-w};
                Vector2[] uvs={new Vector2(0,0),new Vector2(1,0),new Vector2(1,1),new Vector2(0,1)};
                for(int k=0;k<4;k++){
                    data.Positions.Add(corners[k]);
                    data.Normals.Add((face*0.35f+outward*0.65f).normalized);
                    Vector3 t=w.normalized;
                    data.Tangents.Add(new Vector4(t.x,t.y,t.z,1));
                    data.Uv.Add(uvs[k]);
                    data.WindAnchor.Add(windAnchor);
                    data.WindParams.Add(new Vector4(along,phase,k<2?0.4f:1f,0));
                    data.BoneWeights.Add(weights);
                }
                data.SprayIndices.AddRange(new[]{i0,i0+1,i0+2,i0,i0+2,i0+3});
                data.SprayCount++;
            }
        }

        // 管(幹と枝): 中心線 point(s)、半径 radius(s)。揺れの値とボーンの重みは、s と位置から関数で決める。
        private static void AddTube(ProceduralTreeMeshData data,ProceduralTreeSpecies species,Func<float,Vector3> point,Func<float,float> radius,float length,int sides,int segments,
            Func<float,Vector3,Vector4> windAnchor,Func<float,Vector3,Vector4> windParams,Func<float,Vector3,Vector4> weights,float uvCircumference){
            int start=data.Positions.Count;
            for(int i=0;i<=segments;i++){
                float s=(float)i/segments;
                Vector3 p=point(s);
                Vector3 axis=(point(Mathf.Min(s+0.02f,1))-point(Mathf.Max(s-0.02f,0))).normalized;
                Vector3 reference=Mathf.Abs(axis.y)<0.95f?Vector3.up:Vector3.right;
                Vector3 side=Vector3.Cross(axis,reference).normalized;
                Vector3 upward=Vector3.Cross(side,axis);
                float r=radius(s);
                for(int j=0;j<=sides;j++){
                    float a=6.2831853f*j/sides;
                    Vector3 radial=side*Mathf.Cos(a)+upward*Mathf.Sin(a);
                    data.Positions.Add(p+radial*r);
                    data.Normals.Add(radial);
                    data.Tangents.Add(new Vector4(axis.x,axis.y,axis.z,1));
                    data.Uv.Add(new Vector2((float)j/sides*Mathf.Max(r/species.trunkBaseRadius,0.15f),s*length/uvCircumference));
                    data.WindAnchor.Add(windAnchor(s,p));
                    data.WindParams.Add(windParams(s,p));
                    data.BoneWeights.Add(weights(s,p));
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
    }
}
