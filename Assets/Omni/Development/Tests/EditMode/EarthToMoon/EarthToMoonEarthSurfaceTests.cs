using NUnit.Framework;
using Omni.EarthToMoon.Editor;
using Omni.PlanetSurface;
using Unity.Collections;
using UnityEditor;
using UnityEngine;

namespace Omni.EarthToMoon.Tests{
    /// <summary>
    /// 地球の表面(EarthToMoonEarthSurface)を検証します。地球はVG(Virtual Geometry)の地形で描き、高さの正本(GEBCOの陸標高に島の層を重ねたもの)を
    /// 描画・接地・スレッドごとの供給元(EarthToMoonEarthHeightProvider)が共有します。
    /// </summary>
    public sealed class EarthToMoonEarthSurfaceTests{
        [Test]
        public void ProviderMatchesTheHeightSourceOnEveryThread(){
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(EarthToMoonSceneBuilder.Folder+"/Configuration/EarthSurface.asset");
            Assert.That(definition,Is.Not.Null);
            var heights=definition.BaseHeight.GetData<float>();
            int width=definition.HeightWidth,rows=definition.HeightHeight;
            double radius=definition.RadiusMeters;
            var generation=definition.Generation;
            var direct=(IBandLimitedSurfaceHeightSource)EarthToMoonEarthSurface.CreateHeightSource(heights,width,rows,radius,generation,false,default,"");
            var provider=new EarthToMoonEarthHeightProvider(()=>(IBandLimitedSurfaceHeightSource)EarthToMoonEarthSurface.CreateHeightSource(heights,width,rows,radius,generation,false,default,""),direct.MaximumAbsoluteHeightMeters);
            //日本付近、ヒマラヤ、太平洋の3点。どの点・どのスレッドでも、供給元の値は高さ正本と同じ
            var points=new[]{new Vector3(0.7f,-0.4f,0.6f),new Vector3(0.1f,0.4f,0.9f),new Vector3(-0.9f,-0.2f,0.1f)};
            var worker=new double[points.Length];
            var thread=new System.Threading.Thread(()=>{
                for(int i=0;i<points.Length;i++){var u=points[i].normalized;worker[i]=provider.SampleHeightMeters(u.x,u.y,u.z,1000);}
            });
            thread.Start();thread.Join();
            for(int i=0;i<points.Length;i++){
                var u=points[i].normalized;
                double expected=direct.SampleHeightMeters(new SurfaceVector(u.x,u.y,u.z),1000);
                Assert.That(provider.SampleHeightMeters(u.x,u.y,u.z,1000),Is.EqualTo(expected));
                Assert.That(worker[i],Is.EqualTo(expected),"別スレッドの供給元の値が違います: "+i);
            }
        }

        [Test]
        public void SeaLevelIsZeroOverTheOcean(){
            var definition=AssetDatabase.LoadAssetAtPath<PlanetSurfaceDefinition>(EarthToMoonSceneBuilder.Folder+"/Configuration/EarthSurface.asset");
            var source=EarthToMoonEarthSurface.CreateHeightSource(definition,null,"");
            //太平洋の真ん中は海面0(GEBCOの陸標高だけを正本にし、海底は0で頭打ち)
            var u=new Vector3(-0.8f,-0.3f,0.0f).normalized;
            Assert.That(source.SampleHeightMeters(u.x,u.y,u.z),Is.EqualTo(0).Within(1e-6));
        }
    }
}
