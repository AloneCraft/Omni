using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using VirtualGeometry.World;
using L=Omni.Logical;
namespace Omni.SolarSystem.Surface{
    public sealed partial class SolarSurfaceController:ISolarSurfaceMotionContact{
        public bool ProgressiveExplorationEnabled{get;set;}
        private static readonly PlanetCellKey[] ProgressiveRoots={PlanetCellKey.Root(0),PlanetCellKey.Root(1),PlanetCellKey.Root(2),PlanetCellKey.Root(3),PlanetCellKey.Root(4),PlanetCellKey.Root(5)};
        private SolarSurfaceDefinition m_ContactDefinition;private Double3 m_ContactDirection;
        private bool m_ContactGroundKnown,m_SavedContactPrefetch;private List<PlanetContactRegion> m_SavedContacts;
        private SolarBody? m_PathContactBody;private Double3 m_PathContactDirection;
        private void ReleaseProgressiveContact(){
            if(this.m_ContactDefinition==null)return;
            if(this.m_Terrain!=null)this.m_Terrain.SetContactRegions(this.m_SavedContacts,this.m_SavedContactPrefetch);
            this.m_ContactDefinition=null;this.m_SavedContacts=null;this.m_ContactGroundKnown=false;
        }
        /// <summary>経路の到着地点(天体固定の方向)の足元を、最大の細かさで保護する。着陸の最後の数mが粗いメッシュの内側に入らないようにする。</summary>
        public void SetMotionContact(SolarBody body,Double3 localDirection){
            if(!(localDirection.Length>0)||!localDirection.IsFinite)throw new ArgumentOutOfRangeException(nameof(localDirection));
            this.m_PathContactBody=body;this.m_PathContactDirection=localDirection.Normalized;
        }
        private void ClearPathContact(){this.m_PathContactBody=null;}
        /// <summary>自動探索は開始時の真下を足元にする。</summary>
        private void EnsureProgressiveContact(SolarBody body,in SolarMotionPose pose){
            if(this.m_ContactDefinition!=this.m_Definition){
                Double3 local=this.m_Director.BodyToWorld(body).Transposed*SolarSystemMath.Difference(pose.Position,this.m_Director.Position(body));
                this.EnsureContact(local.Normalized);
            }else this.EnsureContact(this.m_ContactDirection);
        }
        private void EnsureContact(Double3 direction){
            bool changed=this.m_ContactDefinition!=this.m_Definition||(direction-this.m_ContactDirection).Length>1e-12;
            if(changed){this.ReleaseProgressiveContact();this.m_ContactDefinition=this.m_Definition;this.m_ContactDirection=direction;this.m_SavedContacts=new List<PlanetContactRegion>(this.m_Terrain.ContactRegions);this.m_SavedContactPrefetch=this.m_Terrain.ContactPrefetchEnabled;}
            if(!changed&&this.m_ContactGroundKnown)return;
            double height=this.m_Heights.SampleHeightMeters(direction.X,direction.Y,direction.Z,.05);
            bool known=double.IsFinite(height);if(!changed&&!known)return;
            this.m_ContactGroundKnown=known;double ground=this.m_Definition.ReferenceRadiusMeters+(known?height:this.m_Definition.HeightMaximumMeters);
            L.Vector3 point=SolarSystemMath.Vector(direction*ground);var contacts=new List<PlanetContactRegion>(this.m_SavedContacts){new PlanetContactRegion(in point,.001f,this.m_Definition.MaximumLevel)};
            this.m_Terrain.SetContactRegions(contacts,true);
        }
        private double AdvanceProgressiveMotion(SolarBody body,Camera camera,double dt,Func<double,SolarMotionPose> sample){
            var current=sample(0);this.EnsureProgressiveContact(body,in current);
            // 自動探索は同じ天体固定方向上の単調な径方向移動。全rootと足元があれば区間途中も覆える。
            bool ready=this.m_ContactGroundKnown&&this.m_Terrain.ContactRegionsReady;
            return this.AdvanceCoarseMotion(body,camera,dt,sample,ready,2);
        }
        /// <summary>
        /// 着陸・旅行の経路。横へ回り込む区間もあるので、区間の両端と中間点で、生成済みの葉または祖先が視野を覆うかを確かめる。
        /// 到着地点の足元が登録されていれば、それが揃うまで待つ。
        /// </summary>
        private double AdvancePathMotion(SolarBody body,Camera camera,double dt,Func<double,SolarMotionPose> sample){
            bool ready=true;
            if(this.m_PathContactBody==body){this.EnsureContact(this.m_PathContactDirection);ready=this.m_ContactGroundKnown&&this.m_Terrain.ContactRegionsReady;}
            return this.AdvanceCoarseMotion(body,camera,dt,sample,ready,3);
        }
        /// <summary>
        /// 手動操作。区間の両端と中間点で、生成済みの葉または祖先が視野を覆うか(経路と同じ)に加えて、
        /// 区間の始点と終点のカメラが、足元に今描いているメッシュ(粗い祖先を含む)より上にあるかを確かめる。
        /// 粗いメッシュがカメラより高い間だけ待ち、細かいセルが届いて下がれば進む(上へ離れる操作は AdvanceMotion が先に許可する)。
        /// </summary>
        private double AdvanceManualMotion(SolarBody body,Camera camera,double dt,Func<double,SolarMotionPose> sample){
            this.ClearPathContact();
            return this.AdvanceCoarseMotion(body,camera,dt,sample,true,3,body);
        }
        /// <summary>手動操作で、カメラと足元の描画中のメッシュとの間に残す距離(m)。</summary>
        public const double ManualMeshClearanceMeters=.25;
        /// <summary>
        /// 直前の <see cref="PlanetLayerSource.ProbeDrawableCut"/> の選択のうち、足元(カメラの真下)を覆うセルの三角形の高さより、
        /// カメラが <see cref="ManualMeshClearanceMeters"/> 以上高いか。足元を覆うセルが無い・高さが読めないときは false。
        /// </summary>
        private bool AboveDrawnGround(SolarBody body,in SolarMotionPose pose){
            Double3 local=this.m_Director.BodyToWorld(body).Transposed*SolarSystemMath.Difference(pose.Position,this.m_Director.Position(body));
            double distance=local.Length;
            if(!(distance>0)||!double.IsFinite(distance))return false;
            Double3 direction=local*(1/distance);
            var selection=this.m_Terrain.DrawableCutSelection;
            for(int i=0;i<selection.Count;i++){
                var key=selection[i];
                if(!PlanetCellLocator.KeyAt(direction.X,direction.Y,direction.Z,key.Level).Equals(key))continue;
                L.Vector3 point=SolarSystemMath.Vector(direction*this.m_Definition.ReferenceRadiusMeters);
                if(!this.m_Terrain.TrySampleMeshHeight(in point,key.Level,true,out double height))return false;
                return distance>=this.m_Definition.ReferenceRadiusMeters+height+ManualMeshClearanceMeters;
            }
            return false;
        }
        private double AdvanceCoarseMotion(SolarBody body,Camera camera,double dt,Func<double,SolarMotionPose> sample,bool ready,int points,SolarBody? clearanceBody=null){
            this.m_Terrain.CancelRequiredPrediction();this.m_Connector?.Tiles?.CancelRequiredPrediction();this.m_WaitReservationGeneration=-1;this.m_RequiredWindow.Reset();
            double required=dt;string reason=null;
            var color=this.m_Connector?.Tiles;if(color!=null){var rootStatus=color.CheckDrawableCut(ProgressiveRoots);ready&=rootStatus==PlanetCellHeightStatus.Ready;if(rootStatus==PlanetCellHeightStatus.Unavailable)reason="stream.failed";}
            for(int i=0;i<points;i++){
                double seconds=required*i/(points-1);var pose=sample(seconds);
                if(!this.TryPredictionView(body,in pose,camera,out var view,out double pixels)){ready=false;reason="stream.unavailable";break;}
                if(i==0){this.SourcePixelMagnification=pixels;this.RequiredDetailStage=SolarSurfaceDetail.Stage(pixels);}
                var cut=this.m_Terrain.ProbeDrawableCut(in view,camera);bool pointReady=cut.Ready;int tileMissing=0;
                var tiles=this.m_Connector?.Tiles;if(tiles!=null){var status=tiles.CheckDrawableCut(this.m_Terrain.DrawableCutSelection);if(status!=PlanetCellHeightStatus.Ready){pointReady=false;tileMissing=1;}if(status==PlanetCellHeightStatus.Unavailable)reason="stream.failed";}
                // 手動: 始点と終点で、足元の描画中のメッシュより上にいるか(粗い祖先の内側へ入らない)。
                if(clearanceBody.HasValue&&(i==0||i==points-1)&&!this.AboveDrawnGround(clearanceBody.Value,in pose))pointReady=false;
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
