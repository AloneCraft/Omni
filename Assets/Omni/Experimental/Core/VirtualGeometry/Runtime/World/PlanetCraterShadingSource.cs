using System;
using System.Collections.Generic;
using UnityEngine;
using Scalar=Omni.Logical.Scalar;

namespace VirtualGeometry.World{
    /// <summary>
    /// 生成クレーターの陰影(Shaders/PlanetCraters.hlsl の VGPlanetCraters)へ、Cell ごとの値を書く。内側の値(色タイル・色のゆらぎなど)を先に書く。
    /// 値は Cell の球面上の原点(R·中心の方向)の、段 0 の格子番号(48 ビット)と端数、シード、置かない範囲(Cell の原点からの相対位置)。並びは hlsl の冒頭の契約と同じ。
    /// </summary>
    public sealed class PlanetCraterShadingSource:IPlanetCellPropertySource{
        private readonly IPlanetCellPropertySource inner;
        private readonly PlanetCraterField field;
        private readonly Scalar radius;
        private readonly int capacity;
        private readonly Dictionary<PlanetCellKey,Entry> cache=new Dictionary<PlanetCellKey,Entry>();
        private static readonly int InfoId=Shader.PropertyToID("_VGCraterInfo");
        private static readonly int LatticeAId=Shader.PropertyToID("_VGCraterLatticeA");
        private static readonly int LatticeBId=Shader.PropertyToID("_VGCraterLatticeB");
        private static readonly int LatticeCId=Shader.PropertyToID("_VGCraterLatticeC");
        private static readonly int KeepOutId=Shader.PropertyToID("_VGCraterKeepOut");
        private static readonly int KeepOutParamsId=Shader.PropertyToID("_VGCraterKeepOutParams");
        private sealed class Entry{public Vector4 A,B,C;public Vector4[] KeepOut,KeepOutParams;}

        public PlanetCraterShadingSource(IPlanetCellPropertySource inner,PlanetCraterField field,int capacity){
            this.inner=inner;
            this.field=field??throw new ArgumentNullException(nameof(field));
            if(!Scalar.TryFromDouble(field.RadiusMeters,out this.radius)){throw new ArgumentOutOfRangeException(nameof(field));}
            this.capacity=Math.Max(1,capacity);
        }

        public PlanetCraterField Field=>this.field;

        public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
            this.inner?.WriteProperties(in key,priority,block);
            if(!this.TryGetEntry(in key,out Entry entry)){block.SetVector(InfoId,Vector4.zero);return;}
            var settings=this.field.Settings;
            block.SetVector(InfoId,new Vector4(settings.Levels,(float)this.field.RadiusMeters,(float)settings.SmallestDiameterMeters,(float)settings.EquilibriumLimitMeters));
            block.SetVector(LatticeAId,entry.A);
            block.SetVector(LatticeBId,entry.B);
            block.SetVector(LatticeCId,entry.C);
            block.SetVectorArray(KeepOutId,entry.KeepOut);
            block.SetVectorArray(KeepOutParamsId,entry.KeepOutParams);
        }

        /// <summary>key の Cell の値(検証用にも使う)。Cell の原点を作れない、格子番号が範囲外なら false。</summary>
        public bool TryGetValues(in PlanetCellKey key,out Vector4 a,out Vector4 b,out Vector4 c,out Vector4[] keepOut,out Vector4[] keepOutParams){
            a=b=c=default;keepOut=keepOutParams=null;
            if(!this.TryGetEntry(in key,out Entry entry)){return false;}
            a=entry.A;b=entry.B;c=entry.C;keepOut=entry.KeepOut;keepOutParams=entry.KeepOutParams;
            return true;
        }

        private bool TryGetEntry(in PlanetCellKey key,out Entry entry){
            if(this.cache.TryGetValue(key,out entry)){return true;}
            if(!PlanetCellFrame.TryCreate(in key,in this.radius,out PlanetCellFrame frame)){return false;}
            PlanetCellMeshBuilder.CenterDirection(in frame,out double ux,out double uy,out double uz);
            if(!TryEncode(this.field,ux,uy,uz,out entry)){return false;}
            if(this.cache.Count>=this.capacity){this.cache.Clear();}
            this.cache.Add(key,entry);
            return true;
        }

        /// <summary>中心の単位方向(ux, uy, uz)の Cell の値。</summary>
        private static bool TryEncode(PlanetCraterField field,double ux,double uy,double uz,out Entry entry){
            entry=null;
            double r=field.RadiusMeters;
            double inverse=1.0/field.LevelCell(0);
            if(!PlanetNoiseLattice.TrySplit(ux*r*inverse,out long ix,out float fx)||!PlanetNoiseLattice.TrySplit(uy*r*inverse,out long iy,out float fy)||
                !PlanetNoiseLattice.TrySplit(uz*r*inverse,out long iz,out float fz)){
                return false;
            }
            uint seed=field.Settings.Seed;
            var keepOuts=field.KeepOuts;
            entry=new Entry{
                A=new Vector4(PlanetNoiseLattice.Low(ix),PlanetNoiseLattice.High(ix),PlanetNoiseLattice.Low(iy),PlanetNoiseLattice.High(iy)),
                B=new Vector4(PlanetNoiseLattice.Low(iz),PlanetNoiseLattice.High(iz),seed&0xffffu,seed>>16),
                C=new Vector4(fx,fy,fz,keepOuts.Count),
                KeepOut=new Vector4[PlanetCraterField.MaximumKeepOuts],
                KeepOutParams=new Vector4[PlanetCraterField.MaximumKeepOuts],
            };
            for(int i=0;i<keepOuts.Count;i++){
                var zone=keepOuts[i];
                entry.KeepOut[i]=new Vector4((float)((zone.Direction.X-ux)*r),(float)((zone.Direction.Y-uy)*r),(float)((zone.Direction.Z-uz)*r),(float)zone.RadiusMeters);
                entry.KeepOutParams[i]=new Vector4((float)zone.MinimumDiameterMeters,zone.IncludeInfluence?1:0,0,0);
            }
            return true;
        }
    }
}
