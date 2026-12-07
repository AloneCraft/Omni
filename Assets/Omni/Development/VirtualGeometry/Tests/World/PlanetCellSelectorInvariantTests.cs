using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// 選択の不変条件(DevelopmentDocs/Plans/VirtualGeometryNaniteMigration.md §3.9、§11)を、Cell の格子の大きさ N(64 = 今、16・8 = クラスタ化の測定)、誤差の定義(E1・E2)、
    /// TargetPixels で網羅する。
    /// 1. 被覆: 選んだ集合が視錐台内の球面を隙間なく覆う(生成が追いつかない場合を含む)。
    /// 2. 隣との階層差: 選んだ Cell と隣の選んだ Cell の階層差は 1 以下(2:1。継ぎ目を無くす方式(S3)の前提)。
    /// </summary>
    public sealed class PlanetCellSelectorInvariantTests{
        private const float Radius=1737400f;
        private const float Height=11000f;
        private const float ProjectionScale=691.6f;
        private const int Width=1280,ScreenHeight=720;
        private const int LeafLevel=36;

        private sealed class Residency:IPlanetCellResidency{
            public PlanetCellSelector Selector;
            public int Quads;
            public Func<PlanetCellKey,bool> Ready=key=>true;
            public bool IsReady(in PlanetCellKey key){return this.Ready(key);}
            public void Request(in PlanetCellKey key,float priority){}
            public void Touch(in PlanetCellKey key){}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
                offset=default;
                radius=this.Selector.QuadArc(key.Level)*this.Quads*0.75f+this.Selector.SkirtDepth(key.Level);
                return true;
            }
        }

        private sealed class Result{
            public List<PlanetCellKey> Selected;
            public int Samples,Misses;
            public Quaternion Rotation;
        }

        private static Result Run(int quads,PlanetErrorMetric metric,float target,float altitude,float pitch,Func<PlanetCellKey,bool> ready=null,int budget=0){
            var selector=new PlanetCellSelector(Radius,Height,quads,PlanetCellFrame.MaximumLevel,2f){TargetPixels=target,Hysteresis=0.1f,ErrorMetric=metric,MaximumSelectedCells=budget};
            var residency=new Residency{Selector=selector,Quads=quads};
            if(ready!=null){residency.Ready=ready;}
            Quaternion rotation=Quaternion.Euler(pitch,0f,0f);
            float fov=2f*Mathf.Atan(ScreenHeight*0.5f/ProjectionScale)*Mathf.Rad2Deg;
            Matrix4x4 projection=Matrix4x4.Perspective(fov,(float)Width/ScreenHeight,0.03f,1e8f);
            Matrix4x4 worldToCamera=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(rotation));
            Plane[] planes=GeometryUtility.CalculateFrustumPlanes(projection*worldToCamera);
            Assert.That(LogicalVector3.TryFromFloat3(Vector3.zero,out LogicalVector3 zero),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(Radius,out LogicalScalar radius),Is.True);
            Assert.That(LogicalScalar.TryFromFloat(altitude,out LogicalScalar height),Is.True);
            Assert.That(LogicalScalar.TryAdd(in radius,in height,out LogicalScalar y),Is.True);
            var view=new PlanetSelectionView(new LogicalVector3(zero.X,y,zero.Z),in radius,Matrix4x4.identity,Vector3.zero,1f,planes,ProjectionScale,0.03f,false,true);
            var selected=new List<PlanetCellKey>();
            HashSet<PlanetCellKey> history=new HashSet<PlanetCellKey>(),scratch=new HashSet<PlanetCellKey>();
            for(int frame=0;frame<3;frame++){
                selector.Select(in view,residency,history,selected,scratch);
                (history,scratch)=(scratch,history);
            }
            var set=new HashSet<PlanetCellKey>(selected);
            var result=new Result{Selected=selected,Rotation=rotation};
            Vector3 forward=rotation*Vector3.forward,right=rotation*Vector3.right,up=rotation*Vector3.up;
            double tanH=Width*0.5/ProjectionScale,tanV=ScreenHeight*0.5/ProjectionScale;
            for(int j=0;j<90;j++){
                for(int i=0;i<160;i++){
                    double nx=((i+0.5)/160.0*2.0-1.0)*tanH,ny=((j+0.5)/90.0*2.0-1.0)*tanV;
                    Vector3 direction=(forward+right*(float)nx+up*(float)ny).normalized;
                    double oy=Radius+altitude,b=oy*direction.y,c=oy*oy-(double)Radius*Radius,discriminant=b*b-c;
                    if(discriminant<0){continue;}
                    double t=-b-Math.Sqrt(discriminant);
                    if(t<0){continue;}
                    double px=t*direction.x,py=oy+t*direction.y,pz=t*direction.z,length=Math.Sqrt(px*px+py*py+pz*pz);
                    result.Samples++;
                    PlanetCellKey cover=PlanetCellLocator.KeyAt(px/length,py/length,pz/length,LeafLevel);
                    bool found=set.Contains(cover);
                    while(!found&&cover.Level>0){cover=cover.Parent();found=set.Contains(cover);}
                    if(!found){result.Misses++;}
                }
            }
            return result;
        }

        // ---- 1. 被覆 ----
        [TestCase(64,PlanetErrorMetric.QuadSize,2f,1.7f,8f)]
        [TestCase(64,PlanetErrorMetric.ProjectedArea,1f,1.7f,8f)]
        [TestCase(64,PlanetErrorMetric.ProjectedArea,1f,0.05f,8f)]
        [TestCase(16,PlanetErrorMetric.QuadSize,2f,1.7f,8f)]
        [TestCase(16,PlanetErrorMetric.ProjectedArea,2f,1.7f,60f)]
        [TestCase(16,PlanetErrorMetric.ProjectedArea,1f,1.0f,15f)]
        [TestCase(8,PlanetErrorMetric.QuadSize,4f,1.7f,8f)]
        [TestCase(8,PlanetErrorMetric.ProjectedArea,4f,1.7f,8f)]
        [TestCase(8,PlanetErrorMetric.ProjectedArea,2f,1.0f,15f)]
        [TestCase(8,PlanetErrorMetric.ProjectedArea,4f,0.05f,8f)]
        public void TheSelectionCoversTheVisibleGroundWithoutHoles(int quads,PlanetErrorMetric metric,float target,float altitude,float pitch){
            Result result=Run(quads,metric,target,altitude,pitch);
            Assert.That(result.Samples,Is.GreaterThan(0));
            Assert.That(result.Misses,Is.EqualTo(0),"N="+quads+" "+metric+" "+target+"px alt="+altitude+" pitch="+pitch+": 選んだ "+result.Selected.Count+" Cell が地面を覆う");
        }

        [TestCase(64,PlanetErrorMetric.ProjectedArea,12)]
        [TestCase(16,PlanetErrorMetric.ProjectedArea,16)]
        [TestCase(8,PlanetErrorMetric.QuadSize,18)]
        [TestCase(8,PlanetErrorMetric.ProjectedArea,20)]
        public void WhenFinerCellsAreNotGeneratedYet_TheCoarserParentsAreDrawnAndNoHoleOpens(int quads,PlanetErrorMetric metric,int generatedUpTo){
            Result result=Run(quads,metric,2f,1.7f,8f,key=>key.Level<=generatedUpTo);
            Assert.That(result.Misses,Is.EqualTo(0),"生成が L"+generatedUpTo+" までしか追いつかなくても、粗い親で覆う");
            foreach(PlanetCellKey key in result.Selected){Assert.That(key.Level,Is.LessThanOrEqualTo(generatedUpTo),"生成されていない階層は選ばない");}
        }

        [TestCase(16,PlanetErrorMetric.ProjectedArea,300)]
        [TestCase(8,PlanetErrorMetric.ProjectedArea,300)]
        [TestCase(8,PlanetErrorMetric.QuadSize,300)]
        public void WhenTheSelectionBudgetIsSmall_TheGroundIsStillCoveredByCoarserCells(int quads,PlanetErrorMetric metric,int budget){
            Result result=Run(quads,metric,2f,1.7f,8f,null,budget);
            Assert.That(result.Misses,Is.EqualTo(0),"上限 "+budget+" でも、細分化を止めて粗い Cell で覆う");
            Assert.That(result.Selected.Count,Is.LessThanOrEqualTo(budget+budget/4+4),"選ぶ数は上限(バランスの余裕を含む)に収まる");
        }

        // ---- 2. 隣との階層差 ----
        [TestCase(64,PlanetErrorMetric.QuadSize,2f,1.7f,8f)]
        [TestCase(64,PlanetErrorMetric.ProjectedArea,2f,1.7f,8f)]
        [TestCase(16,PlanetErrorMetric.ProjectedArea,2f,1.7f,8f)]
        [TestCase(8,PlanetErrorMetric.ProjectedArea,4f,1.7f,8f)]
        [TestCase(8,PlanetErrorMetric.ProjectedArea,4f,0.05f,8f)]
        [TestCase(8,PlanetErrorMetric.QuadSize,4f,1.0f,15f)]
        public void NeighboringSelectedCellsDifferByAtMostOneLevel(int quads,PlanetErrorMetric metric,float target,float altitude,float pitch){
            Result result=Run(quads,metric,target,altitude,pitch);
            var set=new HashSet<PlanetCellKey>(result.Selected);
            int checkedPairs=0,violations=0;
            string first=null;
            foreach(PlanetCellKey key in result.Selected){
                for(int direction=0;direction<PlanetCellKey.DirectionCount;direction++){
                    PlanetCellKey cover=key.Neighbor(direction);
                    bool found=set.Contains(cover);
                    while(!found&&cover.Level>0){cover=cover.Parent();found=set.Contains(cover);}
                    if(!found){continue;}   // 隣が視錐台の外(選ばれていない)
                    checkedPairs++;
                    if(key.Level-cover.Level>1){violations++;first??=key+" の隣は "+cover+"(L"+(key.Level-cover.Level)+" 粗い)";}
                }
            }
            Assert.That(checkedPairs,Is.GreaterThan(0));
            Assert.That(violations,Is.EqualTo(0),"2:1 を破る組が "+violations+" / "+checkedPairs+"。例: "+first);
        }
    }
}
