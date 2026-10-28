using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using Omni.Streaming.Formats;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;
using Debug=UnityEngine.Debug;

namespace Omni.SolarSystem.Editor{
    /// <summary>
    /// 天体の高さの pack(.otp)を焼く。入力は Tools/PrepareSolarSurfaces.py が作る Build/SolarSurfaces/_prepared/&lt;天体&gt;-height.f32(float32 の正距円筒、メートル)と
    /// 同名の .json。立方体の 6 面ごとに 1 ファイル(<see cref="SolarSurfaceDefinition.HeightPackName"/>)へ、階層 0〜最大の全 Cell の格子の高さを焼き、
    /// Build/SolarSurfaces/&lt;天体&gt;/ に pack と manifest-height.json(sha256・サイズ・元データの sha256・出典)を出す(Assets の外、Git 管理外)。
    /// 定義(<see cref="SolarSurfaceCatalog"/>)の半径・刻みと、準備した格子の半径が違うときは焼かない(違う天体の高さを正しい pack として配らない)。
    /// 色の pack は <see cref="BuildAlbedo"/>(同じ出力先に manifest-albedo.json)。manifest は層ごと(manifest-height.json / manifest-albedo.json)。
    /// </summary>
    public static class SolarSurfacePackBuilder{
        public const string OutputRoot="Build/SolarSurfaces";
        public const string PreparedFolder="Build/SolarSurfaces/_prepared";

        /// <summary>準備した格子のフォルダ(既定はこのプロジェクトの Build/SolarSurfaces/_prepared。-solarSurfacePrepared= で変える)。</summary>
        private static string s_PreparedFolder;

        [Serializable]
        private sealed class PreparedHeight{
            public string body;
            public int width,height;
            public double referenceRadiusMeters,minimumMeters,maximumMeters;
            public string sourceId,sourceSha256,description,binary;
            public long sourceBytes,binaryBytes;
        }

        /// <summary>batchmode の入口(-executeMethod)。-solarSurfaceBody=Moon -solarSurfaceLevel=6 [-solarSurfaceAlbedoLevel=5] [-solarSurfaceOutput=パス] [-solarSurfacePrepared=パス]。</summary>
        public static void BuildCommandLine(){
            try{
                SolarBody body=SolarBody.Moon;
                int level=-1,albedoLevel=-1;
                string output=ProjectPath(OutputRoot);
                foreach(string argument in Environment.GetCommandLineArgs()){
                    if(argument.StartsWith("-solarSurfaceBody=",StringComparison.Ordinal)){body=(SolarBody)Enum.Parse(typeof(SolarBody),argument.Substring("-solarSurfaceBody=".Length),true);}
                    else if(argument.StartsWith("-solarSurfaceLevel=",StringComparison.Ordinal)){level=int.Parse(argument.Substring("-solarSurfaceLevel=".Length),CultureInfo.InvariantCulture);}
                    else if(argument.StartsWith("-solarSurfaceAlbedoLevel=",StringComparison.Ordinal)){albedoLevel=int.Parse(argument.Substring("-solarSurfaceAlbedoLevel=".Length),CultureInfo.InvariantCulture);}
                    else if(argument.StartsWith("-solarSurfaceOutput=",StringComparison.Ordinal)){output=argument.Substring("-solarSurfaceOutput=".Length);}
                    else if(argument.StartsWith("-solarSurfacePrepared=",StringComparison.Ordinal)){s_PreparedFolder=argument.Substring("-solarSurfacePrepared=".Length);}
                }
                if(level<0&&albedoLevel<0){throw new ArgumentException("-solarSurfaceLevel=<高さの階層> か -solarSurfaceAlbedoLevel=<色の階層> を指定してください。");}
                if(level>=0){Debug.Log(BuildHeights(body,level,output));}
                if(albedoLevel>=0){Debug.Log(BuildAlbedo(body,albedoLevel,output));}
                EditorApplication.Exit(0);
            }catch(Exception error){
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        [Serializable]
        private sealed class PreparedAlbedo{
            public string body;
            public int width,height,channels;
            /// <summary>単色(channels = 1)の画像にかける色の係数(RGB)。</summary>
            public float[] tint;
            public string sourceId,sourceSha256,description,binary;
            public long sourceBytes,binaryBytes;
        }

        /// <summary>
        /// 準備した色の画像(Tools/PrepareSolarSurfaces.py --albedo。行が北から南、列が経度 -180°→+180°)から、6 面の色の pack を焼く。
        /// 色は equirectangular 画像の双一次補間(経度は巻き込み、緯度は端で止める)。元の画像の細かさを超える階層は焼いても情報が増えないので、定義の
        /// <see cref="SolarSurfaceDefinition.AlbedoMaximumLevel"/> は元の画素が 1 画素 = 1 Cell 画素となる階層までにする(月の 16k は階層 5)。
        /// </summary>
        public static string BuildAlbedo(SolarBody body,int maximumLevel,string outputRoot){
            if(!SolarSurfaceCatalog.TryGetForBake(body,out SolarSurfaceDefinition definition)){throw new InvalidOperationException(body+" の地表の定義がありません。");}
            if(definition.LocalTerrain&&definition.Body!=SolarBody.Earth&&definition.Body!=SolarBody.Venus){throw new InvalidOperationException(body+" は LocalTerrain のため pack を焼きません。");}
            return BuildAlbedo(definition,maximumLevel,outputRoot,s_PreparedFolder??ProjectPath(PreparedFolder));
        }

        /// <summary>Editor明示入口の一body候補用。実行時catalogやコマンドラインを変更せず既存bakerを使う。</summary>
        public static string BuildAlbedo(SolarSurfaceDefinition definition,int maximumLevel,string outputRoot,string preparedFolder){
            if(definition==null){throw new ArgumentNullException(nameof(definition));}
            if(definition.LocalTerrain&&definition.Body!=SolarBody.Earth&&definition.Body!=SolarBody.Venus){throw new InvalidOperationException(definition.Body+" は LocalTerrain のため pack を焼きません。");}
            SolarBody body=definition.Body;
            string folderOfPrepared=preparedFolder;
            string stem=Path.Combine(folderOfPrepared,body.ToString().ToLowerInvariant()+"-albedo");
            if(!File.Exists(stem+".json")){
                throw new FileNotFoundException("準備した色の画像がありません(python -E -P Tools/PrepareSolarSurfaces.py "+body.ToString().ToLowerInvariant()+" --albedo): "+stem+".json");
            }
            PreparedAlbedo info=JsonUtility.FromJson<PreparedAlbedo>(File.ReadAllText(stem+".json",Encoding.UTF8));
            if(info==null||info.width<2||info.height<2||string.IsNullOrEmpty(info.binary)){throw new InvalidDataException("準備した色の情報が不正です: "+stem+".json");}
            if(info.sourceId!=definition.AlbedoSourceId){throw new InvalidDataException("色の元データが定義と違います: "+info.sourceId+" / "+definition.AlbedoSourceId);}
            int channels=info.channels==0?3:info.channels;
            if(channels!=1&&channels!=3){throw new InvalidDataException("色の画像のチャンネル数 "+channels+" は扱えません。");}
            float[] tint=channels==1?(info.tint!=null&&info.tint.Length==3?info.tint:new[]{1f,1f,1f}):null;
            string binary=Path.Combine(folderOfPrepared,info.binary);
            long count=(long)info.width*info.height;
            if(!File.Exists(binary)||new FileInfo(binary).Length!=count*channels){throw new InvalidDataException("準備した色の画像が無いか、大きさが情報と合いません: "+binary);}
            var pixels=new byte[count*channels];
            using(var stream=new FileStream(binary,FileMode.Open,FileAccess.Read,FileShare.Read,1<<22)){
                long done=0;
                while(done<pixels.Length){
                    int read=stream.Read(pixels,(int)done,(int)Math.Min(1<<26,pixels.Length-done));
                    if(read<=0){throw new EndOfStreamException(binary);}
                    done+=read;
                }
            }
            int width=info.width,height=info.height;
            // 階層が浅い(粗い)Cell の 1 画素は元画像の多くの画素に当たる(月・水星・火星で 数十画素)。1 点だけ拾うとエイリアシング(ごま塩状の点)になるので、
            // 元画像を 2×2 平均のミップにして、階層の画素の大きさに合うミップを引く(階層が深くて元の画素より細かいときは、ミップを使わず元と同じ 1 点の双一次補間)。
            var pyramid=new ColorPyramid(pixels,info.width,info.height,channels);
            double sourceTexelMeters=2*Math.PI*definition.ReferenceRadiusMeters/info.width;
            Func<int,DirectionColorSampler> levelSampler=level=>{
                double cellTexelMeters=definition.QuadArcMeters(level)*64.0/definition.AlbedoSize;
                double lod=Math.Max(0.0,Math.Log(cellTexelMeters/sourceTexelMeters,2.0));
                return pyramid.CreateSampler(lod,tint);
            };
            string folder=Path.Combine(outputRoot,body.ToString());
            Directory.CreateDirectory(folder);
            var timer=Stopwatch.StartNew();
            var report=new StringBuilder();
            var files=new List<(string name,long bytes,string sha256)>();
            long total=0;
            for(int face=0;face<definition.FaceCount;face++){
                var options=new CellAlbedoPackBaker.Options{
                    Layer=definition.AlbedoLayer,Face=face,MaximumLevel=maximumLevel,Size=definition.AlbedoSize,Border=definition.AlbedoBorder,LevelSampler=levelSampler,
                };
                options.Metadata["body"]=body.ToString();
                options.Metadata["source"]=info.description;
                options.Metadata["sourceSha256"]=info.sourceSha256;
                options.Metadata["credit"]=definition.Credits;
                string path=Path.Combine(folder,definition.AlbedoPackName(face));
                PackWriteResult result;
                using(var stream=new FileStream(path,FileMode.Create,FileAccess.Write)){
                    result=CellAlbedoPackBaker.BakeFace(options,stream);
                }
                total+=(long)result.TotalBytes;
                files.Add((Path.GetFileName(path),new FileInfo(path).Length,Sha256(path)));
                report.Append("face ").Append(face).Append(": ").Append(result.TileCount).Append(" tiles, ").Append(result.ContentCount).Append(" distinct, ")
                    .Append((result.TotalBytes/1024.0).ToString("0",CultureInfo.InvariantCulture)).Append(" KB\n");
            }
            WriteManifest(folder,"albedo",body,definition,maximumLevel,info.sourceId,info.sourceSha256,info.description,files);
            return body+" albedo packs (levels 0.."+maximumLevel+") written to "+folder+": "+(total/1048576.0).ToString("0.00",CultureInfo.InvariantCulture)+" MB in "
                +timer.Elapsed.TotalSeconds.ToString("0.0",CultureInfo.InvariantCulture)+" s\n"+report;
        }

        /// <summary>
        /// 色の元画像の 2×2 平均のミップ(経度は巻き込み、緯度は端で止める)。<see cref="CreateSampler"/> が、細かさ lod(0 = 元画像、1 = 1 段粗い…)の
        /// 双一次補間(lod が小数なら隣のミップと線形に混ぜる)を返す。単色(channels = 1)は tint(RGB の係数)をかける。
        /// </summary>
        internal sealed class ColorPyramid{
            private readonly List<byte[]> m_Levels=new List<byte[]>();
            private readonly List<int> m_Widths=new List<int>(),m_Heights=new List<int>();
            private readonly int m_Channels;

            public ColorPyramid(byte[] pixels,int width,int height,int channels){
                this.m_Channels=channels;
                this.m_Levels.Add(pixels);this.m_Widths.Add(width);this.m_Heights.Add(height);
                while(this.m_Widths[this.m_Widths.Count-1]>4&&this.m_Heights[this.m_Heights.Count-1]>4){
                    int sourceWidth=this.m_Widths[this.m_Widths.Count-1],sourceHeight=this.m_Heights[this.m_Heights.Count-1];
                    byte[] source=this.m_Levels[this.m_Levels.Count-1];
                    int w=(sourceWidth+1)/2,h=(sourceHeight+1)/2;
                    var target=new byte[(long)w*h*channels];
                    for(int y=0;y<h;y++){
                        int y0=2*y,y1=Math.Min(2*y+1,sourceHeight-1);
                        for(int x=0;x<w;x++){
                            int x0=2*x,x1=Math.Min(2*x+1,sourceWidth-1);
                            for(int c=0;c<channels;c++){
                                int sum=source[((long)y0*sourceWidth+x0)*channels+c]+source[((long)y0*sourceWidth+x1)*channels+c]
                                    +source[((long)y1*sourceWidth+x0)*channels+c]+source[((long)y1*sourceWidth+x1)*channels+c];
                                target[((long)y*w+x)*channels+c]=(byte)((sum+2)>>2);
                            }
                        }
                    }
                    this.m_Levels.Add(target);this.m_Widths.Add(w);this.m_Heights.Add(h);
                }
            }

            public DirectionColorSampler CreateSampler(double lod,float[] tint){
                int last=this.m_Levels.Count-1;
                lod=Math.Max(0.0,Math.Min(last,lod));
                int lower=(int)Math.Floor(lod);
                int upper=Math.Min(last,lower+1);
                double t=lod-lower;
                return (double x,double y,double z,out byte r,out byte g,out byte b)=>{
                    // 経度 -180° から東へ(u = (atan2(z,x)+π)/2π)、上端が北(行 = (0.5 − 緯度/π)·高さ)。高さの格子(PlanetEquirectangularHeightProvider)と同じ規則。
                    double u=(Math.Atan2(z,x)+Math.PI)/(2.0*Math.PI);
                    double v=0.5-Math.Asin(Math.Max(-1.0,Math.Min(1.0,y)))/Math.PI;
                    this.SampleLevel(lower,u,v,out double r0,out double g0,out double b0);
                    if(t>1e-6&&upper!=lower){
                        this.SampleLevel(upper,u,v,out double r1,out double g1,out double b1);
                        r0+=(r1-r0)*t;g0+=(g1-g0)*t;b0+=(b1-b0)*t;
                    }
                    if(this.m_Channels==1){r0*=tint[0];g0*=tint[1];b0*=tint[2];}
                    r=ToByte(r0);g=ToByte(g0);b=ToByte(b0);
                };
            }

            private void SampleLevel(int level,double u,double v,out double r,out double g,out double b){
                int width=this.m_Widths[level],height=this.m_Heights[level];
                byte[] data=this.m_Levels[level];
                double fx=u*width-0.5,fy=v*height-0.5;
                int x0=(int)Math.Floor(fx),y0=(int)Math.Floor(fy);
                double tx=fx-x0,ty=fy-y0;
                int xa=((x0%width)+width)%width,xb=(((x0+1)%width)+width)%width;
                int ya=Math.Max(0,Math.Min(height-1,y0)),yb=Math.Max(0,Math.Min(height-1,y0+1));
                int channels=this.m_Channels;
                long p00=((long)ya*width+xa)*channels,p10=((long)ya*width+xb)*channels,p01=((long)yb*width+xa)*channels,p11=((long)yb*width+xb)*channels;
                r=Bilinear(data[p00],data[p10],data[p01],data[p11],tx,ty);
                if(channels==1){g=r;b=r;return;}
                g=Bilinear(data[p00+1],data[p10+1],data[p01+1],data[p11+1],tx,ty);
                b=Bilinear(data[p00+2],data[p10+2],data[p01+2],data[p11+2],tx,ty);
            }

            private static double Bilinear(byte a,byte b,byte c,byte d,double tx,double ty){
                double top=a*(1-tx)+b*tx,bottom=c*(1-tx)+d*tx;
                return top*(1-ty)+bottom*ty;
            }
        }

        private static byte ToByte(double value)=>(byte)Math.Max(0,Math.Min(255,(int)Math.Round(value)));

        public static string BuildHeights(SolarBody body,int maximumLevel,string outputRoot){
            if(!SolarSurfaceCatalog.TryGetForBake(body,out SolarSurfaceDefinition definition)){throw new InvalidOperationException(body+" の地表の定義がありません。");}
            if(definition.LocalTerrain&&definition.Body!=SolarBody.Earth&&definition.Body!=SolarBody.Venus){throw new InvalidOperationException(body+" は LocalTerrain のため pack を焼きません。");}
            return BuildHeights(definition,maximumLevel,outputRoot,s_PreparedFolder??ProjectPath(PreparedFolder));
        }

        /// <summary>Editor明示入口の一body候補用。明示preparedから既存格子readerとheight bakerへ渡す。</summary>
        public static string BuildHeights(SolarSurfaceDefinition definition,int maximumLevel,string outputRoot,string preparedFolder){
            if(definition==null){throw new ArgumentNullException(nameof(definition));}
            if(definition.LocalTerrain&&definition.Body!=SolarBody.Earth&&definition.Body!=SolarBody.Venus){throw new InvalidOperationException(definition.Body+" は LocalTerrain のため pack を焼きません。");}
            SolarBody body=definition.Body;
            PlanetEquirectangularHeightProvider heights=LoadPrepared(body,definition,preparedFolder,out PreparedHeight info);
            string folder=Path.Combine(outputRoot,body.ToString());
            Directory.CreateDirectory(folder);
            var timer=Stopwatch.StartNew();
            var report=new StringBuilder();
            var files=new List<(string name,long bytes,string sha256)>();
            long total=0;
            for(int face=0;face<definition.FaceCount;face++){
                var options=new CellHeightPackBaker.Options{
                    Layer=definition.HeightLayer,Face=face,MaximumLevel=maximumLevel,RadiusMeters=definition.ReferenceRadiusMeters,
                    Heights=heights,Step=definition.HeightStepMeters,
                };
                options.Metadata["body"]=body.ToString();
                options.Metadata["source"]=info.description;
                options.Metadata["sourceSha256"]=info.sourceSha256;
                options.Metadata["credit"]=definition.Credits;
                string path=Path.Combine(folder,definition.HeightPackName(face));
                PackWriteResult result;
                using(var stream=new FileStream(path,FileMode.Create,FileAccess.Write)){
                    result=CellHeightPackBaker.BakeFace(options,stream);
                }
                total+=(long)result.TotalBytes;
                files.Add((Path.GetFileName(path),new FileInfo(path).Length,Sha256(path)));
                report.Append("face ").Append(face).Append(": ").Append(result.TileCount).Append(" cells, ").Append(result.EntryCount).Append(" entries, ")
                    .Append((result.TotalBytes/1024.0).ToString("0",CultureInfo.InvariantCulture)).Append(" KB\n");
            }
            WriteManifest(folder,"height",body,definition,maximumLevel,info.sourceId,info.sourceSha256,info.description,files);
            return body+" height packs (levels 0.."+maximumLevel+") written to "+folder+": "+(total/1048576.0).ToString("0.00",CultureInfo.InvariantCulture)+" MB in "
                +timer.Elapsed.TotalSeconds.ToString("0.0",CultureInfo.InvariantCulture)+" s\n"+report;
        }

        /// <summary>準備した格子を読む。半径・刻みで収まる範囲・格子の大きさが定義と合わなければ失敗する。</summary>
        private static PlanetEquirectangularHeightProvider LoadPrepared(SolarBody body,SolarSurfaceDefinition definition,string preparedFolder,out PreparedHeight info){
            string stem=Path.Combine(preparedFolder,body.ToString().ToLowerInvariant()+"-height");
            if(!File.Exists(stem+".json")||!File.Exists(stem+".f32")){
                throw new FileNotFoundException("準備した高さの格子がありません(python -E -P Tools/PrepareSolarSurfaces.py "+body.ToString().ToLowerInvariant()+"): "+stem+".json/.f32");
            }
            info=JsonUtility.FromJson<PreparedHeight>(File.ReadAllText(stem+".json",Encoding.UTF8));
            if(info==null||info.width<2||info.height<2){throw new InvalidDataException("準備した格子の情報が不正です: "+stem+".json");}
            if(Math.Abs(info.referenceRadiusMeters-definition.ReferenceRadiusMeters)>1e-6*definition.ReferenceRadiusMeters){
                throw new InvalidDataException("準備した格子の基準半径 "+info.referenceRadiusMeters.ToString("R",CultureInfo.InvariantCulture)+" m が定義の "+definition.ReferenceRadiusMeters.ToString("R",CultureInfo.InvariantCulture)+" m と違います。");
            }
            double limit=32767.0*definition.HeightStepMeters;
            if(Math.Max(Math.Abs(info.minimumMeters),Math.Abs(info.maximumMeters))>Math.Min(limit,definition.HeightMaximumMeters)){
                throw new InvalidDataException("標高の範囲 "+info.minimumMeters+".."+info.maximumMeters+" m が定義の上界 "+definition.HeightMaximumMeters+" m(刻み "+definition.HeightStepMeters+" m の int16 は ±"+limit+" m)を超えています。");
            }
            long count=(long)info.width*info.height;
            if(new FileInfo(stem+".f32").Length!=count*4){throw new InvalidDataException("準備した格子の大きさが情報と合いません: "+stem+".f32");}
            var values=new float[count];
            var buffer=new byte[1<<22];
            using(var stream=new FileStream(stem+".f32",FileMode.Open,FileAccess.Read,FileShare.Read,buffer.Length)){
                long written=0;
                while(written<count){
                    int want=(int)Math.Min(buffer.Length/4,count-written);
                    int read=stream.Read(buffer,0,want*4);
                    if(read<=0||read%4!=0){throw new EndOfStreamException(stem+".f32");}
                    Buffer.BlockCopy(buffer,0,values,(int)written*4,read);
                    written+=read/4;
                }
            }
            return new PlanetEquirectangularHeightProvider(values,info.width,info.height,definition.ReferenceRadiusMeters);
        }

        private static void WriteManifest(string folder,string layer,SolarBody body,SolarSurfaceDefinition definition,int maximumLevel,string sourceId,string sourceSha256,string description,List<(string name,long bytes,string sha256)> files){
            var text=new StringBuilder();
            text.Append("{\n");
            text.Append("  \"body\": ").Append(Quote(body.ToString())).Append(",\n");
            text.Append("  \"layer\": ").Append(Quote(layer)).Append(",\n");
            text.Append("  \"maximumLevel\": ").Append(maximumLevel.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            text.Append("  \"radiusMeters\": ").Append(definition.ReferenceRadiusMeters.ToString("R",CultureInfo.InvariantCulture)).Append(",\n");
            if(layer=="height"){text.Append("  \"stepMeters\": ").Append(definition.HeightStepMeters.ToString("R",CultureInfo.InvariantCulture)).Append(",\n");}
            else{text.Append("  \"tileSize\": ").Append(definition.AlbedoTileSize.ToString(CultureInfo.InvariantCulture)).Append(",\n");}
            text.Append("  \"cellQuads\": ").Append(PlanetLayerSource.CellQuads.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            text.Append("  \"source\": {\"id\": ").Append(Quote(sourceId)).Append(", \"sha256\": ").Append(Quote(sourceSha256)).Append(", \"description\": ").Append(Quote(description)).Append("},\n");
            text.Append("  \"credit\": ").Append(Quote(definition.Credits)).Append(",\n");
            text.Append("  \"files\": [\n");
            for(int i=0;i<files.Count;i++){
                text.Append("    {\"name\": ").Append(Quote(files[i].name)).Append(", \"bytes\": ").Append(files[i].bytes.ToString(CultureInfo.InvariantCulture))
                    .Append(", \"sha256\": ").Append(Quote(files[i].sha256)).Append("}").Append(i+1<files.Count?",":string.Empty).Append("\n");
            }
            text.Append("  ]\n}\n");
            File.WriteAllText(Path.Combine(folder,"manifest-"+layer+".json"),text.ToString(),new UTF8Encoding(false));
        }

        private static string Quote(string value){
            var builder=new StringBuilder("\"");
            foreach(char c in value??string.Empty){
                if(c=='"'||c=='\\'){builder.Append('\\').Append(c);}
                else if(c=='\n'){builder.Append("\\n");}
                else if(c<0x20){builder.Append("\\u").Append(((int)c).ToString("x4",CultureInfo.InvariantCulture));}
                else{builder.Append(c);}
            }
            return builder.Append('"').ToString();
        }

        private static string Sha256(string path){
            using(var stream=File.OpenRead(path))
            using(var hash=SHA256.Create()){
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-",string.Empty).ToLowerInvariant();
            }
        }

        private static string ProjectPath(string relative)=>Path.GetFullPath(Path.Combine(Application.dataPath,"..",relative));
    }
}
