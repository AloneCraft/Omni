using UnityEngine;

namespace Omni.GasGiants
{
    /// <summary>本描画とGPU密度検査で同じプロファイル値を使う境界。</summary>
    internal readonly struct GasGiantCloudParameters
    {
        private readonly GasGiantCloudProfile profile;
        internal GasGiantCloudParameters(GasGiantCloudProfile profile){this.profile=profile;}
        private Vector4 Shape=>new Vector4(profile.ShapeScaleKm,profile.DetailScaleKm,profile.Erosion,profile.Coverage);
        private Vector4 Wind=>new Vector4(profile.WindMetersPerSecond*.001f,profile.BandCount,profile.BandShear,profile.CurlAmplitudeKm);
        private Vector4 Vortex=>new Vector4(profile.StormRadiusKm,profile.StormCoreKm,profile.Anisotropy,profile.MultipleScattering);
        internal void ApplyGlobals(){
            Shader.SetGlobalVector("_GasShape",Shape);Shader.SetGlobalVector("_GasWind",Wind);Shader.SetGlobalVector("_GasVortex",Vortex);
            Shader.SetGlobalTexture("_GasBaseNoise",profile.BaseNoise);Shader.SetGlobalTexture("_GasDetailNoise",profile.DetailNoise);Shader.SetGlobalTexture("_GasCurlNoise",profile.CurlNoise);
        }
        internal void Apply(ComputeShader shader,int kernel,bool bindNoise=true){
            shader.SetVector("_GasShape",Shape);shader.SetVector("_GasWind",Wind);shader.SetVector("_GasVortex",Vortex);
            if(bindNoise){shader.SetTexture(kernel,"_GasBaseNoise",profile.BaseNoise);shader.SetTexture(kernel,"_GasDetailNoise",profile.DetailNoise);shader.SetTexture(kernel,"_GasCurlNoise",profile.CurlNoise);}
            shader.SetVector("_GasNorth",new Vector4(0,0,1,0));
        }
    }
}
