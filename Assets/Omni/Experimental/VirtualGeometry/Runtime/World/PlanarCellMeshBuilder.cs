using System;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World{
    /// <summary>平面の地形の高さの正本(平面上の点 (x, z) m、平面の中心が原点)。</summary>
    public interface IPlanarHeightField{
        /// <summary>点 (x, z) の高さ(m)。spacing はこの階層の 1 quad の長さ(帯域制限に使う)。有限でない値は、その Cell を描かない。</summary>
        double SampleHeightMeters(double x,double z,double spacing);
        /// <summary>|高さ| の上限(m)。選択の bounds に含める。</summary>
        float MaximumAbsoluteHeightMeters{get;}
    }

    /// <summary>
    /// 平面の Cell 1 つ分の頂点(<see cref="VirtualGeometryGridLayout"/> の配置)を CPU で作る。高さ 0 の平面(field が null)は、旧 GPU 生成(PlaneTerrainGenerate.compute)と bit 単位で同じ。
    /// 位置は Cell の原点(平面上の Cell の中心)からの相対位置 ((i−N/2)·q, h, (j−N/2)·q)。q は 1 quad の長さ。
    /// 法線は格子の外の 1 周を含めた中心差分 normalize(cross(dv, du))(球の <see cref="PlanetCellMeshBuilder"/> と同じ式)で、高さ 0 では常に +Y。
    /// </summary>
    public sealed class PlanarCellMeshBuilder{
        private readonly int cellQuads;
        private readonly int side;
        private readonly int ring;
        private readonly double[] heights;

        public PlanarCellMeshBuilder(int cellQuads){
            if(cellQuads<1){throw new ArgumentOutOfRangeException(nameof(cellQuads));}
            this.cellQuads=cellQuads;this.side=cellQuads+1;this.ring=cellQuads+3;
            this.heights=new double[this.ring*this.ring];
            this.SlotVertexCount=this.side*this.side+4*this.side;
        }

        /// <summary>1 Cell の頂点数(grid と 4 辺の skirt)。</summary>
        public int SlotVertexCount{get;}

        /// <summary>
        /// Cell の頂点を vertices[offset..offset+<see cref="SlotVertexCount"/>) に書く。centerX・centerZ は Cell の中心の平面上の位置(m)、quadLength は 1 quad の長さ、
        /// skirtDepth は 4 辺の skirt を下げる距離、faceRange は UV。bounds は Cell の原点からの中心 xyz と半径 w。高さが有限でなければ false。
        /// </summary>
        public bool Build(IPlanarHeightField field,double centerX,double centerZ,float quadLength,float skirtDepth,Vector4 faceRange,
            VirtualGeometryPackedVertex[] vertices,int offset,out Vector4 bounds){
            bounds=default;
            if(vertices==null||offset<0||offset+this.SlotVertexCount>vertices.Length){throw new ArgumentOutOfRangeException(nameof(vertices));}
            float half=this.cellQuads*0.5f;
            if(field!=null){
                for(int j=0;j<this.ring;j++){
                    for(int i=0;i<this.ring;i++){
                        double x=centerX+(double)((i-1-half)*quadLength),z=centerZ+(double)((j-1-half)*quadLength);
                        double h=field.SampleHeightMeters(x,z,quadLength);
                        if(double.IsNaN(h)||double.IsInfinity(h)){return false;}
                        this.heights[j*this.ring+i]=h;
                    }
                }
            }else{
                Array.Clear(this.heights,0,this.heights.Length);
            }
            Vector3 low=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue);
            Vector3 high=new Vector3(float.MinValue,float.MinValue,float.MinValue);
            float uvScale=faceRange.z/this.cellQuads;
            for(int j=0;j<this.side;j++){
                for(int i=0;i<this.side;i++){
                    int index=(j+1)*this.ring+(i+1);
                    Vector3 position=new Vector3((i-half)*quadLength,(float)this.heights[index],(j-half)*quadLength);
                    Vector3 normal=this.Normal(i+1,j+1,quadLength);
                    Vector2 uv=new Vector2(faceRange.x+i*uvScale,faceRange.y+j*uvScale);
                    vertices[offset+j*this.side+i]=new VirtualGeometryPackedVertex(position,normal,uv);
                    low=Vector3.Min(low,position);high=Vector3.Max(high,position);
                }
            }
            int grid=this.side*this.side;
            for(int edge=0;edge<4;edge++){
                for(int t=0;t<this.side;t++){
                    int i=t,j=t;
                    if(edge==0){j=0;}else if(edge==1){i=this.cellQuads;}else if(edge==2){j=this.cellQuads;}else{i=0;}
                    VirtualGeometryPackedVertex top=vertices[offset+j*this.side+i];
                    Vector3 position=top.Position;position.y-=skirtDepth;
                    vertices[offset+grid+edge*this.side+t]=new VirtualGeometryPackedVertex(position,top.Normal,top.UV);
                    low=Vector3.Min(low,position);high=Vector3.Max(high,position);
                }
            }
            Vector3 middle=(low+high)*0.5f;
            float extent=((high-low)*0.5f).magnitude;
            if(float.IsNaN(extent)||float.IsInfinity(extent)){return false;}
            bounds=new Vector4(middle.x,middle.y,middle.z,extent);
            return true;
        }

        // 格子の (i, j)(外の 1 周を含む番号)の法線。du=(2q, hR−hL, 0)、dv=(0, hU−hD, 2q) から cross(dv, du) = (−2q·(hR−hL), 4q², −2q·(hU−hD))。
        private Vector3 Normal(int i,int j,float quadLength){
            double dx=this.heights[j*this.ring+(i+1)]-this.heights[j*this.ring+(i-1)];
            double dz=this.heights[(j+1)*this.ring+i]-this.heights[(j-1)*this.ring+i];
            double span=2.0*quadLength;
            double length=Math.Sqrt(dx*dx+span*span+dz*dz);
            if(!(length>0)){return Vector3.up;}
            // +0f は、高さ 0 の −0 を +0 にする(旧 GPU 生成と bit 単位で同じにする)。
            return new Vector3((float)(-dx/length)+0f,(float)(span/length),(float)(-dz/length)+0f);
        }
    }
}
