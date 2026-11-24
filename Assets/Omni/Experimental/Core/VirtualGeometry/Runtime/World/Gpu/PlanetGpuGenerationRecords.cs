using System;
using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;

namespace VirtualGeometry.World{
    /// <summary>1 octaveの64 bit latticeと中心端数。中心値はCPUが別に保持し、GPUは変化分だけを生成する。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuGenerationOctave{
        public const int Stride=64;
        public uint4 XY,ZSeedFlags;
        public Vector4 FractionAmplitude,Parameters;
        private static bool Split(double value,out long index,out float fraction){
            index=0;fraction=0;
            if(!double.IsFinite(value)||Math.Abs(value)>9223372036854773760.0){return false;}
            double floor=Math.Floor(value);index=(long)floor;fraction=(float)(value-floor);
            if(fraction>=1){index++;fraction=0;}return true;
        }
        /// <summary>flagsのbit0=形、bit1=陰影。帯域で消えるoctave、非有限値、範囲外はfalse。</summary>
        public static bool TryCreate(PlanetAmplifiedHeightProvider layer,int octave,double ux,double uy,double uz,double spacing,uint flags,
            out PlanetGpuGenerationOctave result,out double centerHeight){
            result=default;centerHeight=0;
            if(layer==null||octave<0||octave>=layer.Octaves||flags==0||(flags&~3u)!=0||!(spacing>0)||!double.IsFinite(spacing)){return false;}
            double wavelength=layer.OctaveWavelength(octave),inverse=1/wavelength;
            double amplitude=layer.OctaveAmplitude(octave)*PlanetAmplifiedHeightProvider.BandWeight(wavelength,spacing);
            float scale=(float)inverse,weight=(float)amplitude;
            if(!(weight>0)||!float.IsFinite(weight)||!(scale>0)||!float.IsFinite(scale)){return false;}
            double x=(ux*layer.RadiusMeters)*inverse,y=(uy*layer.RadiusMeters)*inverse,z=(uz*layer.RadiusMeters)*inverse;
            if(!Split(x,out long ix,out float fx)||!Split(y,out long iy,out float fy)||!Split(z,out long iz,out float fz)){return false;}
            uint seed=layer.OctaveSeed(octave);centerHeight=amplitude*PlanetGradientNoise.Sample(x,y,z,seed);
            result=new PlanetGpuGenerationOctave{XY=new uint4((uint)ix,(uint)(ix>>32),(uint)iy,(uint)(iy>>32)),ZSeedFlags=new uint4((uint)iz,(uint)(iz>>32),seed,flags),
                FractionAmplitude=new Vector4(fx,fy,fz,weight),Parameters=new Vector4(scale,0,0,0)};
            return double.IsFinite(centerHeight);
        }
    }
    /// <summary>1 slotのGPU生成。patchの高さはbasis中心からの差、height.y/zは全高さ中心とHeightShiftとの差。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuGenerationTask{
        public const int Stride=96;
        public uint4 Identity,PatchRanges,NoiseRange;
        public Vector4 Sphere,Height,FaceRange;
        /// <summary>nは8/16のみ。接地保護やslotの重複・寿命は呼出し側の生成batchが検査する。</summary>
        public static PlanetGpuGenerationTask Create(in PlanetCellFrame frame,float radius,int n,int slot,int version,float skirt,float geometryCenterResidual,float shadingCenterResidual,
            int geometryPatchBase,int geometryPatchCount,int shadingPatchBase,int shadingPatchCount,int octaveBase,int octaveCount,uint poolEpoch=1,uint dispatchSerial=0){
            if((n!=8&&n!=16)||slot<0||version<=0||!(radius>0)||!float.IsFinite(radius)||skirt<0||!float.IsFinite(skirt)||!float.IsFinite(geometryCenterResidual)||!float.IsFinite(shadingCenterResidual)||
                geometryPatchBase<0||geometryPatchCount<0||shadingPatchBase<0||shadingPatchCount<0||octaveBase<0||octaveCount<0||poolEpoch==0){throw new ArgumentOutOfRangeException();}
            frame.TangentU.TryToDouble(out double u);frame.TangentV.TryToDouble(out double v);
            float angle=(float)(Math.PI*.5*Math.Pow(2,-frame.Key.Level)/n);
            PlanetCellSelector.FaceRange(in frame.Key,out float s,out float t,out float size);
            return new PlanetGpuGenerationTask{Identity=new uint4((uint)slot,(uint)version,(uint)n,(uint)frame.Key.Face),
                PatchRanges=new uint4((uint)geometryPatchBase,(uint)geometryPatchCount,(uint)shadingPatchBase,(uint)shadingPatchCount),NoiseRange=new uint4((uint)octaveBase,(uint)octaveCount,poolEpoch,dispatchSerial),
                Sphere=new Vector4((float)u,(float)v,radius,angle),Height=new Vector4(frame.HeightShift,geometryCenterResidual,shadingCenterResidual,skirt),FaceRange=new Vector4(s,t,size,0)};
        }
    }
    /// <summary>生成resultと圧縮recordを同じreadbackで返す。slot表全体は読み戻さない。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuPackedCompletion{
        public const int Stride=112;
        public PlanetGpuGenerationResult Result;
        public PlanetTerrainStorageRecord Storage;
    }
    /// <summary>Identity=(slot,version,status,poolEpoch)。HeightRange.zwはdispatchSerialの下位/上位16 bitを正確なfloat整数で返す。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PlanetGpuGenerationResult{
        public const int Stride=48;
        public uint4 Identity;
        public Vector4 Bounds,HeightRange;
        public bool TryGetDispatchSerial(out uint serial){
            serial=0;float low=HeightRange.z,high=HeightRange.w;
            if(!float.IsFinite(low)||!float.IsFinite(high)||low<0||low>65535||high<0||high>65535||low!=(uint)low||high!=(uint)high){return false;}
            serial=(uint)low|((uint)high<<16);return true;
        }
    }
}
