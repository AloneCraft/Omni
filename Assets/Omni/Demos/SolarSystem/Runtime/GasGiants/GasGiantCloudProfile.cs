using UnityEngine;

namespace Omni.GasGiants
{
    /// <summary>雲頂を高度0とするガス惑星の共通描画設定。距離はkm、時刻は固定epochからの秒。</summary>
    public sealed class GasGiantCloudProfile : ScriptableObject
    {
        public Color CloudColor = new Color(.86f, .76f, .57f);
        public Color DeepColor = new Color(.40f, .25f, .11f);
        public float TopKm = 80, BottomKm = -60, Density = .28f;
        public float WindMetersPerSecond = 80, VortexRadiusKm = 6, Lightning = 1;
        public float VortexRadiansPerSecond=.03f, VerticalShear=.003f;
        public int Seed = 173;
    }
}
