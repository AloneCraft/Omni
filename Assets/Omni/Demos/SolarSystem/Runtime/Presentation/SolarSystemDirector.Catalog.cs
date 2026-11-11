using System;
using System.Collections.Generic;
using UnityEngine;
using Omni.Exploration;
using Omni.SolarSystem.Exploration;
using Omni.SolarSystem.Ephemeris;
using L=Omni.Logical;

namespace Omni.SolarSystem{
    /// <summary>共通catalog UIの選択専用入口と現在位置を保持する明示取消。SolarSystemの既存Directorに接続する。</summary>
    public sealed partial class SolarSystemDirector{
        /// <summary>共通catalogの検索欄に入力中だけ、通常のゲーム操作キーを受け取らない。</summary>
        private readonly HashSet<object> m_CatalogTextInputOwners=new HashSet<object>();
        public bool CatalogTextInputActive=>this.m_CatalogTextInputOwners.Count>0;
        /// <summary>検索入力の抑止をhostごとに所有し、別hostのFocusOut/Disableで解除しない。</summary>
        public void SetCatalogTextInputActive(object owner,bool active){
            if(owner==null){throw new ArgumentNullException(nameof(owner));}
            if(active){this.m_CatalogTextInputOwners.Add(owner);}else{this.m_CatalogTextInputOwners.Remove(owner);}
        }
        public bool CatalogNavigationMoving=>this.m_CatalogMinorNavigation.Moving||this.ExplorationRunning||this.m_CameraController.CurrentMode==SolarSystemCameraController.Mode.Travel||
            this.m_InjectedInput.HasValue&&this.m_InjectedInput.Value.Jump.HasValue||!double.IsNaN(this.m_LandingStart)||
            this.m_PullBackPlayback!=null&&!this.m_PullBackPlayback.Finished||
            !double.IsNaN(this.m_ApproachStart)&&UnityEngine.Time.realtimeSinceStartupAsDouble-this.m_ApproachStart<SolarSystemApproach.DurationSeconds;

        /// <summary>一覧の初回確定。現在の位置・姿勢・FOVを保持して全体表示へ移動する。</summary>
        public void BeginCatalogFrame(Omni.SolarSystem.Ephemeris.SolarBody body){
            this.ClearPresetView(preserveFov:true);this.m_InjectedInput=null;
            if(this.CompareActive){this.EndCompare();}
            this.Select(body);this.m_Lighting.ForcedTarget=body;
            this.m_CameraController.TravelTo(body,SolarSystemCameraController.ArrivalOffset(body,this),this);
        }

        /// <summary>着陸できない対象は推定地形や雲頂の外で停止する。恒星は2Rの安全な近景とし、着陸と区別する。</summary>
        public void BeginCatalogCloseView(Omni.SolarSystem.Ephemeris.SolarBody body){
            this.ClearPresetView(preserveFov:true);this.m_InjectedInput=null;
            if(this.CompareActive){this.EndCompare();}
            this.Select(body);this.m_Lighting.ForcedTarget=body;
            var outward=SolarSystemMath.Difference(this.m_CameraController.Position,this.Position(body)).Normalized;
            if(!(outward.Length>0)){outward=new Double3(0,0,-1);}
            double radius=this.Radius(body);
            double distance=body==Omni.SolarSystem.Ephemeris.SolarBody.Sun?radius*2:radius+Math.Max(10000,radius*.02);
            if(body==Omni.SolarSystem.Ephemeris.SolarBody.Saturn){
                // 環寸法はSceneBuilderが土星本体へ設定した派生manifest由来の値を読む。
                Renderer renderer=this.m_Bodies[(int)body].GetComponentInChildren<Renderer>();
                Material material=renderer!=null?renderer.sharedMaterial:null;
                if(material==null||!material.HasProperty("_SolarRing")){throw new InvalidOperationException("土星の環寸法がありません。");}
                Vector4 ring=material.GetVector("_SolarRing");
                if(!(ring.x>1&&ring.y>ring.x&&ring.y<3)){throw new InvalidOperationException("土星の環寸法が不正です。");}
                this.m_CameraController.TravelViaSaturnRing(radius*((double)ring.x+ring.y)*.5,this);
                return;
            }
            this.m_CameraController.TravelTo(body,outward*distance,this,8);
        }

        private readonly SolarMinorNavigation m_CatalogMinorNavigation=new SolarMinorNavigation();
        private SolarExplorationCatalog m_CatalogMinorCatalog;
        private ExplorationTarget m_CatalogMinorTarget;
        private Quaternion m_CatalogMinorStartRotation;
        // 小天体への移動の再生(Logical Timeline)。移動中だけ。中心は今のフレームの暦で解いた値。
        private SolarSpacePathPlayback m_CatalogMinorPlayback;
        private L.Vector3 m_CatalogMinorCenter;
        /// <summary>8惑星ツアーだけの状態。単体探索とは区別する。</summary>
        public bool ExplorationTourRunning=>this.ExplorationRunning&&this.m_ExplorationPlan!=null&&this.m_ExplorationPlan.Length==ExplorationPlanets.Length;
        public bool CatalogMinorNavigationActive=>this.m_CatalogMinorNavigation.Active;
        public int CatalogMinorNavigationRow=>this.m_CatalogMinorNavigation.Active?this.m_CatalogMinorNavigation.Row:-1;
        public string CatalogMinorNavigationFailure{get;private set;}
        private void CancelCatalogMinorNavigation(){this.m_CatalogMinorNavigation.Cancel();this.m_CatalogMinorCatalog=null;this.m_CatalogMinorTarget=null;this.ReleaseCatalogMinorPlayback();}
        private void ReleaseCatalogMinorPlayback(){this.m_CatalogMinorPlayback?.Release();this.m_CatalogMinorPlayback=null;}

        /// <summary>選択は能力を照合するだけ。既存点描画と同じSMB1 rowが使えるときだけ明示移動を許す。</summary>
        public bool CanNavigateCatalogMinor(SolarExplorationCatalog catalog,ExplorationTarget target){
            if(!Application.isPlaying||!this.Started||!SolarMinorPositionResolver.MatchesRenderedTable(catalog,target,this.MinorBodies?.Table)){return false;}
            return SolarMinorPositionResolver.TryPosition(catalog,target,this.m_Clock.TtSeconds,this.Position,out _);
        }

        /// <summary>SolarSystem HUD の明示 Frame/Approach。現在cameraを開始点にし、未知の位置やLandは成功にしない。</summary>
        public bool BeginCatalogMinorNavigation(SolarExplorationCatalog catalog,ExplorationTarget target,ExplorationAction action){
            if(action!=ExplorationAction.Frame&&action!=ExplorationAction.Approach||!this.CanNavigateCatalogMinor(catalog,target)){return false;}
            this.ClearPresetView(preserveFov:true);this.m_InjectedInput=null;
            if(this.CompareActive){this.EndCompare();}
            if(!SolarMinorPositionResolver.TryPosition(catalog,target,this.m_Clock.TtSeconds,this.Position,out var center)){return false;}
            this.Select(null);this.MinorBodies.Selected=target.MinorRow;
            this.m_CatalogMinorStartRotation=this.m_CameraController.Rotation;
            this.m_CatalogMinorCatalog=catalog;this.m_CatalogMinorTarget=target;this.CatalogMinorNavigationFailure=null;
            this.m_Tour?.Update(UnityEngine.Time.realtimeSinceStartupAsDouble,true);
            if(!this.m_CatalogMinorNavigation.Begin(target,action,this.m_CameraController.Position,center)){return false;}
            this.ReleaseCatalogMinorPlayback();
            this.m_CatalogMinorPlayback=new SolarSpacePathPlayback(CatalogMinorClipId,this.m_CatalogMinorNavigation.Duration,this.PathDirector,this);
            return true;
        }

        /// <summary>描画中の選択小天体を現在位置から周回する。初回選択や移動途中でも再配置しない。</summary>
        public bool BeginCatalogMinorOrbit(SolarExplorationCatalog catalog,ExplorationTarget target){
            if(this.m_CatalogMinorNavigation.Active&&this.m_CatalogMinorTarget?.Id==target?.Id){this.m_CatalogMinorNavigation.InterruptTravel();return true;}
            if(!this.BeginCatalogMinorNavigation(catalog,target,ExplorationAction.Approach)){return false;}
            this.m_CatalogMinorNavigation.InterruptTravel();return true;
        }

        /// <summary>確定した小天体の平均昼面を表示露出の基準にする。太陽光と反射率は描画と同じ正本から読む。</summary>
        public bool TryCatalogMinorExposure(out float ev){
            ev=0;
            if(this.SelectedBody.HasValue||this.MinorBodies==null||!this.MinorBodies.TrySelectedPosition(out var center)){return false;}
            double distance=SolarSystemMath.Difference(center,this.Position(SolarBody.Sun)).Length;
            double albedo=this.MinorBodies.Table[this.MinorBodies.Selected].Albedo;
            double intensity=SolarSystemLighting.IntensityFor(distance,this.m_Lighting.IntensityAt1Au,this.m_Lighting.ExposureCompensation);
            if(!double.IsFinite(intensity)||!(intensity>0)||!double.IsFinite(albedo)||albedo<0||albedo>1){return false;}
            // 平均昼面を基準にし、夜面や食を物理照明の変更で明るくしない。
            ev=SolarSystemExposure.EvFor((float)intensity,(float)albedo,1);return true;
        }

        private bool UpdateCatalogMinorNavigation(SolarSystemInputSnapshot input,double seconds){
            if(!this.m_CatalogMinorNavigation.Active){return false;}
            if(!SolarMinorPositionResolver.MatchesRenderedTable(this.m_CatalogMinorCatalog,this.m_CatalogMinorTarget,this.MinorBodies?.Table)||
                !SolarMinorPositionResolver.TryPosition(this.m_CatalogMinorCatalog,this.m_CatalogMinorTarget,this.m_Clock.TtSeconds,this.Position,out var center)){
                this.CatalogMinorNavigationFailure="Minor position or rendered orbit table unavailable";this.CancelCatalogMinorNavigation();
                this.m_CameraController.Place(this.m_CameraController.Position,this.m_CameraController.Rotation);return true;
            }
            if(this.m_CatalogMinorNavigation.Moving&&this.m_CatalogMinorPlayback!=null){
                // 移動中は Logical Timeline の時刻で進める(受け手が同じ式 SolarMinorNavigation.Update を呼ぶ)。周回・ズームは着いた後だけ。
                this.m_CatalogMinorCenter=center;
                this.m_CatalogMinorPlayback.Advance(seconds);this.m_CatalogMinorPlayback.Present();
            }else{
                this.ReleaseCatalogMinorPlayback();
                this.m_CatalogMinorNavigation.Update(center,seconds,input.OrbitDelta.x,input.OrbitDelta.y,input.Scroll);
            }
            this.m_CameraController.Place(this.m_CatalogMinorNavigation.Position,this.m_CameraController.Rotation);
            this.m_CameraController.AimAlong(-this.m_CatalogMinorNavigation.Offset);
            if(this.m_CatalogMinorNavigation.Moving){this.m_CameraController.SetRotation(Quaternion.Slerp(this.m_CatalogMinorStartRotation,this.m_CameraController.Rotation,(float)this.m_CatalogMinorNavigation.LookProgress));}
            return true;
        }

        /// <summary>小天体の情報選択だけを変える。Scene/Camera/時刻/追従先は変えない。</summary>
        public bool SelectMinorBodyOnly(string name){
            if(this.MinorBodies==null){return false;}int row=this.MinorBodies.Find(name);if(row<0){return false;}
            this.Select(null);this.MinorBodies.Selected=row;return true;
        }

        /// <summary>現在のLogical位置と姿勢を保持し、自動移動だけを取り消す。</summary>
        public void CancelCatalogNavigation(){
            if(!Application.isPlaying||!this.Started){return;}
            this.CancelCatalogMinorNavigation();
            this.StopExploration();this.m_InjectedInput=null;
            this.m_TrackTarget=null;this.m_Lighting.ForcedTarget=null;
            this.EndPullBack();this.m_ApproachStart=double.NaN;this.EndLanding();
            // Place は Quaternion を再正規化するため、取消では保存済み姿勢を raw のまま Free へ移す。
            var state=this.m_CameraController.Save();
            this.m_CameraController.Restore(new SolarSystemCameraController.State(SolarSystemCameraController.Mode.Free,state.Target,state.Offset,state.Position,state.Rotation,state.SpeedFactor));
            this.m_Tour?.Update(UnityEngine.Time.realtimeSinceStartupAsDouble,true);
        }
    }
}
