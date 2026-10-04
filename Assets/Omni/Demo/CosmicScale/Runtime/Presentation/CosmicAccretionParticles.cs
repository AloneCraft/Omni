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
    /// この物体はブラックホールの Logical Transform の子（局所の 1 単位 = Rs）です。原点から遠い VFX は、製品が
    /// カメラごとの精密な位置の表（RadialVfxAnchorTable）で描くので、ほかの物体と同じく深度で隠れ、ワイプや Scene View にも映ります。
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
        /// <summary>段ごとに、粒子の表示が使えるか（Director が光線追跡の円盤を薄めてよいか）。</summary>
        private static readonly bool[] s_Available=new bool[CosmicCatalog.Count];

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
            bool ready=Application.platform!=RuntimePlatform.WebGLPlayer&&SystemInfo.supportsComputeShaders&&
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
        }
    }
}
