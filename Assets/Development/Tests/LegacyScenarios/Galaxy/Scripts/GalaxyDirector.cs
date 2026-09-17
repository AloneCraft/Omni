using System;
using Omni.Core;
using Omni.Diagnostics;
using Unity.Mathematics;
using UnityEngine;

namespace Omni.Galaxy{
    /// <summary>
    /// Galaxyデモの進行を司ります。Play開始で自動再生し、ショット定義に従って
    /// カメラ・キャプション・効果音・自転を駆動します。
    /// <para>
    /// 設計の要点は「<see cref="Evaluate"/> を時刻の純関数にする」ことです。
    /// 内部状態から次の位置を積分するのではなく、渡された時刻だけからその瞬間の絵を
    /// 決定します。これにより (1) Recorderのフレーム固定下でも完全に決定的、
    /// (2) 検証時に任意の時刻へ一瞬でシークしてスクリーンショットが撮れる、
    /// (3) 数学部分をEditModeテストで単体検証できる、の3つが同時に成立します。
    /// </para>
    /// <para>
    /// カメラのTransformへ書くのはこのコンポーネントだけです（LogicalTransformは
    /// 「書き手はひとり」を不変条件にしており、複数から書くとエラー検出されます）。
    /// </para>
    /// シーン: Assets/Development/Tests/LegacyScenarios/Galaxy/Galaxy.unity の "Galaxy Director" に付きます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GalaxyDirector:MonoBehaviour{
        /// <summary>カメラが天体表面へめり込まないための最小距離（半径の倍数）。</summary>
        /// <remarks>
        /// Radial系シェーダーは背面カリングするため、カメラがメッシュ内部へ入ると
        /// 画面が真っ黒になります。1.15はDemoの既存ツアーが使っている実績値です。
        /// </remarks>
        private static readonly Omni.Logical.Scalar MinimumDistanceRadii=FromFloatOrThrow(1.15f);

        [SerializeField]private GalaxyShowDefinition m_Show;
        [SerializeField]private Camera m_Camera;
        [SerializeField][global::UnityEngine.Serialization.FormerlySerializedAs("m_CameraLogicalTransform")]
private Omni.Logical.Transform m_CameraTransform;
        [SerializeField]private GalaxyCaptionController m_Caption;
        [SerializeField]private GalaxyAudioController m_Audio;
        [SerializeField]private GalaxyBodyRegistry m_Bodies;
        [SerializeField]private Light m_KeyLight;
        [SerializeField]private bool m_PlayOnEnable=true;
        [SerializeField]private bool m_Loop;

        /// <summary>キーライトをカメラから右へ振る角度（度）。三日月ではなく立体感のある陰影にします。</summary>
        [SerializeField]private float m_KeyLightYawOffset=35.0f;

        /// <summary>キーライトをカメラから上へ振る角度（度）。</summary>
        [SerializeField]private float m_KeyLightPitchOffset=18.0f;

        private double m_Time;
        private bool m_Playing;
        private bool m_RuntimeInputOverride;
        private int m_LastShotIndex=-1;
        private bool m_SuppressSound;
        private GalaxyLogDistanceCurve m_DistanceCurve;

        /// <summary>現在の再生時刻（秒）。</summary>
        public double CurrentTime{
            get{
                return this.m_Time;
            }
        }

        /// <summary>再生中のショー定義。</summary>
        public GalaxyShowDefinition Show{
            get{
                return this.m_Show;
            }
        }

        /// <summary>デモ全体の尺（秒）。ショー未設定なら0です。</summary>
        public double TotalDurationSeconds{
            get{
                if(this.m_Show==null){
                    return 0.0;
                }

                return this.m_Show.TotalDurationSeconds;
            }
        }

        /// <summary>
        /// シーン生成時に依存を配線します。GalaxySceneBuilderから呼びます。
        /// </summary>
        /// <param name="show">再生するショー定義。</param>
        /// <param name="camera">駆動対象のカメラ。</param>
        /// <param name="cameraTransform">カメラのLogicalTransform（論理座標の書き込み先）。</param>
        /// <param name="caption">キャプション表示。nullでも動きます。</param>
        /// <param name="audio">音の再生。nullでも動きます。</param>
        /// <param name="bodies">天体の実体を引くレジストリ。</param>
        /// <param name="keyLight">主光源。カメラに追従させて、どの構図でも陰影が出るようにします。</param>
        public void Configure(GalaxyShowDefinition show,Camera camera,Omni.Logical.Transform cameraTransform,GalaxyCaptionController caption,GalaxyAudioController audio,GalaxyBodyRegistry bodies,Light keyLight){
            this.m_Show=show;
            this.m_Camera=camera;
            this.m_CameraTransform=cameraTransform;
            this.m_Caption=caption;
            this.m_Audio=audio;
            this.m_Bodies=bodies;
            this.m_KeyLight=keyLight;
            this.m_DistanceCurve=default;
        }

        /// <summary>再生するショーを差し替えます。プリセット切替（Short/Standard/Long）に使います。</summary>
        /// <param name="show">新しいショー定義。</param>
        public void SetShow(GalaxyShowDefinition show){
            this.m_Show=show;
            this.m_LastShotIndex=-1;
            this.m_DistanceCurve=default;
            if(this.m_Caption!=null){
                this.m_Caption.PrewarmForShow(show);
            }
        }

        /// <summary>
        /// 通常のショーによるカメラ書き込みを止め、共通Runtime入力へカメラ所有権を
        /// 一時的に渡しているかを返します。
        /// </summary>
        public bool IsRuntimeInputOverride{
            get{
                return this.m_RuntimeInputOverride;
            }
        }

        private void OnEnable(){
            this.m_LastShotIndex=-1;
            this.m_DistanceCurve=default;
            if(this.m_PlayOnEnable){
                this.Play();
            }
        }

        /// <summary>先頭から再生します。</summary>
        public void Play(){
            this.m_Time=0.0;
            this.m_Playing=true;
            this.m_RuntimeInputOverride=false;
            this.m_LastShotIndex=-1;
            if(this.m_Caption!=null){
                this.m_Caption.PrewarmForShow(this.m_Show);
            }
            if(this.m_Audio!=null&&this.m_Show!=null){
                this.m_Audio.PlayMusic(this.m_Show.BackgroundMusic,this.m_Show.MusicVolume);
            }

            this.Evaluate(0.0);
        }

        /// <summary>
        /// 共通Runtime入力がカメラを操作する間だけ、ショーのカメラ書き込みを抑制します。
        /// 天体の有効島、自転、Caption、音の進行は継続するため、入力受入で使っても
        /// 通常のShow状態と描画対象の契約は失われません。
        /// </summary>
        /// <param name="enabled">trueならRuntime入力へカメラ所有権を渡します。</param>
        public void SetRuntimeInputOverride(bool enabled){
            this.m_RuntimeInputOverride=enabled;
        }

        /// <summary>
        /// 指定時刻へシークして1フレーム分の絵を確定させます。検証・録画準備で使います。
        /// 効果音は鳴らしません（シークは音のタイミングとは無関係のため）。
        /// </summary>
        /// <param name="timeSeconds">シーク先の時刻（秒）。</param>
        public void SeekAndEvaluate(double timeSeconds){
            this.m_SuppressSound=true;
            this.m_Time=timeSeconds;
            this.m_LastShotIndex=-1;
            this.Evaluate(timeSeconds);
            this.m_SuppressSound=false;
        }

        /// <summary>
        /// 検証撮影中だけ通常再生を停止し、指定時刻の状態をフレーム間で固定します。
        /// settle待ちの間にUpdateがShot境界を跨ぎ、Camera・Caption・Radial Snapshotが
        /// 別時刻になることを防ぐ内部入口です。通常の再生APIには影響しません。
        /// </summary>
        internal void SeekAndEvaluateForCapture(double timeSeconds){
            this.m_Playing=false;
            this.SeekAndEvaluate(timeSeconds);
        }

        private void Update(){
            if(!this.m_Playing){
                return;
            }

            this.m_Time+=Time.deltaTime;
            double total=this.TotalDurationSeconds;
            if(total>0.0&&this.m_Time>=total){
                if(this.m_Loop){
                    this.m_Time=0.0;
                    this.m_LastShotIndex=-1;
                }else{
                    this.m_Time=total;
                    this.m_Playing=false;
                }
            }

            using(OmniPerformanceMarkers.GalaxyDirector.Auto()){
                this.Evaluate(this.m_Time);
            }
        }

        /// <summary>
        /// 指定時刻の状態（カメラ姿勢・キャプション・自転）を確定させます。
        /// 副作用は「その時刻の絵を作る」ことだけで、時刻自体は進めません。
        /// </summary>
        /// <param name="timeSeconds">評価する時刻（秒）。</param>
        public void Evaluate(double timeSeconds){
            if(this.m_Show==null||this.m_Bodies==null){
                return;
            }

            if(!this.m_Show.TryResolveShot(timeSeconds,out int shotIndex,out double elapsedInShot,out float normalized)){
                return;
            }

            GalaxyShot shot=this.m_Show.Shots[shotIndex];

            // カメラを置く前に対象の島を有効化します。他の島は無効になるので、
            // 背景に別の比較セットが映り込むことがありません。
            this.m_Bodies.SetActiveIsland(shot.TargetIsland);
            if(!this.m_RuntimeInputOverride){
                this.ApplyCamera(in shot,normalized);
            }
            this.m_Bodies.ApplySpin(timeSeconds);

            if(this.m_Caption!=null){
                float alpha=GalaxyMath.FadeAlpha(elapsedInShot,shot.DurationSeconds,shot.CaptionFadeIn,shot.CaptionFadeOut);
                this.m_Caption.Apply(in shot,alpha);
            }

            if(shotIndex!=this.m_LastShotIndex){
                this.m_LastShotIndex=shotIndex;
                if(this.m_Audio!=null&&!this.m_SuppressSound){
                    this.m_Audio.FireCue(shot.SoundCue);
                }
            }

            if(this.m_Audio!=null&&!this.m_SuppressSound){
                this.m_Audio.UpdateMusicFade(timeSeconds,this.TotalDurationSeconds,this.m_Show.MusicFadeOutSeconds);
            }
        }

        /// <summary>
        /// ショット定義と経過比率から、カメラの論理位置・回転・画角を決めます。
        /// </summary>
        private void ApplyCamera(in GalaxyShot shot,float normalized){
            using(OmniPerformanceMarkers.GalaxyDirectorApplyCamera.Auto()){
                if(this.m_CameraTransform==null){
                    return;
                }

                Omni.Logical.Position3 targetPosition;
                GalaxyBodyInfo info;
                using(OmniPerformanceMarkers.GalaxyDirectorApplyCameraResolveTarget.Auto()){
                    if(!this.m_Bodies.TryGetBodyWorldPosition(shot.TargetIsland,shot.TargetBody,out targetPosition,out info)){
                        return;
                    }
                }

                float eased;
                float fieldOfView;
                Omni.Logical.Position3 cameraPosition;
                Omni.Logical.Vector3 direction;
                using(OmniPerformanceMarkers.GalaxyDirectorApplyCameraBuildPose.Auto()){
                    eased=shot.ApplyEase(normalized);
                    fieldOfView=Mathf.Lerp(
                        shot.StartFieldOfView,shot.EndFieldOfView,eased);
                    Omni.Logical.Scalar startRadii=Max(shot.StartDistanceRadii,MinimumDistanceRadii);
                    Omni.Logical.Scalar endRadii=Max(shot.EndDistanceRadii,MinimumDistanceRadii);
                    if(!Omni.Logical.Scalar.TryMultiply(info.RadiusMeters,startRadii,out Omni.Logical.Scalar startDistance)||
                        !Omni.Logical.Scalar.TryMultiply(info.RadiusMeters,endRadii,out Omni.Logical.Scalar endDistance)){
                        return;
                    }

                    if(!this.m_DistanceCurve.Matches(startDistance,endDistance)){
                        if(!GalaxyLogDistanceCurve.TryCreate(
                            startDistance,endDistance,out GalaxyLogDistanceCurve rebuiltCurve)){
                            return;
                        }

                        this.m_DistanceCurve=rebuiltCurve;
                    }

                    if(!this.m_DistanceCurve.TryEvaluate(eased,out Omni.Logical.Scalar distance)){
                        return;
                    }

                    float yaw=GalaxyMath.LerpAngleDegrees(shot.StartYawDegrees,shot.EndYawDegrees,eased);
                    float pitch=Mathf.Lerp(shot.StartPitchDegrees,shot.EndPitchDegrees,eased);
                    if(!GalaxyMath.TryDirectionFromYawPitch(yaw,pitch,out direction)){
                        return;
                    }

                    if(!shot.TryEvaluateLookOffset(
                            startDistance,endDistance,distance,
                            out Omni.Logical.Vector3 lookOffsetRadii)||
                        !shot.TryFitTargetDistanceForAspect(
                            info.RadiusMeters,
                            lookOffsetRadii,
                            direction,
                            distance,
                            fieldOfView,
                            ResolveCameraAspect(this.m_Camera),
                            out Omni.Logical.Scalar aspectFittedDistance)||
                        !Omni.Logical.Vector3.TryScale(
                            lookOffsetRadii,info.RadiusMeters,
                            out Omni.Logical.Vector3 lookOffset)||
                        !Omni.Logical.Position3.TryAdd(targetPosition,lookOffset,out Omni.Logical.Position3 lookAt)||
                        !Omni.Logical.Vector3.TryScale(
                            direction,aspectFittedDistance,
                            out Omni.Logical.Vector3 cameraOffset)||
                        !Omni.Logical.Position3.TryAdd(lookAt,cameraOffset,out cameraPosition)){
                        return;
                    }
                }

                using(OmniPerformanceMarkers.GalaxyDirectorApplyCameraSyncTransform.Auto()){
                    this.m_CameraTransform.LocalPosition=cameraPosition.Value;
                    if(!direction.TryToFloat3(out float3 unityDirectionFloat)){
                        return;
                    }

                    Vector3 unityDirection=new Vector3(
                        unityDirectionFloat.x,
                        unityDirectionFloat.y,
                        unityDirectionFloat.z);
                    if(unityDirection.sqrMagnitude>1e-12f){
                        Quaternion unityRotation=Quaternion.LookRotation(
                            -unityDirection,Vector3.up);
                        if(Omni.Logical.Quaternion.TryFromFloat4(
                            unityRotation.x,unityRotation.y,
                            unityRotation.z,unityRotation.w,
                            out Omni.Logical.Quaternion logicalRotation)){
                            this.m_CameraTransform.LocalRotation=logicalRotation;
                        }
                    }

                    this.m_CameraTransform.SyncUnityTransform();
                    if(this.m_Camera!=null){
                        this.m_Camera.fieldOfView=fieldOfView;
                    }
                }

                using(OmniPerformanceMarkers.GalaxyDirectorApplyCameraApplyKeyLight.Auto()){
                    this.ApplyKeyLight();
                }
            }
        }
        private static Omni.Logical.Scalar Max(in Omni.Logical.Scalar left,in Omni.Logical.Scalar right){
            return left>=right?left:right;
        }

        /// <summary>
        /// 現在の描画先に対応するCamera aspectを返します。Game Viewを縦長へDockした場合や
        /// 検証用RenderTextureでも、Project既定の16:9を仮定せず実画素寸法を使います。
        /// </summary>
        private static float ResolveCameraAspect(Camera camera){
            const float fallbackAspect=16.0f/9.0f;
            if(camera==null){
                return fallbackAspect;
            }

            int pixelWidth=camera.pixelWidth;
            int pixelHeight=camera.pixelHeight;
            if(pixelWidth>0&&pixelHeight>0){
                float pixelAspect=(float)pixelWidth/pixelHeight;
                if(float.IsFinite(pixelAspect)&&pixelAspect>0.0f){
                    return pixelAspect;
                }
            }

            float configuredAspect=camera.aspect;
            return float.IsFinite(configuredAspect)&&configuredAspect>0.0f
                ? configuredAspect
                : fallbackAspect;
        }

        private static Omni.Logical.Scalar FromFloatOrThrow(float value){
            if(!Omni.Logical.Scalar.TryFromFloat(value,out Omni.Logical.Scalar result)){
                throw new InvalidOperationException("Galaxy Directorの無次元距離をLogical値へ変換できません。");
            }

            return result;
        }
        /// <summary>
        /// 主光源をカメラの向きから決めます。
        /// <para>
        /// 天体は互いに何千万kmも離れているため、光源を空間に固定すると
        /// 「カメラが回り込んだ結果、真っ暗な面しか見えない」カットが簡単に生まれます。
        /// カメラから一定の角度だけずらした向きに光を置くことで、どの構図でも
        /// 手前側が照らされ、輪郭を作る陰影が必ず出ます。
        /// </para>
        /// </summary>
        private void ApplyKeyLight(){
            if(this.m_KeyLight==null||this.m_CameraTransform==null){
                return;
            }

            if(!this.m_CameraTransform.TryGetWorldTrs(out Omni.Logical.Position3 _,out Omni.Logical.Quaternion logicalCameraRotation,out Omni.Logical.Vector3 _)||
                !logicalCameraRotation.TryToFloat4(out float x,out float y,out float z,out float w)){
                return;
            }

            Quaternion cameraRotation=new Quaternion(x,y,z,w);
            Quaternion offset=Quaternion.Euler(this.m_KeyLightPitchOffset,this.m_KeyLightYawOffset,0.0f);
            this.m_KeyLight.transform.rotation=cameraRotation*offset;
        }
    }
}
