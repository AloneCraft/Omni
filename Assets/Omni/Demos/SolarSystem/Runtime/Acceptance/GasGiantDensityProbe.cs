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
        internal static IEnumerator Measure(GasGiantCloudProfile profile,double radiusMeters,Action<float> completed,string kernelName="Probe")
        {
            if(profile==null||!profile.Ready||!SystemInfo.supportsComputeShaders)throw new InvalidOperationException("Gas density GPU probe unavailable");
            var asset=Resources.Load<ComputeShader>("SolarSystem/GasDensityProbe");
            if(asset==null)throw new InvalidOperationException("Gas density GPU probe shader missing");
            var shader=UnityEngine.Object.Instantiate(asset);
            var buffer=new ComputeBuffer(9,sizeof(float));
            try
            {
                int kernel=shader.FindKernel(kernelName);
                shader.SetVector("_GasEye",new Vector4(0,-50,0,(float)(radiusMeters*.001)));
                shader.SetVector("_GasSettings",new Vector4(0,profile.Density,profile.VortexRadiusKm,0));
                shader.SetVector("_GasLayer",new Vector4(profile.TopKm,profile.BottomKm,profile.Seed,40));
                shader.SetVector("_GasStorm",new Vector4(0,0,profile.VortexRadiansPerSecond,profile.VerticalShear));
                new GasGiantCloudParameters(profile).Apply(shader,kernel,kernelName!="AdvectionProbe");
                shader.SetBuffer(kernel,"_GasProbeResult",buffer);shader.Dispatch(kernel,1,1,1);
                float value;var values=new float[9];
                if(Application.isEditor){buffer.GetData(values);}
                else if(SystemInfo.supportsAsyncGPUReadback)
                {
                    var request=AsyncGPUReadback.Request(buffer);double deadline=Time.realtimeSinceStartupAsDouble+15;
                    while(!request.done){if(Time.realtimeSinceStartupAsDouble>deadline)throw new TimeoutException("Gas density GPU readback timed out");yield return null;}
                    if(request.hasError)throw new InvalidOperationException("Gas density GPU readback failed");
                    var samples=request.GetData<float>();for(int i=0;i<samples.Length;i++)values[i]=samples[i];
                }
                else
                {
                    if(Application.platform==RuntimePlatform.WebGLPlayer)throw new InvalidOperationException("WebGPU density readback unavailable");
                    buffer.GetData(values);
                }
                value=0;foreach(float sample in values)value=Mathf.Max(value,sample);
                float limit=kernelName=="AdvectionProbe" ? .002f : .001f;
                if(float.IsNaN(value)||float.IsInfinity(value)||value<0||value>=limit)
                    throw new InvalidOperationException("Gas GPU probe failed: "+kernelName+" value="+value+" limit="+limit+" samples="+string.Join(",",values));
                completed(value);
            }
            finally{buffer.Dispose();if(Application.isPlaying)UnityEngine.Object.Destroy(shader);else UnityEngine.Object.DestroyImmediate(shader);}
        }
    }
}
