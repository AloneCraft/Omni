using System;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Model=Omni.EarthToMoon2.EarthToMoon2AtmosphereModel;

namespace Omni.EarthToMoon2.Tests{
    /// <summary>
    /// 大気(P6)の参照実装・GPUの透過率LUT・空の環境光(SH)・太陽光の色を検証します。
    /// </summary>
    public sealed class EarthToMoon2AtmosphereTests{
        private const double GroundRadius=6371.0;

        [Test]
        public void Transmittance(){
            {
                //海面から天頂: 指数分布の光学的厚さの解析解と1%以内で一致する
                double[] t=Model.Transmittance(GroundRadius,GroundRadius,1);
                double top=Model.AtmosphereHeightKm;
                for(int c=0;c<3;c++){
                    double depth=Model.RayleighScattering[c]*8*(1-Math.Exp(-top/8))+(Model.MieScattering+Model.MieAbsorption)*1.2*(1-Math.Exp(-top/1.2))+Model.OzoneAbsorption[c]*15;
                    Assert.That(t[c],Is.EqualTo(Math.Exp(-depth)).Within(Math.Exp(-depth)*0.01),"channel "+c);
                }
            }
            {
                //地面に当たる向きは0、低い太陽ほど暗く赤い
                Assert.That(Model.Transmittance(GroundRadius,GroundRadius+1,-0.5)[0],Is.EqualTo(0));
                double[] high=Model.Transmittance(GroundRadius,GroundRadius,Math.Sin(60*Math.PI/180));
                double[] low=Model.Transmittance(GroundRadius,GroundRadius,Math.Sin(5*Math.PI/180));
                Assert.That(low[2],Is.LessThan(high[2]));
                Assert.That(low[0]/low[2],Is.GreaterThan(high[0]/high[2]));
            }
            {
                //大気の外で大気を通らない向きは1
                double[] t=Model.SunTransmittance(GroundRadius,0,0,GroundRadius+500,0,0,1);
                Assert.That(t[0],Is.EqualTo(1));
            }
        }

        [Test]
        public void TransmittanceLut(){
            //GPUの透過率LUT(AtmosphereLut.shader Pass 0)が参照実装と2%以内で一致し、NaNを含まない
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Omni/Demo/EarthToMoon2/Shaders/AtmosphereLut.shader");
            Assert.That(shader,Is.Not.Null);
            Assert.That(shader.isSupported,Is.True);
            var material=new Material(shader);
            int w=Model.TransmittanceWidth,h=Model.TransmittanceHeight;
            var target=new RenderTexture(w,h,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
            var image=new Texture2D(w,h,TextureFormat.RGBAFloat,false,true);
            var previousPlanet=Shader.GetGlobalVector("_E2AtmPlanet");
            try{
                Shader.SetGlobalVector("_E2AtmPlanet",new Vector4((float)GroundRadius,(float)(GroundRadius+Model.AtmosphereHeightKm),0.3f,20));
                target.Create();
                using(var commands=new CommandBuffer()){
                    commands.SetRenderTarget(target);
                    commands.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3);
                    Graphics.ExecuteCommandBuffer(commands);
                }
                var previous=RenderTexture.active;
                RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,w,h),0,0);image.Apply();
                RenderTexture.active=previous;
                double worst=0;string at="";
                for(int y=0;y<h;y++){
                    // 最終列は地平線ちょうど(かすめる向き)で、参照側の地面判定の丸めに敏感なので除きます。
                    for(int x=0;x<w-1;x++){
                        Color gpu=image.GetPixel(x,y);
                        Model.TransmittanceTexel(GroundRadius,x,y,out double r,out double mu);
                        double[] expected=Model.Transmittance(GroundRadius,r,mu);
                        for(int c=0;c<3;c++){
                            float value=gpu[c];
                            Assert.That(float.IsNaN(value)||float.IsInfinity(value),Is.False);
                            double error=Math.Abs(value-expected[c])/Math.Max(expected[c],0.02);
                            if(error>worst){worst=error;at=FormattableString.Invariant($"x={x} y={y} c={c} gpu={value} expected={expected[c]}");}
                        }
                    }
                }
                Assert.That(worst,Is.LessThanOrEqualTo(0.02),at);
            }finally{
                Shader.SetGlobalVector("_E2AtmPlanet",previousPlanet);
                target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void MultiScatteringLut(){
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Omni/Demo/EarthToMoon2/Shaders/AtmosphereLut.shader");
            var material=new Material(shader);
            int n=EarthToMoon2Atmosphere.MultiScatteringSize;
            var transmittance=new RenderTexture(Model.TransmittanceWidth,Model.TransmittanceHeight,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
            var target=new RenderTexture(n,n,0,RenderTextureFormat.ARGBFloat,RenderTextureReadWrite.Linear);
            var image=new Texture2D(n,n,TextureFormat.RGBAFloat,false,true);
            var previousPlanet=Shader.GetGlobalVector("_E2AtmPlanet");
            var previousLut=Shader.GetGlobalTexture("_E2TransmittanceLut");
            float Luminance(Color c)=>0.2126f*c.r+0.7152f*c.g+0.0722f*c.b;
            Color[] Render(float albedo){
                Shader.SetGlobalVector("_E2AtmPlanet",new Vector4((float)GroundRadius,(float)(GroundRadius+Model.AtmosphereHeightKm),albedo,20));
                using(var commands=new CommandBuffer()){
                    commands.SetRenderTarget(transmittance);
                    commands.DrawProcedural(Matrix4x4.identity,material,0,MeshTopology.Triangles,3);
                    commands.SetGlobalTexture("_E2TransmittanceLut",transmittance);
                    commands.SetRenderTarget(target);
                    commands.DrawProcedural(Matrix4x4.identity,material,2,MeshTopology.Triangles,3);
                    Graphics.ExecuteCommandBuffer(commands);
                }
                var previous=RenderTexture.active;
                RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,n,n),0,0);image.Apply();
                RenderTexture.active=previous;
                return image.GetPixels();
            }
            try{
                transmittance.Create();target.Create();
                Color[] bright=Render(0.3f);
                Color[] dark=Render(0);
                {
                    //全画素が有限で負にならない
                    foreach(Color c in bright){
                        for(int i=0;i<3;i++){
                            Assert.That(float.IsNaN(c[i])||float.IsInfinity(c[i]),Is.False);
                            Assert.That(c[i],Is.GreaterThanOrEqualTo(0));
                        }
                    }
                }
                {
                    //地表(下端の行)では、太陽が天頂(右端)にあるほうが地平線(中央)より明るく、地平線の下18度より深い(左端)ではほぼ0
                    float zenith=Luminance(bright[n-1]),horizon=Luminance(bright[n/2]),below=Luminance(bright[0]);
                    Assert.That(zenith,Is.GreaterThan(horizon));
                    Assert.That(horizon,Is.GreaterThan(below));
                    Assert.That(below,Is.LessThan(zenith*1e-3f));
                }
                {
                    //地面の反射率を上げると、地表付近の多重散乱は増える(地面で返った光も再散乱する)
                    Assert.That(Luminance(bright[n-1]),Is.GreaterThan(Luminance(dark[n-1])));
                }
            }finally{
                Shader.SetGlobalVector("_E2AtmPlanet",previousPlanet);
                Shader.SetGlobalTexture("_E2TransmittanceLut",previousLut);
                transmittance.Release();target.Release();
                UnityEngine.Object.DestroyImmediate(transmittance);UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(image);UnityEngine.Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void ProjectSkyView(){
            int w=Model.SkyViewWidth,h=Model.SkyViewHeight;
            var texels=new NativeArray<Vector4>(w*h,Allocator.Temp);
            try{
                float radius=(float)GroundRadius;
                Vector3 up=Vector3.forward,toSun=(Vector3.forward+Vector3.left).normalized;
                {
                    //一様な放射輝度Lの全天(地面も同じ明るさ)は、どの向きでもLを返す(Unityのambient probeの規約)
                    for(int i=0;i<texels.Length;i++){texels[i]=new Vector4(0.2f,0.3f,0.5f,1);}
                    var sh=EarthToMoon2Atmosphere.ProjectSkyView(texels,w,h,radius+0.01f,radius,up,toSun,1,Color.clear);
                    var directions=new[]{up,-up,Vector3.left,Vector3.up};
                    var results=new Color[directions.Length];
                    sh.Evaluate(directions,results);
                    foreach(Color c in results){
                        Assert.That(c.r,Is.EqualTo(0.2f).Within(0.01f));
                        Assert.That(c.b,Is.EqualTo(0.5f).Within(0.025f));
                    }
                }
                {
                    //空だけが明るく地面が暗ければ、上向きの面の方が明るい(方向の規約)
                    float horizon=EarthToMoon2Atmosphere.HorizonElevation(radius+0.01f,radius);
                    Assert.That(horizon*Mathf.Rad2Deg,Is.InRange(-0.2f,0f),"高度10mの地平線はわずかに下");
                    for(int y=0;y<h;y++){
                        float elevation=EarthToMoon2Atmosphere.Elevation((y+0.5f)/h,horizon);
                        for(int x=0;x<w;x++){
                            float value=0;
                            if(elevation>=horizon){value=1;}
                            texels[y*w+x]=new Vector4(value,value,value,1);
                        }
                    }
                    var sh=EarthToMoon2Atmosphere.ProjectSkyView(texels,w,h,radius+0.01f,radius,up,toSun,1,Color.clear);
                    var results=new Color[2];
                    sh.Evaluate(new[]{up,-up},results);
                    Assert.That(results[0].r,Is.GreaterThan(results[1].r+0.5f));
                }
            }finally{
                texels.Dispose();
            }
        }

        [Test]
        public void EarthSunLight(){
            double radius=GroundRadius*1000;
            float e=EarthToMoon2PhaseLighting.IslandSunElevation*Mathf.Deg2Rad;
            Vector3 toSun=new Vector3(-Mathf.Cos(e),0,Mathf.Sin(e));
            {
                //島の基準(海抜0、高度35度)では、P5までの強さ1.6の近く
                EarthToMoon2PhaseLighting.EarthSunLight(0,0,radius,toSun,out Color color,out float intensity);
                float luminance=(0.2126f*color.r+0.7152f*color.g+0.0722f*color.b)*intensity;
                float expected=(0.2126f*EarthToMoon2PhaseLighting.EarthSunColor.r+0.7152f*EarthToMoon2PhaseLighting.EarthSunColor.g+0.0722f*EarthToMoon2PhaseLighting.EarthSunColor.b)*EarthToMoon2PhaseLighting.SunIntensity;
                Assert.That(luminance,Is.EqualTo(expected).Within(expected*0.03f));
            }
            {
                //大気の上(高度500km)では明るく、青の割合が増える
                EarthToMoon2PhaseLighting.EarthSunLight(0,0,radius,toSun,out Color ground,out float groundIntensity);
                EarthToMoon2PhaseLighting.EarthSunLight(0,0,radius+500000,toSun,out Color space,out float spaceIntensity);
                Assert.That(spaceIntensity*space.g,Is.GreaterThan(groundIntensity*ground.g));
                Assert.That(space.b/space.r,Is.GreaterThan(ground.b/ground.r));
            }
            {
                //太陽が地平線の下なら光らない
                EarthToMoon2PhaseLighting.EarthSunLight(0,0,radius+10,new Vector3(0,0,-1),out _,out float intensity);
                Assert.That(intensity,Is.EqualTo(0));
            }
        }
    }
}
