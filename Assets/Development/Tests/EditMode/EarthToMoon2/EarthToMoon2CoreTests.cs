using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using L=Omni.Logical;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// EarthToMoon2のforkした演出計算が、EarthToMoon(Assembly-CSharp)と同じ値を保つことと、新しい上昇経路の性質を検証します。
    /// EarthToMoon側の型はasmdefから参照できないため、既存テストと同じくリフレクションで読みます。
    /// </summary>
    public sealed class EarthToMoon2CoreTests{
        private const BindingFlags AnyStatic=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;

        private static Type Original(string name){
            Type type=Type.GetType("Omni.EarthToMoon."+name+", Assembly-CSharp");
            Assert.That(type,Is.Not.Null,name);
            return type;
        }

        [Test]
        public void ScalarConversion(){
            MethodInfo fromDouble=typeof(L.Scalar).GetMethod("TryFromDouble",AnyStatic,null,new[]{typeof(double),typeof(L.Scalar).MakeByRefType()},null);
            MethodInfo toDouble=typeof(L.Scalar).GetMethod("TryToDouble",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
            Assert.That(fromDouble,Is.Not.Null);
            Assert.That(toDouble,Is.Not.Null);
            var random=new System.Random(20260924);
            double[] fixedValues={0,1,-1,0.5,1e-9,-1e-9,2.3283064365386963e-10,1.1641532182693481e-10,3.4924596548080444e-10,6371000,-6371000,384400000,35786000.123456789,1e15,-1e15,123456.789,Math.PI,-Math.E};
            {
                //固定値: 0、半量子付近の丸め境界、天体距離
                foreach(double value in fixedValues){AssertSameConversion(value,fromDouble,toDouble);}
            }
            {
                //乱数: 仮数と指数を広く散らした値
                for(int i=0;i<20000;i++){
                    double value=(random.NextDouble()*2-1)*Math.Pow(10,random.Next(-9,19));
                    AssertSameConversion(value,fromDouble,toDouble);
                }
            }
            {
                //非有限と範囲外は失敗
                Assert.That(EarthToMoon2ScalarConversion.TryFromDouble(double.NaN,out _),Is.False);
                Assert.That(EarthToMoon2ScalarConversion.TryFromDouble(double.PositiveInfinity,out _),Is.False);
                Assert.That(EarthToMoon2ScalarConversion.TryFromDouble(1e40,out _),Is.False);
            }
        }

        private static void AssertSameConversion(double value,MethodInfo fromDouble,MethodInfo toDouble){
            object[] args={value,null};
            bool expectedOk=(bool)fromDouble.Invoke(null,args);
            bool ok=EarthToMoon2ScalarConversion.TryFromDouble(value,out L.Scalar actual);
            Assert.That(ok,Is.EqualTo(expectedOk),"ok "+value.ToString("R"));
            if(!ok){return;}
            var expected=(L.Scalar)args[1];
            Assert.That(actual.Raw,Is.EqualTo(expected.Raw),"raw "+value.ToString("R"));
            object[] back={0.0};
            Assert.That((bool)toDouble.Invoke(expected,back),Is.True);
            Assert.That(EarthToMoon2ScalarConversion.TryToDouble(actual,out double read),Is.True);
            Assert.That(BitConverter.DoubleToInt64Bits(read),Is.EqualTo(BitConverter.DoubleToInt64Bits((double)back[0])),"double "+value.ToString("R"));
        }

        [Test]
        public void TetherModelParity(){
            Type original=Original("EarthToMoonTetherModel");
            {
                //静止軌道高度とL1高度が一致
                Assert.That(EarthToMoon2TetherModel.EarthStationAltitude,Is.EqualTo((double)original.GetProperty("EarthStationAltitude").GetValue(null)));
                Assert.That(EarthToMoon2TetherModel.MoonL1Altitude,Is.EqualTo((double)original.GetProperty("MoonL1Altitude").GetValue(null)));
            }
            {
                //断面積が高度0〜1億mで一致
                MethodInfo earth=original.GetMethod("EarthArea"),moon=original.GetMethod("MoonArea");
                foreach(double h in new[]{0,1000,30000,200000,35786000,1e8}){
                    Assert.That(EarthToMoon2TetherModel.EarthArea(h),Is.EqualTo((double)earth.Invoke(null,new object[]{h})),"earth "+h);
                    Assert.That(EarthToMoon2TetherModel.MoonArea(h),Is.EqualTo((double)moon.Invoke(null,new object[]{h})),"moon "+h);
                }
            }
        }

        [Test]
        public void RideModelAscentHeight(){
            {
                //節点で指定高度を通り、両端は乗車時の床と静止軌道
                double[] times=EarthToMoon2RideModel.AscentTimes,heights=EarthToMoon2RideModel.AscentHeights;
                for(int i=0;i<times.Length;i++){Assert.That(EarthToMoon2RideModel.AscentHeight(times[i]),Is.EqualTo(heights[i]).Within(Math.Max(1e-6,heights[i]*1e-9)),"knot "+i);}
                Assert.That(EarthToMoon2RideModel.AscentHeight(0),Is.EqualTo(EarthToMoon2RideModel.Floor));
                Assert.That(EarthToMoon2RideModel.AscentHeight(300),Is.EqualTo(heights[heights.Length-1]));
            }
            {
                //単調増加で、0.01秒刻みの跳びがない(連続速度)
                double previous=EarthToMoon2RideModel.AscentHeight(27.99);
                double maxRatio=0;
                for(double t=28;t<=125;t+=0.01){
                    double h=EarthToMoon2RideModel.AscentHeight(t);
                    Assert.That(h,Is.GreaterThanOrEqualTo(previous),"t="+t);
                    maxRatio=Math.Max(maxRatio,(h+10)/(previous+10));
                    previous=h;
                }
                Assert.That(maxRatio,Is.LessThan(1.01),"1フレームで高度(+10m)が1%を超えて跳ばない");
            }
            {
                //雲層(2km)は章2、カーマン線(100km)は章3の中で通過
                Assert.That(ChapterAtAltitude(2000),Is.EqualTo(2));
                Assert.That(ChapterAtAltitude(100000),Is.EqualTo(3));
            }
        }

        private static int ChapterAtAltitude(double altitude){
            for(double t=28;t<=125;t+=0.05){
                if(EarthToMoon2RideModel.AscentHeight(t)>=altitude){return EarthToMoon2RideModel.Evaluate(t).Chapter;}
            }
            return -1;
        }

        [Test]
        public void RideModelEvaluate(){
            Type original=Original("EarthToMoonRideModel");
            MethodInfo evaluate=original.GetMethod("Evaluate");
            Type math=Original("EarthToMoonMath");
            MethodInfo read=math.GetMethod("Read");
            {
                //月側(月の降下キャビン以降)はEarthToMoonと同じ位置・姿勢。地球側はパッド標高(海抜12m)の分だけ意図的に異なります。
                foreach(double t in new[]{240.0,250,259.5,265,300,343,352,359.9}){
                    object frame=evaluate.Invoke(null,new object[]{t});
                    object camera=frame.GetType().GetField("Camera").GetValue(frame);
                    var position=(L.Vector3)camera.GetType().GetField("Position").GetValue(camera);
                    var rotation=(Quaternion)camera.GetType().GetField("Rotation").GetValue(camera);
                    var mine=EarthToMoon2RideModel.Evaluate(t).Camera;
                    Assert.That(EarthToMoon2Math.Read(mine.Position.X),Is.EqualTo((double)read.Invoke(null,new object[]{position.X})).Within(1e-6),"x t="+t);
                    Assert.That(EarthToMoon2Math.Read(mine.Position.Y),Is.EqualTo((double)read.Invoke(null,new object[]{position.Y})).Within(1e-6),"y t="+t);
                    Assert.That(EarthToMoon2Math.Read(mine.Position.Z),Is.EqualTo((double)read.Invoke(null,new object[]{position.Z})).Within(1e-6),"z t="+t);
                    Assert.That(Quaternion.Angle(mine.Rotation,rotation),Is.LessThan(1e-3f),"rotation t="+t);
                }
            }
            {
                //全区間でカメラは地球平均半径の外側
                double radius=EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius);
                for(double t=0;t<=125;t+=0.5){
                    double distance=EarthToMoon2Math.Length(EarthToMoon2RideModel.Evaluate(t).Camera.Position);
                    Assert.That(distance,Is.GreaterThan(radius),"t="+t);
                }
            }
            {
                //上昇中(60〜85秒)は視線が水平線の見下ろし角より下がりすぎず、地球の縁が画面内に残る
                for(double t=60;t<=85;t+=1){
                    var frame=EarthToMoon2RideModel.Evaluate(t);
                    double dip=EarthToMoon2RideModel.HorizonDipDegrees(frame.EarthAltitude);
                    Vector3 forward=frame.Camera.Rotation*Vector3.forward;
                    double below=Math.Asin(Math.Clamp(-Vector3.Dot(forward,Vector3.forward),-1,1))*180/Math.PI;
                    Assert.That(below-dip,Is.InRange(0,27.5),"t="+t);
                }
            }
            {
                //0〜360秒をベイクと同じ1/120秒刻みで評価し、カメラの位置・向きが孤立して跳ぶ刻み(テレポート)がない。
                //跳び: 1刻みの移動が1mを超え、かつ前後の刻みの20倍を超える。向きは2度を超え、かつ前後の20倍を超える。
                const double step=1.0/120;
                int count=(int)Math.Round(EarthToMoon2RideModel.Duration/step);
                var moves=new double[count];
                var turns=new double[count];
                var previous=EarthToMoon2RideModel.Evaluate(0).Camera;
                for(int i=0;i<count;i++){
                    var current=EarthToMoon2RideModel.Evaluate((i+1)*step).Camera;
                    moves[i]=EarthToMoon2Math.Length(EarthToMoon2Math.Subtract(current.Position,previous.Position));
                    turns[i]=Quaternion.Angle(previous.Rotation,current.Rotation);
                    previous=current;
                }
                for(int i=0;i<count;i++){
                    double moveNeighbors=0,turnNeighbors=0;
                    if(i>0){moveNeighbors=Math.Max(moveNeighbors,moves[i-1]);turnNeighbors=Math.Max(turnNeighbors,turns[i-1]);}
                    if(i<count-1){moveNeighbors=Math.Max(moveNeighbors,moves[i+1]);turnNeighbors=Math.Max(turnNeighbors,turns[i+1]);}
                    double t=(i+1)*step;
                    Assert.That(moves[i]>1&&moves[i]>moveNeighbors*20,Is.False,"位置の跳び t="+t+" move="+moves[i]+"m neighbors="+moveNeighbors+"m");
                    Assert.That(turns[i]>2&&turns[i]>turnNeighbors*20,Is.False,"向きの跳び t="+t+" turn="+turns[i]+"deg neighbors="+turnNeighbors+"deg");
                }
            }
        }

        [Test]
        public void EarthSurfaceBodyRotation(){
            Quaternion rotation=EarthToMoon2EarthSurface.BodyRotation();
            {
                //天体座標の北極(+Z)・経度0(+Y)・東経90度(+X)が、RideModelの地理座標と同じ向き
                Assert.That(Vector3.Angle(rotation*Vector3.forward,Direction(EarthToMoon2RideModel.EarthGeographic(90,0,0))),Is.LessThan(1e-3f));
                Assert.That(Vector3.Angle(rotation*Vector3.up,Direction(EarthToMoon2RideModel.EarthGeographic(0,0,0))),Is.LessThan(1e-3f));
                Assert.That(Vector3.Angle(rotation*Vector3.right,Direction(EarthToMoon2RideModel.EarthGeographic(0,90,0))),Is.LessThan(1e-3f));
            }
            {
                //アンカー経度(-150)は親空間の+Z(EarthPointの地表方向)
                Assert.That(Vector3.Angle(Direction(EarthToMoon2RideModel.EarthGeographic(0,EarthToMoon2RideModel.EarthLongitude,0)),Vector3.forward),Is.LessThan(1e-3f));
            }
            {
                //EarthPointの高さ0は海抜パッド面
                double radius=EarthToMoon2Math.Read(EarthToMoon2Math.EarthRadius);
                Assert.That(EarthToMoon2Math.Length(EarthToMoon2RideModel.EarthPoint(0,0,0))-radius,Is.EqualTo(EarthToMoon2RideModel.EarthPadElevation).Within(1e-6));
            }
        }

        private static Vector3 Direction(L.Vector3 v){
            return new Vector3((float)EarthToMoon2Math.Read(v.X),(float)EarthToMoon2Math.Read(v.Y),(float)EarthToMoon2Math.Read(v.Z)).normalized;
        }

        [Test]
        public void DefinitionChapters(){
            {
                //本編は11章、確認区間は月の全景(本編265秒)から始まる
                var main=ScriptableObject.CreateInstance<EarthToMoon2Definition>();
                var preview=ScriptableObject.CreateInstance<EarthToMoon2Definition>();
                try{
                    main.ConfigureJourney(false);preview.ConfigureJourney(true);
                    Assert.That(main.Shots.Length,Is.EqualTo(EarthToMoon2RideModel.ChapterTimes.Length));
                    Assert.That(main.Duration,Is.EqualTo(360));
                    Assert.That(preview.Duration,Is.EqualTo(85));
                    Assert.That(preview.Shots[0].Title,Is.EqualTo(EarthToMoon2RideModel.Titles[EarthToMoon2RideModel.PreviewFirstChapter]));
                    Assert.That(preview.Shots[0].Time,Is.EqualTo(0));
                    Assert.That(preview.MainTime(85),Is.EqualTo(360));
                    Assert.That(main.IndexAt(50),Is.EqualTo(2));
                }finally{
                    UnityEngine.Object.DestroyImmediate(main);UnityEngine.Object.DestroyImmediate(preview);
                }
            }
        }

        [Test]
        public void PhaseLightingSun(){
            {
                //月面の太陽はEarthToMoonSurfaceDetail.MoonSurfaceSunRotationと同じ方向
                MethodInfo method=Original("EarthToMoonSurfaceDetail").GetMethod("MoonSurfaceSunRotation",AnyStatic);
                Quaternion original=(Quaternion)method.Invoke(null,null);
                Vector3 expected=-(original*Vector3.forward);
                Assert.That(Vector3.Angle(expected,EarthToMoon2PhaseLighting.MoonToSun()),Is.LessThan(0.01f));
                Assert.That(Vector3.Angle(-(EarthToMoon2PhaseLighting.SunRotation(300)*Vector3.forward),expected),Is.LessThan(0.01f));
            }
            {
                //島の太陽は地表(+Z)から高度35度、東(-X)寄り
                Vector3 toSun=-(EarthToMoon2PhaseLighting.SunRotation(0)*Vector3.forward);
                Assert.That(Mathf.Asin(Vector3.Dot(toSun,Vector3.forward))*Mathf.Rad2Deg,Is.EqualTo(35).Within(0.01f));
                Assert.That(Vector3.Dot(toSun,Vector3.left),Is.GreaterThan(0.7f));
            }
        }
    }
}
