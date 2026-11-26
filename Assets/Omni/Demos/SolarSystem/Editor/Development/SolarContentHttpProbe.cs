using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using Omni.Streaming;
using Omni.Streaming.Formats;
using Omni.Streaming.Unity;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.Streaming;
using Debug=UnityEngine.Debug;

namespace Omni.SolarSystem.Editor{
    /// <summary>既存の共有 Editor で、Scene を変更せず Mars の HTTP200 配信を明示実行する開発用 probe。</summary>
    public static class SolarContentHttpProbe{
        private const string EvidenceBase="TestResults/ChatConsolidation/20261026-163640/Execution02/SolarHttpProbe";
        private const string ExistingContent="TestResults/SolarSystem/scalable-exploration-20261026/full-packs-01";
        [Serializable] private sealed class Config{
            public string projectRoot,sourceRoot,contentRoot,baseUrl,eventsPath,output;
            public int expectedEditorPid=80844;
        }
        [Serializable] private sealed class Evidence{
            public string status="Running",phase,startedUtc,endedUtc,error,manifestSha256,baseUrl;
            public int editorPid,coldDecodedRoots,decodedRoots,coldTransfers,surfaceTransfers;
            public List<string> checks=new List<string>();
            public List<string> warnings=new List<string>();
            public List<string> errors=new List<string>();
            public List<string> hashes=new List<string>();
        }
        [Serializable] private sealed class ServerEvent{public string kind,path;public int active;}
        private static Config s_Config;
        private static Evidence s_Result;
        private static IEnumerator s_Routine;
        private static double s_Started;
        public static bool Running=>s_Routine!=null;

        /// <summary>Root が所有するループバックサーバと証跡 config を指定して開始する。Scene/Play/AssetDatabase は操作しない。</summary>
        public static string Start(string configPath){
            if(Running){throw new InvalidOperationException("A Solar HTTP probe is already active.");}
            if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling||EditorApplication.isUpdating){throw new InvalidOperationException("Editor must be idle in Edit Mode.");}
            string project=Path.GetFullPath(Path.GetDirectoryName(Application.dataPath));
            string allowed=Path.Combine(project,EvidenceBase);
            Require(IsWithin(configPath,allowed),"Config must be in the dedicated G-side evidence stage.");
            Config config=JsonUtility.FromJson<Config>(File.ReadAllText(configPath));
            Require(config!=null&&Path.GetFullPath(config.projectRoot)==project,"Project root differs from the config.");
            Require(string.Equals(project,@"G:\Unity\6.6\Omni",StringComparison.OrdinalIgnoreCase),"This probe is authorized for the G checkout only.");
            Require(Process.GetCurrentProcess().Id==config.expectedEditorPid,"Root-owned Editor PID differs from the config.");
            Require(IsWithin(config.output,allowed)&&IsWithin(config.eventsPath,allowed),"Evidence must remain in the dedicated stage.");
            Require(string.Equals(Path.GetFullPath(config.contentRoot),Path.GetFullPath(Path.Combine(project,ExistingContent)),StringComparison.OrdinalIgnoreCase),"Reuse the existing full-packs-01 content; do not regenerate it.");
            Require(string.Equals(Path.GetFullPath(config.sourceRoot),Path.Combine(project,"Build","SolarSurfaces"),StringComparison.OrdinalIgnoreCase),"The input must be the existing Build/SolarSurfaces root.");
            var uri=new Uri(config.baseUrl);
            Require(uri.Scheme=="http"&&uri.Host=="127.0.0.1"&&uri.Port>0&&uri.AbsolutePath.EndsWith("/",StringComparison.Ordinal),"Only the explicit loopback HTTP server is accepted.");
            Require(File.Exists(config.eventsPath),"Root must start the server before the probe.");
            Require(!File.Exists(Path.Combine(config.output,"result.json")),"Do not overwrite an existing result.");
            Require(!File.Exists(Path.Combine(config.output,"result.pending.json")),"Do not overwrite a previous pending result.");
            Directory.CreateDirectory(config.output);
            s_Config=config;s_Result=new Evidence{editorPid=Process.GetCurrentProcess().Id,baseUrl=config.baseUrl,startedUtc=DateTime.UtcNow.ToString("O")};
            s_Result.manifestSha256=Hash(File.ReadAllBytes(Path.Combine(config.contentRoot,"content.json")));
            s_Started=EditorApplication.timeSinceStartup;s_Routine=Run();
            Application.logMessageReceived+=OnLog;
            AssemblyReloadEvents.beforeAssemblyReload+=OnReload;
            EditorApplication.quitting+=OnQuit;
            EditorApplication.update+=Tick;
            return "started; result="+Path.Combine(config.output,"result.json");
        }

        /// <summary>この probe が所有する要求だけを取り消す。Editor とサーバは終了しない。</summary>
        public static string Cancel(){if(Running){Finish("Cancelled","Explicit probe cancellation.");}return "probe stopped";}
        private static bool IsWithin(string path,string root)=>!string.IsNullOrEmpty(path)&&Path.GetFullPath(path).StartsWith(Path.GetFullPath(root).TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
        private static void Require(bool condition,string error){if(!condition){throw new InvalidOperationException(error);}}
        private static string Url(string relative)=>new Uri(new Uri(s_Config.baseUrl),relative).AbsoluteUri;
        private static string PackPath=>Path.Combine(s_Config.sourceRoot,"Mars","mars-height-f0.otp");
        private static string Hash(byte[] data){using(var sha=SHA256.Create()){return BitConverter.ToString(sha.ComputeHash(data)).Replace("-",string.Empty).ToLowerInvariant();}}
        private static int RangeWarnings(){int count=0;foreach(string warning in s_Result.warnings){if(warning.StartsWith("[OmniStreaming] The server ignored the Range header (HTTP 200)",StringComparison.Ordinal)){count++;}}return count;}
        private static byte[] ReadRange(long offset,int length){
            var data=new byte[length];
            using(var file=File.OpenRead(PackPath)){
                file.Position=offset;int read=0;
                while(read<length){int count=file.Read(data,read,length-read);Require(count>0,"Local source range is short.");read+=count;}
            }
            return data;
        }
        private static void CheckBytes(PooledBuffer buffer,byte[] expected,string label){
            Require(buffer.Length==expected.Length,label+": decoded byte length differs.");
            string actual=Hash(buffer.ReadOnlyMemory.ToArray()),wanted=Hash(expected);
            Require(actual==wanted,label+": SHA256 differs from the local pack range.");
            s_Result.hashes.Add(label+" bytes="+buffer.Length+" sha256="+actual);
        }
        private static bool ServerStarted(string relative,bool prefix=false){
            string path=new Uri(Url(relative)).AbsolutePath;
            foreach(ServerEvent item in Events()){if(item.kind=="begin"&&(prefix?item.path.StartsWith(path,StringComparison.Ordinal):item.path==path)){return true;}}
            return false;
        }
        private static List<ServerEvent> Events(){
            var result=new List<ServerEvent>();
            try{
                foreach(string line in File.ReadAllLines(s_Config.eventsPath)){
                    if(!line.EndsWith("}",StringComparison.Ordinal)){continue;}
                    ServerEvent item=JsonUtility.FromJson<ServerEvent>(line);if(item!=null){result.Add(item);}
                }
            }catch(IOException){}
            return result;
        }

        private static IEnumerator Run(){
            var pool=new ArrayBufferPool(0);
            s_Result.phase="legacy-http200-offset";
            var legacy=new HttpByteSource(1);
            int container=legacy.Add(Url("legacy/Mars/mars-height-f0.otp"));
            IByteRequest legacyRequest=legacy.Begin(new ByteLocation(container,17,257),pool);
            try{
                while(!legacyRequest.IsDone){yield return null;}
                Require(legacyRequest.IsSuccess,legacyRequest.Error);
                PooledBuffer buffer=legacyRequest.TakeResult();
                try{CheckBytes(buffer,ReadRange(17,257),"legacy-offset");}finally{buffer.Release();}
            }finally{legacyRequest.Cancel();}
            Require(RangeWarnings()>0,"Range200 warning was not observed on the legacy route.");
            s_Result.checks.Add("Legacy HTTP200 nonzero-offset slicing matches local bytes.");

            s_Result.phase="manifest-boundary-and-byte-lifetime";
            using(var source=new SolarContentSource(Url("ok/content.json"),new[]{"Mars/mars-height-f0.otp"})){
                long offset=4L*1024*1024-17;
                IByteRequest request=source.Begin(new ByteLocation(0,offset,257),pool);
                try{
                    while(!request.IsDone){yield return null;}
                    Require(request.IsSuccess,request.Error);
                    PooledBuffer buffer=request.TakeResult();
                    try{
                        source.Dispose();request.Cancel();
                        Require(buffer.ReferenceCount==1,"Returned bytes lost caller ownership.");
                        CheckBytes(buffer,ReadRange(offset,257),"manifest-boundary-after-dispose");
                    }finally{buffer.Release();}
                }finally{request.Cancel();}
            }
            s_Result.checks.Add("Cross-chunk read hash/length and caller byte lifetime passed.");

            s_Result.phase="whole-file-length-validation";
            foreach(string mode in new[]{"short","overlong"}){
                using(var source=new SolarContentSource(Url(mode+"/content.json"),new[]{"Mars/mars-height-f0.otp"})){
                    IByteRequest request=source.Begin(new ByteLocation(0,0,127),pool);
                    try{
                        while(!request.IsDone){yield return null;}
                        Require(!request.IsSuccess&&request.Error!=null&&request.Error.Contains("whole-file length mismatch"),mode+" chunk was not rejected by decoded body length: "+request.Error);
                    }finally{request.Cancel();}
                }
            }
            var fullSource=new HttpByteSource(1,wholeFiles:true);
            int fullContainer=fullSource.Add(Url("ok/content.json"));
            IByteRequest invalidOffset=fullSource.Begin(new ByteLocation(fullContainer,1,1),pool);
            Require(invalidOffset.IsDone&&!invalidOffset.IsSuccess&&invalidOffset.Error.Contains("offset zero"),"Whole-file source accepted a nonzero offset.");
            invalidOffset.Cancel();
            s_Result.checks.Add("Short/overlong decoded chunk bodies and nonzero whole-file offset were rejected.");

            s_Result.phase="corrupt-chunk";
            using(var source=new SolarContentSource(Url("corrupt/content.json"),new[]{"Mars/mars-height-f0.otp"})){
                IByteRequest request=source.Begin(new ByteLocation(0,0,127),pool);
                try{
                    while(!request.IsDone){yield return null;}
                    Require(!request.IsSuccess&&request.Error!=null&&request.Error.Contains("SHA256 mismatch"),"Corrupt HTTP200 chunk was not rejected: "+request.Error);
                }finally{request.Cancel();}
            }
            s_Result.checks.Add("Corrupted physical chunk exposes no public bytes.");

            s_Result.phase="cancel-in-flight-manifest";
            using(var source=new SolarContentSource(Url("slow-manifest/content.json"),new[]{"Mars/mars-height-f0.otp"})){
                IByteRequest request=source.Begin(new ByteLocation(0,0,127),pool);
                try{
                    while(!ServerStarted("slow-manifest/content.json")){Require(!request.IsDone,"Delayed manifest completed before the cancellation receipt.");yield return null;}
                    request.Cancel();Require(request.IsDone&&!request.IsSuccess,"Manifest cancellation did not settle.");
                    request.Cancel();source.Dispose();
                }finally{request.Cancel();}
            }
            s_Result.checks.Add("Manifest request canceled after server begin receipt; repeated Cancel/Dispose is safe.");

            s_Result.phase="dispose-in-flight-chunk";
            using(var source=new SolarContentSource(Url("slow-chunk/content.json"),new[]{"Mars/mars-height-f0.otp"})){
                IByteRequest request=source.Begin(new ByteLocation(0,0,127),pool);
                try{
                    while(!ServerStarted("slow-chunk/shard-",true)){Require(!request.IsDone,"Delayed chunk completed before the disposal receipt.");yield return null;}
                    source.Dispose();Require(request.IsDone&&!request.IsSuccess,"Chunk disposal did not settle.");
                    source.Dispose();request.Cancel();
                }finally{request.Cancel();}
            }
            s_Result.checks.Add("Source disposed after a chunk server begin receipt; pending request is terminal.");

            Require(SolarSurfaceCatalog.TryGet(SolarBody.Mars,out SolarSurfaceDefinition definition),"Mars surface definition is unavailable.");
            s_Result.phase="cold-host-twelve-root-payloads";
            var names=new string[definition.FaceCount*2];
            for(int face=0;face<definition.FaceCount;face++){names[face*2]="Mars/"+definition.HeightPackName(face);names[face*2+1]="Mars/"+definition.AlbedoPackName(face);}
            using(var source=new SolarContentSource(Url("ok/content.json"),names)){
                var catalogs=new PackSetCatalog();var heights=new List<PackCatalog>();
                for(int face=0;face<definition.FaceCount;face++){
                    var height=new PackCatalog(source,pool,face*2);heights.Add(height);
                    catalogs.Add(definition.HeightLayer,face,height);
                    catalogs.Add(definition.AlbedoLayer,face,new PackCatalog(source,pool,face*2+1));
                }
                var config=new StreamingHostConfig{Source=source,Catalog=catalogs,Store=new MemoryStore(32L*1024*1024),Pool=pool,Options=StreamingDefaults.Options()};
                config.Decoders.Add(new CellHeightGridDecoder());config.Decoders.Add(new ImageTileDecoder(definition.AlbedoTileSize*definition.AlbedoTileSize));
                using(var host=new StreamingHost(config)){
                    IEnumerator roots=AcquireRoots(host,definition,()=>ValidateCatalogs(heights,definition),true);
                    try{while(roots.MoveNext()){yield return roots.Current;}}finally{(roots as IDisposable)?.Dispose();}
                }
            }
            s_Result.coldDecodedRoots=definition.FaceCount*2;
            s_Result.checks.Add("Memory-only cold host fetched and decoded twelve real roots through SolarContentSource/PackCatalog; no persistent cache was consulted.");

            s_Result.phase="surface-streaming-twelve-root-payloads";
            using(var streaming=SolarSurfaceStreaming.Create(definition,Url("ok/content.json")))
            {
                Require(streaming.IsHttp,"SurfaceStreaming did not select HTTP.");
                IEnumerator roots=AcquireRoots(streaming.Host,definition,()=>{
                    bool? valid=streaming.ValidateHeights(definition,out string reason);
                    Require(valid!=false,"Mars height metadata validation failed: "+reason);return valid;
                },false);
                try{while(roots.MoveNext()){yield return roots.Current;}}finally{(roots as IDisposable)?.Dispose();}
            }
            s_Result.decodedRoots=definition.FaceCount*2;
            Require(s_Result.coldTransfers>0,"Cold host decoded no transfer supplied by the adapter.");
            s_Result.checks.Add("SurfaceStreaming factory connected twelve roots and validated height metadata. Its existing persistent cache may participate.");
            s_Result.phase="network-settle";
            while(true){List<ServerEvent> events=Events();if(events.Count>0&&events[events.Count-1].active==0){break;}yield return null;}
            Require(RangeWarnings()==1,"Only the legacy range route should warn; complete chunk GETs must not send Range.");
            Require(s_Result.errors.Count==0,"Editor error/exception/assertion occurred during the probe.");
        }

        private static bool? ValidateCatalogs(List<PackCatalog> heights,SolarSurfaceDefinition definition){
            foreach(PackCatalog catalog in heights){
                Require(catalog.State!=PackCatalog.InitState.Failed,"Cold height catalog failed: "+catalog.Error);
                if(catalog.State!=PackCatalog.InitState.Ready){return null;}
                Require(catalog.Metadata.TryGetValue("radius",out string text)&&double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double radius)&&Math.Abs(radius-definition.ReferenceRadiusMeters)<=1e-6*definition.ReferenceRadiusMeters,"Cold height radius metadata differs.");
                Require(catalog.Metadata.TryGetValue("cellQuads",out string quads)&&quads==VirtualGeometry.World.PlanetLayerSource.CellQuads.ToString(CultureInfo.InvariantCulture),"Cold height cellQuads differs.");
            }
            return true;
        }

        private static IEnumerator AcquireRoots(StreamingHost host,SolarSurfaceDefinition definition,Func<bool?> validate,bool cold){
            var keys=new StreamKey[definition.FaceCount*2];var leases=new PayloadLease[keys.Length];
            using(var interest=host.CreateInterest()){
                try{
                    host.InternalError+=error=>s_Result.errors.Add("host: "+error);
                    host.KeyFailed+=(key,error)=>s_Result.errors.Add(key+": "+error);
                    host.TransferFinished+=transfer=>{
                        Require(transfer.Success,"Root payload transfer failed: "+transfer.Error);
                        if(cold){s_Result.coldTransfers++;}else{s_Result.surfaceTransfers++;}
                    };
                    for(int face=0;face<definition.FaceCount;face++){keys[face*2]=StreamKey.Root(definition.HeightLayer,face);keys[face*2+1]=StreamKey.Root(definition.AlbedoLayer,face);}
                    while(true){
                        interest.Begin();foreach(StreamKey key in keys){interest.Want(key,1);}interest.End();
                        host.Tick(StreamingDefaults.DefaultFrameBudget());
                        Require(s_Result.errors.Count==0,"Surface host or Editor reported an error.");
                        int ready=0;
                        for(int i=0;i<keys.Length;i++){if(leases[i]==null){host.TryAcquire(keys[i],out leases[i]);}if(leases[i]!=null){ready++;}}
                        bool? valid=validate();
                        if(ready==keys.Length&&valid==true){break;}
                        yield return null;
                    }
                    for(int i=0;i<leases.Length;i++){
                        IDecodedPayload payload=leases[i].Payload;
                        Require(payload!=null&&payload.ByteSize>0,"Root payload is empty: "+keys[i]);
                        if((i&1)==0){Require(payload is CellHeightGrid grid&&grid.Heights.Length==grid.Side*grid.Side,"Height decoder did not return a valid grid.");}
                        else{Require(payload is ImageTile tile&&tile.Data.Length==ImageTile.ExpectedBytes(tile.Width,tile.Height,tile.Format),"Albedo decoder returned a malformed tile.");}
                    }
                    host.Dispose();
                    foreach(PayloadLease lease in leases){Require(lease.Payload!=null&&lease.Payload.ByteSize>0,"Host disposal invalidated a held payload lease.");}
                }finally{foreach(PayloadLease lease in leases){lease?.Dispose();}}
            }
        }

        private static void OnLog(string condition,string stack,LogType type){
            if(type==LogType.Warning){s_Result.warnings.Add(condition);}
            else if(type==LogType.Error||type==LogType.Exception||type==LogType.Assert){s_Result.errors.Add(type+": "+condition);}
        }
        private static void Tick(){
            try{
                if(EditorApplication.isPlayingOrWillChangePlaymode||EditorApplication.isCompiling){Finish("Unavailable","Editor ownership/state changed.");return;}
                Require(EditorApplication.timeSinceStartup-s_Started<240,"HTTP probe exceeded 240 seconds at "+s_Result.phase);
                if(!s_Routine.MoveNext()){Finish("Passed",null);}
            }catch(Exception error){Finish("Failed",error.ToString());}
        }
        private static void OnReload()=>Finish("Unavailable","Assembly reload interrupted the probe.");
        private static void OnQuit()=>Finish("Unavailable","Editor quit interrupted the probe.");
        private static void Finish(string status,string error){
            if(s_Routine==null){return;}
            EditorApplication.update-=Tick;Application.logMessageReceived-=OnLog;
            AssemblyReloadEvents.beforeAssemblyReload-=OnReload;EditorApplication.quitting-=OnQuit;
            IEnumerator routine=s_Routine;s_Routine=null;
            try{(routine as IDisposable)?.Dispose();}catch(Exception cleanup){status="Failed";error=(error??string.Empty)+"\ncleanup: "+cleanup;}
            s_Result.status=status;s_Result.error=error;s_Result.endedUtc=DateTime.UtcNow.ToString("O");
            string temporary=Path.Combine(s_Config.output,"result.pending.json");
            File.WriteAllText(temporary,JsonUtility.ToJson(s_Result,true));File.Move(temporary,Path.Combine(s_Config.output,"result.json"));
            Debug.Log("[SolarContentHttpProbe] "+status+" phase="+s_Result.phase+" result="+Path.Combine(s_Config.output,"result.json"));
        }
    }
}
