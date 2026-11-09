using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using VirtualGeometry.World;
using L=Omni.Logical;
namespace Omni.SolarSystem.Surface{
    public sealed partial class SolarSurfaceController{
        public bool ProgressiveExplorationEnabled{get;set;}
        private static readonly PlanetCellKey[] ProgressiveRoots={PlanetCellKey.Root(0),PlanetCellKey.Root(1),PlanetCellKey.Root(2),PlanetCellKey.Root(3),PlanetCellKey.Root(4),PlanetCellKey.Root(5)};
        private SolarSurfaceDefinition m_ContactDefinition;private Double3 m_ContactDirection;
        private bool m_ContactGroundKnown,m_SavedContactPrefetch;private List<PlanetContactRegion> m_SavedContacts;
        private void ReleaseProgressiveContact(){
            if(this.m_ContactDefinition==null)return;
            if(this.m_Terrain!=null)this.m_Terrain.SetContactRegions(this.m_SavedContacts,this.m_SavedContactPrefetch);
            this.m_ContactDefinition=null;this.m_SavedContacts=null;this.m_ContactGroundKnown=false;
        }
        private void EnsureProgressiveContact(SolarBody body,in SolarMotionPose pose){
            Double3 local=this.m_Director.BodyToWorld(body).Transposed*SolarSystemMath.Difference(pose.Position,this.m_Director.Position(body));
            bool changed=this.m_ContactDefinition!=this.m_Definition;
            if(changed){this.ReleaseProgressiveContact();this.m_ContactDefinition=this.m_Definition;this.m_ContactDirection=local.Normalized;this.m_SavedContacts=new List<PlanetContactRegion>(this.m_Terrain.ContactRegions);this.m_SavedContactPrefetch=this.m_Terrain.ContactPrefetchEnabled;}
            if(!changed&&this.m_ContactGroundKnown)return;
            var direction=this.m_ContactDirection;double height=this.m_Heights.SampleHeightMeters(direction.X,direction.Y,direction.Z,.05);
            bool known=double.IsFinite(height);if(!changed&&!known)return;
            this.m_ContactGroundKnown=known;double ground=this.m_Definition.ReferenceRadiusMeters+(known?height:this.m_Definition.HeightMaximumMeters);
            L.Vector3 point=SolarSystemMath.Vector(direction*ground);var contacts=new List<PlanetContactRegion>(this.m_SavedContacts){new PlanetContactRegion(in point,.001f,this.m_Definition.MaximumLevel)};
            this.m_Terrain.SetContactRegions(contacts,true);
        }
        private double AdvanceProgressiveMotion(SolarBody body,Camera camera,double dt,Func<double,SolarMotionPose> sample){
            this.m_Terrain.CancelRequiredPrediction();this.m_Connector?.Tiles?.CancelRequiredPrediction();this.m_WaitReservationGeneration=-1;this.m_RequiredRemaining=0;
            var current=sample(0);this.EnsureProgressiveContact(body,in current);
            // 自動探索は同じ天体固定方向上の単調な径方向移動。全rootと足元があれば区間途中も覆える。
            double required=dt;bool ready=this.m_ContactGroundKnown&&this.m_Terrain.ContactRegionsReady;string reason=null;
            var color=this.m_Connector?.Tiles;if(color!=null){var rootStatus=color.CheckDrawableCut(ProgressiveRoots);ready&=rootStatus==PlanetCellHeightStatus.Ready;if(rootStatus==PlanetCellHeightStatus.Unavailable)reason="stream.failed";}
            for(int i=0;i<2;i++){
                double seconds=required*i;var pose=sample(seconds);
                if(!this.TryPredictionView(body,in pose,camera,out var view,out double pixels)){ready=false;reason="stream.unavailable";break;}
                if(i==0){this.SourcePixelMagnification=pixels;this.RequiredDetailStage=SolarSurfaceDetail.Stage(pixels);}
                var cut=this.m_Terrain.ProbeDrawableCut(in view,camera);bool pointReady=cut.Ready;int tileMissing=0;
                var tiles=this.m_Connector?.Tiles;if(tiles!=null){var status=tiles.CheckDrawableCut(this.m_Terrain.DrawableCutSelection);if(status!=PlanetCellHeightStatus.Ready){pointReady=false;tileMissing=1;}if(status==PlanetCellHeightStatus.Unavailable)reason="stream.failed";}
                ready&=pointReady;var result=new PlanetPredictionResult(cut.Drawn,cut.MissingRoots+cut.ContactIncomplete,false);
                this.m_MotionSamples.Add(new SolarMotionSampleDiagnostics(seconds,result,0,tileMissing,false,pointReady,true));
            }
            if(this.m_Terrain.DrawError!=null){ready=false;reason="stream.failed";}
            if(reason=="stream.failed"||reason=="stream.unavailable")this.MotionFailure="Progressive surface data or drawable cut is unavailable.";
            this.ReadyMotionSeconds=ready?required:0;this.MotionStatus=ready?null:reason??"stream.wait";
            if(ready)this.RecordPreparationReady();
            double now=Time.realtimeSinceStartupAsDouble;
            if(!ready||this.m_Terrain.VisibleGenerationPending)this.CancelOptionalMotionPrefetch();
            else if(now>=this.m_NextPrefetch){this.m_NextPrefetch=now+.1;double seconds=required+Math.Max(0,this.HorizonSeconds-required)/4;this.EvaluateMotionSample(body,camera,sample(seconds),seconds,false,false,out _,out _,out _,out _);}
            return this.m_MotionProgress.AdvanceRequired(dt,this.ReadyMotionSeconds);
        }
        private bool TryProgressiveGround(Double3 direction,out double height){
            height=0;if(!this.m_ContactGroundKnown||!this.m_Terrain.ContactRegionsReady)return false;
            L.Vector3 point=SolarSystemMath.Vector(direction*this.m_Definition.ReferenceRadiusMeters);
            return this.m_Terrain.TrySampleMeshHeight(in point,this.m_Definition.MaximumLevel,true,out height);
        }
    }
}
