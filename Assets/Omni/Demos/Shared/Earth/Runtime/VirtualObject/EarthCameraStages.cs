using System;
using Omni.VirtualObject;

namespace Omni.Earth{
    /// <summary>
    /// カメラ 1 台ぶんの、地球の大気と雲の VO の段(Camera の部品の ID ごとに 1 つ持つ)。
    /// 段は画素の大きさだけで <see cref="VirtualObjectSelector"/> が選ぶ(ヒステリシスつき)。段が替わると、重みを <see cref="FadeSeconds"/> かけて移す
    /// (絵が跳ばない。合成が、前の段の絵と次の段の絵を重みで混ぜる)。
    /// - 大気: 段 0 = 描かない、段 1 = 描く。画素は地球(大気の上端まで)の角直径。
    /// - 雲: 段 0 = 殻、段 1 = 立体。画素は、雲の層のいちばん近い点で長さ 1 km が何画素に見えるか。立体は準備(予算に収まる)ができているときだけ選ぶ。
    /// 立体の段はもう 1 つ(近接)に分けない。積分が近いほど細かく進むので、近くでも同じ描き方で足りる。
    /// </summary>
    public sealed class EarthCameraStages{
        /// <summary>大気を描き始める地球の直径(画素)。点に見える大きさで切るので、切れても目に見えない。</summary>
        public const double AtmosphereEnterPixels=8;
        /// <summary>立体の雲にする「1 km が何画素か」。</summary>
        public const double CloudVolumeEnterPixels=0.5;
        /// <summary>段の切替で重みを移す時間(秒)。</summary>
        public const float FadeSeconds=0.5f;

        private static readonly VirtualObjectSelector AtmosphereSelector=new VirtualObjectSelector(new[]{AtmosphereEnterPixels});
        private static readonly VirtualObjectSelector CloudSelector=new VirtualObjectSelector(new[]{CloudVolumeEnterPixels});

        private bool started;

        public int AtmosphereLevel{get;private set;}
        public int CloudLevel{get;private set;}
        /// <summary>大気の重み(0 = 描かない、1 = 描く)。</summary>
        public float AtmosphereWeight{get;private set;}
        /// <summary>立体の雲の重み(0 = 殻だけ、1 = 立体だけ)。</summary>
        public float VolumeWeight{get;private set;}
        /// <summary>段が替わった回数(診断)。</summary>
        public int Transitions{get;private set;}

        /// <summary>
        /// 画素の大きさから段を選び、重みを進める。earthPixels: 地球の角直径(画素)。kmPixels: 雲の層のいちばん近い点での 1 km の画素(層の中は無限大)。
        /// volumeReady: 立体の雲を描けるか。false なら殻へ戻す(重みもすぐ 0。描けない絵を混ぜない)。deltaSeconds: 前のフレームからの時間。
        /// 最初の呼び出しは理想の段から始め、重みも段に揃える。
        /// </summary>
        public void Update(double earthPixels,double kmPixels,bool volumeReady,float deltaSeconds){
            int atmosphere,cloud;
            if(!this.started){
                atmosphere=AtmosphereSelector.Ideal(earthPixels);
                cloud=CloudSelector.Ideal(kmPixels);
            }else{
                atmosphere=AtmosphereSelector.Select(earthPixels,this.AtmosphereLevel);
                cloud=CloudSelector.Select(kmPixels,this.CloudLevel,level=>volumeReady);
            }
            if(!volumeReady){cloud=0;}
            if(this.started&&(atmosphere!=this.AtmosphereLevel||cloud!=this.CloudLevel)){this.Transitions++;}
            this.AtmosphereLevel=atmosphere;this.CloudLevel=cloud;
            if(!this.started){
                this.AtmosphereWeight=atmosphere;this.VolumeWeight=cloud;
                this.started=true;
                return;
            }
            float step=Math.Max(0,deltaSeconds)/FadeSeconds;
            this.AtmosphereWeight=Toward(this.AtmosphereWeight,atmosphere,step);
            this.VolumeWeight=volumeReady?Toward(this.VolumeWeight,cloud,step):0;
        }

        private static float Toward(float value,float target,float step){
            if(value<target){return Math.Min(target,value+step);}
            return Math.Max(target,value-step);
        }
    }
}
