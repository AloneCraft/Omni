using System;
using Omni.SolarSystem.Exploration;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace Omni.SolarSystem
{
    /// <summary>SolarSystem Director上の輪の表示切替と品質制御。HUDは既存UI Toolkitへ追加する。</summary>
    internal sealed class SaturnRingPresentation:MonoBehaviour
    {
        private SolarSystemDirector director;private Label label;private double bad,good;private int warm;
        internal static int BudgetQuality(int current,double seconds,ref double slow,ref double fast){
            double ms=seconds*1000;slow=ms>33.3?slow+seconds:0;fast=ms<20?fast+seconds:0;
            if(slow>2){current=Math.Min(4,current+1);slow=0;}
            if(fast>5){current=Math.Max(0,current-1);fast=0;}return current;
        }
        private void Start(){
            director=GetComponent<SolarSystemDirector>();
            SaturnRingAppearance.DebugEnabled=SolarSystemDirector.FindArgumentValue("saturn-debug=",Environment.GetCommandLineArgs(),Application.absoluteURL)=="1";
        }
        private void LateUpdate(){
            if(director==null)return;
            if(!director.InputSuppressed&&Keyboard.current?.f4Key.wasPressedThisFrame==true)SaturnRingAppearance.DebugEnabled=!SaturnRingAppearance.DebugEnabled;
            if(!director.InputSuppressed&&Keyboard.current?.f5Key.wasPressedThisFrame==true)SolarGasGiantRenderer.DiagnosticMode=(SolarGasGiantRenderer.DiagnosticMode+1)%8;
            SaturnRingAppearance.Advance(Time.unscaledDeltaTime);
            if(SaturnRingAppearance.AutomaticQuality&&warm++>120){
                SaturnRingAppearance.QualityLevel=BudgetQuality(SaturnRingAppearance.QualityLevel,Time.unscaledDeltaTime,ref bad,ref good);
            }
            var color=VolumeManager.instance.stack?.GetComponent<ColorAdjustments>();Shader.SetGlobalFloat("_SaturnDebugExposure",color?.postExposure.value??0);
            // 奥行きを見るモーションブラー(Omni.Rendering.OmniMotionBlur)。URP の Motion Blur は手前の色が縁の外へはみ出すので使わない。
            var blur=VolumeManager.instance.stack?.GetComponent<Omni.Rendering.OmniMotionBlur>();
            if(blur!=null){
                double seconds=director.CameraController.GasCinematicSeconds;
                bool guide=director.CameraController.SaturnRingTravelActive;
                float fast=guide?(float)(SolarGasCinematicPath.Ease((seconds-11)/1.2)*(1-SolarGasCinematicPath.Ease((seconds-15)/3))):0;
                blur.quality.value=SaturnRingAppearance.QualityLevel>0?MotionBlurQuality.Low:MotionBlurQuality.Medium;
                blur.intensity.value=Mathf.Lerp(.35f,.6f,fast);blur.clamp.value=Mathf.Lerp(.012f,.025f,fast);
            }
            Shader.SetGlobalFloat("_SaturnDetailStrength",SaturnRingAppearance.QualityLevel>=2?.5f:1);
            if(label==null||label.panel==null){
                var document=FindAnyObjectByType<UIDocument>();if(document!=null){
                    label=new Label();label.pickingMode=PickingMode.Ignore;label.style.position=Position.Absolute;
                    label.style.right=12;label.style.top=70;label.style.backgroundColor=new Color(0,0,0,.8f);label.style.color=Color.white;
                    label.style.fontSize=14;label.style.paddingLeft=8;label.style.paddingRight=8;document.rootVisualElement.Add(label);
                }
            }
            if(label!=null){
                label.style.display=SaturnRingAppearance.DebugEnabled?DisplayStyle.Flex:DisplayStyle.None;
                var ring=director.RingRenderer;var w=ring?.TrackedWeights??Vector4.zero;
                label.text=$"F4 通常 / 4段階\n赤橙 VG / 黄 近距離2D / 水色 GPU中距離 / 青紫 遠景\n粒ID {ring?.TrackedId}\n追跡粒の重み {w.x:F2} / {w.y:F2} / {w.z:F2} / {w.w:F2}\n直径 {ring?.TrackedDiameter:F2} m  自転 {SaturnRingAppearance.SpinDegrees(ring?.TrackedSeed??0)*SaturnRingAppearance.SpinRate:F2} °/s\n移動 {director.CameraController.LastSpeed:F1} m/s  {Time.unscaledDeltaTime*1000:F1} ms\n品質 {SaturnRingAppearance.QualityLevel}  描画候補 {director.SaturnRingSubmittedCount}\nBlur {(SaturnRingAppearance.QualityLevel>0?"Low":"Medium")} / VG {(SaturnRingAppearance.QualityLevel>=2?"1.0":"0.5")} px\n自転 ×{SaturnRingAppearance.SpinRate:F2} / 案内 ×{(director.CameraController.SaturnRingTravelActive?1:SaturnRingAppearance.MotionRate):F2}";
                var gas=director.GasRenderer;
                if(gas?.ActiveBody!=null)label.text+=$"\nガス {gas.ActiveBody} 高度 {gas.AltitudeKm:F1} km / {gas.Status}\nフラクタル体積雲 / F5 base・detail・flow・透過・光・履歴\nMode {SolarGasGiantRenderer.DiagnosticMode} / {gas.Samples} samples / GPU資源 {gas.GpuBytes/1048576f:F1} MiB";
            }
        }
        private void OnDestroy(){label?.RemoveFromHierarchy();}
    }
}
