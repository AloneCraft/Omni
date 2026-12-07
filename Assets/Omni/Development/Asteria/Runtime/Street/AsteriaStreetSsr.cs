using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Omni.Asteria{
    /// <summary>
    /// 夜の通りの床の画面空間の反射（実験 E2。DevelopmentDocs/Plans/AsteriaNightStreet.md「E2 の結果」）。既定は無効（street:ssr:on で有効）。
    /// 共有の URP Renderer 資産は変えず、通りが置かれているとき、Game のカメラの描画の開始時にそのカメラの Renderer へだけパスを足す（AsteriaAtmosphere と同じ）。
    /// 不透明描画と大気の合成の後に、色を全解像度で複製し、床の画素へだけ反射（Fresnel × 反射の光線が当たった画素の色。当たらなければ線光源の鏡面）を足す
    /// （Shaders/AsteriaStreetSsr.shader）。URP 標準の SSR は使わない（Radial の写像後の深度・法線を線形の透視として読むため）。
    /// パスが動くカメラでは、床の線光源の鏡面は forward が足さずこのパスが足す（_AsteriaStreetSsr.x。パスを記録できなかったカメラでは 0 のままで、forward が足す = 鏡面が消えない）。
    /// 床の画素は Stencil の印（<see cref="AsteriaStreet.FloorStencilBit"/>）で決める。深度の 3 cm の差は距離に依らず分けられず、床の上の導線の発光の帯と区別できないため。印を取り出す全画面のパスを先に 1 つ足す。
    /// 線光源の診断（street:debug:1〜8）の間と、材質が印を書かない・MSAA のカメラでは、パスを足さない（forward だけの結果）。
    /// 実験の置き場: Shader は Shader.Find で探す（Player ビルドには入らない。Fail Closed で、鏡面は forward の解析の式だけになる）。方式が決まったら参照を持たせる。
    /// </summary>
    public sealed class AsteriaStreetSsr{
        public const string ShaderName="Hidden/Omni/Asteria/StreetSsr";
        private static readonly int GlobalId=Shader.PropertyToID("_AsteriaStreetSsr");
        private static readonly int ParamsId=Shader.PropertyToID("_StreetSsrParams");
        private static readonly int FloorId=Shader.PropertyToID("_StreetSsrFloor");
        private static readonly int FloorStartId=Shader.PropertyToID("_StreetSsrFloorStart");
        private static readonly int DepthId=Shader.PropertyToID("_StreetSsrDepth");
        private static readonly int FloorMaskId=Shader.PropertyToID("_StreetSsrFloorMask");
        // Shader の Pass の番号（0 = 反射、1 = 床の画素の印の取り出し）
        private const int ReflectionPass=0,FloorMaskPass=1;

        /// <summary>有効か（street:ssr:on）。</summary>
        public bool Enabled{get;set;}
        /// <summary>床の粗さのむら（水たまり。street:wet:on）。SSR の有無とは独立。</summary>
        public bool WetVariation{get;set;}
        /// <summary>光線を進む段数の上限（画面上の 2 画素ごとに 1 段、これを超えない）。1080p・Windows の GPU の追加分（SSR 有りと無しの差）は 32 段で約 +1.0 ms（wet:on で約 +1.2 ms。予算 1.5 ms 以内。内訳と測り方は計画書「SSR の GPU 時間の最適化」）。</summary>
        public int Steps{get;set;}=32;
        /// <summary>光線の最大の長さ（m）。</summary>
        public float MaxDistance{get;set;}=80f;
        /// <summary>当たりの厚さ（m。面より奥にいてよい距離）。</summary>
        public float Thickness{get;set;}=0.3f;
        /// <summary>診断の表示（0 = 通常、1 = 当たりの種類、2 = 反射だけ、3 = 解析の鏡面だけ、4 = 床の mask、5 = 床の位置の誤差、6 = 段数、7 = 当たりの uv、12 = 床の画素の印（Stencil）だけ）。</summary>
        public int DebugMode{get;set;}
        /// <summary>床の位置の許容（距離に対する相対。深度から物理へ戻した距離と、視線と床の平面の交点の距離の差）。</summary>
        public float FloorTolerance{get;set;}=0.02f;

        /// <summary>パスを足した回数（診断）。</summary>
        public static int EnqueuedCount{get;private set;}
        /// <summary>パスを記録した回数（診断。足したのに記録されなければ Skip の理由が LastSkip に残る）。</summary>
        public static int RecordedCount{get;private set;}
        /// <summary>最後にパスを動かせなかった理由（空 = 動いた）。</summary>
        public static string LastSkip{get;private set;}="";

        private Material material;
        private Pass pass;
        private bool shaderMissing;
        private float halfWidth,floorStart,floorEnd,roughness;

        /// <summary>Shader が見つかり、Material を作れたか（見つからない・WebGPU のとき、パスは足さず、鏡面は forward の解析の式だけ）。</summary>
        public bool Available{
            get{
                if(this.material!=null){return true;}
                if(this.shaderMissing){return false;}
                // WebGPU は対象外（Windows だけの追加の候補。計画書の決定）。ここで使えないとして、鏡面は forward の解析の式だけにする。
                if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.WebGPU){this.shaderMissing=true;LastSkip="WebGPU is not supported";return false;}
                Shader shader=Shader.Find(ShaderName);
                if(shader==null||!shader.isSupported){this.shaderMissing=true;LastSkip="shader missing";return false;}
                this.material=CoreUtils.CreateEngineMaterial(shader);
                this.pass=new Pass(this);
                return true;
            }
        }

        /// <summary>
        /// カメラの描画の開始時に呼ぶ。床の水たまりの有無を書き、Game のカメラへパスを足す（有効のとき）。
        /// パスが記録された時点で _AsteriaStreetSsr.x = 1 にする（forward の床の鏡面を止める）。ここでは 0。
        /// floorMarked = 床と壁の材質が床の画素の印を書く設定か（<see cref="AsteriaStreet.MarksFloorStencil"/>）。floorStart・floorEnd は床の南・北の端の s（m）。
        /// </summary>
        public void BeginCamera(Camera camera,bool haveCamera,float floorHalfWidth,float floorStart,float floorEnd,float floorRoughness,bool floorMarked){
            Shader.SetGlobalVector(GlobalId,new Vector4(0f,this.WetVariation?1f:0f,0f,0f));
            if(!this.Enabled||!haveCamera||camera==null||camera.cameraType!=CameraType.Game||!this.Available){return;}
            // 線光源の診断（拡散だけ・鏡面だけ・精度の検査値）は forward だけの結果にする。パスを足すと、検査値（street:debug:4〜8）へ鏡面が足されて値が壊れ、
            // 拡散だけ・鏡面だけの表示（1〜3）へ床の鏡面が混ざる。x は 0 のまま = 診断の間も forward が床の鏡面を足す。
            if(AsteriaLineLights.DebugMode!=0){LastSkip="line light diagnostic mode";return;}
            // 材質が床の画素の印を書かないと、印の画像が空になり床の鏡面が全部消える。パスを足さず forward が足す。
            if(!floorMarked){LastSkip="street materials do not write the floor stencil";return;}
            var data=camera.GetUniversalAdditionalCameraData();
            if(data==null||data.scriptableRenderer==null){return;}
            this.halfWidth=floorHalfWidth;this.floorStart=floorStart;this.floorEnd=floorEnd;this.roughness=floorRoughness;
            data.scriptableRenderer.EnqueuePass(this.pass);
            EnqueuedCount++;
        }

        /// <summary>
        /// CPU の参照モデル（Shaders/Common/AsteriaStreetSsrMath.hlsl の AsteriaStreetSsrRayT と同じ式）。実行時には使わない（描画は Shader の式）。
        /// 反射の光線を画面上の等間隔（線形の媒介変数 s = 0..1）で進むとき、s に対する光線の長さ方向の位置 t（m）。
        /// 透視投影では画面上の線形の動きと 3 次元の線形の動きは一致せず、視点からの奥行き w の逆数 1/w が s の一次式になる。w0・w1 は始点・終点の奥行き（物理、m。正）、rayLength は光線の長さ（m）。
        /// Shader の式がこれと（さらに、投影の定義と）一致することは、GPU で同じ HLSL 関数を呼ぶ試験（AsteriaStreetSsrTests.ShaderRayParameterMatchesTheProjection）が確かめる。
        /// </summary>
        public static float RayParameter(float w0,float w1,float rayLength,float s){
            float dw=w1-w0;
            if(Mathf.Abs(dw)<1e-4f){return s*rayLength;}
            float invW=Mathf.Lerp(1f/w0,1f/w1,s);
            return Mathf.Clamp01((1f/invW-w0)/dw)*rayLength;
        }

        /// <summary>片付ける（Material を壊し、forward へ鏡面を返す）。</summary>
        public void Release(){
            Shader.SetGlobalVector(GlobalId,Vector4.zero);
            this.pass=null;
            if(this.material!=null){CoreUtils.Destroy(this.material);this.material=null;}
            this.shaderMissing=false;
        }

        public string Status()=>FormattableString.Invariant($"ssr enabled={this.Enabled} available={this.material!=null} steps={this.Steps} maxDistance={this.MaxDistance:0.#}m thickness={this.Thickness:0.##}m debug={this.DebugMode} wet={this.WetVariation} enqueued={EnqueuedCount} recorded={RecordedCount} lastSkip='{LastSkip}'");

        /// <summary>床の画素の印（Stencil）を取り出し、カメラの色を複製し、深度と印を読みながら床へ反射を足して書き戻す Render Graph のパス。</summary>
        private sealed class Pass:ScriptableRenderPass{
            private readonly AsteriaStreetSsr owner;
            private sealed class PassData{public TextureHandle Source;public TextureHandle Depth;public TextureHandle FloorMask;public Material Material;public Vector4 Params;public Vector4 Floor;public float FloorStart;}

            public Pass(AsteriaStreetSsr owner){
                this.owner=owner;
                // 大気の合成（BeforeRenderingTransparents）の後。反射の色は大気を通った後の色。
                this.renderPassEvent=RenderPassEvent.BeforeRenderingTransparents+1;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
                AsteriaStreetSsr s=this.owner;
                var resources=frameData.Get<UniversalResourceData>();
                if(resources.isActiveTargetBackBuffer){LastSkip="active target is the back buffer";return;}
                if(s.material==null){LastSkip="no material";return;}
                TextureHandle depthAttachment=resources.activeDepthTexture;
                // 印の取り出しは深度アタッチメントの Stencil をそのまま使う。MSAA の深度は、床の印の画像（解決しない）と画素が対応しない。
                if(renderGraph.GetTextureDesc(depthAttachment).msaaSamples!=MSAASamples.None){LastSkip="MSAA is not supported";return;}
                LastSkip="";RecordedCount++;
                Shader.SetGlobalVector(GlobalId,new Vector4(1f,s.WetVariation?1f:0f,0f,0f));
                TextureHandle color=resources.activeColorTexture;
                TextureDesc desc=renderGraph.GetTextureDesc(color);
                // 床の画素の印: 深度アタッチメント（読み取りだけ）の Stencil の床の bit を R8 の画像へ。
                TextureDesc maskDesc=desc;
                maskDesc.name="AsteriaStreetFloorMask";maskDesc.format=GraphicsFormat.R8_UNorm;maskDesc.clearBuffer=true;maskDesc.clearColor=Color.clear;
                maskDesc.msaaSamples=MSAASamples.None;maskDesc.enableRandomWrite=false;maskDesc.filterMode=FilterMode.Point;
                TextureHandle floorMask=renderGraph.CreateTexture(maskDesc);
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("Asteria Street Floor Mask",out var maskData)){
                    maskData.Material=s.material;
                    builder.SetRenderAttachment(floorMask,0,AccessFlags.Write);
                    builder.SetRenderAttachmentDepth(depthAttachment,AccessFlags.Read);
                    builder.SetRenderFunc((PassData d,RasterGraphContext ctx)=>Blitter.BlitTexture(ctx.cmd,new Vector4(1,1,0,0),d.Material,FloorMaskPass));
                }
                desc.name="AsteriaStreetSsrSource";desc.clearBuffer=false;
                TextureHandle copy=renderGraph.CreateTexture(desc);
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("Asteria Street SSR Copy",out var copyData)){
                    copyData.Source=color;
                    builder.UseTexture(color,AccessFlags.Read);
                    builder.SetRenderAttachment(copy,0,AccessFlags.Write);
                    builder.SetRenderFunc((PassData d,RasterGraphContext ctx)=>Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),0,false));
                }
                using(var builder=renderGraph.AddRasterRenderPass<PassData>("Asteria Street SSR",out var data)){
                    data.Source=copy;data.Depth=depthAttachment;data.FloorMask=floorMask;data.Material=s.material;
                    data.Params=new Vector4(s.Steps,s.MaxDistance,s.Thickness,s.DebugMode);
                    data.Floor=new Vector4(s.halfWidth,s.floorEnd,s.roughness,s.FloorTolerance);data.FloorStart=s.floorStart;
                    builder.UseTexture(copy,AccessFlags.Read);
                    builder.UseTexture(data.Depth,AccessFlags.Read);
                    builder.UseTexture(floorMask,AccessFlags.Read);
                    builder.SetRenderAttachment(color,0,AccessFlags.Write);
                    builder.SetRenderFunc((PassData d,RasterGraphContext ctx)=>{
                        d.Material.SetTexture(DepthId,d.Depth);
                        d.Material.SetTexture(FloorMaskId,d.FloorMask);
                        d.Material.SetVector(ParamsId,d.Params);
                        d.Material.SetVector(FloorId,d.Floor);
                        d.Material.SetFloat(FloorStartId,d.FloorStart);
                        Blitter.BlitTexture(ctx.cmd,d.Source,new Vector4(1,1,0,0),d.Material,ReflectionPass);
                    });
                }
            }
        }
    }
}
