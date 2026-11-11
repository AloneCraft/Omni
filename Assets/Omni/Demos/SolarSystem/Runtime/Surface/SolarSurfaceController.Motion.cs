using System;
using System.Collections.Generic;
using UnityEngine;
using Omni.SolarSystem.Ephemeris;
using VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.SolarSystem.Surface{
    /// <summary>SolarSystemの実Camera進行で評価した1つの将来View。計測専用で制御には使わない。</summary>
    public readonly struct SolarMotionSampleDiagnostics{
        public readonly double Seconds;
        public readonly int Required,Missing,ClosureRequired,NewSlots,TileRequired,TileMissing;
        public readonly bool SelectionLimited,AdmissionLimited,TileCapacityLimited,Ready,RequiredPath;
        public SolarMotionSampleDiagnostics(double seconds,PlanetPredictionResult geometry,int tileRequired,int tileMissing,bool tileCapacity,bool ready,bool required){
            this.Seconds=seconds;this.Required=geometry.Required;this.Missing=geometry.Missing;this.ClosureRequired=geometry.ClosureRequired;this.NewSlots=geometry.NewSlots;
            this.SelectionLimited=geometry.SelectionLimited;this.AdmissionLimited=geometry.AdmissionLimited;
            this.TileRequired=tileRequired;this.TileMissing=tileMissing;this.TileCapacityLimited=tileCapacity;this.Ready=ready;this.RequiredPath=required;
        }
    }
    public sealed partial class SolarSurfaceController:ISolarSurfaceMotion,ISolarSurfaceMotionFailure,ISolarSurfaceLookahead{
        private readonly SolarMotionProgress m_MotionProgress=new SolarMotionProgress();
        private readonly SolarPredictionHorizon m_PredictionHorizon=new SolarPredictionHorizon();
        private readonly List<SolarMotionSampleDiagnostics> m_MotionSamples=new List<SolarMotionSampleDiagnostics>();
        private Camera m_MotionCamera;
        private SolarSurfaceDefinition m_MotionDefinition;
        private double m_LastLatency=-1,m_NextPrefetch,m_LastRequiredImprovement=-1;
        private int m_BestRequiredMissing=int.MaxValue;
        private readonly SolarRequiredWindow m_RequiredWindow=new SolarRequiredWindow();
        private int m_WaitReservationGeneration=-1;
        private SolarSurfaceDefinition m_PreparationDefinition;private double m_PreparationRequested=-1,m_PreparationReady=-1;
        public double RequiredPreparationLatencySeconds=>this.m_PreparationReady>=this.m_PreparationRequested&&this.m_PreparationRequested>=0?this.m_PreparationReady-this.m_PreparationRequested:-1;
        public SolarBody? RequiredPreparationBody=>this.m_PreparationDefinition?.Body;
        private void RecordPreparationReady(){if(this.m_PreparationRequested>=0&&this.m_PreparationReady<0)this.m_PreparationReady=Time.realtimeSinceStartupAsDouble;}
        private readonly Plane[] m_PredictionPlanes=new Plane[6];
        public double HorizonSeconds=>this.m_PredictionHorizon.Seconds;
        public double Rate=>this.m_MotionProgress.Rate;
        public IReadOnlyList<SolarMotionSampleDiagnostics> MotionSamples=>this.m_MotionSamples;
        /// <summary>容量探索のうち、最後に採用した区間の診断開始位置。拒否された大きな候補を進展判定へ混ぜない。</summary>
        public int RequiredObservationStart{get;private set;}
        /// <summary>収容できない必須区間など、自動経路を有限に終了させる理由。</summary>
        public string MotionFailure{get;private set;}
        /// <summary>HUD用の文言ID。内部データの診断文字列をそのまま利用者へ表示しない。</summary>
        public string MotionStatus{get;private set;}
        /// <summary>
        /// 直前の移動許可で待った理由(診断用、計測の記録だけが読む)。待っていなければ null。複数あれば '+' でつなぐ:
        /// surface(地表の準備・切替の前)、contact(到着地点の足元)、roots(6面の根の色)、coverage(画面の覆い)、color(色の upload)、
        /// clearance(足元の描画中のメッシュとの間隔)、unavailable(視点を作れない)、required(従来の厳しい判定の必須区間)。
        /// </summary>
        public string MotionWaitReason{get;private set;}
        public double ReadyMotionSeconds{get;private set;}
        public double SourcePixelMagnification{get;private set;}
        public int RequiredDetailStage{get;private set;}
        public void CancelMotion(){
            this.m_Terrain?.CancelPrediction();this.m_Terrain?.CancelRequiredPrediction();
            this.m_Connector?.Tiles?.CancelPrediction();this.m_Connector?.Tiles?.CancelRequiredPrediction();
            this.m_MotionProgress.Reset();this.m_PredictionHorizon.Reset();this.m_MotionDefinition=null;this.m_MotionCamera=null;
            this.MotionStatus=null;this.MotionFailure=null;this.ReadyMotionSeconds=0;this.SourcePixelMagnification=0;this.RequiredDetailStage=0;
            this.m_LastLatency=-1;this.m_LastRequiredImprovement=-1;this.m_BestRequiredMissing=int.MaxValue;this.m_RequiredWindow.Reset();this.m_NextPrefetch=0;this.RequiredObservationStart=0;this.m_MotionSamples.Clear();this.m_WaitReservationGeneration=-1;
            if(this.m_Director==null||!this.m_Director.ExplorationRunning){this.ReleaseProgressiveContact();this.m_PreparationDefinition=null;this.m_PreparationRequested=this.m_PreparationReady=-1;}
        }
        /// <summary>必須の近未来を予約し、その準備済み区間だけ進める。遠方先読みの達成率は速度へ混ぜない。</summary>
        public double AdvanceMotion(SolarBody body,double deltaSeconds,Func<double,SolarMotionPose> sample,SolarMotionKind kind=SolarMotionKind.Manual){
            using var measure=SolarExecutionMarkers.Advance.Auto();
            if(sample==null)throw new ArgumentNullException(nameof(sample));
            if(!double.IsFinite(deltaSeconds)||deltaSeconds<0)throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            this.m_MotionSamples.Clear();this.RequiredObservationStart=0;this.ReadyMotionSeconds=0;this.MotionFailure=null;this.MotionWaitReason=null;
            if(kind==SolarMotionKind.Manual)this.ClearPathContact();
            if(deltaSeconds==0)return 0;
            Camera camera=this.m_Director!=null?this.m_Director.RenderCamera:null;
            if(!this.TryDefinition(body,out var definition)||SolarBodies.HasRealShape(body)){this.MotionStatus=null;return deltaSeconds;}
            SolarMotionPose current=sample(0),end=sample(deltaSeconds);
            double startDistance=SolarSystemMath.Difference(current.Position,this.m_Director.Position(body)).Length;
            double endDistance=SolarSystemMath.Difference(end.Position,this.m_Director.Position(body)).Length;
            // 宇宙での移動と地表から離れる操作は、地表生成待ちから退出できる。
            if(startDistance>definition.ReferenceRadiusMeters*(1+definition.WarmAltitudeRadii)&&endDistance>definition.ReferenceRadiusMeters*(1+definition.WarmAltitudeRadii)||endDistance>startDistance+Math.Max(.001,startDistance*1e-12)){
                if(this.m_MotionDefinition!=null)this.CancelMotion();this.MotionStatus=null;return deltaSeconds;
            }
            double warmBoundary=definition.ReferenceRadiusMeters*(1+definition.WarmAltitudeRadii*.99);
            if(this.m_Definition!=definition&&startDistance>warmBoundary){
                if(endDistance>=warmBoundary)return deltaSeconds;
                double lo=0,hi=deltaSeconds;
                for(int i=0;i<16;i++){double mid=(lo+hi)*.5;if(SolarSystemMath.Difference(sample(mid).Position,this.m_Director.Position(body)).Length>warmBoundary)lo=mid;else hi=mid;}
                return hi;
            }
            if(this.m_PreparationDefinition!=definition){this.m_PreparationDefinition=definition;this.m_PreparationRequested=Time.realtimeSinceStartupAsDouble;this.m_PreparationReady=-1;}
            if(camera==null||camera.scaledPixelHeight<1||camera.scaledPixelWidth<1||this.m_Definition!=definition||!this.Readiness.MotionObservationReady){
                this.MotionStatus=!string.IsNullOrEmpty(this.Failure)?"stream.failed":"stream.wait";this.MotionWaitReason="surface";
                return this.m_MotionProgress.AdvanceRequired(deltaSeconds,0);
            }
            if(this.m_MotionDefinition!=definition||this.m_MotionCamera!=camera){this.CancelMotion();this.m_MotionDefinition=definition;this.m_MotionCamera=camera;}
            this.m_Terrain.PredictionEnabled=true;
            // 先読みの長さ(生成遅延の実測)は、どの進め方でも更新する(経路の先行カーソルが読む)。
            double latency=this.m_Terrain.LastPredictionLatencySeconds;
            if(latency>=0&&latency!=this.m_LastLatency){this.m_PredictionHorizon.Observe(latency);this.m_LastLatency=latency;}
            if(this.ProgressiveExplorationEnabled&&this.m_Director.ExplorationRunning)return this.AdvanceProgressiveMotion(body,camera,deltaSeconds,sample);
            // 経路が決まっている移動は、粗い段階で視野を覆えれば予定の速度で進む(Windows Editor の既定。Player/WebGPU には自動で適用しない)。
            if(this.ProgressiveExplorationEnabled&&kind==SolarMotionKind.Path)return this.AdvancePathMotion(body,camera,deltaSeconds,sample);
            // 手動操作も同じく粗い段階で進む。行き先が決まっていないので、足元はカメラが描画中のメッシュの内側へ入らないことで守る。
            if(this.ProgressiveExplorationEnabled&&kind==SolarMotionKind.Manual)return this.AdvanceManualMotion(body,camera,deltaSeconds,sample);
            // 停止中は同じ区間を保持する。frame時間の揺れで未完の予約を毎回組み直さない。
            double required=this.m_RequiredWindow.Next(deltaSeconds,this.m_Terrain.VisibleGenerationFirst);
            bool admitted=false,ready=false,temporary=false;string reason=null;int requiredObservationStart=0;
            // 自動経路の時計が止まっている間は予約の完成だけを確認する。完成したら最新poseを全点再評価する。
            // 手動操作は毎回新しい方向を評価し、予約のpollだけでは決して移動を許可しない。
            bool waiting=false;
            if(this.m_Director.ExplorationRunning&&this.m_Terrain.VisibleGenerationFirst&&this.m_RequiredWindow.Holding&&this.m_WaitReservationGeneration==this.m_Terrain.RequiredReservationGeneration){
                admitted=this.PollMotionReservation(out ready,out reason);waiting=!ready;
            }
            for(int attempt=0;!waiting&&attempt<=12;attempt++){
                admitted=true;ready=true;reason=null;temporary=false;requiredObservationStart=this.m_MotionSamples.Count;this.RequiredObservationStart=requiredObservationStart;
                int count=Math.Clamp((int)Math.Ceiling(required/.05),1,4);
                // 始点を含め、長いframeの経路途中も同じ予約へまとめる。
                for(int i=0;i<=count;i++){
                    double seconds=required*i/count;
                    if(!this.EvaluateMotionSample(body,camera,sample(seconds),seconds,true,i!=0,out bool pointReady,out bool capacity,out bool busy,out string pointReason)){
                        admitted=false;temporary=busy;reason=pointReason;break;
                    }
                    ready&=pointReady;if(pointReason!=null)reason=pointReason;
                }
                if(admitted||temporary||reason!="stream.capacity")break;
                required*=.5;
            }
            if(!waiting)this.m_WaitReservationGeneration=admitted&&!ready?this.m_Terrain.RequiredReservationGeneration:-1;
            this.m_RequiredWindow.Hold(required);
            if(!admitted){
                if(this.m_Terrain.VisibleGenerationFirst)this.CancelOptionalMotionPrefetch();
                this.MotionStatus=reason??"stream.wait";
                if(!temporary&&reason=="stream.capacity")this.MotionFailure="Required surface path does not fit protected geometry or colour capacity.";
                else if(reason=="stream.failed"||reason=="stream.unavailable")this.MotionFailure="Required surface path data is unavailable.";
                return this.m_MotionProgress.AdvanceRequired(deltaSeconds,0);
            }
            int missing=0;
            for(int i=requiredObservationStart;i<this.m_MotionSamples.Count;i++){var observation=this.m_MotionSamples[i];if(observation.RequiredPath)missing=Math.Max(missing,observation.Missing+observation.TileMissing);}
            double observationTime=Time.realtimeSinceStartupAsDouble;
            if(this.m_LastRequiredImprovement<0||missing<this.m_BestRequiredMissing){this.m_LastRequiredImprovement=observationTime;this.m_BestRequiredMissing=missing;}
            if(!ready&&observationTime-this.m_LastRequiredImprovement>=30){this.MotionFailure="Required surface generation made no progress for 30 seconds.";}
            this.ReadyMotionSeconds=ready?required:0;
            if(ready)this.RecordPreparationReady();
            this.MotionStatus=ready?null:reason??"stream.wait";
            // 任意先読みは低頻度・低優先度。必須予約の資源を追い出さず、完了率で現在の速度を落とさない。
            double now=Time.realtimeSinceStartupAsDouble;
            if(this.m_Terrain.VisibleGenerationFirst&&(!ready||this.m_Terrain.VisibleGenerationPending))this.CancelOptionalMotionPrefetch();
            else if(now>=this.m_NextPrefetch){
                this.m_NextPrefetch=now+.1;
                double horizon=Math.Max(required,this.HorizonSeconds);
                int count=this.m_Terrain.VisibleGenerationFirst?1:4;
                for(int i=1;i<=count;i++){
                    double seconds=required+(horizon-required)*i/4;
                    this.EvaluateMotionSample(body,camera,sample(seconds),seconds,false,false,out _,out _,out _,out _);
                }
            }
            double advance=this.m_MotionProgress.AdvanceRequired(deltaSeconds,this.ReadyMotionSeconds);
            this.m_RequiredWindow.Complete(required,advance,ready);
            if(advance>1e-9){this.m_LastRequiredImprovement=now;this.m_BestRequiredMissing=int.MaxValue;this.m_WaitReservationGeneration=-1;}
            return advance;
        }
        private bool PollMotionReservation(out bool ready,out string reason){
            var result=this.m_Terrain.PollRequired(this.m_WaitReservationGeneration);ready=result.Ready;reason=null;
            var heights=this.m_Connector?.Source;
            using(SolarExecutionMarkers.DataStatus.Auto())if(heights!=null)foreach(var key in this.m_Terrain.RequiredSelection)if(heights.PredictionStatus(in key)==PlanetCellHeightStatus.Unavailable){ready=false;reason="stream.failed";}
            var tiles=this.m_Connector?.Tiles;int tileRequired=0,tileMissing=0;
            using(SolarExecutionMarkers.Color.Auto())if(tiles!=null){var status=tiles.RefreshRequired();tileRequired=tiles.RequiredRequestedCount;tileMissing=tiles.RequiredMissing;if(status!=PlanetCellHeightStatus.Ready)ready=false;if(status==PlanetCellHeightStatus.Unavailable)reason="stream.failed";}
            if(this.m_Terrain.DrawError!=null){ready=false;reason="stream.failed";}
            this.m_MotionSamples.Add(new SolarMotionSampleDiagnostics(0,result,tileRequired,tileMissing,false,ready,true));
            return !result.AdmissionLimited&&reason!="stream.failed";
        }
        /// <summary>
        /// 経路の先行カーソルが差し出す将来の視点を、任意の先読み(<see cref="PlanetLayerSource.Predict"/>、低優先度・予算内)として要求する。
        /// 必須区間が未完成の間(<see cref="AdvanceMotion"/> と同じ休止規則)と、予算で収まらない間は受けない。1回の呼出しで1視点だけ評価する。
        /// </summary>
        public bool Prefetch(SolarBody body,in SolarMotionPose pose,double slackSeconds){
            if(!double.IsFinite(slackSeconds)||slackSeconds<0)throw new ArgumentOutOfRangeException(nameof(slackSeconds));
            Camera camera=this.m_Director!=null?this.m_Director.RenderCamera:null;
            if(camera==null||camera.scaledPixelHeight<1||camera.scaledPixelWidth<1)return false;
            if(!this.TryDefinition(body,out var definition)||this.m_Definition!=definition||this.m_Terrain==null||!this.Readiness.MotionObservationReady)return false;
            if(this.m_Terrain.VisibleGenerationFirst&&(this.ReadyMotionSeconds<=0||this.m_Terrain.VisibleGenerationPending))return false;
            this.m_Terrain.PredictionEnabled=true;
            return this.EvaluateMotionSample(body,camera,in pose,slackSeconds,false,false,out _,out _,out _,out _);
        }
        private void CancelOptionalMotionPrefetch(){this.m_Terrain?.CancelPrediction();this.m_Connector?.Tiles?.CancelPrediction();}
        private bool EvaluateMotionSample(SolarBody body,Camera camera,in SolarMotionPose pose,double seconds,bool required,bool append,out bool ready,out bool capacity,out bool busy,out string reason){
            using var measure=SolarExecutionMarkers.Sample.Auto();
            ready=false;capacity=false;busy=false;reason=null;
            if(!this.TryPredictionView(body,in pose,camera,out var view,out double magnification)){reason="stream.unavailable";return false;}
            if(required&&seconds==0){this.SourcePixelMagnification=magnification;this.RequiredDetailStage=SolarSurfaceDetail.Stage(magnification);}
            var result=required?this.m_Terrain.PredictRequired(in view,1,append):this.m_Terrain.Predict(in view,(float)(1/(1+seconds)));
            ready=result.Ready;capacity=required?result.AdmissionLimited:result.BudgetLimited;
            busy=result.TemporarilyBlocked;
            var keys=this.m_Terrain.PredictedSelection;
            var heights=this.m_Connector!=null?this.m_Connector.Source:null;
            using(SolarExecutionMarkers.DataStatus.Auto())if(heights!=null){for(int k=0;k<keys.Count;k++){var key=keys[k];if(heights.PredictionStatus(in key)==PlanetCellHeightStatus.Unavailable){ready=false;reason="stream.failed";}}}
            var tiles=this.m_Connector!=null?this.m_Connector.Tiles:null;int tileRequired=0,tileMissing=0;bool tileCapacity=false;
            using(SolarExecutionMarkers.Color.Auto())if(tiles!=null){
                if(required){
                    var status=tiles.ReserveRequired(keys,1,append);tileRequired=tiles.RequiredRequestedCount;tileMissing=tiles.RequiredMissing;tileCapacity=tiles.RequiredBudgetLimited;
                    busy|=tiles.RequiredTemporarilyBlocked;
                    if(status!=PlanetCellHeightStatus.Ready)ready=false;
                    if(status==PlanetCellHeightStatus.Unavailable)reason="stream.failed";
                }else{
                    for(int k=0;k<keys.Count;k++){var key=keys[k];var status=tiles.Predict(in key,(float)(1/(1+seconds)));if(status!=PlanetCellHeightStatus.Ready)ready=false;}
                    tileCapacity=tiles.PredictionBudgetLimited;
                }
            }
            capacity|=tileCapacity;
            if(capacity&&reason==null)reason="stream.capacity";
            // 任意の遠方セルの累計失敗数で、準備済みの必須区間を失敗へ変えない。
            if(required&&this.m_Terrain.DrawError!=null){ready=false;reason="stream.failed";}
            this.m_MotionSamples.Add(new SolarMotionSampleDiagnostics(seconds,result,tileRequired,tileMissing,tileCapacity,ready,required));
            return !capacity&&reason!="stream.failed";
        }
        private bool TryPredictionView(SolarBody body,in SolarMotionPose pose,Camera camera,out PlanetSelectionView view,out double sourcePixels){
            using var measure=SolarExecutionMarkers.View.Auto();
            view=default;sourcePixels=0;
            Matrix3 frame=this.m_Director.BodyToWorld(body);
            Double3 local=frame.Transposed*SolarSystemMath.Difference(pose.Position,this.m_Director.Position(body));
            if(!local.IsFinite)return false;
            L.Vector3 cameraLocal=SolarSystemMath.Vector(local);
            Double3 forward=frame.Transposed*SolarSystemMath.ToDouble3(pose.Rotation*Vector3.forward);
            Double3 up=frame.Transposed*SolarSystemMath.ToDouble3(pose.Rotation*Vector3.up);
            Quaternion rotation=Quaternion.LookRotation(SolarSystemMath.ToVector3(forward),SolarSystemMath.ToVector3(up));
            float fov=pose.FieldOfView>0?pose.FieldOfView:camera.fieldOfView;
            float near=Mathf.Max(.001f,camera.nearClipPlane),far=Mathf.Max(near*2,(float)(local.Length+this.m_Definition.ReferenceRadiusMeters*3));
            float aspect=(float)camera.scaledPixelWidth/camera.scaledPixelHeight;
            Matrix4x4 projection=camera.orthographic?Matrix4x4.Ortho(-camera.orthographicSize*aspect,camera.orthographicSize*aspect,-camera.orthographicSize,camera.orthographicSize,near,far):Matrix4x4.Perspective(fov,aspect,near,far);
            float scale=camera.orthographic?camera.scaledPixelHeight/(2*camera.orthographicSize):camera.scaledPixelHeight/(2*Mathf.Tan(fov*Mathf.Deg2Rad*.5f));
            view=SolarSurfaceProjection.Create(in cameraLocal,this.m_Terrain.Selector.LogicalRadius,rotation,projection,scale,near,camera.orthographic,this.m_PredictionPlanes);
            double altitude=Math.Max(.001,local.Length-this.m_Definition.ReferenceRadiusMeters);
            sourcePixels=this.m_Definition.SourceAlbedoMeters*(camera.orthographic?scale:scale/altitude);return true;
        }
    }
}
