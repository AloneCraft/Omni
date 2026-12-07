using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Omni.VirtualObject;
using UnityEngine;

namespace Omni.Asteria.Tests{
    /// <summary>
    /// 詳細（リングの区画・都市の区画）を全体へ広げるときの見積もりを、幾何と既定の閾値から実数で出します（DevelopmentDocs/Plans/AsteriaVirtualObject.md「全体への適用の見積もり」）。
    /// 通常の実行には含めません（[Explicit]）。実行: -testFilter "Omni.Asteria.Tests.AsteriaDetailBudgetEstimate"、結果は TestContext の出力。
    /// 視点は、詳細の閾値（上がる側: 段の閾値 × ヒステリシス）で詳細が出る距離の内側を、ケースごとに探す。BRG は視錐台カリングをしないので、閾値の内側はすべて数える。
    /// </summary>
    [Explicit("全体適用の見積もり。通常の実行には含めない")]
    public sealed class AsteriaDetailBudgetEstimate{
        private const int Height=1080;

        [Test]
        public void EstimateRingBays(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            var model=new AsteriaRingModel(world);
            // 区画 1 つの三角形と大きさ（試験の区画と同じ材質・同じ形）
            double bayLength=0;
            int triangles=0;
            long bytes=0;
            {
                var rings=model.Rings;
                AsteriaRing first=rings[AsteriaRingDetail.TrialRing];
                bayLength=model.BayFor(first);
                Mesh mesh=AsteriaRingDetailModel.Build("estimate",first.Width,first.Thickness,bayLength,AsteriaRingDetailModel.CenterX(bayLength,0),model.Chords);
                try{
                    triangles=(int)(mesh.GetIndexCount(0)/3);
                    bytes=(long)mesh.vertexCount*(12+12+8+8+16)+(long)mesh.GetIndexCount(0)*4;
                }finally{UnityEngine.Object.DestroyImmediate(mesh);}
            }
            TestContext.WriteLine($"区画 1 つ: 三角形 {triangles}、大きさ {bytes/1024.0:0} KB、長さ {bayLength:0} m");

            long totalBays=0;
            foreach(AsteriaRing ring in model.Rings){
                double bay=model.BayFor(ring);
                double arc=ring.Radius*AsteriaRing.SegmentDeg*Math.PI/180;
                int perSegment=(int)Math.Max(1,Math.Round(arc/bay));
                int segments=0;
                for(int k=0;k<360;k++){if(!ring.InGap(k+0.5)){segments++;}}
                totalBays+=(long)segments*perSegment;
                TestContext.WriteLine($"リング {ring.Id}: 半径 {ring.Radius/1000:0} km、区間 {segments}（欠けた区間を除く）、区間あたり {perSegment} 区画、区画 {bay:0} m、区画の数 {(long)segments*perSegment}");
            }
            TestContext.WriteLine($"リングの区画の総数 {totalBays}（全部を常駐させると {totalBays*(long)triangles:N0} 三角形）");

            // 視点の周りで詳細が出る区画の数（視点は各リングの面の上、高さ h の位置を、角度 0.5° ごとに動かす）
            foreach(double fov in new[]{55.0,70.0}){
                double projection=VirtualObjectSelector.ProjectionScale((float)(fov*Math.PI/180),Height);
                foreach(double altitude in new[]{0.0,5000.0}){
                    foreach(AsteriaRing ring in model.Rings){
                        double bay=model.BayFor(ring);
                        // 区画の中心の角度と位置（リングの面の上、半径 R）
                        var angles=new List<double>();
                        var positions=new List<AsteriaRingPiece>();
                        double arc=ring.Radius*AsteriaRing.SegmentDeg*Math.PI/180;
                        int perSegment=(int)Math.Max(1,Math.Round(arc/bay));
                        for(int k=0;k<360;k++){
                            if(ring.InGap(k+0.5)){continue;}
                            for(int j=-perSegment/2;j<perSegment-perSegment/2;j++){
                                double centerX=(j+0.5)*bay;
                                double angle=AsteriaRingDetailModel.AngleDeg(ring.Radius,k,centerX);
                                angles.Add(angle);
                                positions.Add(ring.Frame("",angle,ring.Radius));
                            }
                        }
                        // 詳細が出る距離の上限（区画の長さが、段の閾値 × ヒステリシスの画素になる距離）
                        double enter=AsteriaRingDetail.EnterPixels*1.25;
                        double reach=bay*projection/enter;
                        int max=0;
                        double sum=0;
                        int samples=0;
                        for(double view=0;view<360;view+=0.5){
                            AsteriaRingPiece eye=ring.Frame("",view,ring.Radius+altitude);
                            int count=0;
                            for(int b=0;b<angles.Count;b++){
                                double da=Math.Abs(((angles[b]-view)%360+540)%360-180);
                                if(da*Math.PI/180*ring.Radius>reach*1.5){continue;}
                                double dx=eye.X-positions[b].X,dy=eye.Y-positions[b].Y,dz=eye.Z-positions[b].Z;
                                double distance=Math.Sqrt(dx*dx+dy*dy+dz*dz);
                                if(VirtualObjectSelector.LinearScreenSize((float)bay,(float)distance,(float)projection)>=enter){count++;}
                            }
                            max=Math.Max(max,count);
                            sum+=count;
                            samples++;
                        }
                        TestContext.WriteLine($"リング {ring.Id} fov {fov:0}° 高さ {altitude/1000:0} km: 同時に詳細が出る区画 最大 {max}・平均 {sum/samples:0.0}（距離の上限 {reach/1000:0.0} km。三角形の最大 {max*(long)triangles:N0}、大きさ {max*bytes/1024.0/1024.0:0.0} MB）");
                    }
                }
            }
        }

        [Test]
        public void EstimateCityTiles(){
            var world=AsteriaWorld.Parse(File.ReadAllText(AsteriaWorld.AssetPath));
            var layout=new AsteriaLayout(world);
            AsteriaNode demo=world.Node("city","plan","demo");
            double[] center=demo.Numbers("center");
            double size=demo.Number("size")+2*demo.Number("margin");
            var model=new AsteriaCityModel(world,new AsteriaHeightSource(world,layout),new CityPoint(center[0],center[1]),size);
            var keys=new List<long>(model.BuildingTileKeys);
            var tiles=new List<(double x,double y)>();
            double minX=double.PositiveInfinity,minY=double.PositiveInfinity,maxX=double.NegativeInfinity,maxY=double.NegativeInfinity;
            long allTriangles=0;
            int maxTriangles=0;
            foreach(long key in keys){
                AsteriaCityModel.FromKey(key,out int ix,out int iy);
                AsteriaCityModel.TileCenter(ix,iy,out double cx,out double cy);
                Mesh mesh=model.BuildTileDetail(ix,iy,out _).Build("estimate",0);
                int triangles;
                try{triangles=(int)(mesh.GetIndexCount(0)/3);}finally{UnityEngine.Object.DestroyImmediate(mesh);}
                allTriangles+=triangles;
                maxTriangles=Math.Max(maxTriangles,triangles);
                tiles.Add((cx,cy));
                minX=Math.Min(minX,cx);minY=Math.Min(minY,cy);maxX=Math.Max(maxX,cx);maxY=Math.Max(maxY,cy);
            }
            TestContext.WriteLine($"建物のある区画 {keys.Count}（範囲 {(maxX-minX)/1000:0.0} km × {(maxY-minY)/1000:0.0} km）、全部の詳細の三角形 {allTriangles:N0}、区画の最大 {maxTriangles:N0}、平均 {(keys.Count>0?allTriangles/(double)keys.Count:0):0}");

            // 同時に詳細が出る区画の最大数（区画の中心の距離が、上がる側の閾値の内側。視点は区画の範囲を 250 m ごとに動かす）
            foreach(double fov in new[]{55.0,70.0}){
                double projection=VirtualObjectSelector.ProjectionScale((float)(fov*Math.PI/180),Height);
                double enter=AsteriaCity.DetailEnterPixels*1.25;
                double reach=AsteriaCityModel.TileSize*projection/enter;
                int max=0;
                for(double x=minX-reach;x<=maxX+reach;x+=250){
                    for(double y=minY-reach;y<=maxY+reach;y+=250){
                        int count=0;
                        foreach(var t in tiles){
                            double dx=x-t.x,dy=y-t.y;
                            double distance=Math.Sqrt(dx*dx+dy*dy);
                            if(distance>reach){continue;}
                            if(VirtualObjectSelector.LinearScreenSize((float)AsteriaCityModel.TileSize,(float)distance,(float)projection)>=enter){count++;}
                        }
                        max=Math.Max(max,count);
                    }
                }
                TestContext.WriteLine($"都市 fov {fov:0}°: 同時に詳細が出る区画 最大 {max}（距離の上限 {reach:0} m。三角形の最大 {max*(long)maxTriangles:N0}）");
            }
        }
    }
}
