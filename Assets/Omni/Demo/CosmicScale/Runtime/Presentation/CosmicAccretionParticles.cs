using UnityEngine;
using UnityEngine.VFX;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>
    /// ブラックホールの降着円盤の近距離表示（VFX Graph の粒子、VFX/CosmicAccretionDisk.vfx）。
    /// 粒子はケプラー回転しながら内側へ渦を巻いて落ち、出力の段で光線の表（<see cref="CosmicLensTable"/>）を引いて、
    /// 一次像（直接届く光）と二次像（円盤の裏を回って影の上下に見える光）の見かけの位置へ移します（Radial の対数写像はその後）。
    /// 粒子の見た目は、3次元ノイズの雲の断面を順にめくるフリップブック（体積テクスチャの断面）です。
    /// 遠くでは円盤が小さく粒子が画素より細かくなるので、光線追跡の体積の円盤（CosmicBlackHole）へ滑らかに切り替えます
    /// （重みは <see cref="CosmicShotState.DiskNear"/>、シェーダーは _CosmicState[i].z の分だけ円盤を薄めます）。
    /// VFX Graph が無い環境（Visual Effect の資産が無い）では、この表示を使わず光線追跡の円盤のままにします。
    /// 観測者の位置は Logical の差から求めて渡します（1e18 m を超えると Unity Transform は仮置きのため）。
    /// この物体は Logical Transform を持たず、毎フレーム、カメラ相対の代理の位置（ブラックホールの方向、見かけの大きさを保つ倍率）に置きます。
    /// </summary>
    [RequireComponent(typeof(VisualEffect))]
    public sealed class CosmicAccretionParticles:MonoBehaviour{
        private static readonly int ObserverId=Shader.PropertyToID("Observer");
        private static readonly int OpacityId=Shader.PropertyToID("Opacity");
        private static readonly int LensTableId=Shader.PropertyToID("LensTable");
        private static readonly int InnerRadiusId=Shader.PropertyToID("InnerRadius");
        private static readonly int OuterRadiusId=Shader.PropertyToID("OuterRadius");
        private static readonly int InnerPeriodId=Shader.PropertyToID("InnerPeriod");
        private static readonly int TemperatureId=Shader.PropertyToID("Temperature");
        private static readonly int BrightnessId=Shader.PropertyToID("Brightness");
        /// <summary>代理の位置のカメラからの距離（Unity の単位。カメラの遠クリップ 1000 の内側）。</summary>
        public const float ProxyDistance=200f;
        /// <summary>段ごとに、粒子の表示が使えるか（Director が光線追跡の円盤を薄めてよいか）。</summary>
        private static readonly bool[] s_Available=new bool[CosmicCatalog.Count];
        /// <summary>
        /// 暫定で粒子の表示を止めています（光線追跡の円盤だけで描く）。2026-10-04 に製品の VFX の Radial のパッチが実際に効くようになり、
        /// カメラ相対の代理の位置に置いた粒子は、共有の経路で遠くへ写像されて見えなくなったため。原点から遠い VFX の精密な位置の経路
        /// （製品）と、粒子をブラックホールの子にする作り直しが済んだら外します（Docs/CurrentWork.md の RENDER-VFX-003）。
        /// </summary>
        public const bool SuspendedUntilPreciseVfx=true;

        [SerializeField]private CosmicScaleDirector m_Director;
        [SerializeField]private int m_Index;
        [SerializeField]private float m_InnerRadius=3,m_OuterRadius=8.5f,m_InnerPeriod=5,m_Temperature=9000,m_Brightness=1;
        private VisualEffect m_Effect;

        public void Configure(CosmicScaleDirector director,int index,float innerRadius,float outerRadius,float innerPeriod,float temperature,float brightness){
            this.m_Director=director;this.m_Index=index;this.m_InnerRadius=innerRadius;this.m_OuterRadius=outerRadius;
            this.m_InnerPeriod=innerPeriod;this.m_Temperature=temperature;this.m_Brightness=brightness;
        }

        /// <summary>段 <paramref name="index"/> の円盤を粒子で描けるか。</summary>
        public static bool IsAvailable(int index)=>index>=0&&index<s_Available.Length&&s_Available[index];

        private void OnEnable(){
            this.m_Effect=this.GetComponent<VisualEffect>();
            // Web（WebGPU）では VFX Graph の対応が実験段階なので粒子を使わず、光線追跡の体積の円盤のままにします。
            bool ready=!SuspendedUntilPreciseVfx&&Application.platform!=RuntimePlatform.WebGLPlayer&&SystemInfo.supportsComputeShaders&&
                this.m_Effect!=null&&this.m_Effect.visualEffectAsset!=null&&this.m_Effect.HasVector3(ObserverId)&&this.m_Effect.HasTexture(LensTableId);
            if(!ready&&this.m_Effect!=null){this.m_Effect.enabled=false;}
            if(this.m_Index>=0&&this.m_Index<s_Available.Length){s_Available[this.m_Index]=ready;}
            if(!ready){return;}
            this.m_Effect.SetTexture(LensTableId,CosmicLensTable.Texture);
            this.m_Effect.SetFloat(InnerRadiusId,this.m_InnerRadius);this.m_Effect.SetFloat(OuterRadiusId,this.m_OuterRadius);
            this.m_Effect.SetFloat(InnerPeriodId,this.m_InnerPeriod);this.m_Effect.SetFloat(TemperatureId,this.m_Temperature);
            this.m_Effect.SetFloat(BrightnessId,this.m_Brightness);
        }

        private Renderer m_Renderer;

        private void OnDisable(){
            if(this.m_Index>=0&&this.m_Index<s_Available.Length){s_Available[this.m_Index]=false;}
        }

        private void LateUpdate(){
            if(this.m_Effect==null||!IsAvailable(this.m_Index)||this.m_Director==null||this.m_Director.State==null||this.m_Director.Layout==null){return;}
            CosmicShotState state=this.m_Director.State;
            float weight=state.DiskNear[this.m_Index]*state.Fade[this.m_Index];
            // 粒子が見えない間はシミュレーションも描画も止めます（遠くでは光線追跡の円盤だけ）。止めた粒子を描き続けると、
            // 不透明度 0 でも出力の頂点ごとのレンズの計算が毎フレーム走るためです。
            bool visible=weight>0.002f;
            if(this.m_Effect.pause==visible){this.m_Effect.pause=!visible;}
            if(this.m_Renderer==null){this.m_Renderer=this.GetComponent<Renderer>();}
            if(this.m_Renderer!=null&&this.m_Renderer.enabled!=visible){this.m_Renderer.enabled=visible;}
            this.m_Effect.SetFloat(OpacityId,weight);
            if(!visible){return;}
            // 観測者の位置（ブラックホールの局所座標、Rs 単位）。
            CosmicEntry entry=CosmicCatalog.All[this.m_Index];
            CosmicVector offset=CosmicMath.Difference(state.CameraPosition,this.m_Director.Layout[this.m_Index].Center)/entry.RadiusMeters;
            Q orientation=CosmicLayout.OrientationOf(entry);
            CosmicVector local=CosmicVector.Rotate(Q.Inverse(orientation),offset);
            this.m_Effect.SetVector3(ObserverId,new Vector3((float)local.X,(float)local.Y,(float)local.Z));
            // 代理の位置: カメラの Unity の位置から、ブラックホールの方向へ ProxyDistance の点に置き、見かけの大きさが同じになる
            // 倍率にします。Omni の VFX の経路は Unity の座標をそのまま描き、
            // Logical の遠い位置（Unity Transform は仮置き）も絶対位置の float 精度（5e20 m で約 7e13 m）も円盤に足りないため。
            // 深度は Radial の対数深度と一致しないので、VFX の出力は ZTest Always（ブラックホールの後に加算）で描きます。
            Camera camera=this.m_Director.RenderCamera;
            Vector3 origin=camera!=null?camera.transform.position:Vector3.zero;
            // offset は Rs 単位なので、粒子の 1 単位（Rs）は ProxyDistance ÷ 距離（Rs）の Unity の単位になります。
            double range=offset.Length;
            CosmicVector toward=-offset/range;
            float scale=(float)(ProxyDistance/range);
            this.transform.SetPositionAndRotation(origin+new Vector3((float)toward.X,(float)toward.Y,(float)toward.Z)*ProxyDistance,orientation);
            this.transform.localScale=Vector3.one*scale;

        }
    }
}
