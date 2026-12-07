using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using CopyDepthPass=UnityEngine.Rendering.Universal.Internal.CopyDepthPass;

namespace Omni.Asteria{
    /// <summary>
    /// 夜の通りの線光源の深度の門（DevelopmentDocs/Plans/AsteriaNightStreet.md「線光源の深度の門」、Shaders/Common/AsteriaStreetDepthGate.hlsl）。
    /// AsteriaStructure の ForwardLit は SV_Depth を書くので early-Z が効かず、Depth Priming の後でも隠れる fragment が線光源のループを回してから ZTest Equal で捨てられる。
    /// 共有の URP Renderer 資産は変えず、通りが置かれているとき、Game のカメラの描画の開始時にそのカメラの Renderer へだけパスを足す（AsteriaStreetSsr と同じ）。
    /// パスは深度の前段の後（AfterRenderingPrePasses）に activeDepthTexture を R32 の浮動小数の画像へ正確に写し（URP の CopyDepthPass。LOAD で画素ごと）、
    /// global の _AsteriaStreetGateDepth に結び、このカメラの命令の中で _AsteriaStreetGate.x を立てる。不透明の描画の後（AfterRenderingOpaques）に 0 へ戻す。
    /// 使えない条件（<see cref="UnavailableReason"/>）では何も足さない（Fail Closed = 全部を計算する、門の無い結果）: Depth Priming が無い（WebGPU・WebGL・MSAA など。
    /// 前段の後の深度が全部そろっていない）、深度が浮動小数でない（写した値が量子化されて、見える fragment の深度と等しくならない）、MSAA、深度が back buffer、R32 の画像を描けない。
    /// </summary>
    public sealed class AsteriaStreetDepthGate{
        /// <summary>門の動作（Shader の _AsteriaStreetGate.x と同じ番号）。</summary>
        public enum GateMode{
            /// <summary>使わない（全部を計算する。門の前と同じ）。</summary>
            Off=0,
            /// <summary>前段の深度より奥の fragment の線光源を飛ばす（既定。見た目は変わらない）。</summary>
            On=1,
            /// <summary>計測専用: 見える fragment の線光源を飛ばし、隠れる fragment だけ計算する（隠れる面の費用の切り分け。見た目は壊れる）。</summary>
            Inverse=2,
        }

        private static readonly int GateId=Shader.PropertyToID("_AsteriaStreetGate");
        private static readonly int GateDepthId=Shader.PropertyToID("_AsteriaStreetGateDepth");
        private static readonly PropertyInfo DepthPrimingProperty=typeof(ScriptableRenderer).GetProperty("useDepthPriming",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);

        /// <summary>動作（street:gate:on|off|inverse）。既定は On。</summary>
        public GateMode Mode{get;set;}=GateMode.On;

        /// <summary>パスを足した回数・門を立てた回数（診断）と、最後に門を使えなかった理由（空 = 使った）と、そのときの深度の形式・Depth Priming。</summary>
        public static int EnqueuedCount{get;private set;}
        public static int RecordedCount{get;private set;}
        public static string LastSkip{get;private set;}="";
        public static GraphicsFormat LastDepthFormat{get;private set;}
        public static string LastDepthPriming{get;private set;}="unknown";

        private GatePass gatePass;
        private ResetPass resetPass;
        private CopyDepthPass copyPass;
        private bool copyMissing;

        /// <summary>
        /// 門を使えない理由（使えるなら null）。純粋な判定（AsteriaStreetDepthGateTests が直接調べる）。
        /// depthPriming = このカメラで Depth Priming が有効か（null = URP から読めない）、depthFormat = activeDepthTexture の形式、msaa = その標本数、
        /// depthIsBackBuffer = 深度が back buffer（画像として読めない）、floatTargetRenderable = R32 の浮動小数の画像へ描けるか。
        /// </summary>
        public static string UnavailableReason(bool? depthPriming,GraphicsFormat depthFormat,MSAASamples msaa,bool depthIsBackBuffer,bool floatTargetRenderable){
            if(depthPriming==null){return "depth priming state unavailable";}
            if(!depthPriming.Value){return "depth priming is off";}
            if(msaa!=MSAASamples.None){return "MSAA is not supported";}
            if(depthIsBackBuffer){return "depth is the back buffer";}
            if(!IsFloatDepth(depthFormat)){return "depth format is not 32-bit float ("+depthFormat+")";}
            if(!floatTargetRenderable){return "R32_SFloat render target unsupported";}
            return null;
        }

        /// <summary>浮動小数 32 bit の深度か（写した値がビット単位で深度の試験の値と同じになる形式）。</summary>
        public static bool IsFloatDepth(GraphicsFormat format)=>format==GraphicsFormat.D32_SFloat||format==GraphicsFormat.D32_SFloat_S8_UInt;

        /// <summary>
        /// CPU の参照（Shader の AsteriaDepthGateSkipsLineLights と同じ判定）: fragment の深度が写した深度より厳密に奥なら、門の動作 On で飛ばす（Inverse は逆）。等しい値は奥ではない。
        /// </summary>
        public static bool SkipsLineLights(GateMode mode,float fragmentDepth,float gateDepth,bool reversedZ){
            if(mode==GateMode.Off){return false;}
            bool hidden=reversedZ?fragmentDepth<gateDepth:fragmentDepth>gateDepth;
            return mode==GateMode.On?hidden:!hidden;
        }

        /// <summary>URP の深度の写しの Shader（UniversalRendererResources.copyDepthPS）から写しのパスを作れたか。</summary>
        private bool EnsureCopyPass(){
            if(this.copyPass!=null){return true;}
            if(this.copyMissing){return false;}
            Shader shader=null;
            try{shader=GraphicsSettings.GetRenderPipelineSettings<UniversalRendererResources>()?.copyDepthPS;}catch(Exception){shader=null;}
            if(shader==null||!shader.isSupported){this.copyMissing=true;LastSkip="copy depth shader unavailable";return false;}
            this.copyPass=new CopyDepthPass(RenderPassEvent.AfterRenderingPrePasses,shader,customPassName:"Asteria Street Depth Gate Copy");
            this.gatePass=new GatePass(this);
            this.resetPass=new ResetPass();
            return true;
        }

        /// <summary>
        /// カメラの描画の開始時に呼ぶ。門を 0 にし（この時点では使わない）、条件を満たす Game のカメラへパスを足す。lightsActive = 線光源を Shader へ渡しているか（0 本なら門は要らない）。
        /// </summary>
        public void BeginCamera(Camera camera,bool lightsActive){
            Shader.SetGlobalVector(GateId,Vector4.zero);
            if(this.Mode==GateMode.Off){LastSkip="off";return;}
            if(!lightsActive){LastSkip="no line lights";return;}
            if(camera==null||camera.cameraType!=CameraType.Game){return;}
            if(!this.EnsureCopyPass()){return;}
            var data=camera.GetUniversalAdditionalCameraData();
            if(data==null||data.scriptableRenderer==null){return;}
            data.scriptableRenderer.EnqueuePass(this.gatePass);
            data.scriptableRenderer.EnqueuePass(this.resetPass);
            EnqueuedCount++;
        }

        /// <summary>片付ける（門を 0 にし、写しのパスの Material を壊す）。</summary>
        public void Release(){
            Shader.SetGlobalVector(GateId,Vector4.zero);
            this.copyPass?.Dispose();
            this.copyPass=null;this.gatePass=null;this.resetPass=null;
            this.copyMissing=false;
        }

        public string Status()=>FormattableString.Invariant($"gate mode={this.Mode} enqueued={EnqueuedCount} recorded={RecordedCount} depthPriming={LastDepthPriming} depthFormat={LastDepthFormat} lastSkip='{LastSkip}'");

        /// <summary>前段の後: 深度を R32 へ写し、global に結び、門を立てる。</summary>
        private sealed class GatePass:ScriptableRenderPass{
            private readonly AsteriaStreetDepthGate owner;
            private sealed class PassData{public TextureHandle Depth;public Vector4 Gate;}

            public GatePass(AsteriaStreetDepthGate owner){this.owner=owner;this.renderPassEvent=RenderPassEvent.AfterRenderingPrePasses;}

            public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
                var resources=frameData.Get<UniversalResourceData>();
                var cameraData=frameData.Get<UniversalCameraData>();
                bool? priming=null;
                try{if(DepthPrimingProperty!=null&&cameraData.renderer!=null){priming=(bool)DepthPrimingProperty.GetValue(cameraData.renderer);}}catch(Exception){priming=null;}
                LastDepthPriming=priming==null?"unknown":priming.Value?"on":"off";
                TextureHandle depth=resources.activeDepthTexture;
                if(!depth.IsValid()){LastSkip="no active depth";return;}
                TextureDesc depthDesc=renderGraph.GetTextureDesc(depth);
                LastDepthFormat=depthDesc.format;
                string reason=UnavailableReason(priming,depthDesc.format,depthDesc.msaaSamples,resources.isActiveTargetBackBuffer,SystemInfo.IsFormatSupported(GraphicsFormat.R32_SFloat,GraphicsFormatUsage.Render));
                if(reason!=null){LastSkip=reason;return;}
                TextureDesc gateDesc=new TextureDesc(depthDesc.width,depthDesc.height){
                    name="AsteriaStreetGateDepth",format=GraphicsFormat.R32_SFloat,clearBuffer=false,msaaSamples=MSAASamples.None,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,
                };
                TextureHandle gate=renderGraph.CreateTexture(gateDesc);
                this.owner.copyPass.Render(renderGraph,frameData,gate,depth,false,"Asteria Street Depth Gate Copy");
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("Asteria Street Depth Gate",out var data)){
                    data.Depth=gate;data.Gate=new Vector4((float)this.owner.Mode,0f,0f,0f);
                    builder.UseTexture(gate,AccessFlags.Read);
                    builder.SetGlobalTextureAfterPass(gate,GateDepthId);
                    builder.AllowGlobalStateModification(true);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (PassData d,RasterGraphContext ctx)=>ctx.cmd.SetGlobalVector(GateId,d.Gate));
                }
                LastSkip="";RecordedCount++;
            }
        }

        /// <summary>不透明の描画の後: 門を 0 に戻す（後の描画・ほかのカメラ・Scene View は門を読まない）。</summary>
        private sealed class ResetPass:ScriptableRenderPass{
            private sealed class PassData{}
            public ResetPass(){this.renderPassEvent=RenderPassEvent.AfterRenderingOpaques;}
            public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("Asteria Street Depth Gate Reset",out var _)){
                    builder.AllowGlobalStateModification(true);
                    builder.AllowPassCulling(false);
                    builder.SetRenderFunc(static (PassData d,RasterGraphContext ctx)=>ctx.cmd.SetGlobalVector(GateId,Vector4.zero));
                }
            }
        }
    }
}
