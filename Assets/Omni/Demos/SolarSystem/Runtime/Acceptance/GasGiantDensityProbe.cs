using System;
using System.Collections;
using Omni.GasGiants;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.SolarSystem
{
    /// <summary>SolarSystemの明示受入だけで、実際の共通HLSLが深部のガスを光学的に厚く描くことを検査する。</summary>
    internal static class GasGiantDensityProbe
    {
        internal static IEnumerator Measure(GasGiantCloudProfile profile,double radiusMeters,Action<float> completed)
        {
            if(profile==null||!SystemInfo.supportsComputeShaders)throw new InvalidOperationException("Gas density GPU probe unavailable");
            var asset=Resources.Load<ComputeShader>("SolarSystem/GasDensityProbe");
            if(asset==null)throw new InvalidOperationException("Gas density GPU probe shader missing");
            var shader=UnityEngine.Object.Instantiate(asset);
            var buffer=new ComputeBuffer(1,sizeof(float));
            try
            {
                int kernel=shader.FindKernel("Probe");
                shader.SetVector("_GasEye",new Vector4(0,-50,0,(float)(radiusMeters*.001)));
                shader.SetVector("_GasSettings",new Vector4(0,profile.Density,profile.VortexRadiusKm,0));
                shader.SetVector("_GasLayer",new Vector4(profile.TopKm,profile.BottomKm,profile.Seed,40));
                shader.SetVector("_GasStorm",new Vector4(0,0,profile.VortexRadiansPerSecond,profile.VerticalShear));
                shader.SetVectorArray("_GasLobes",GasGiantCloudField.Lobes);
                shader.SetBuffer(kernel,"_GasProbeResult",buffer);shader.Dispatch(kernel,1,1,1);
                float value;
                if(SystemInfo.supportsAsyncGPUReadback)
                {
                    var request=AsyncGPUReadback.Request(buffer);double deadline=Time.realtimeSinceStartupAsDouble+15;
                    while(!request.done){if(Time.realtimeSinceStartupAsDouble>deadline)throw new TimeoutException("Gas density GPU readback timed out");yield return null;}
                    if(request.hasError)throw new InvalidOperationException("Gas density GPU readback failed");
                    value=request.GetData<float>()[0];
                }
                else
                {
                    if(Application.platform==RuntimePlatform.WebGLPlayer)throw new InvalidOperationException("WebGPU density readback unavailable");
                    var values=new float[1];buffer.GetData(values);value=values[0];
                }
                if(float.IsNaN(value)||float.IsInfinity(value)||value<0||value>=.001f)
                    throw new InvalidOperationException("Deep gas leaks background light: transmission="+value);
                completed(value);
            }
            finally{buffer.Dispose();if(Application.isPlaying)UnityEngine.Object.Destroy(shader);else UnityEngine.Object.DestroyImmediate(shader);}
        }
    }
}
