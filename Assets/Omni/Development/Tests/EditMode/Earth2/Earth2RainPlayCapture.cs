using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using NUnit.Framework;
using Omni.Earth.Demo;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.VFX;

namespace Omni.Earth2.Tests{
    /// <summary>
    /// 雨・嵐の VFX を Play で動かして画面を撮る(編集中の画面では VFX が更新されないため。DevelopmentDocs/Plans/0.2.0/Earth2Design.md の「天候: 雨・稲妻・嵐」)。
    /// 頼む印(Temp/Earth2RainCapture.request)がある時だけ動く。行ごとに「weather=Rain」「pose=緯度,経度,高度km,向き,俯角」「frames=90」。
    /// 結果は <c>TestResults/Earth2Rain/rain.png</c> と <c>rain.txt</c>(粒子の数・カリング・位置)。
    /// </summary>
    public sealed class Earth2RainPlayCapture{
        private const string ScenePath="Assets/Omni/Demos/Earth2/Earth2.unity";
        public const string RequestPath="Temp/Earth2RainCapture.request";

        [UnityTest,Explicit("雨を Play で撮る(約 1 分)。Temp/Earth2RainCapture.request を置いて、名前を指定して動かす。")]
        [Timeout(300000)]
        public IEnumerator CaptureRain(){
            if(!File.Exists(RequestPath)){Assert.Ignore("頼む印("+RequestPath+")が無いので撮らない。");}
            var preset=Earth2WeatherPreset.Rain;double[] pose={36.0,139.6,0.03,0,-3};int frames=90;double[] strike=null;double cinematicTime=-1;int shotView=-1;double[] sideView=null;string outName="rain";
            foreach(string line in File.ReadAllLines(RequestPath)){
                string[] pair=line.Split('=');
                if(pair.Length!=2){continue;}
                string key=pair[0].Trim(),value=pair[1].Trim();
                if(key=="weather"){preset=(Earth2WeatherPreset)Enum.Parse(typeof(Earth2WeatherPreset),value,true);}
                else if(key=="frames"){frames=int.Parse(value,CultureInfo.InvariantCulture);}
                else if(key=="strike"){
                    // strike=水平の距離(m),方位(度)。稲妻を 1 つ落とし、閃光を最大のまま止めて撮る。
                    string[] v=value.Split(',');strike=new[]{double.Parse(v[0],CultureInfo.InvariantCulture),double.Parse(v[1],CultureInfo.InvariantCulture)};
                }
                else if(key=="cinematic"){cinematicTime=double.Parse(value,CultureInfo.InvariantCulture);}
                else if(key=="out"){outName=value;}
                else if(key=="shot"){shotView=int.Parse(value,CultureInfo.InvariantCulture);}
                else if(key=="side"){string[] v=value.Split(',');sideView=new double[3];for(int i=0;i<3;i++){sideView[i]=double.Parse(v[i],CultureInfo.InvariantCulture);}}
                else if(key=="pose"){
                    string[] v=value.Split(',');pose=new double[5];
                    for(int i=0;i<5;i++){pose[i]=double.Parse(v[i],CultureInfo.InvariantCulture);}
                }
            }
            File.Delete(RequestPath);
            string directory=Path.Combine(Directory.GetParent(Application.dataPath).FullName,"TestResults","Earth2Rain");
            Directory.CreateDirectory(directory);
            var setup=EditorSceneManager.GetSceneManagerSetup();
            EditorSceneManager.OpenScene(ScenePath,OpenSceneMode.Single);
            yield return new EnterPlayMode();
            for(int i=0;i<20;i++){yield return null;}
            var orbit=UnityEngine.Object.FindAnyObjectByType<EarthOrbitCamera>();
            var weather=UnityEngine.Object.FindAnyObjectByType<Earth2Weather>();
            var precipitation=UnityEngine.Object.FindAnyObjectByType<Earth2Precipitation>();
            Assert.IsNotNull(orbit);Assert.IsNotNull(weather);
            // 飛行と自由飛行が姿勢を書き換えないようにする
            foreach(var behaviour in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None)){
                string name=behaviour.GetType().Name;
                if(name=="Earth2Flight"||name=="Earth2FreeFlight"){behaviour.enabled=false;}
            }
            weather.Preset=preset;
            orbit.SetPose(pose[0],pose[1],pose[2]*1000.0,pose[3],pose[4]);
            // cinematic=秒: 脚本(Earth2Cinematic)のその時刻へ飛ぶ(姿勢・天候・ビームがその時刻の絵になる)。pose は使わない。
            if(cinematicTime>=0){
                var cinematic=UnityEngine.Object.FindAnyObjectByType<Earth2Cinematic>();
                Assert.IsNotNull(cinematic,"Earth2Cinematic が場面に無い");
                cinematic.Seek(cinematicTime);
                // shot=i: i 発目の爆発の跡を、規模の 1.4 倍の高さから真下に見る(撃った後の地形の変化を見るため)。
                if(shotView>=0){
                    double[] anchor=Earth2Cinematic.ShotAnchor(shotView);
                    if(sideView!=null){
                        // side=距離(規模の倍),高さ(規模の倍),俯角: 爆発の道筋を、正面(撃った時の向き)から、指定の距離・高さで見る。
                        double scale=Earth2Cinematic.Shots[shotView][1],back=sideView[0]*scale,heading=anchor[2]*Math.PI/180.0;
                        double lat=anchor[0]-Math.Cos(heading)*back/111320.0,lon=anchor[1]-Math.Sin(heading)*back/(111320.0*Math.Max(Math.Cos(anchor[0]*Math.PI/180.0),0.05));
                        orbit.SetPose(lat,lon,sideView[1]*scale,anchor[2],sideView[2]);
                    }else{
                        orbit.SetPose(anchor[0],anchor[1],Earth2Cinematic.Shots[shotView][1]*1.4,anchor[2],-89.0);
                    }
                }
            }
            var lightning=UnityEngine.Object.FindAnyObjectByType<Earth2Lightning>();
            if(strike!=null){
                Assert.IsNotNull(lightning,"Lightning が場面に無い(author-earth2-vfx のあとで build-earth2-scene)");
                for(int i=0;i<10;i++){yield return null;}
                lightning.Strike(7,strike[0],strike[1]);lightning.HoldFlash=true;
            }
            for(int i=0;i<frames;i++){yield return null;}
            yield return new WaitForEndOfFrame();
            var texture=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(directory,outName+".png"),texture.EncodeToPNG());
            UnityEngine.Object.Destroy(texture);
            var report=new StringBuilder();
            report.Append("weather=").Append(preset).Append(" screen=").Append(Screen.width).Append('x').Append(Screen.height).Append('\n');
            var sky=UnityEngine.Object.FindAnyObjectByType<Omni.Earth.EarthSkyRenderer>();
            report.Append("sky=").Append(sky==null?"none":(sky.enabled?"on":"off")+"/"+(sky.Status??"ok")).Append(" camera=").Append(Camera.main==null?"none":Camera.main.name+"/"+Camera.main.transform.position.ToString("F1")).Append(" preset=").Append(weather.Preset).Append('\n');
            if(lightning!=null){report.Append("lightning flash=").Append(lightning.Flash.ToString(CultureInfo.InvariantCulture)).Append(" enabled=").Append(lightning.Effect.enabled).Append(" alive=").Append(lightning.Effect.aliveParticleCount).Append(" culled=").Append(lightning.Effect.culled).Append('\n');}
            if(precipitation==null){report.Append("rain=none\n");}
            else{
                var effect=precipitation.Effect;
                report.Append("rain intensity=").Append(precipitation.Intensity.ToString(CultureInfo.InvariantCulture))
                    .Append(" enabled=").Append(effect.enabled).Append(" alive=").Append(effect.aliveParticleCount).Append(" culled=").Append(effect.culled)
                    .Append(" pos=").Append(effect.transform.position.ToString("F1")).Append('\n');
            }
            File.WriteAllText(Path.Combine(directory,outName+".txt"),report.ToString(),new UTF8Encoding(false));
            TestContext.WriteLine(report.ToString().Replace("\n"," | "));
            yield return new ExitPlayMode();
            bool restorable=setup.Length>0&&Array.TrueForAll(setup,s=>!string.IsNullOrEmpty(s.path));
            if(restorable){EditorSceneManager.RestoreSceneManagerSetup(setup);}else{EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);}
        }
    }
}
