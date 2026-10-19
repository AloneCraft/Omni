using System;
using Unity.Mathematics;
using UnityEngine;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;

namespace Omni.Moon{
    /// <summary>
    /// 地面の POM の座標系。高さテクスチャの座標 w は、面の座標(Cell の格子 (X+u)/2^L、面全体で連続)に比例させる: w = 面の座標 × (S / 周期)(S = 面の一辺の弧長の基準 = π/2·R)。
    /// 頂点の UV は面の座標を float で持つので、深い階層では 0.16 m 刻みに量子化されて使えない。そこで Cell の原点の w を double で求め、wrap した値(phase)を渡し、
    /// Cell の中は原点からの相対位置(物体空間、mm の精度)を、地面に沿った双対基底(dualU/dualV)で w の差にする。隣の Cell は同じ面の座標から出るので、境界で w が連続する
    /// (面の境界、立方体の辺では連続しない)。基準点を決める必要がなく、月のどこでも同じ式で動く。
    /// </summary>
    public static class MoonPomMapping{
        /// <summary>w の単位長が表す距離(m)の基準: 面の一辺の弧長 = π/2·R。</summary>
        public static readonly double FaceArcMeters=Math.PI*0.5*MoonDefinition.RadiusMeters;

        /// <summary>
        /// key の Cell の POM の座標系を求める。phase = 原点の w を 1 で wrap した値。dualU/dualV = (地面に沿った変位 Δ[m]) · dual / (Cell の原点までの距離[m]) が w の差になるベクトル
        /// (単位球面での値。shader が _PlanetCellUp.w で割る)。階層が深すぎる Cell は false。
        /// </summary>
        public static bool TryCell(in PlanetCellKey key,double periodMeters,out Vector2 phase,out Vector3 dualU,out Vector3 dualV){
            phase=default;dualU=default;dualV=default;
            if(key.Level>30||key.X.High!=0||key.Y.High!=0||!(periodMeters>0)){return false;}
            uint cellX=(uint)key.X.Low,cellY=(uint)key.Y.Low;
            double count=Math.Pow(2.0,key.Level);
            // Cell の 1 quad(64 分の 1)だけ離れた 4 点の方向から、Cell の中心での接線を数値微分で求める(単位球面)。
            const double step=1.0/64.0;
            CubeGridMap.DirectionFromCell(key.Face,key.Level,cellX,cellY,0.5,0.5,out double cx,out double cy,out double cz);
            CubeGridMap.DirectionFromCell(key.Face,key.Level,cellX,cellY,0.5+step,0.5,out double ux1,out double uy1,out double uz1);
            CubeGridMap.DirectionFromCell(key.Face,key.Level,cellX,cellY,0.5-step,0.5,out double ux0,out double uy0,out double uz0);
            CubeGridMap.DirectionFromCell(key.Face,key.Level,cellX,cellY,0.5,0.5+step,out double vx1,out double vy1,out double vz1);
            CubeGridMap.DirectionFromCell(key.Face,key.Level,cellX,cellY,0.5,0.5-step,out double vx0,out double vy0,out double vz0);
            double3 normal=new double3(cx,cy,cz);
            double3 tangentU=new double3(ux1-ux0,uy1-uy0,uz1-uz0)/(2*step);
            double3 tangentV=new double3(vx1-vx0,vy1-vy0,vz1-vz0)/(2*step);
            // 地面の中の双対基底: Δ = a·Tu + b·Tv のとき a = Δ·Du、b = Δ·Dv。
            double3 crossV=math.cross(tangentV,normal);
            double3 crossU=math.cross(normal,tangentU);
            double denominatorU=math.dot(tangentU,crossV),denominatorV=math.dot(tangentV,crossU);
            if(!(Math.Abs(denominatorU)>1e-30)||!(Math.Abs(denominatorV)>1e-30)){return false;}
            double3 dualDirectionU=crossV/denominatorU,dualDirectionV=crossU/denominatorV;
            // w = (X+u)/2^L · (S/周期)。Cell の中の u の 1 単位あたりの w は kappa。
            double scale=FaceArcMeters/periodMeters;
            double kappa=scale/count;
            double wu=(cellX+0.5)/count*scale,wv=(cellY+0.5)/count*scale;
            phase=new Vector2((float)(wu-Math.Floor(wu)),(float)(wv-Math.Floor(wv)));
            dualU=new Vector3((float)(dualDirectionU.x*kappa),(float)(dualDirectionU.y*kappa),(float)(dualDirectionU.z*kappa));
            dualV=new Vector3((float)(dualDirectionV.x*kappa),(float)(dualDirectionV.y*kappa),(float)(dualDirectionV.z*kappa));
            return true;
        }

        /// <summary>Cell の中心の w(wrap 前、double)。検証用。</summary>
        public static void CenterW(in PlanetCellKey key,double periodMeters,out double wu,out double wv){
            double count=Math.Pow(2.0,key.Level),scale=FaceArcMeters/periodMeters;
            wu=((double)key.X.Low+0.5)/count*scale;wv=((double)key.Y.Low+0.5)/count*scale;
        }
    }

    /// <summary>
    /// Cell ごとの draw の値を、色のタイル(<see cref="IPlanetCellPropertySource"/> の既存の供給元)と POM の座標系の両方で書く。
    /// 書く値: _MoonPomPhase = (phase.x, phase.y, 0, 有効なら 1)、_MoonPomDualU / _MoonPomDualV = 双対基底(<see cref="MoonPomMapping"/>)。
    /// </summary>
    public sealed class MoonCellProperties:IPlanetCellPropertySource{
        private static readonly int PhaseId=Shader.PropertyToID("_MoonPomPhase");
        private static readonly int DualUId=Shader.PropertyToID("_MoonPomDualU");
        private static readonly int DualVId=Shader.PropertyToID("_MoonPomDualV");
        private readonly IPlanetCellPropertySource inner;
        private readonly double periodMeters;

        public MoonCellProperties(IPlanetCellPropertySource inner,double periodMeters){
            this.inner=inner;this.periodMeters=periodMeters;
        }

        public void WriteProperties(in PlanetCellKey key,float priority,MaterialPropertyBlock block){
            this.inner?.WriteProperties(in key,priority,block);
            if(MoonPomMapping.TryCell(in key,this.periodMeters,out Vector2 phase,out Vector3 dualU,out Vector3 dualV)){
                block.SetVector(PhaseId,new Vector4(phase.x,phase.y,0,1));
                block.SetVector(DualUId,dualU);block.SetVector(DualVId,dualV);
            }else{
                block.SetVector(PhaseId,Vector4.zero);
            }
        }
    }
}
