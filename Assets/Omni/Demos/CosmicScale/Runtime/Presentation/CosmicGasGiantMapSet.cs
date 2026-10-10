using UnityEngine;

namespace Omni.CosmicScale{
    /// <summary>
    /// ガス惑星（木星・海王星）の表面の画像（NASA の画像から作った正距円筒図法）を持つ資産。Windows のビルドは画像を参照したままで、
    /// WebGPU のビルドは、ビルドの間だけ参照を外す（CosmicScalePlayerBuilder）ので、大きな画像が入らず、手続きの描き方になる。
    /// 土星は画像を持たず、手続きのままです（2026-10-08 のユーザーの指示「Windows ビルドは NASA の画像、WebGPU はプロシージャル」）。
    /// </summary>
    public sealed class CosmicGasGiantMapSet:ScriptableObject{
        [Tooltip("木星。NASA/JPL/Space Science Institute の Cassini の円筒図法の地図（PIA07782）から作った 4096×2048。")]
        [SerializeField]private Texture2D m_Jupiter;
        [Tooltip("海王星。NASA の 3D モデル（VTAD）の画像から作った 1024×512（NASA に高解像度の地図は無い）。")]
        [SerializeField]private Texture2D m_Neptune;

        public Texture2D Jupiter{get=>this.m_Jupiter;set=>this.m_Jupiter=value;}
        public Texture2D Neptune{get=>this.m_Neptune;set=>this.m_Neptune=value;}
    }
}
