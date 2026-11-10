using UnityEngine;

namespace Omni.GasGiants
{
    /// <summary>SolarSystem四巨大惑星の体積雲設定。既存資産のGUIDと旧フィールドを維持する。</summary>
    public sealed class GasGiantCloudProfile : ScriptableObject
    {
        public Color CloudColor = new Color(.86f,.76f,.57f);
        public Color DeepColor = new Color(.40f,.25f,.11f);
        public float TopKm=80,BottomKm=-60,Density=.28f;
        public float WindMetersPerSecond=80,VortexRadiusKm=6,Lightning=1;
        public float VortexRadiansPerSecond=.03f,VerticalShear=.003f;
        public int Seed=173;
        [Header("Fractal volume v1")]
        public int VolumeVersion;
        public Texture3D BaseNoise,DetailNoise,CurlNoise;
        public float ShapeScaleKm=8,DetailScaleKm=.5f,Erosion=.32f,Coverage=.52f;
        public float BandCount=24,BandShear=.35f,CurlAmplitudeKm=.7f;
        public float StormRadiusKm=25,StormCoreKm=3,Anisotropy=.55f,MultipleScattering=.22f;
        public Vector3 StormAxis=Vector3.right;
        public float HistoryWeight=.82f;
        internal long NoiseBytes=>Bytes(BaseNoise)+Bytes(DetailNoise)+Bytes(CurlNoise);
        private static long Bytes(Texture3D t)=>t==null?0:(long)t.width*t.height*t.depth*4*8/7;
        internal bool Ready=>VolumeVersion==1&&BaseNoise!=null&&DetailNoise!=null&&CurlNoise!=null;
    }
}
