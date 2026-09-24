using System;
using System.IO;
using NUnit.Framework;
using Omni.EarthToMoon2.Editor;
using Omni.PlanetSurface;
using UnityEditor;
using UnityEngine;
using Layout=Omni.EarthToMoon2.EarthToMoon2IslandLayout;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// 地上アンカーの島(生成器・高さ上書き層・焼き込み)の性質を検証します。
    /// 生成は決定論的で、Sceneが参照する生成物(Data/island-heights-2049.bytes)と同じ結果になる必要があります。
    /// </summary>
    public sealed class EarthToMoon2IslandTests{
        private static EarthToMoon2IslandData s_Generated;
        private static EarthToMoon2IslandData Generated{
            get{
                if(s_Generated==null){s_Generated=EarthToMoon2IslandGenerator.Generate();}
                return s_Generated;
            }
        }
        private static float Height(EarthToMoon2IslandData data,double east,double north){
            int i=(int)Math.Round(Layout.GridX(east)),j=(int)Math.Round(Layout.GridY(north));
            return data.Heights[j*data.Resolution+i];
        }

        [Test]
        public void Generate(){
            EarthToMoon2IslandData data=Generated;
            {
                //決定性: 保存済みの生成物と記録のhashに一致する
                var record=EarthToMoon2SceneBuilder.LoadIslandRecord();
                Assert.That(record,Is.Not.Null,"buildで島の生成物を作ってから実行してください。");
                Assert.That(record.generatorVersion,Is.EqualTo(Layout.GeneratorVersion));
                Assert.That(data.Hash,Is.EqualTo(record.dataHash));
                var stored=File.ReadAllBytes(EarthToMoon2SceneBuilder.IslandHeightsPath);
                var bytes=new byte[data.Heights.Length*4];
                Buffer.BlockCopy(data.Heights,0,bytes,0,bytes.Length);
                Assert.That(stored,Is.EqualTo(bytes));
            }
            {
                //山頂: 700〜820m
                float max=float.MinValue;
                foreach(float h in data.Heights){max=Math.Max(max,h);}
                Assert.That(max,Is.InRange(700f,820f));
            }
            {
                //パッド: 半径920m以内は海抜12mから5cm以内
                double worst=0;
                int r=data.Resolution;
                for(int j=0;j<r;j++){
                    for(int i=0;i<r;i++){
                        double e=Layout.East(i),n=Layout.North(j);
                        if(e*e+n*n>Layout.PadRadiusMeters*Layout.PadRadiusMeters){continue;}
                        worst=Math.Max(worst,Math.Abs(data.Heights[j*r+i]-EarthToMoon2RideModel.EarthPadElevation));
                    }
                }
                Assert.That(worst,Is.LessThanOrEqualTo(0.05));
            }
            {
                //西の断面(北0m): 砂浜 → 水深3〜8mの礁湖 → 海面近くの礁 → 外洋斜面
                double coast=double.NaN;
                for(double e=0;e>-Layout.HalfExtentMeters;e-=Layout.CellMeters){
                    if(Height(data,e,0)<0){coast=e;break;}
                }
                Assert.That(double.IsNaN(coast),Is.False,"西の海岸線が見つかりません。");
                Assert.That(coast,Is.LessThan(-Layout.PadRadiusMeters-Layout.PadBlendMeters),"海岸がパッドの造成域に入っています。");
                bool beach=false;
                for(double e=coast;e<coast+200;e+=Layout.CellMeters){
                    int k=(int)Math.Round(Layout.GridY(0))*data.Resolution+(int)Math.Round(Layout.GridX(e));
                    float h=data.Heights[k];
                    if(h>=0&&h<=3&&data.Masks[k*4]>128){beach=true;}
                }
                Assert.That(beach,Is.True,"西岸に砂浜がありません。");
                // 外洋斜面(-30m)を先に見つけ、そこから内側250mを礁、残りを礁湖とします(礁湖内の離礁と区別するため)。
                double outer=double.NaN;
                for(double e=coast;e>-Layout.HalfExtentMeters;e-=Layout.CellMeters){
                    if(Height(data,e,0)<-30){outer=e;break;}
                }
                Assert.That(double.IsNaN(outer),Is.False,"外洋斜面が見つかりません。");
                double deepest=0,crest=double.MinValue;
                for(double e=coast;e>outer;e-=Layout.CellMeters){
                    double h=Height(data,e,0);
                    if(e>outer+250){deepest=Math.Max(deepest,-h);}else{crest=Math.Max(crest,h);}
                }
                Assert.That(coast-outer,Is.InRange(1000.0,1800.0),"西の礁は沖1〜1.5km(礁の幅を含む)");
                Assert.That(deepest,Is.InRange(3.0,8.5),"礁湖の最大水深");
                Assert.That(crest,Is.InRange(-1.2,0.5),"礁の頂部");
                Assert.That(Height(data,outer-1000,0),Is.LessThan(-150),"礁の外は深く落ちる");
            }
        }

        [Test]
        public void Sample(){
            var heights=File.ReadAllBytes(EarthToMoon2SceneBuilder.IslandHeightsPath);
            var grid=new float[heights.Length/4];
            Buffer.BlockCopy(heights,0,grid,0,heights.Length);
            double radius=6371000;
            var layer=new EarthToMoon2IslandHeight(radius,i=>grid[i],"test",true);
            {
                //格子点では格子の値をそのまま返す(パッドの外)
                double e=Layout.East(1700),n=Layout.North(1100);
                double expected=Math.Max(0,grid[1100*Layout.Resolution+1700]);
                Assert.That(layer.Sample(e,n),Is.EqualTo(expected).Within(1e-4));
            }
            {
                //パッドは補間に関係なく12m、海底は海面0で頭打ち
                Assert.That(layer.Sample(0,0),Is.EqualTo(EarthToMoon2RideModel.EarthPadElevation));
                Assert.That(layer.Sample(900*Math.Cos(1),900*Math.Sin(1)),Is.EqualTo(EarthToMoon2RideModel.EarthPadElevation).Within(1e-9));
                Assert.That(layer.Sample(-3000,0),Is.EqualTo(0));
                var raw=new EarthToMoon2IslandHeight(radius,i=>grid[i],"test",false);
                Assert.That(raw.Sample(-3000,0),Is.LessThan(-1));
            }
            {
                //天体座標: アンカー方向は全置換でパッド面、遠方(100km)は恒等
                SurfaceVector anchor=EarthToMoon2IslandHeight.AnchorDirection();
                SurfaceHeightBlend blend=layer.Sample(anchor);
                Assert.That(blend.NaturalWeight,Is.EqualTo(0));
                Assert.That(blend.OffsetHeightMeters,Is.EqualTo(EarthToMoon2RideModel.EarthPadElevation).Within(1e-9));
                SurfaceVector east=EarthToMoon2IslandHeight.AnchorEast();
                double angle=100000/radius;
                SurfaceVector far=anchor*Math.Cos(angle)+east*Math.Sin(angle);
                Assert.That(layer.Sample(far).NaturalWeight,Is.EqualTo(1));
            }
            {
                //東の火山側は陸で、パッドより高い
                Assert.That(layer.Sample(2650,250),Is.GreaterThan(400));
            }
        }

        [Test]
        public void AnchorDirection(){
            {
                //地球のBody回転で、アンカー方向は地上フレームの上(親空間+Z)、東は地上フレームの東(親空間-X)へ向く
                Quaternion body=EarthToMoon2EarthSurface.BodyRotation();
                SurfaceVector a=EarthToMoon2IslandHeight.AnchorDirection(),e=EarthToMoon2IslandHeight.AnchorEast();
                Vector3 up=body*new Vector3((float)a.X,(float)a.Y,(float)a.Z);
                Vector3 east=body*new Vector3((float)e.X,(float)e.Y,(float)e.Z);
                Quaternion ground=EarthToMoon2RideModel.EarthRotation;
                Assert.That(Vector3.Distance(up,ground*Vector3.up),Is.LessThan(1e-5f));
                Assert.That(Vector3.Distance(east,ground*Vector3.left),Is.LessThan(1e-5f));
            }
        }

        [Test]
        public void LinearAlbedo(){
            var file=EarthToMoon2SceneBuilder.LoadIslandLayers();
            var means=new double[6][];
            for(int i=0;i<6;i++){means[i]=Array.ConvertAll(file.layers[i].meanLinear,v=>(double)v);}
            var ocean=Array.ConvertAll(file.oceanLinear,v=>(double)v);
            {
                //単一層の焼き込み色は近景の平均と一致する(sRGB 8bitへ丸めても色差ΔE≤3)
                double[][] pure={new double[]{1,0,0,0},new double[]{0,1,0,0},new double[]{0,0,1,0},new double[]{0,0,0,1},new double[]{0,0,0,0}};
                int[] layerOf={0,2,4,3,5};
                for(int p=0;p<pure.Length;p++){
                    double[] color=EarthToMoon2IslandTextureBaker.LinearAlbedo(10,pure[p],means,ocean,out double alpha);
                    Assert.That(alpha,Is.EqualTo(1));
                    var baked=new double[3];
                    for(int c=0;c<3;c++){baked[c]=EarthToMoon2IslandTextureBaker.SrgbToLinear(Math.Round(EarthToMoon2IslandTextureBaker.LinearToSrgb(color[c])*255)/255);}
                    Assert.That(DeltaE(baked,means[layerOf[p]]),Is.LessThanOrEqualTo(3),file.layers[layerOf[p]].name);
                }
            }
            {
                //汀線の砂は濡れた砂の色になる
                double[] wet=EarthToMoon2IslandTextureBaker.LinearAlbedo(0.1,new double[]{1,0,0,0},means,ocean,out _);
                Assert.That(DeltaE(wet,means[1]),Is.LessThanOrEqualTo(3));
            }
            {
                //深い水は外洋の色で、重み0(地球の昼画像へ戻す)
                double[] deep=EarthToMoon2IslandTextureBaker.LinearAlbedo(-100,new double[]{1,0,0,0},means,ocean,out double alpha);
                Assert.That(alpha,Is.EqualTo(0));
                Assert.That(DeltaE(deep,ocean),Is.LessThanOrEqualTo(3));
            }
        }

        /// <summary>線形RGB(sRGB原色、D65)のCIE76色差です。</summary>
        private static double DeltaE(double[] a,double[] b){
            double[] la=Lab(a),lb=Lab(b);
            return Math.Sqrt((la[0]-lb[0])*(la[0]-lb[0])+(la[1]-lb[1])*(la[1]-lb[1])+(la[2]-lb[2])*(la[2]-lb[2]));
        }
        private static double[] Lab(double[] rgb){
            double x=(0.4124*rgb[0]+0.3576*rgb[1]+0.1805*rgb[2])/0.95047;
            double y=0.2126*rgb[0]+0.7152*rgb[1]+0.0722*rgb[2];
            double z=(0.0193*rgb[0]+0.1192*rgb[1]+0.9505*rgb[2])/1.08883;
            double F(double t){
                if(t>0.008856){return Math.Pow(t,1.0/3);}
                return 7.787*t+16.0/116;
            }
            return new[]{116*F(y)-16,500*(F(x)-F(y)),200*(F(y)-F(z))};
        }
    }
}
