using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Surface;
using Omni.Streaming;
using Omni.Streaming.Formats;
using UnityEditor;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.SolarSystem.Editor{
    /// <summary>既存Europa Render hostに、実Landing経路と独立した保存入力照合を追加します。</summary>
    public static partial class SolarEuropaRenderGate{
        public enum GateMode{Render,LandingContact}
        const string LandingPinsSha="c4aef38884ef52e45c25ce1fa18375e8f3db2390534fb9740b052243e1ddf007";
        const double LandingNumeric=1e-5,ClearanceTolerance=1e-4;
        static LandingOracle landingOracle;
        static int landingFrame=-1,landingWaitFrame,landingStableFrames;
        static double landingLastElapsed=-1,downwardStartClearance;
        static bool landingReleaseQueued;
        static bool IsLandingMode=>result!=null&&result.gateMode==GateMode.LandingContact;

        /// <summary>共用hostで実行中のLanding modeだけを取り消します。</summary>
        public static string CancelLanding(){
            if(string.IsNullOrEmpty(State)){return Status();}Resume();Require(IsLandingMode,"active host belongs to another gate mode");return Cancel();
        }
        public static string LandingStatus(){
            if(string.IsNullOrEmpty(State)){return Status();}Resume();return IsLandingMode?Status():"Unavailable: another gate mode owns the host";
        }

        [Serializable]sealed class LandingPin{
            public string relativePath,sha256,afterSha256;public long bytes;
        }
        [Serializable]sealed class LandingPins{
            public string scope,evidence;public bool ready;public LandingPin[] files;
        }
        [Serializable]sealed class LandingEvidence{
            public string status="Unrun",phase,error,pinsSha,sceneFileBeforeSha,sceneFileAfterSha,contactModel="RadialGroundProbeAndIndependentPackOracle";
            public string scientificEvidence="ImageEstimated",catalog="Unrun",landingMovement="Unrun",sourceOracle="Unrun",zoomFloor="Unrun",downwardFloor="Unrun",inputsUnchanged="Unrun",cancelReceipt="Unrun";
            public bool ready=false,landingBegan,landingFinished,intermediateDescentObserved,cancelRequested,landingClearedForRetire;
            public int observedFrames,unknownGroundFrames,oracleQueries;public double eyeHeight=2,startClearance,minimumKnownClearance=double.MaxValue,elapsed,finalClearance;
            public List<LandingPin> inputFiles=new List<LandingPin>();public List<LandingPoint> points=new List<LandingPoint>();
        }
        [Serializable]sealed class LandingPoint{
            public string phase,positionRaw,mode,key,oracleStatus="Unrun";public int frame,drawn,notReady,pending,inFlight;
            public bool groundKnown,navigationReady,settled,bodyLocked;
            public double x,y,z,radius,groundRadius,clearance,controllerAltitude,terrainHeight;
            public double preparedBilinear,unquantizedCubeInterpolation,packInterpolation,providerDelta,sourceResamplingDelta,quantizationDelta,quantizationBound,weightL1,maximumNodeQuantizationError;
        }

        static string LandingInputPath(string relative){
            Require(!string.IsNullOrEmpty(relative)&&!Path.IsPathRooted(relative),"landing input must be relative");
            string full=Path.GetFullPath(Path.Combine(result.project,relative));
            Require(full.StartsWith(result.project.TrimEnd('\\','/')+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"landing input escapes project");return full;
        }
        static void PrepareLandingInputs(){
            if(!IsLandingMode){return;}
            result.landing=new LandingEvidence{status="Running",phase="inputs"};
            result.landing.sceneFileBeforeSha=Hash(Path.Combine(result.project,ScenePath));
            string file=Path.Combine(result.project,Root,"EuropaLandingCandidate/input-pins.json");
            result.landing.pinsSha=Hash(file);Require(result.landing.pinsSha==LandingPinsSha,"landing pin manifest changed");
            LandingPins pins=JsonUtility.FromJson<LandingPins>(File.ReadAllText(file));
            Require(pins!=null&&pins.files!=null&&pins.files.Length==23&&!pins.ready&&pins.evidence=="ImageEstimated","landing input pin contract changed");
            foreach(LandingPin pin in pins.files){
                string path=LandingInputPath(pin.relativePath);Require(new FileInfo(path).Length==pin.bytes&&Hash(path)==pin.sha256,"landing input changed: "+pin.relativePath);
                result.landing.inputFiles.Add(pin);
            }
            Require(!SolarSurfaceCatalog.TryGet(SolarBody.Europa,out _)&&!SolarSurfaceCatalog.TryGetForBake(SolarBody.Europa,out _),"Europa entered product catalog");
            result.landing.catalog="PendingExcluded";File.WriteAllText(Path.Combine(output,"input-manifest-before.json"),JsonUtility.ToJson(pins,true));
        }

        static void BeginLandingContact(){
            Require(IsLandingMode&&result.landing!=null&&result.landing.status=="Running","landing evidence missing");
            Require(!director.TourRunning&&!director.ExplorationRunning&&!director.LandingBody.HasValue,"another camera operation is active");
            Require(ReferenceEquals(director.CameraController.Surface,surface)&&ReferenceEquals(director.CameraController.Frames,director),"actual controller probe/frame ownership mismatch");
            Require(director.CanLand(SolarBody.Europa)&&surface.IsSurfaceBody(SolarBody.Europa),"pending instance session is not navigable");
            landingOracle=new LandingOracle(result.project);
            LandingPoint start=ObserveLandingPoint("pre-landing",true);
            Require(start.groundKnown&&Math.Abs(start.clearance-500)<=ClearanceTolerance,"landing does not begin at known ground plus the observed 500m shot");
            result.landing.startClearance=start.clearance;
            double latitude=Math.Asin(Math.Clamp(direction.Y,-1,1))*180/Math.PI,longitude=Math.Atan2(direction.Z,direction.X)*180/Math.PI;
            director.BeginLanding(SolarBody.Europa,latitude,longitude);
            Require(director.LandingBody==SolarBody.Europa&&!director.Clock.Paused&&director.Clock.Scale==1,"actual BeginLanding did not enter owned 1x movement");
            result.landing.landingBegan=true;result.landing.phase="descending";
            landingFrame=-1;landingStableFrames=0;landingLastElapsed=-1;landingReleaseQueued=false;
            State="landing";result.phase=State;deadline=EditorApplication.timeSinceStartup+240;Save();
        }

        static LandingPoint ObserveLandingPoint(string phase,bool independent){
            var camera=director.CameraController;var terrain=surface.Terrain;
            Require(terrain!=null&&surface.ActiveBody==SolarBody.Europa&&surface.State==SolarSurfaceState.Near&&surface.Failure==null,"active landing terrain lost");
            Double3 offset=SolarSystemMath.Difference(camera.Position,director.Position(SolarBody.Europa));
            Double3 local=(director.BodyToWorld(SolarBody.Europa).Transposed*offset).Normalized;
            var p=new LandingPoint{phase=phase,frame=Time.frameCount,positionRaw=camera.Position.ToString(),mode=camera.CurrentMode.ToString(),bodyLocked=camera.BodyLocked,
                x=local.X,y=local.Y,z=local.Z,radius=offset.Length,navigationReady=surface.NavigationReady,settled=surface.Settled,
                drawn=terrain.LastDrawnCells,notReady=terrain.LastNotReadyCells,pending=terrain.PendingGeneration,inFlight=terrain.CellsInFlight};
            p.groundKnown=surface.TryGroundRadius(SolarBody.Europa,local,out p.groundRadius);
            Require(FiniteLanding(p.groundRadius)&&p.groundRadius>0,"ground radius is nonfinite or absent");
            p.clearance=p.radius-p.groundRadius;p.controllerAltitude=camera.AltitudeAbove(SolarBody.Europa,offset,director);
            Require(Math.Abs(p.controllerAltitude-p.clearance)<=ClearanceTolerance,"camera altitude and direct surface probe disagree");
            if(p.groundKnown){
                result.landing.minimumKnownClearance=Math.Min(result.landing.minimumKnownClearance,p.clearance);
                Require(p.clearance>=surface.EyeHeightMeters-ClearanceTolerance,"camera entered the ground-eye exclusion region");
                if(independent){
                    LandingOracle.Sample sample=landingOracle.Evaluate(local);result.landing.oracleQueries++;
                    p.oracleStatus="Compared";
                    p.key=sample.key;p.preparedBilinear=sample.prepared;p.unquantizedCubeInterpolation=sample.unquantized;p.packInterpolation=sample.quantized;
                    p.weightL1=sample.weightL1;p.quantizationBound=.25*sample.weightL1;p.maximumNodeQuantizationError=sample.maximumNodeError;
                    p.quantizationDelta=sample.quantized-sample.unquantized;p.sourceResamplingDelta=sample.unquantized-sample.prepared;
                    p.terrainHeight=terrain.Heights.SampleHeightMeters(local.X,local.Y,local.Z,.05);
                    p.providerDelta=p.groundRadius-1560800-sample.quantized;
                    Require(FiniteLanding(p.terrainHeight)&&Math.Abs(p.providerDelta)<=LandingNumeric&&Math.Abs(p.terrainHeight-sample.quantized)<=LandingNumeric,"actual Surface/terrain provider differs from independent local pack interpolation");
                    Require(sample.maximumNodeError<=.25+LandingNumeric&&sample.weightL1<=1.5625+1e-9&&Math.Abs(p.quantizationDelta)<=p.quantizationBound+LandingNumeric,"prepared-node quantization bound failed");
                }
            }else{
                p.oracleStatus="Unavailable:GroundNotKnown";
                result.landing.unknownGroundFrames++;Require(p.groundRadius==1560800+8901,"unknown ground must retain the definition upper bound");
            }
            if(independent||result.landing.points.Count==0||phase!=result.landing.points[result.landing.points.Count-1].phase){
                Require(result.landing.points.Count<512,"bounded landing trace exhausted");result.landing.points.Add(p);
            }
            return p;
        }
        static bool FiniteLanding(double value)=>!double.IsNaN(value)&&!double.IsInfinity(value);
        static bool LandingCutComplete()=>surface.NavigationReady&&surface.Settled&&surface.Terrain!=null&&surface.Terrain.LastDrawnCells>0&&surface.Terrain.LastNotReadyCells==0&&surface.Terrain.PendingGeneration==0&&surface.Terrain.CellsInFlight==0;

        static void TickLandingContact(){
            Require(IsLandingMode&&EditorApplication.isPlaying&&director!=null&&surface!=null&&landingOracle!=null,"landing host ownership lost");
            if(Time.frameCount==landingFrame){return;}landingFrame=Time.frameCount;
            result.landing.observedFrames++;Require(result.landing.observedFrames<=3600,"landing frame budget exhausted");
            Require(!SolarSurfaceCatalog.TryGet(SolarBody.Europa,out _)&&!SolarSurfaceCatalog.TryGetForBake(SolarBody.Europa,out _),"pending definition escaped instance lease");
            string phase=result.landing.phase;
            bool sample=phase!="descending"||result.landing.observedFrames%15==0;
            LandingPoint p=ObserveLandingPoint(phase,sample);
            if(phase=="descending"){
                double elapsed=director.LandingElapsedSeconds;
                Require(elapsed>=landingLastElapsed&&FiniteLanding(elapsed),"landing elapsed regressed or became nonfinite");landingLastElapsed=elapsed;result.landing.elapsed=elapsed;
                if(p.groundKnown&&p.clearance>surface.EyeHeightMeters+.1&&p.clearance<result.landing.startClearance-.1){result.landing.intermediateDescentObserved=true;}
                if(director.LandingBody.HasValue){Require(director.LandingBody==SolarBody.Europa,"landing target changed");if(sample){Save();}return;}
                if(!result.landing.intermediateDescentObserved||result.landing.observedFrames<3){Stop("Unavailable","Intermediate descent was not observed before LandingBody cleared; inspect frame/elapsed trace");return;}
                Require(elapsed>=SolarSystemDirector.LandingSeconds&&director.CameraController.CurrentMode==SolarSystemCameraController.Mode.Follow&&director.CameraController.Target==SolarBody.Europa&&p.bodyLocked,"landing ended before its movement completed");
                Require(p.groundKnown&&Math.Abs(p.clearance-surface.EyeHeightMeters)<=ClearanceTolerance,"final landing clearance differs from eye height");
                Require((new Double3(p.x,p.y,p.z)-direction).Length<=1e-9,"final body-local direction differs from requested latitude/longitude");
                result.landing.landingFinished=true;result.landing.landingMovement="Passed";result.landing.phase="landed-settle";director.Clock.SetPaused(true);Save();return;
            }
            Require(!director.LandingBody.HasValue,"landing restarted during contact regression");
            if(phase=="landed-settle"){
                landingStableFrames=LandingCutComplete()?landingStableFrames+1:0;if(landingStableFrames<10){return;}
                Require(p.groundKnown&&Math.Abs(p.clearance-surface.EyeHeightMeters)<=ClearanceTolerance,"settled landed clearance is wrong");
                // 目の高さから一度離してから戻す。2mのまま何もしない実装を合格させない。
                director.CameraController.Zoom(-1,director);landingWaitFrame=Time.frameCount;result.landing.phase="zoom-out";return;
            }
            if(phase=="zoom-out"){
                if(Time.frameCount<=landingWaitFrame+1){return;}
                Require(p.groundKnown&&p.clearance>surface.EyeHeightMeters+.1,"zoom out did not create a measurable clearance");
                director.CameraController.Zoom(200,director);landingWaitFrame=Time.frameCount;result.landing.phase="zoom-floor";return;
            }
            if(phase=="zoom-floor"){
                if(Time.frameCount<=landingWaitFrame+1){return;}
                Require(p.groundKnown&&Math.Abs(p.clearance-surface.EyeHeightMeters)<=ClearanceTolerance,"zoom crossed or drifted above the ground-eye floor");
                result.landing.zoomFloor="Passed";
                // 小さく持ち上げてから下入力を注入し、入力未消費の 2m 静止を区別する。
                director.CameraController.Zoom(-.01f,director);
                LandingPoint lifted=ObserveLandingPoint("downward-start",true);
                Require(lifted.groundKnown&&lifted.clearance>surface.EyeHeightMeters+.001,"downward test did not establish nonzero clearance");
                downwardStartClearance=lifted.clearance;
                Double3 worldDown=-(director.BodyToWorld(SolarBody.Europa)*new Double3(lifted.x,lifted.y,lifted.z));
                Vector3 localMove=Quaternion.Inverse(director.CameraController.Rotation)*SolarSystemMath.ToVector3(worldDown);
                Require(director.InputSuppressed&&localMove.sqrMagnitude>.99f,"downward input is unavailable");
                director.InjectInput(new SolarSystemInputSnapshot{Move=localMove.normalized,Boost=true});
                landingWaitFrame=Time.frameCount;result.landing.phase="downward-floor";return;
            }
            if(phase=="downward-floor"){
                if(Time.frameCount<=landingWaitFrame+1){return;}
                Require(p.groundKnown&&p.clearance<downwardStartClearance-.0001&&
                    Math.Abs(p.clearance-surface.EyeHeightMeters)<=ClearanceTolerance,
                    "downward input did not move to the actual terrain-eye floor");
                result.landing.downwardFloor="Passed";result.landing.phase="final-settle";landingStableFrames=0;return;
            }
            Require(phase=="final-settle","unknown landing phase");
            landingStableFrames=LandingCutComplete()?landingStableFrames+1:0;if(landingStableFrames<10){return;}
            Require(p.groundKnown&&Math.Abs(p.clearance-surface.EyeHeightMeters)<=ClearanceTolerance,"final terrain contact regressed");
            Require(result.landing.oracleQueries>=5&&p.oracleStatus=="Compared","independent contact observations incomplete");
            result.landing.finalClearance=p.clearance;result.landing.sourceOracle="Passed";result.landing.status="PassedContactPendingCleanup";
            result.groundRadius=p.groundRadius;result.altitude=p.clearance;result.ground="Observed";
            result.frame=Time.frameCount;result.drawn=p.drawn;result.notReady=p.notReady;result.pending=p.pending;result.inFlight=p.inFlight;
            result.levels=surface.Terrain.DescribeSelectedLevels();result.selectedKeys=string.Join(";",surface.Terrain.LastSelected.Select(k=>k.ToString()));
            runner=new Runner();State="capture";result.phase=State;deadline=EditorApplication.timeSinceStartup+10;Save();runner.Coroutine=surface.StartCoroutine(runner.Guard());
        }

        static void OnLandingStop(string status,string reason){
            if(!IsLandingMode||result.landing==null){return;}
            if(status=="Cancelled"){result.landing.status="Cancelled";result.landing.cancelRequested=true;}
            else if(status!="Partial"){result.landing.status=status;result.landing.error=reason;}
        }
        static bool PrepareLandingRetire(){
            if(!IsLandingMode){return true;}
            if(director.LandingBody.HasValue){
                if(!landingReleaseQueued){director.InjectInput(new SolarSystemInputSnapshot{Release=true});landingReleaseQueued=true;Save();}
                return false;
            }
            result.landing.landingClearedForRetire=true;return true;
        }
        static void FinalizeLandingReceipt(){
            if(!IsLandingMode||result.landing==null){return;}
            landingOracle?.Dispose();landingOracle=null;
            bool inputs=true;
            try{foreach(LandingPin pin in result.landing.inputFiles){string path=LandingInputPath(pin.relativePath);pin.afterSha256=Hash(path);inputs&=new FileInfo(path).Length==pin.bytes&&pin.afterSha256==pin.sha256;}}
            catch(Exception error){inputs=false;result.landing.error="Input after-hash failed: "+error;}
            result.landing.inputsUnchanged=inputs?"Passed":"Failed";
            try{result.landing.sceneFileAfterSha=Hash(Path.Combine(result.project,ScenePath));}
            catch(Exception error){result.landing.sceneFileAfterSha="Unavailable";result.landing.error+="; Scene after-hash failed: "+error;}
            bool receipt=inputs&&result.cleanup=="Passed"&&result.rawBefore==result.rawAfter&&result.playOptionsRestoreConfirmed&&result.editorSettingsBeforeSha==result.editorSettingsAfterSha&&result.landing.sceneFileBeforeSha==result.landing.sceneFileAfterSha;
            result.landing.cancelReceipt=result.landing.cancelRequested?(receipt&&(!result.landing.landingBegan||result.landing.landingClearedForRetire)?"Passed":"Failed"):"Unrun";
            if(!receipt){result.status="Failed";result.cleanup="Failed";result.landing.status="Failed";result.error+="; landing input/Scene/raw/EditorSettings byte restoration failed";}
            else if(result.landing.status=="PassedContactPendingCleanup"){result.landing.status="Passed";}
            File.WriteAllText(Path.Combine(output,"input-manifest-after.json"),JsonUtility.ToJson(new LandingPins{scope="LocalPendingEuropaLanding",evidence="ImageEstimated",ready=false,files=result.landing.inputFiles.ToArray()},true));
            File.WriteAllText(Path.Combine(output,"landing-contact.json"),JsonUtility.ToJson(result.landing,true));
        }

        /// <summary>保存f32の独立双線形式と、packの独立Catmull基底式。実provider/private補間を呼びません。</summary>
        sealed class LandingOracle:IDisposable{
            internal sealed class Sample{internal string key;internal double prepared,quantized,unquantized,weightL1,maximumNodeError;}
            readonly BinaryReader raw;readonly string packDirectory;readonly Dictionary<int,PackFile> packs=new Dictionary<int,PackFile>();
            readonly Dictionary<StreamKey,CellHeightGrid> grids=new Dictionary<StreamKey,CellHeightGrid>();
            internal LandingOracle(string project){
                packDirectory=Path.Combine(project,Root,"SolarEuropaFullGate/full-bake-01/Europa");
                raw=new BinaryReader(File.OpenRead(Path.Combine(project,Root,"SolarGroundAdapter/prepared-01/europa-height.f32")));
                try{Require(BitConverter.IsLittleEndian&&raw.BaseStream.Length==8192L*4096*4,"prepared f32 layout changed");}catch{raw.Dispose();throw;}
            }
            internal Sample Evaluate(Double3 direction){
                Double3 d=direction.Normalized;int face=0;double largest=double.NegativeInfinity;
                for(int f=0;f<6;f++){Vector3Int normal=CubeSphere.Normal(f);double dot=d.X*normal.x+d.Y*normal.y+d.Z*normal.z;if(dot>largest){largest=dot;face=f;}}
                Vector3Int n=CubeSphere.Normal(face),u=CubeSphere.U(face),v=CubeSphere.V(face);
                double a=(Math.Atan((d.X*u.x+d.Y*u.y+d.Z*u.z)/largest)+Math.PI/4)/(Math.PI/2)*32;
                double b=(Math.Atan((d.X*v.x+d.Y*v.y+d.Z*v.z)/largest)+Math.PI/4)/(Math.PI/2)*32;
                uint x=(uint)Math.Clamp((int)Math.Floor(a),0,31),y=(uint)Math.Clamp((int)Math.Floor(b),0,31);
                double gu=Math.Clamp((a-x)*64,0,64),gv=Math.Clamp((b-y)*64,0,64);
                var key=new StreamKey(1,face,5,x,y);
                if(!grids.TryGetValue(key,out CellHeightGrid grid)){
                    if(!packs.TryGetValue(face,out PackFile pack)){pack=new PackFile(File.ReadAllBytes(Path.Combine(packDirectory,"europa-height-f"+face+".otp")));Require(pack.Header.Face==face&&pack.Header.MaxLevel==5,"pack face/maxlevel changed");packs.Add(face,pack);}
                    Require(pack.TryFind(5,x,y,out PackEntry entry)&&entry.Kind==CellHeightGridCodec.Kind,"local L5 height entry missing");
                    grid=CellHeightGridCodec.Decode(pack.Content(in entry));Require(grid.Side==67&&grid.Step==.5f&&!grid.HasShading,"local grid contract changed");grids.Add(key,grid);
                }
                int ix=Math.Clamp((int)Math.Floor(gu),-1,64),iy=Math.Clamp((int)Math.Floor(gv),-1,64);double[] wx=Weights(gu-ix),wy=Weights(gv-iy);
                var sample=new Sample{key=key.ToString(),prepared=Prepared(d)};
                for(int j=0;j<4;j++)for(int i=0;i<4;i++){
                    int nodeX=Math.Clamp(ix-1+i,-1,65),nodeY=Math.Clamp(iy-1+j,-1,65);
                    double s=Math.Tan(-Math.PI/4+(x+nodeX/64.0)/32*Math.PI/2),t=Math.Tan(-Math.PI/4+(y+nodeY/64.0)/32*Math.PI/2);
                    Double3 node=new Double3(n.x+s*u.x+t*v.x,n.y+s*u.y+t*v.y,n.z+s*u.z+t*v.z).Normalized;
                    // L5のquad間隔は8192列の赤道texel間隔と同じ。帯域制限はmip0である。
                    double original=Prepared(node),decoded=grid.Heights[(nodeY+1)*67+nodeX+1]*grid.Step,w=wx[i]*wy[j];
                    sample.maximumNodeError=Math.Max(sample.maximumNodeError,Math.Abs(decoded-original));sample.quantized+=w*decoded;sample.unquantized+=w*original;sample.weightL1+=Math.Abs(w);
                }
                return sample;
            }
            static double[] Weights(double t){double t2=t*t,t3=t2*t;return new[]{-.5*t+t2-.5*t3,1-2.5*t2+1.5*t3,.5*t+2*t2-1.5*t3,-.5*t2+.5*t3};}
            double Prepared(Double3 d){
                double x=(Math.Atan2(d.Z,d.X)/(2*Math.PI)+.5)*8192-.5,y=(.5-Math.Asin(Math.Clamp(d.Y,-1,1))/Math.PI)*4096-.5;
                int ix=(int)Math.Floor(x),iy=(int)Math.Floor(y);double tx=x-Math.Floor(x),ty=y-Math.Floor(y);
                double a=Raw(ix,iy),b=Raw(ix+1,iy),c=Raw(ix,iy+1),e=Raw(ix+1,iy+1);return (a+(b-a)*tx)*(1-ty)+(c+(e-c)*tx)*ty;
            }
            float Raw(int x,int y){x=((x%8192)+8192)%8192;y=Math.Clamp(y,0,4095);raw.BaseStream.Position=((long)y*8192+x)*4;return raw.ReadSingle();}
            public void Dispose(){raw.Dispose();packs.Clear();grids.Clear();}
        }
    }
}
