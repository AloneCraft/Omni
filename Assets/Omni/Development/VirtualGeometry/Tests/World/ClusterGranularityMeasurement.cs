using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World.Tests{
    /// <summary>
    /// 測定専用(DevelopmentDocs/Plans/VirtualGeometryNaniteMigration.md の段階 1a)。実際の <see cref="PlanetCellSelector"/> を、Cell の格子の大きさ N(64/16/8 quad)を変えて回し、
    /// 選んだ node の数・三角形・最も深い階層・選択の CPU 時間を測る。環境変数 OMNI_VG_GRANULARITY=1 のときだけ動く(通常の回帰には入れない)。
    /// 結果は TestResults/VirtualGeometry/ClusterGranularity.txt。bounds は <see cref="PlanetCellSelectorCoverageTests"/> と同じ(Cell を囲む小さな球)。
    /// </summary>
    public sealed class ClusterGranularityMeasurement{
        private const float Radius=1737400f;
        private const float Height=11000f;
        private const float ProjectionScale=691.6f;
        private const int Width=1280,ScreenHeight=720;

        private sealed class Residency:IPlanetCellResidency{
            public PlanetCellSelector Selector;
            public int Quads;
            public bool IsReady(in PlanetCellKey key){return true;}
            public void Request(in PlanetCellKey key,float priority){}
            public void Touch(in PlanetCellKey key){}
            public bool TryGetBounds(in PlanetCellKey key,out Vector3 offset,out float radius){
                float side=this.Selector.QuadArc(key.Level)*this.Quads;
                offset=default;
                radius=side*0.75f+this.Selector.SkirtDepth(key.Level);
                return true;
            }
        }

        private static readonly (string name,float altitude,float pitch)[] Poses={("stand8",1.7f,8f),("cm5",0.05f,8f),("look60",1.7f,60f),("crouch15",1.0f,15f)};

        [Test]
        public void MeasureNodesAndTrianglesByCellQuads(){
            if(Environment.GetEnvironmentVariable("OMNI_VG_GRANULARITY")!="1"){Assert.Ignore("OMNI_VG_GRANULARITY=1 のときだけ動く測定です。");}
            var report=new StringBuilder();
            report.AppendLine("pose\ttarget\tN\tnodes\tdeepest\ttriangles\ttri_per_pixel\tselect_ms_median\tselect_us_per_node");
            float verticalFov=2f*Mathf.Atan(ScreenHeight*0.5f/ProjectionScale)*Mathf.Rad2Deg;
            foreach(var pose in Poses){
                Quaternion rotation=Quaternion.Euler(pose.pitch,0f,0f);
                Matrix4x4 projection=Matrix4x4.Perspective(verticalFov,(float)Width/ScreenHeight,0.03f,1e8f);
                Matrix4x4 worldToCamera=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(rotation));
                Plane[] planes=GeometryUtility.CalculateFrustumPlanes(projection*worldToCamera);
                Assert.That(LogicalVector3.TryFromFloat3(Vector3.zero,out LogicalVector3 zero),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(Radius,out LogicalScalar radius),Is.True);
                Assert.That(LogicalScalar.TryFromFloat(pose.altitude,out LogicalScalar altitude),Is.True);
                Assert.That(LogicalScalar.TryAdd(in radius,in altitude,out LogicalScalar y),Is.True);
                var local=new LogicalVector3(zero.X,y,zero.Z);
                var view=new PlanetSelectionView(in local,in radius,Matrix4x4.identity,Vector3.zero,1f,planes,ProjectionScale,0.03f,false,true);
                foreach(float target in new[]{4f,2f,1f}){
                    foreach(int quads in new[]{64,16,8}){
                        // 1 px の N=8 は node が 30 万を超える。選択の時間も測るので回す(重い)。
                        var selector=new PlanetCellSelector(Radius,Height,quads,PlanetCellFrame.MaximumLevel,2f){TargetPixels=target,Hysteresis=0.1f,MaximumSelectedCells=0};
                        var residency=new Residency{Selector=selector,Quads=quads};
                        var selected=new List<PlanetCellKey>();
                        HashSet<PlanetCellKey> history=new HashSet<PlanetCellKey>(),scratch=new HashSet<PlanetCellKey>();
                        var times=new List<double>();
                        for(int frame=0;frame<4;frame++){
                            long start=Stopwatch.GetTimestamp();
                            selector.Select(in view,residency,history,selected,scratch);
                            times.Add((Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency);
                            (history,scratch)=(scratch,history);
                        }
                        times.RemoveAt(0);times.Sort();
                        double median=times[times.Count/2];
                        int deepest=0;foreach(PlanetCellKey key in selected){deepest=Math.Max(deepest,key.Level);}
                        long triangles=(long)selected.Count*quads*quads*2;
                        report.AppendLine(pose.name+"\t"+target.ToString("0.##")+"\t"+quads+"\t"+selected.Count+"\tL"+deepest+"\t"+triangles+"\t"+(triangles/(double)(Width*ScreenHeight)).ToString("0.00")+"\t"+median.ToString("0.0")+"\t"+(median*1000.0/Math.Max(1,selected.Count)).ToString("0.00"));
                    }
                }
            }
            string directory=Path.Combine(Directory.GetCurrentDirectory(),"TestResults","VirtualGeometry");
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory,"ClusterGranularity.txt"),report.ToString());
            UnityEngine.Debug.Log(report.ToString());
        }
    }
}
