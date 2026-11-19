using System;

namespace Omni.Earth{
    /// <summary>
    /// 降りる場所の周りの侵食の決まり(<see cref="EarthErosionSimulator"/>)。保存するのはこの値だけで、結果の高さは起動のときに GPU で計算する。
    /// 高さと水の深さは「点の間隔」を 1 とする単位(m ÷ 点の間隔)で、時間は 1 歩 <see cref="Dt"/> 秒。値は推測を含む初期値。
    /// </summary>
    [Serializable]
    public sealed class EarthErosionSettings{
        /// <summary>範囲の中心(度)。ベルニナの峰の近く。</summary>
        public double CenterLatitude=46.40,CenterLongitude=9.90;
        /// <summary>細かい格子の点の間隔(m)と、点の数(1 辺)。3,073 点で 12,288 m。</summary>
        public double CellMeters=4;
        public int Points=3073;
        /// <summary>粗い格子は細かい格子の何倍の間隔か(粗い格子で大きな谷筋を作ってから、細かい格子で溝を刻む)。</summary>
        public int CoarseRatio=4;
        public int CoarseIterations=800,FineIterations=250;
        /// <summary>崩れた石を崩す計算を何歩おきに行うか。</summary>
        public int ThermalEvery=2;
        public float Dt=0.05f,Rain=0.02f,Gravity=9.81f,Capacity=0.05f,Dissolve=0.3f,Hardness=0.3f,Deposit=0.3f,Evaporation=0.5f;
        public float MinimumTilt=0.05f,DepthReference=0.01f;
        /// <summary>崩れた石の安息角(度)。</summary>
        public float TalusDegrees=35f;
        public float ThermalRate=0.5f;
        /// <summary>
        /// 這い下がり(土と石が隣との高さの差に比べてゆっくり低い方へ動く)の強さ。崩れの計算 1 回で、隣との差のこの割合を移す(0.25 未満)。
        /// 無いと、斜面を下る向きの点 1 つ分の幅の溝が、ならされずに育って縞になった。0.02 では山が丸く溶け、0.005 では短い縞が残った(2026-11-19 の陰影図)。
        /// </summary>
        public float CreepRate=0.01f;
        /// <summary>これより急な岩盤(度)は少しずつ崩れて崩れた石になる。</summary>
        public float WeatherDegrees=50f;
        public float WeatherRate=0.02f;
        /// <summary>細かい格子へ広げるときに足す小さな起伏の振幅(細かい格子の点の間隔の何倍か)。</summary>
        public float SeedAmplitude=0.15f;
        public uint Seed=0x45524F44u;
        /// <summary>範囲の縁から内側へ、侵食の高さから元の高さへ戻す幅(m)。</summary>
        public double FeatherMeters=1000;

        public int CoarsePoints=>(this.Points-1)/this.CoarseRatio+1;
        public double CoarseCellMeters=>this.CellMeters*this.CoarseRatio;

        /// <summary>値が使えるか(使えなければ理由)。</summary>
        public string Validate(){
            if(!(this.CellMeters>0)||this.Points<17){return "点の間隔と点の数が小さすぎます。";}
            if(this.CoarseRatio<1||(this.Points-1)%this.CoarseRatio!=0){return "点の数 − 1 が粗い格子の倍率で割り切れません。";}
            if(this.CoarseIterations<0||this.FineIterations<0||this.ThermalEvery<1){return "歩数が不正です。";}
            if(!(this.CreepRate>=0&&this.CreepRate<0.25f)){return "這い下がりの強さは 0 以上 0.25 未満にします(大きいと計算が揺れて壊れる)。";}
            if(!(this.Dt>0)||!(this.FeatherMeters>0)||!(this.FeatherMeters*2<this.CellMeters*(this.Points-1))){return "時間の刻みか縁の幅が不正です。";}
            return null;
        }

        /// <summary>結果を取っておくときの鍵(同じ値なら同じ結果)。</summary>
        public string Key()=>FormattableString.Invariant(
            $"{this.CenterLatitude:R},{this.CenterLongitude:R},{this.CellMeters:R},{this.Points},{this.CoarseRatio},{this.CoarseIterations},{this.FineIterations},{this.ThermalEvery},{this.Dt:R},{this.Rain:R},{this.Gravity:R},{this.Capacity:R},{this.Dissolve:R},{this.Hardness:R},{this.Deposit:R},{this.Evaporation:R},{this.MinimumTilt:R},{this.DepthReference:R},{this.TalusDegrees:R},{this.ThermalRate:R},{this.CreepRate:R},{this.WeatherDegrees:R},{this.WeatherRate:R},{this.SeedAmplitude:R},{this.Seed},{this.FeatherMeters:R}");
    }
}
