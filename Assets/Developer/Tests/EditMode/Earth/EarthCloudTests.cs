using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Omni.Earth.Editor;
using UnityEngine;

namespace Omni.Earth.Tests{
    /// <summary>
    /// 地球の雲: 3D ノイズが決定論で、継ぎ目なく繰り返すこと。見えている雲と地表の影が同じ厚さの関数を使うこと。
    /// 雲の資産が無いときは雲を描かないこと(根拠のない雲を出さない)。
    /// </summary>
    public sealed class EarthCloudTests{
        [Test]
        public void Noise_IsDeterministic(){
            Color a=EarthCloudNoiseBuilder.Sample(0.123f,0.456f,0.789f);
            Color b=EarthCloudNoiseBuilder.Sample(0.123f,0.456f,0.789f);
            Assert.That(a,Is.EqualTo(b));
        }

        // 周期の端どうし(0 と 1)が同じ値なら、テクスチャを繰り返しても継ぎ目が出ない。
        [Test]
        public void Noise_TilesWithoutSeams(){
            foreach(float y in new[]{0.1f,0.37f,0.81f}){
                foreach(float z in new[]{0.05f,0.5f,0.93f}){
                    Color start=EarthCloudNoiseBuilder.Sample(0f,y,z);
                    Color end=EarthCloudNoiseBuilder.Sample(1f,y,z);
                    Assert.That(end.r,Is.EqualTo(start.r).Within(1e-4f));
                    Assert.That(end.g,Is.EqualTo(start.g).Within(1e-4f));
                    Assert.That(end.b,Is.EqualTo(start.b).Within(1e-4f));
                    Assert.That(end.a,Is.EqualTo(start.a).Within(1e-4f));
                }
            }
        }

        [Test]
        public void Noise_StaysInTheUnitRange(){
            for(int i=0;i<64;i++){
                Color c=EarthCloudNoiseBuilder.Sample(i*0.0371f%1f,i*0.0713f%1f,i*0.1129f%1f);
                Assert.That(new[]{c.r,c.g,c.b,c.a},Has.All.InRange(0f,1f));
            }
        }

        // 見えている雲(合成)と、地表に落ちる影が、同じ「真上から見た光学的厚さ」の関数を使う。違う関数だと、影と雲の形がずれる。
        [Test]
        public void SkyAndTerrain_UseTheSameCloudThickness(){
            string clouds=Read(EarthSceneBuilder.Folder+"/Shaders/Common/EarthClouds.hlsl");
            string sky=Read(EarthSceneBuilder.SkyShaderPath);
            string terrain=Read(EarthSceneBuilder.Folder+"/Shaders/EarthTerrain.shader");
            StringAssert.Contains("EarthCloudShellOpticalDepth",sky);
            StringAssert.Contains("EarthCloudShadow",terrain);
            Match shadow=Regex.Match(clouds,@"float EarthCloudShadow\([^)]*\)\s*\{(.*?)\n\}",RegexOptions.Singleline);
            Assert.That(shadow.Success,Is.True);
            StringAssert.Contains("EarthCloudShellOpticalDepth",shadow.Groups[1].Value);
        }

        // 雲の資産が無ければ、描き方は None(シェーダーへ 0 を渡し、雲も影も出さない)。
        [Test]
        public void MissingCloudAssets_DisableClouds(){
            var go=new GameObject("EarthCloudTests");
            try{
                var sky=go.AddComponent<EarthSkyRenderer>();
                sky.CloudMode=EarthCloudMode.Shell;
                Assert.That(sky.CloudsReady,Is.False);
                Assert.That(sky.ActiveCloudMode,Is.EqualTo(EarthCloudMode.None));
                sky.ConfigureClouds(Texture2D.whiteTexture,new Texture3D(1,1,1,TextureFormat.RGBA32,false));
                Assert.That(sky.ActiveCloudMode,Is.EqualTo(EarthCloudMode.Shell));
                sky.AtmosphereVisible=false;
                Assert.That(sky.ActiveCloudMode,Is.EqualTo(EarthCloudMode.None),"大気を描かない段では雲も描かない");
            }finally{
                Object.DestroyImmediate(go);
            }
        }

        // 立体の雲は殻と同じ被覆・同じ 3D ノイズから作る(殻から切り替えても雲の場所が変わらない)。
        [Test]
        public void Volume_UsesTheSameCoverageAndNoiseAsTheShell(){
            string clouds=Read(EarthSceneBuilder.Folder+"/Shaders/Common/EarthClouds.hlsl");
            string volume=Body(clouds,"float EarthCloudVolumeDensity");
            StringAssert.Contains("EarthCloudCoverage(p, pixelKm)",volume);
            StringAssert.Contains("p / EARTH_CLOUD_NOISE_KM",volume);
            StringAssert.Contains("p / EARTH_CLOUD_NOISE_KM",Body(clouds,"float EarthCloudShellOpticalDepth"));
            StringAssert.Contains("EarthMarchCloudVolume",Read(EarthSceneBuilder.SkyShaderPath));
        }

        // 高さの形の平均(EARTH_CLOUD_PROFILE_MEAN)は、形を 0〜1 で積分した値と同じ。違うと、立体の雲の量が殻とずれる。
        [Test]
        public void VolumeProfileMean_MatchesTheIntegralOfTheProfile(){
            string clouds=Read(EarthSceneBuilder.Folder+"/Shaders/Common/EarthClouds.hlsl");
            Match mean=Regex.Match(clouds,@"#define EARTH_CLOUD_PROFILE_MEAN ([0-9.]+)");
            Assert.That(mean.Success,Is.True);
            StringAssert.Contains("return saturate(h01 * 6.0) * saturate((1.0 - h01) * 2.0);",Body(clouds,"float EarthCloudProfile"));
            const int n=100000;
            double sum=0;
            for(int i=0;i<n;i++){
                double x=(i+0.5)/n;
                sum+=System.Math.Min(1,x*6)*System.Math.Min(1,(1-x)*2);
            }
            Assert.That(float.Parse(mean.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture),Is.EqualTo(sum/n).Within(1e-3));
        }

        // 塊の形を順位へ直す範囲(EARTH_CLOUD_SHAPE_LOW / HIGH)で、雲が覆う割合が被覆とおおむね同じになる。
        // 直す前は形の値が 0.73〜0.91 に集まり、被覆 0.3 以上でほぼ全部が雲になった。
        [Test]
        public void ShapeRank_MakesTheCoveredFractionFollowTheCoverage(){
            string clouds=Read(EarthSceneBuilder.Folder+"/Shaders/Common/EarthClouds.hlsl");
            float low=Define(clouds,"EARTH_CLOUD_SHAPE_LOW"),high=Define(clouds,"EARTH_CLOUD_SHAPE_HIGH");
            StringAssert.Contains("smoothstep(EARTH_CLOUD_SHAPE_LOW, EARTH_CLOUD_SHAPE_HIGH, shape)",Body(clouds,"float EarthCloudShapeRank"));
            const int n=3000;
            var ranks=new float[n];
            var random=new System.Random(7);
            for(int i=0;i<n;i++){
                Color c=EarthCloudNoiseBuilder.Sample((float)random.NextDouble(),(float)random.NextDouble(),(float)random.NextDouble());
                float lowFbm=c.g*0.625f+c.b*0.25f+c.a*0.125f;
                float shape=Mathf.Clamp01((c.r-(lowFbm-1f))/(2f-lowFbm));
                float x=Mathf.Clamp01((shape-low)/(high-low));
                ranks[i]=x*x*(3-2*x);
            }
            foreach(float coverage in new[]{0.2f,0.5f,0.8f}){
                int covered=0;
                foreach(float rank in ranks){if(rank>1-coverage){covered++;}}
                Assert.That((float)covered/n,Is.EqualTo(coverage).Within(0.07f),"被覆 "+coverage);
            }
        }

        // EarthSkyRenderer が番号で呼ぶパスの順(0 = 合成、1 = froxel、2 = 立体の雲の積分、3 = 履歴と混ぜる、4 = 自動露出の測定)。
        [Test]
        public void SkyShader_PassOrder(){
            var shader=UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>(EarthSceneBuilder.SkyShaderPath);
            Assert.That(shader,Is.Not.Null);
            var data=UnityEditor.ShaderUtil.GetShaderData(shader).GetSubshader(0);
            Assert.That(data.PassCount,Is.EqualTo(5));
            Assert.That(data.GetPass(4).Name,Is.EqualTo("EarthExposure"));
            Assert.That(data.GetPass(0).Name,Is.EqualTo("EarthSkyComposite"));
            Assert.That(data.GetPass(1).Name,Is.EqualTo("EarthSkyFroxel"));
            Assert.That(data.GetPass(2).Name,Is.EqualTo("EarthCloudVolume"));
            Assert.That(data.GetPass(3).Name,Is.EqualTo("EarthCloudResolve"));
        }

        // 関数の本体(宣言の行から、行頭の閉じ括弧まで)。
        private static string Body(string code,string declaration){
            Match match=Regex.Match(code,Regex.Escape(declaration)+@"\([^)]*\)\s*\{(.*?)\n\}",RegexOptions.Singleline);
            Assert.That(match.Success,Is.True,declaration);
            return match.Groups[1].Value;
        }

        private static float Define(string code,string name){
            Match match=Regex.Match(code,"#define "+name+@" ([0-9.]+)");
            Assert.That(match.Success,Is.True,name);
            return float.Parse(match.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string Read(string path)=>File.ReadAllText(path);
    }
}
