using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using VirtualizedGeometry;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>geomorph(DevelopmentDocs/Plans/VirtualGeometryNaniteMigration.md §2.3.4)の CPU 側の規則と、親の頂点への対応(頂点 shader と同じ規則)。</summary>
    public sealed class PlanetCellMorphTests{
        private const int N=64;
        private const float Radius=1737400f;

        [Test]
        public void TheDisplacementBoundContainsEveryIntermediateMorphedVertex(){
            var ownCenter=new Vector3(7,-3,2);
            var parentCenter=new Vector3(-11,5,6);
            const float ownRadius=4f,parentRadius=13f,maximumAmount=0.7f;
            float padding=PlanetCellMorph.DisplacementBound(ownCenter,ownRadius,parentCenter,parentRadius,maximumAmount);
            var random=new System.Random(71);
            for(int i=0;i<1000;i++){
                var u=new Vector3((float)random.NextDouble()*2-1,(float)random.NextDouble()*2-1,(float)random.NextDouble()*2-1).normalized;
                var v=new Vector3((float)random.NextDouble()*2-1,(float)random.NextDouble()*2-1,(float)random.NextDouble()*2-1).normalized;
                Vector3 own=ownCenter+u*ownRadius,target=parentCenter+v*parentRadius;
                Vector3 morphed=Vector3.Lerp(own,target,maximumAmount*(float)random.NextDouble());
                Assert.That(Vector3.Distance(morphed,own),Is.LessThanOrEqualTo(padding+1e-5f));
            }
            Assert.That(PlanetCellMorph.DisplacementBound(ownCenter,ownRadius,parentCenter,parentRadius,0),Is.Zero);
            Assert.That(System.Runtime.InteropServices.Marshal.SizeOf<VirtualGeometryInstanceData>(),Is.EqualTo(VirtualGeometryInstanceData.Stride),"カリングの padding に既存の予約領域を使い、GPU record の stride を保つ");
        }

        // ---- 寄せる割合 ----
        [Test]
        public void TheAmountIsOneNearTheTargetAndZeroAtTwiceTheTarget_AndNeverIncreasesWithTheParentError(){
            const float target=4f,hysteresis=0.1f;
            Assert.That(PlanetCellMorph.Amount(target*0.5f,target,hysteresis),Is.EqualTo(1f),"親が目標より細かく見える(合併に近い)");
            Assert.That(PlanetCellMorph.Amount(target*(1f-hysteresis),target,hysteresis),Is.EqualTo(1f).Within(1e-6f));
            Assert.That(PlanetCellMorph.Amount(target*(1f+hysteresis),target,hysteresis),Is.EqualTo(1f).Within(1e-6f),"split の閾値ちょうどで 1(入れ替わっても形が跳ばない)");
            Assert.That(PlanetCellMorph.Amount(target*2f,target,hysteresis),Is.EqualTo(0f).Within(1e-6f));
            Assert.That(PlanetCellMorph.Amount(target*10f,target,hysteresis),Is.EqualTo(0f));
            float previous=1f;
            for(float error=0f;error<=10f;error+=0.05f){
                float amount=PlanetCellMorph.Amount(error,target,hysteresis);
                Assert.That(amount,Is.LessThanOrEqualTo(previous+1e-6f),"誤差 "+error);
                previous=amount;
            }
            Assert.That(PlanetCellMorph.Amount(float.NaN,target,hysteresis),Is.EqualTo(0f));
        }

        // ---- 隅の強制 ----
        private static readonly PlanetCellKey Key=new PlanetCellKey(2,5,new PlanetCellCoordinate(11UL,0u),new PlanetCellCoordinate(13UL,0u));

        [Test]
        public void ACornerNextToACoarserCellIsPinnedToTheParent_AndOtherCornersKeepTheirOwnAmount(){
            // X が偶数の Cell。左の隣(−u)の親が自分を含まない粗い Cell で、隅 0(0,0)・隅 2(0,N)がその辺に接する。
            var key=new PlanetCellKey(2,5,new PlanetCellCoordinate(12UL,0u),new PlanetCellCoordinate(13UL,0u));
            PlanetCellKey coarse=key.Neighbor(0).Parent();
            Assert.That(coarse.Contains(key),Is.False);
            Func<PlanetCellKey,int> cover=cell=>coarse.Contains(cell)?coarse.Level:cell.Level;
            var errors=new[]{8f,8f,8f,8f};   // 親の誤差が大きい = 自分の形(0)
            var amounts=new float[4];
            PlanetCellMorph.CornerAmounts(in key,errors,4f,0.1f,cover,amounts);
            Assert.That(amounts[0],Is.EqualTo(1f),"粗い隣に接する隅");
            Assert.That(amounts[2],Is.EqualTo(1f),"粗い隣に接する隅");
            Assert.That(amounts[1],Is.EqualTo(0f).Within(1e-6f));
            Assert.That(amounts[3],Is.EqualTo(0f).Within(1e-6f));
            // 辺の中ほどの点は、2 隅の双線形なので、辺全体が 1(粗い辺に載る)
            for(int j=0;j<=N;j+=8){Assert.That(PlanetCellMorph.Interpolate(amounts,N,0,j),Is.EqualTo(1f).Within(1e-6f),"左の辺 j="+j);}
            Assert.That(PlanetCellMorph.Interpolate(amounts,N,N,N/2),Is.EqualTo(0f).Within(1e-6f),"右の辺");
        }

        [Test]
        public void ACoarserDiagonalCellAloneAlsoPinsTheSharedCorner(){
            PlanetCellKey coarse=Key.Neighbor(1).Neighbor(3).Parent();   // 右上の対角
            Func<PlanetCellKey,int> cover=cell=>coarse.Contains(cell)||cell.Equals(coarse)?coarse.Level:cell.Level;
            var amounts=new float[4];
            PlanetCellMorph.CornerAmounts(in Key,new[]{8f,8f,8f,8f},4f,0.1f,cover,amounts);
            Assert.That(amounts[3],Is.EqualTo(1f),"対角が粗い隅");
            Assert.That(amounts[0],Is.EqualTo(0f).Within(1e-6f));
        }

        [Test]
        public void TwoSameLevelCellsSharingACornerAgreeOnItsAmount(){
            // 隅の値は、位置と階層だけで決まる(親の誤差を同じ点で測る)ので、隣り合う Cell で一致する。強制も同じ集合を見るので一致する。
            PlanetCellKey right=Key.Neighbor(1);
            PlanetCellKey coarse=Key.Neighbor(3).Parent();   // 上の隣が粗い(Key の隅 2・3 と right の隅 2 が接する)
            Func<PlanetCellKey,int> cover=cell=>{
                PlanetCellKey walk=cell;
                for(int step=0;step<2;step++){
                    if(walk.Equals(coarse)){return walk.Level;}
                    if(walk.Level==0){break;}
                    walk=walk.Parent();
                }
                return cell.Level;
            };
            var errors=new[]{6f,6f,6f,6f};
            var own=new float[4];var other=new float[4];
            PlanetCellMorph.CornerAmounts(in Key,errors,4f,0.1f,cover,own);
            PlanetCellMorph.CornerAmounts(in right,errors,4f,0.1f,cover,other);
            // Key の隅 1(N,0)・3(N,N)は、right の隅 0(0,0)・2(0,N)と同じ点。
            Assert.That(own[1],Is.EqualTo(other[0]).Within(1e-6f));
            Assert.That(own[3],Is.EqualTo(other[2]).Within(1e-6f));
        }

        [Test]
        public void TheCoarseSideOfARefinementBoundaryKeepsItsOwnEdge(){
            // 細かい側は「変形前の粗い辺」を目標にする。その粗い辺まで祖父へ動かすと境界が離れる。
            PlanetCellKey refinedNeighbor=Key.Neighbor(1);
            Func<PlanetCellKey,int> cover=cell=>cell.Equals(refinedNeighbor)?Key.Level+1:cell.Level;
            var amount=new float[4];
            PlanetCellMorph.CornerAmounts(in Key,new[]{0f,0f,0f,0f},4f,0.1f,cover,amount);
            Assert.That(amount[1],Is.Zero,"右下は細かい隣が参照する粗い辺を保つ");
            Assert.That(amount[3],Is.Zero,"右上は細かい隣が参照する粗い辺を保つ");
            Assert.That(amount[0],Is.EqualTo(1f),"離れた隅は通常の morph を続ける");
            Assert.That(amount[2],Is.EqualTo(1f),"離れた隅は通常の morph を続ける");
        }

        [Test]
        public void SameLevelCornersAgreeAcrossEveryCubeFaceBoundary(){
            const int level=3,side=1<<level;
            int compared=0;
            for(int coarseFace=0;coarseFace<6;coarseFace++){
                for(int coarseCorner=0;coarseCorner<4;coarseCorner++){
                    int cx=(coarseCorner&1)==0?0:(side/2-1),cy=(coarseCorner&2)==0?0:(side/2-1);
                    var coarse=new PlanetCellKey(coarseFace,level-1,new PlanetCellCoordinate((ulong)cx,0),new PlanetCellCoordinate((ulong)cy,0));
                    var selected=new HashSet<PlanetCellKey>();
                    var refined=new HashSet<PlanetCellKey>();
                    for(int face=0;face<6;face++)for(int y=0;y<side;y++)for(int x=0;x<side;x++){
                        var k=new PlanetCellKey(face,level,new PlanetCellCoordinate((ulong)x,0),new PlanetCellCoordinate((ulong)y,0));
                        if(!coarse.Contains(k)){selected.Add(k);}
                    }
                    selected.Add(coarse);
                    foreach(var selectedKey in selected){var k=selectedKey;while(k.Level>0){k=k.Parent();if(!refined.Add(k)){break;}}}
                    Func<PlanetCellKey,int> cover=k=>{
                        if(refined.Contains(k)){return k.Level+1;}
                        while(true){if(selected.Contains(k)){return k.Level;}if(k.Level==0){return -1;}k=k.Parent();}
                    };
                    var seen=new Dictionary<Vector3Int,float>();
                    foreach(var key in selected){
                        if(key.Level!=level){continue;}
                        var amounts=new float[4];
                        PlanetCellMorph.CornerAmounts(in key,new[]{6f,6f,6f,6f},4f,0.1f,cover,amounts);
                        for(int corner=0;corner<4;corner++){
                            int x=(int)key.X.Low+(corner&1),y=(int)key.Y.Low+(corner>>1);
                            Vector3Int point=CubeSphere.Normal(key.Face)*side+CubeSphere.U(key.Face)*(2*x-side)+CubeSphere.V(key.Face)*(2*y-side);
                            if(seen.TryGetValue(point,out float other)){
                                compared++;
                                Assert.That(amounts[corner],Is.EqualTo(other).Within(1e-6f),"coarse="+coarse+" key="+key+" corner="+corner+" cube point="+point);
                            }else{seen.Add(point,amounts[corner]);}
                        }
                    }
                }
            }
            Assert.That(compared,Is.GreaterThan(1000));
        }

        // ---- 親の頂点への対応 ----
        [Test]
        public void ParentReferenceCoversEveryChildPointWithinTheParentGrid(){
            for(int quadrantY=0;quadrantY<2;quadrantY++){
                for(int quadrantX=0;quadrantX<2;quadrantX++){
                    for(int j=0;j<=N;j++){
                        for(int i=0;i<=N;i++){
                            PlanetCellMorph.ParentReference(N,quadrantX,quadrantY,i,j,out int a0,out int b0,out int a1,out int b1);
                            Assert.That(a0,Is.InRange(0,N));Assert.That(b0,Is.InRange(0,N));Assert.That(a1,Is.InRange(0,N));Assert.That(b1,Is.InRange(0,N));
                        }
                    }
                }
            }
            PlanetCellMorph.ParentReference(N,1,0,0,0,out int x0,out int y0,out int x1,out int y1);
            Assert.That((x0,y0,x1,y1),Is.EqualTo((N/2,0,N/2,0)),"右の子の左下は、親の格子の中央の下辺");
            PlanetCellMorph.ParentReference(N,0,1,N,N,out x0,out y0,out x1,out y1);
            Assert.That((x0,y0,x1,y1),Is.EqualTo((N/2,N,N/2,N)),"上の子の右上は、親の格子の上辺の中央");
            PlanetCellMorph.ParentReference(N,0,0,1,1,out x0,out y0,out x1,out y1);
            Assert.That((x0,y0,x1,y1),Is.EqualTo((1,0,0,1)),"四角の中心は、対角線 b=(x+1,y)・c=(x,y+1)");
        }

        private sealed class SmoothHeights:IPlanetHeightProvider{
            public double MaximumAbsoluteHeightMeters=>60;
            // 波長が Cell より十分長く、間隔に依らない(親と子で同じ点は同じ高さ)。
            public double SampleHeightMeters(double x,double y,double z,double spacing){return 30.0*Math.Sin(3.1*x+1.0)*Math.Cos(2.3*y)+20.0*Math.Sin(4.7*z);}
        }

        // 親の格子の頂点から求めた、子の格子の点 (i, j) の目標(子の原点からの相対位置)。頂点 shader と同じ規則。
        private static Vector3 Target(VirtualGeometryPackedVertex[] parent,Vector3 parentMinusChildOrigin,int quadrantX,int quadrantY,int i,int j){
            PlanetCellMorph.ParentReference(N,quadrantX,quadrantY,i,j,out int ai,out int aj,out int bi,out int bj);
            Vector3 a=parent[aj*(N+1)+ai].Position,b=parent[bj*(N+1)+bi].Position;
            return (a+b)*0.5f+parentMinusChildOrigin;
        }

        [TestCase(0,0)]
        [TestCase(1,0)]
        [TestCase(0,1)]
        [TestCase(1,1)]
        public void TheParentSurfaceUnderEachChildPointMatchesTheChildVertex(int quadrantX,int quadrantY){
            var heights=new SmoothHeights();
            Assert.That(LogicalScalar.TryFromFloat(Radius,out LogicalScalar logicalRadius),Is.True);
            foreach(int face in new[]{0,2,5}){
                var parentKey=new PlanetCellKey(face,10,new PlanetCellCoordinate(300UL,0u),new PlanetCellCoordinate(713UL,0u));
                PlanetCellKey childKey=parentKey.Child(quadrantX|(quadrantY<<1));
                Assert.That(PlanetCellFrame.TryCreate(in parentKey,in logicalRadius,out PlanetCellFrame parentFrame),Is.True);
                Assert.That(PlanetCellFrame.TryCreate(in childKey,in logicalRadius,out PlanetCellFrame childFrame),Is.True);
                var builder=new PlanetCellMeshBuilder(N);
                var parentVertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                var childVertices=new VirtualGeometryPackedVertex[builder.SlotVertexCount];
                double quadArc=Math.PI*0.5*Radius*Math.Pow(2.0,-10)/N;
                PlanetCellSelector.FaceRange(in parentKey,out float ps,out float pt,out float psize);
                PlanetCellSelector.FaceRange(in childKey,out float cs,out float ct,out float csize);
                Assert.That(builder.Build(in parentFrame,Radius,heights,quadArc,0f,new Vector4(ps,pt,psize,0),parentVertices,0,out _,out _,out _),Is.True);
                Assert.That(builder.Build(in childFrame,Radius,heights,quadArc*0.5,0f,new Vector4(cs,ct,csize,0),childVertices,0,out _,out _,out _),Is.True);
                Assert.That(LogicalVector3.TrySubtract(parentFrame.Origin,childFrame.Origin,out LogicalVector3 difference),Is.True);
                Assert.That(difference.TryToFloat3(out Unity.Mathematics.float3 offset),Is.True);
                float childQuad=(float)(quadArc*0.5);
                float worst=0f;
                for(int j=0;j<=N;j++){
                    for(int i=0;i<=N;i++){
                        Vector3 target=Target(parentVertices,(Vector3)offset,quadrantX,quadrantY,i,j);
                        worst=Mathf.Max(worst,(target-childVertices[j*(N+1)+i].Position).magnitude);
                    }
                }
                // 親の面は、子の面を線形に近似したもの: 差は球面のたわみと高さの 2 階差の分(子の quad の数分の 1)。対応が違えば Cell の大きさ(quad の 32 倍)だけずれる。
                Assert.That(worst,Is.LessThan(childQuad*0.5f),"face "+face+" 子("+quadrantX+","+quadrantY+") の最大のずれ "+worst+" m(子の quad "+childQuad+" m)");
            }
        }
    }
}
