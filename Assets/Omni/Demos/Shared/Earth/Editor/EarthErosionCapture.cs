using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Omni.Earth.Editor{
    /// <summary>
    /// 降りる場所の周りの侵食を 1 回計算し、確かめるための画像を書く(batchmode。D3D12 などの計算シェーダーが使える Editor で動かす)。
    /// 入口: -executeMethod Omni.Earth.Editor.EarthErosionCapture.RunCommandLine。
    /// 引数: -earthOut &lt;フォルダー&gt;、-erosionSet "Capacity=0.1;Dissolve=0.5"(<see cref="EarthErosionSettings"/> の値を変えて試す。省くと既定)。
    /// 結果: before.png(侵食の前の陰影)、after.png(後の陰影)、loose.png(崩れた石と土)、flow.png(水の集まり)、diff.png(削れた所が青、積もった所が赤)、report.txt。
    /// 画像は 1 画素 = 2 点(8 m)、北が上。陰影は北西の低い太陽。
    /// </summary>
    public static class EarthErosionCapture{
        public static void RunCommandLine(){
            try{
                string output=Argument("-earthOut")??"TestResults/Earth/erosion/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
                Directory.CreateDirectory(output);
                var settings=new EarthErosionSettings();
                string overrides=Argument("-erosionSet");
                if(!string.IsNullOrEmpty(overrides)){Apply(settings,overrides);}
                string report=Capture(settings,output);
                File.WriteAllText(Path.Combine(output,"report.txt"),report);
                Debug.Log("[Earth] "+report);
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>開いている Editor で撮る(capture-earth-erosion)。overrides は -erosionSet と同じ形(空なら既定)。Unity は終了しない。</summary>
        public static string CaptureInEditor(string output,string overrides){
            Directory.CreateDirectory(output);
            var settings=new EarthErosionSettings();
            if(!string.IsNullOrEmpty(overrides)){Apply(settings,overrides);}
            string report=Capture(settings,output);
            File.WriteAllText(Path.Combine(output,"report.txt"),report);
            return report;
        }

        public static string Capture(EarthErosionSettings settings,string output){
            var heightAsset=Require<TextAsset>(EarthSceneBuilder.HeightPath);
            float[] values=heightAsset.GetData<float>().ToArray();
            var relief=new EarthReliefHeightProvider(new global::VirtualGeometry.World.PlanetEquirectangularHeightProvider(values,EarthDefinition.HeightWidth,EarthDefinition.HeightRows,EarthDefinition.RadiusMeters));
            EarthRegionDem coarse=EarthRegionDem.Read(Require<TextAsset>(EarthSceneBuilder.AlpsCoarsePath).bytes);
            EarthRegionDem fine=EarthRegionDem.Read(Require<TextAsset>(EarthSceneBuilder.AlpsFinePath).bytes);
            var water=new EarthRegionWaterMask(coarse,EarthRegionLakes.Read(Require<TextAsset>(EarthSceneBuilder.AlpsLakesPath).bytes),
                EarthRegionRivers.Read(Require<TextAsset>(EarthSceneBuilder.AlpsRiversPath).bytes));
            var regional=new EarthRegionalHeightProvider(relief,coarse,fine,water);
            var shader=Require<ComputeShader>(EarthSceneBuilder.ErosionShaderPath);
            // 決まりを変えて試すたびに計算し直す(鍵に時刻を入れて、前の結果を使わない)
            EarthErosionPatch patch=EarthErosionSimulator.Run(shader,settings,regional,"capture-"+DateTime.UtcNow.Ticks,out string failure);
            if(patch==null){throw new InvalidOperationException("侵食を計算できません: "+failure);}
            int n=patch.Points,stride=2,size=(n-1)/stride+1;
            var after=new float[size*size];var before=new float[size*size];var loose=new float[size*size];var flow=new float[size*size];
            Parallel.For(0,size,y=>{
                for(int x=0;x<size;x++){
                    int r=y*stride,c=x*stride;
                    after[y*size+x]=patch.HeightAt(r,c);
                    loose[y*size+x]=patch.LooseAt(r,c);
                    flow[y*size+x]=patch.FlowAt(r,c);
                    EarthErosionPatch.PointLatitudeLongitude(settings,r,c,out double latitude,out double longitude);
                    double lat=latitude*Math.PI/180.0,lon=longitude*Math.PI/180.0;
                    before[y*size+x]=(float)regional.SampleHeightMeters(Math.Cos(lat)*Math.Cos(lon),Math.Sin(lat),Math.Cos(lat)*Math.Sin(lon),settings.CellMeters*stride);
                }
            });
            double cell=settings.CellMeters*stride;
            Write(Path.Combine(output,"before.png"),size,i=>Shade(before,size,i,cell));
            Write(Path.Combine(output,"after.png"),size,i=>Shade(after,size,i,cell));
            Write(Path.Combine(output,"loose.png"),size,i=>{float v=Mathf.Clamp01(loose[i]/4f);return new Color(v,v*0.8f,v*0.6f);});
            Write(Path.Combine(output,"flow.png"),size,i=>{float v=flow[i];return new Color(v*0.3f,v*0.6f,v);});
            Write(Path.Combine(output,"diff.png"),size,i=>{float d=(after[i]-before[i])/10f;return new Color(Mathf.Clamp01(d),0,Mathf.Clamp01(-d));});
            double sumAbs=0,cut=0,fill=0,looseSum=0;
            for(int i=0;i<after.Length;i++){double d=after[i]-before[i];sumAbs+=Math.Abs(d);cut=Math.Min(cut,d);fill=Math.Max(fill,d);looseSum+=loose[i];}
            return EarthErosionSimulator.LastReport+FormattableString.Invariant($"\nversusRegional8m meanAbs={sumAbs/after.Length:F2}m cut={cut:F1}m fill={fill:F1}m meanLoose={looseSum/after.Length:F2}m\nsettings={settings.Key()}");
        }

        // 陰影(北西の高さ 30 度の太陽、ランバート)。
        private static Color Shade(float[] h,int size,int i,double cell){
            int x=i%size,y=i/size;
            float e=h[y*size+Math.Min(x+1,size-1)]-h[y*size+Math.Max(x-1,0)];
            float s=h[Math.Min(y+1,size-1)*size+x]-h[Math.Max(y-1,0)*size+x];
            var normal=new Vector3(-e/(float)(2*cell),1f,s/(float)(2*cell)).normalized;
            var sun=new Vector3(-0.61f,0.5f,0.61f).normalized;
            float v=Mathf.Clamp01(Vector3.Dot(normal,sun))*0.9f+0.05f;
            return new Color(v,v,v);
        }

        private static void Write(string path,int size,Func<int,Color> color){
            var texture=new Texture2D(size,size,TextureFormat.RGB24,false,false);
            var pixels=new Color32[size*size];
            // 画像の行 0 は下(南)なので、北の行 0 を上にする
            for(int y=0;y<size;y++){for(int x=0;x<size;x++){pixels[(size-1-y)*size+x]=color(y*size+x);}}
            texture.SetPixels32(pixels);
            File.WriteAllBytes(path,texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
        }

        private static void Apply(EarthErosionSettings settings,string text){
            foreach(string item in text.Split(';')){
                if(string.IsNullOrWhiteSpace(item)){continue;}
                int equal=item.IndexOf('=');
                if(equal<=0){throw new ArgumentException("-erosionSet は 名前=値;... の形で指定します: "+item);}
                FieldInfo field=typeof(EarthErosionSettings).GetField(item.Substring(0,equal).Trim(),BindingFlags.Public|BindingFlags.Instance);
                if(field==null){throw new ArgumentException("EarthErosionSettings に無い名前です: "+item);}
                field.SetValue(settings,Convert.ChangeType(item.Substring(equal+1).Trim(),field.FieldType,CultureInfo.InvariantCulture));
            }
        }

        private static T Require<T>(string path) where T:UnityEngine.Object{
            var asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(asset==null){throw new InvalidOperationException("資産がありません: "+path);}
            return asset;
        }

        private static string Argument(string name){
            string[] args=Environment.GetCommandLineArgs();
            for(int i=0;i<args.Length-1;i++){if(args[i]==name){return args[i+1];}}
            return null;
        }
    }
}
