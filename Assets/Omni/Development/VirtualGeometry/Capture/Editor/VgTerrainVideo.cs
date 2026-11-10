using System;
using System.Collections;
using System.IO;
using Omni.CosmicScale;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry.Editor;

namespace VirtualGeometry.Development{
    /// <summary>同じ連続経路を、実時間によらず毎フレーム撮る比較用の録画。Play 中だけ使い、Scene へ保存しない。</summary>
    [InitializeOnLoad]
    public sealed class VgTerrainVideo{
        private static readonly System.Collections.Generic.List<Material> captureMaterials=new System.Collections.Generic.List<Material>();
        private static readonly System.Collections.Generic.List<Shader> captureShaders=new System.Collections.Generic.List<Shader>();
        private static void ClearCaptureMaterials(PlayModeStateChange state){
            if(state!=PlayModeStateChange.EnteredEditMode){return;}
            foreach(var material in captureMaterials){if(material!=null){UnityEngine.Object.DestroyImmediate(material);}}captureMaterials.Clear();
            foreach(var shader in captureShaders){if(shader!=null){UnityEngine.Object.DestroyImmediate(shader);}}captureShaders.Clear();
        }
        private static void EnsureIndexedMaterial(PlanetHeightTerrainSource source){
            var material=source.Material;if(material==null){throw new InvalidOperationException("Terrain material unavailable");}
            if(material.FindPass("VirtualGeometryForwardTerrain")>=0){return;}
            var importer=AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(material.shader)) as VirtualGeometryShaderImporter;
            if(importer==null||importer.Source==null){throw new InvalidOperationException("Indexed capture requires a VG shader with a source shader");}
            string path=AssetDatabase.GetAssetPath(importer.Source);
            var converted=VirtualGeometryShaderSource.Convert(File.ReadAllText(FileUtil.GetPhysicalPath(path)),path,FileUtil.GetPhysicalPath,true);
            if(converted.Error!=null){throw new InvalidOperationException(converted.Error);}
            var shader=ShaderUtil.CreateShaderAsset(converted.Source.Replace("Shader \""+converted.ShaderName+"\"","Shader \"Hidden/Omni/VGCapture"+captureShaders.Count+"\""),true);captureShaders.Add(shader);
            if(ShaderUtil.ShaderHasError(shader)){throw new InvalidOperationException(string.Join("\n",Array.ConvertAll(ShaderUtil.GetShaderMessages(shader),m=>m.message)));}
            var clone=new Material(material){shader=shader,hideFlags=HideFlags.DontSave};captureMaterials.Add(clone);source.Material=clone;
        }
        [Serializable]
        private sealed class Request{public string output;public double from,to;public string stopUtc;}
        [Serializable] private sealed class ControlRequest{public string action,mode;public int grid=8;public float pixels=4;}
        private static void PollControl(string folder){
            string path=Path.Combine(folder,"control.json");if(!File.Exists(path)){return;}
            try{
                var request=JsonUtility.FromJson<ControlRequest>(File.ReadAllText(path));File.Delete(path);
                if(!EditorApplication.isPlaying||active!=null||UnityEngine.Object.FindFirstObjectByType<CosmicScaleDirector>()==null){throw new InvalidOperationException("CosmicScale Play is required and recording must be idle");}
                if(request.action!="stats"&&request.action!="configure"){throw new ArgumentException("Unknown VG capture control");}
                if(request.action=="configure"&&(request.mode!="cpu"&&request.mode!="gpu")){throw new ArgumentException("mode must be cpu or gpu");}
                var report=new System.Text.StringBuilder("utc="+DateTime.UtcNow.ToString("O")+" frame="+Time.frameCount+" resolution="+Screen.width+"x"+Screen.height);
                foreach(var source in UnityEngine.Object.FindObjectsByType<PlanetHeightTerrainSource>(FindObjectsSortMode.None)){
                    if(request.action=="configure"){
                        EnsureIndexedMaterial(source);source.GpuTerrainRecords=false;source.GridQuads=request.grid;source.ErrorMetric=PlanetErrorMetric.ProjectedArea;source.Geomorph=true;source.LodBudgetMode=PlanetLodBudgetMode.Fixed;source.TargetPixels=request.pixels;source.IndexedTerrain=true;source.GpuTerrainRecords=request.mode=="gpu";
                    }
                    source.CollectCameraDiagnostics=true;source.CollectDrawDiagnostics=true;
                    report.Append("\nsource="+source.name+" grid="+source.GridQuads+" pixels="+source.TargetPixels+" effective="+source.EffectiveTargetPixels+" indexed="+source.IndexedTerrain+" indexedReason="+source.IndexedTerrainReason+" gpu="+source.GpuTerrainRecords+" recordViews="+source.GpuTerrainRecordings+" fallbacks="+source.GpuTerrainRecordFallbacks+" gpuReason="+source.GpuTerrainRecordReason);
                    report.Append("\nslots="+source.UsedSlots+" capacity="+source.PoolCapacity+" selected="+source.LastSelected.Count+" drawn="+source.LastDrawnCells+" pending="+source.PendingGeneration+" failed="+source.FailedCells+" lastBuildMs="+source.LastFrameBuildMilliseconds+" vertexBufferBytes="+source.TerrainVertexStorageBytes);
                    foreach(string field in new[]{"indexedRecordShader","indexedUsageShader"}){
                        var value=(UnityEngine.Object)typeof(PlanetLayerSource).GetField(field,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(source);
                        report.Append("\nshader="+field+" referenceNull="+ReferenceEquals(value,null)+" nativeNull="+(value==null));
                    }
                    foreach(string resource in new[]{"VirtualGeometryTerrainRecords","VirtualGeometryTerrainUsage"}){report.Append("\nresource="+resource+" available="+(Resources.Load<ComputeShader>("VirtualGeometryCompute/"+resource)!=null));}
                    foreach(var pair in source.CameraDiagnostics){report.Append("\ncamera="+pair.Key+" "+pair.Value);}
                    foreach(var camera in UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None)){
                        bool valid=source.TryGetIndexedDrawDiagnostics(camera,out var sample,out string error);
                        report.Append("\ndrawCamera="+camera.name+" valid="+valid+" sampleFrame="+sample.Frame+" selected="+sample.SelectedCells+" grid="+sample.GridInstances+" skirts="+sample.SkirtInstances+" triangles="+sample.SubmittedTriangles+" error="+error);
                    }
                }
                File.WriteAllText(Path.Combine(folder,"control-response.txt"),"OK "+report);
            }catch(Exception e){File.WriteAllText(Path.Combine(folder,"control-response.txt"),"ERROR "+e);}
        }
        private static double nextPoll;
        private static VgTerrainVideo active;
        static VgTerrainVideo(){EditorApplication.update+=PollRequest;EditorApplication.update+=Advance;AssemblyReloadEvents.beforeAssemblyReload+=Abort;EditorApplication.playModeStateChanged+=ClearCaptureMaterials;}
        private static void PollRequest(){
            if(EditorApplication.timeSinceStartup<nextPoll){return;}
            nextPoll=EditorApplication.timeSinceStartup+0.5;
            string folder=Path.GetFullPath("Temp/VgTerrainCapture");
            PollControl(folder);
            string path=Path.Combine(folder,"request.json");
            if(!File.Exists(path)){return;}
            try{
                Request request=JsonUtility.FromJson<Request>(File.ReadAllText(path));File.Delete(path);
                Begin(request.output,request.from,request.to,request.stopUtc);
                File.WriteAllText(Path.Combine(folder,"response.txt"),"OK started "+request.output);
            }catch(Exception e){File.WriteAllText(Path.Combine(folder,"response.txt"),"ERROR "+e);}
        }
        private RecorderController controller;
        private string output;
        private CosmicScaleDirector director;
        private bool wasPlaying,wasSuppressed;
        private double previousU;
        private DateTime deadlineUtc;
        private IEnumerator routine;
        private int lastFrame=-1;
        private string outcome;
        private readonly System.Text.StringBuilder frameLog=new System.Text.StringBuilder("sample,unityFrame,u\n");

        private static void Abort(){if(active!=null){active.Finish();}}
        private static void Advance(){
            VgTerrainVideo job=active;
            if(job==null){return;}
            if(!EditorApplication.isPlaying||DateTime.UtcNow>=job.deadlineUtc||File.Exists(job.output+".stop")){job.Finish();return;}
            if(job.lastFrame==Time.frameCount){return;}
            job.lastFrame=Time.frameCount;
            try{if(!job.routine.MoveNext()){job.Finish();}}
            catch(Exception e){job.outcome="error "+e;job.Finish();Debug.LogException(e);}
        }

        /// <summary>30 fps、10 秒。終点まで進んで戻る。同じ設定で下見し、生成待ちが落ち着いてから呼ぶ。</summary>
        public static void Begin(string path,double from,double to,string stopUtc){
            if(!EditorApplication.isPlaying){throw new InvalidOperationException("録画は Play 中に開始します。");}
            if(active!=null){throw new InvalidOperationException("録画が進行中です。");}
            var director=UnityEngine.Object.FindFirstObjectByType<CosmicScaleDirector>();
            if(director==null){throw new InvalidOperationException("CosmicScaleDirector がありません。");}
            var capture=new VgTerrainVideo();
            capture.output=Path.GetFullPath(path);capture.director=director;
            capture.deadlineUtc=DateTime.Parse(stopUtc,System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AdjustToUniversal);
            capture.wasPlaying=director.Playing;capture.wasSuppressed=director.InputSuppressed;capture.previousU=director.U;
            capture.routine=capture.Record(from,to);active=capture;
        }

        private IEnumerator Record(double from,double to){
            Directory.CreateDirectory(Path.GetDirectoryName(this.output));
            this.director.Playing=false;this.director.InputSuppressed=true;
            this.director.Seek(from);
            for(int i=0;i<10;i++){yield return null;}
            var movie=ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name="VG geomorph 比較";movie.Enabled=true;movie.CaptureAudio=false;movie.CaptureAlpha=false;
            movie.EncoderSettings=new ProResEncoderSettings{Format=ProResEncoderSettings.OutputFormat.ProRes422HQ};
            movie.ImageInputSettings=new GameViewInputSettings{OutputWidth=1920,OutputHeight=1080};
            movie.OutputFile=this.output;
            var settings=ScriptableObject.CreateInstance<RecorderControllerSettings>();
            settings.AddRecorderSettings(movie);settings.SetRecordModeToManual();
            settings.FrameRatePlayback=FrameRatePlayback.Constant;settings.FrameRate=30;settings.CapFrameRate=true;settings.ExitPlayMode=false;
            this.controller=new RecorderController(settings);this.controller.PrepareRecording();
            if(!this.controller.StartRecording()){throw new InvalidOperationException("Recorder を開始できませんでした。");}
            File.WriteAllText(this.output+".status","recording");
            for(int frame=0;frame<300;frame++){
                if(DateTime.UtcNow>=this.deadlineUtc||File.Exists(this.output+".stop")){
                    yield break;
                }
                double t=frame/299.0;
                double triangle=t<0.5?t*2:(1-t)*2;
                double smooth=triangle*triangle*(3-2*triangle);
                this.director.Seek(from+(to-from)*smooth);
                this.frameLog.Append(frame).Append(',').Append(Time.frameCount).Append(',').Append(this.director.U.ToString("R",System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                yield return null;
            }
            this.controller.StopRecording();this.controller=null;
            this.outcome="complete samples=300 fps=30 from="+from+" to="+to;
        }

        private void Finish(){
            if(this.controller!=null&&this.controller.IsRecording()){
                this.controller.StopRecording();
            }
            File.WriteAllText(this.output+".status",this.outcome??"interrupted");
            File.WriteAllText(this.output+".csv",this.frameLog.ToString());
            if(this.director!=null){this.director.Seek(this.previousU);this.director.Playing=this.wasPlaying;this.director.InputSuppressed=this.wasSuppressed;}
            active=null;
        }
    }
}
