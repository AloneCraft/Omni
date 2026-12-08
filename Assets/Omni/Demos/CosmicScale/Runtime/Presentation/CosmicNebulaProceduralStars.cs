using System;
using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// 画像のガイドが無い環境（配布物）の、形の模型がある星雲の星を手続きで作ります（DevelopmentDocs/Plans/CosmicNebula3D.md の段階 4）。
    /// 開発用の星の一覧（画像から拾った星、CosmicGuideLibrary）と同じ形式で、星雲の星のテクスチャの画素の並び
    /// （<see cref="CosmicVolumeAtlas.WriteStars"/> と同じ。1 つ目の画素 = (px, py, z, 一様乱数)、2 つ目 = (r, g, b, 0)）へ書きます。
    /// 画像の面の座標 p ∈ [−1, 1]²（画像の半幅 = 1）に、星団（プラマー型の分布）と散らばった星を置き、主な星（惑星状星雲の中心星、
    /// かにのパルサー、オリオンの θ1 Ori C、タランチュラの R136a1）は形の模型の位置と奥行きに置きます。奥行き z が 9 の星は、
    /// 描くときに形の模型の下地の密度から選びます（CosmicNebulaStars.shader）。
    /// 光束は N(&gt;F) ∝ 1/F のべき分布で、開発用の星の一覧の分布（中央値 約 1e-5、上位 10% 約 5e-5）と同じ程度にし、
    /// 色は温度からの黒体の色（3 つの波長のプランク関数）です。どれも観測の値をなぞらない「それらしい」星の並びです。
    /// </summary>
    public static class CosmicNebulaProceduralStars{
        /// <summary>星雲ごとの星の並びの数値。</summary>
        public readonly struct Parameters{
            /// <summary>星の数（主な星を含む）。</summary>
            public readonly int Count;
            /// <summary>星団の中心（画像の面）と、プラマー型の分布の芯の半径。</summary>
            public readonly Vector2 ClusterCenter;public readonly float ClusterRadius;
            /// <summary>星団に属す星の割合（残りは半径 1 の円の中に一様に散らばる）。</summary>
            public readonly float ClusterFraction;
            /// <summary>主な星（無ければ Key.z が NaN）: (px, py, z) と光束、温度（K）。</summary>
            public readonly Vector3 Key;public readonly float KeyFlux,KeyTemperature;
            public Parameters(int count,Vector2 clusterCenter,float clusterRadius,float clusterFraction,Vector3 key,float keyFlux,float keyTemperature){
                this.Count=count;this.ClusterCenter=clusterCenter;this.ClusterRadius=clusterRadius;this.ClusterFraction=clusterFraction;
                this.Key=key;this.KeyFlux=keyFlux;this.KeyTemperature=keyTemperature;
            }
        }

        /// <summary>光束の下限と上限（星の一覧の r + g + b の和の単位）。中央値は下限の 2 倍、上位 10% は 10 倍。</summary>
        public const float MinimumFlux=4e-6f,MaximumFlux=2e-3f;
        private static readonly Vector3 NoKey=new Vector3(0,0,float.NaN);

        /// <summary>
        /// 形の模型の番号（<see cref="CosmicVolumeAtlas.ModelOf"/>）ごとの数値。星団の中心は形の模型の空洞の中心
        /// （CosmicNebulaModels.hlsl の放物面の中心）、主な星の奥行きは開発用の一覧（materials nebula-stars）と同じ規則です。
        /// </summary>
        public static Parameters For(int model)=>model switch{
            // 惑星状星雲・超新星残骸: 星団は無く、主な星は中心（z = 0）。散らばった星は銀河面からの離れ具合で数を変える（らせんは高い銀緯で少なめ）。
            1=>new Parameters(40,Vector2.zero,0,0,Vector3.zero,3e-4f,120000),
            2=>new Parameters(700,Vector2.zero,0,0,Vector3.zero,4e-4f,100000),
            3=>new Parameters(20,Vector2.zero,0,0,Vector3.zero,1.2e-3f,80000),
            4=>new Parameters(400,Vector2.zero,0,0,Vector3.zero,2e-4f,20000),
            // オリオン: トラペジウム星団（オリオン星雲星団）。θ1 Ori C は奥の壁の手前（z = 0.1）。
            5=>new Parameters(500,new Vector2(-0.10f,0.08f),0.08f,0.7f,new Vector3(-0.12f,0.10f,0.1f),1e-3f,39000),
            // わし: 星団 NGC 6611 は空洞の上側。
            6=>new Parameters(2500,new Vector2(0.04f,0.12f),0.14f,0.35f,NoKey,0,0),
            // タランチュラ: 中心の星団 R136 と、そのまわりの若い星。
            7=>new Parameters(4000,new Vector2(-0.02f,0.06f),0.035f,0.45f,new Vector3(-0.02f,0.06f,0),2e-3f,50000),
            _=>new Parameters(0,Vector2.zero,0,0,NoKey,0,0),
        };

        /// <summary>
        /// 星を明るい順に texels へ書き、星の数を返します（<see cref="CosmicVolumeAtlas.MaxStars"/> と texels の大きさで止める）。
        /// 同じ模型とシードからは毎回同じ星になります。
        /// </summary>
        public static int Write(int model,int seed,Color[] texels){
            Parameters parameters=For(model);
            int capacity=Math.Min(Math.Min(parameters.Count,CosmicVolumeAtlas.MaxStars),texels.Length/2);
            if(capacity<=0){return 0;}
            var stars=new (Vector3 Place,float Flux,float Temperature)[capacity];
            int k=0;
            if(!float.IsNaN(parameters.Key.z)){stars[k++]=(parameters.Key,parameters.KeyFlux,parameters.KeyTemperature);}
            for(int n=0;k<capacity;n++,k++){
                float Random(int salt)=>CosmicVolumeAtlas.StarRandom(seed*31+salt,n);
                bool cluster=Random(1)<parameters.ClusterFraction&&parameters.ClusterRadius>0;
                Vector2 p;
                if(cluster){
                    // プラマー型: 中心からの半径 r = a / sqrt(u^(−2/3) − 1)（u は質量の割合）。外れすぎた星は半径 1 の円へ戻す。
                    float u=Mathf.Clamp(Random(2),1e-4f,0.98f);
                    float r=parameters.ClusterRadius/Mathf.Sqrt(Mathf.Pow(u,-2f/3f)-1f);
                    float angle=Random(3)*Mathf.PI*2f;
                    p=parameters.ClusterCenter+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*r;
                    if(p.sqrMagnitude>1f){p=p.normalized*Random(4);}
                }else{
                    float r=Mathf.Sqrt(Random(5));
                    float angle=Random(6)*Mathf.PI*2f;
                    p=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*r;
                }
                // N(>F) ∝ 1/F（下限の 2 倍が中央値）。上限で切ります。
                float flux=MinimumFlux/Mathf.Max(1f-Random(7)*(1f-MinimumFlux/MaximumFlux),1e-6f);
                // 星団の星は若く熱い（8,000〜35,000 K）、散らばった星は主に太陽より冷たい側（3,500〜10,000 K）。
                float temperature=cluster?Mathf.Lerp(8000f,35000f,Random(8)*Random(8)):Mathf.Lerp(3500f,10000f,Random(9)*Random(9));
                stars[k]=(new Vector3(p.x,p.y,9f),flux,temperature);
            }
            Array.Sort(stars,(a,b)=>b.Flux.CompareTo(a.Flux));
            for(int i=0;i<capacity;i++){
                Vector3 c=BlackbodyColor(stars[i].Temperature)*stars[i].Flux;
                int texel=(i/CosmicVolumeAtlas.StarsPerRow)*CosmicVolumeAtlas.StarsPerRow*2+(i%CosmicVolumeAtlas.StarsPerRow)*2;
                texels[texel]=new Color(stars[i].Place.x,stars[i].Place.y,stars[i].Place.z,CosmicVolumeAtlas.StarRandom(seed,i));
                texels[texel+1]=new Color(c.x,c.y,c.z,0);
            }
            return capacity;
        }

        /// <summary>黒体の色（R 610 nm、G 550 nm、B 465 nm のプランク関数の比）。成分の和は 1。</summary>
        public static Vector3 BlackbodyColor(float temperature){
            static float Planck(float wavelengthNanometers,float t){
                double lambda=wavelengthNanometers*1e-9;
                return (float)(1.0/(Math.Pow(lambda,5)*(Math.Exp(0.0143877735/(lambda*Math.Max(t,500.0)))-1.0)));
            }
            var c=new Vector3(Planck(610,temperature),Planck(550,temperature),Planck(465,temperature));
            return c/Mathf.Max(c.x+c.y+c.z,1e-30f);
        }
    }
}
