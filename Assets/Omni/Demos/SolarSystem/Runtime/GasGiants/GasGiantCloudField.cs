using System;
using UnityEngine;

namespace Omni.GasGiants
{
    /// <summary>VG生成と体積密度の共通雲塊。HLSLのGasLobesと同じ固定配置。</summary>
    internal static class GasGiantCloudField
    {
        internal const double CellKm = 8;
        internal static readonly Vector4[] Lobes = {
            new Vector4(0,0,0,.34f), new Vector4(.19f,.06f,.05f,.26f),
            new Vector4(-.18f,-.02f,.08f,.25f), new Vector4(.02f,.17f,-.09f,.26f),
            new Vector4(.05f,-.15f,-.12f,.24f), new Vector4(-.08f,.01f,-.20f,.25f),
            new Vector4(.05f,.04f,.21f,.24f), new Vector4(-.16f,.16f,.05f,.20f)
        };
        internal static float Sdf(Vector3 p)
        {
            float d=10;
            foreach(var l in Lobes)
            {
                float b=(p-new Vector3(l.x,l.y,l.z)).magnitude-l.w;
                float h=Mathf.Clamp01(.5f+.5f*(b-d)/.08f);
                d=Mathf.Lerp(b,d,h)-.08f*h*(1-h);
            }
            return d;
        }
        internal static uint Hash(int x,int y,int z,int seed)
        {
            unchecked { uint h=(uint)x*1597334677u^(uint)y*3812015801u^(uint)z*2798796415u^(uint)seed;h^=h>>16;h*=2246822519u;return h^(h>>13); }
        }
        internal static double Drift(double seconds,float wind)=>seconds*wind*.001;
        internal static double Funnel(double heightKm,float radius)=>radius*(1+.12*Math.Sin(heightKm*.18));
    }
}
