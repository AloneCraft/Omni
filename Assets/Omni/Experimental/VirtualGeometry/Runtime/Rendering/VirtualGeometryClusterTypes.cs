using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace VirtualizedGeometry{
    /// <summary>
    /// 実行時生成clusterの1 slot(cell)の頂点とclusterの配置。全slotが同じ配置を使い、index値はslot内の頂点番号。
    /// 頂点はgrid((N+1)×(N+1)、行優先 v=y*(N+1)+x)の後に、4辺のskirt(辺ごとにN+1個。辺0:y=0、1:x=N、2:y=N、3:x=0、辺に沿ってx・yの増える順)を置く。
    /// clusterはM×M quadの格子で、cell境界に接するclusterは、その辺のskirt(両面)も含む。
    /// 供給元はgridのu(x方向)・v(y方向)を、外向き法線がcross(v,u)になる向きで置く(Unityの左手系で時計回りが表)。
    /// </summary>
    public sealed class VirtualGeometryGridLayout{
        public int CellQuads{get;}
        public int ClusterQuads{get;}
        public int GridVertexCount{get;}
        public int SlotVertexCount{get;}
        public int SlotClusterCount{get;}
        public int SlotIndexCount{get;}
        internal uint[] TemplateRanges{get;}
        internal uint[] TemplateIndices{get;}

        public VirtualGeometryGridLayout(int cellQuads,int clusterQuads){
            if(clusterQuads<1||cellQuads<clusterQuads||cellQuads%clusterQuads!=0){throw new ArgumentException("cellQuadsはclusterQuadsの正の倍数にしてください。");}
            this.CellQuads=cellQuads;this.ClusterQuads=clusterQuads;
            int side=cellQuads+1;
            this.GridVertexCount=side*side;
            this.SlotVertexCount=this.GridVertexCount+4*side;
            int clustersPerSide=cellQuads/clusterQuads;
            this.SlotClusterCount=clustersPerSide*clustersPerSide;
            this.TemplateRanges=new uint[this.SlotClusterCount*2];
            List<uint> indices=new List<uint>();
            for(int cy=0;cy<clustersPerSide;cy++){
                for(int cx=0;cx<clustersPerSide;cx++){
                    int cluster=cy*clustersPerSide+cx;
                    this.TemplateRanges[cluster*2]=(uint)indices.Count;
                    for(int y=cy*clusterQuads;y<(cy+1)*clusterQuads;y++){
                        for(int x=cx*clusterQuads;x<(cx+1)*clusterQuads;x++){
                            uint a=this.Grid(x,y);uint b=this.Grid(x+1,y);uint c=this.Grid(x,y+1);uint d=this.Grid(x+1,y+1);
                            indices.Add(a);indices.Add(c);indices.Add(b);
                            indices.Add(b);indices.Add(c);indices.Add(d);
                        }
                    }
                    if(cy==0){this.AddSkirt(indices,0,cx*clusterQuads,clusterQuads);}
                    if(cx==clustersPerSide-1){this.AddSkirt(indices,1,cy*clusterQuads,clusterQuads);}
                    if(cy==clustersPerSide-1){this.AddSkirt(indices,2,cx*clusterQuads,clusterQuads);}
                    if(cx==0){this.AddSkirt(indices,3,cy*clusterQuads,clusterQuads);}
                    this.TemplateRanges[cluster*2+1]=(uint)indices.Count-this.TemplateRanges[cluster*2];
                }
            }
            this.TemplateIndices=indices.ToArray();
            int maximum=0;
            for(int cluster=0;cluster<this.SlotClusterCount;cluster++){maximum+=(int)this.TemplateRanges[cluster*2+1];}
            this.SlotIndexCount=maximum;
        }

        /// <summary>grid頂点(x,y)のslot内番号。</summary>
        public uint Grid(int x,int y){
            return (uint)(y*(this.CellQuads+1)+x);
        }

        /// <summary>辺edgeのt番目のskirt頂点のslot内番号。</summary>
        public uint Skirt(int edge,int t){
            return (uint)(this.GridVertexCount+edge*(this.CellQuads+1)+t);
        }

        /// <summary>辺edgeのt番目に対応するgrid頂点。</summary>
        public uint EdgeGrid(int edge,int t){
            int n=this.CellQuads;
            if(edge==0){return this.Grid(t,0);}
            if(edge==1){return this.Grid(n,t);}
            if(edge==2){return this.Grid(t,n);}
            return this.Grid(0,t);
        }

        private void AddSkirt(List<uint> indices,int edge,int start,int count){
            for(int t=start;t<start+count;t++){
                uint g0=this.EdgeGrid(edge,t);uint g1=this.EdgeGrid(edge,t+1);uint s0=this.Skirt(edge,t);uint s1=this.Skirt(edge,t+1);
                // 視点が辺のどちら側にあっても隙間を塞ぐため、両面を出す。
                indices.Add(g0);indices.Add(s0);indices.Add(g1);
                indices.Add(g1);indices.Add(s0);indices.Add(s1);
                indices.Add(g0);indices.Add(g1);indices.Add(s0);
                indices.Add(g1);indices.Add(s1);indices.Add(s0);
            }
        }
    }

    /// <summary>
    /// cluster の cull を行う空間。world とは限らない(Omni の対数描画では、カメラ相対の物理空間)。
    /// カメラの位置・視錐台の6平面・HZB 用の ViewProjection はすべてこの空間で表す。
    /// </summary>
    public readonly struct VirtualGeometryClusterCullSpace{
        public readonly Vector3 CameraPosition;
        public readonly Plane[] Planes;
        public readonly Matrix4x4 ViewProjection;
        public readonly float NearPlane;
        /// <summary>HZB の遮蔽判定を使ってよいか。深度が ViewProjection と同じ写像でないとき(対数描画など)は false。</summary>
        public readonly bool OcclusionAllowed;

        public VirtualGeometryClusterCullSpace(Vector3 cameraPosition,Plane[] planes,Matrix4x4 viewProjection,float nearPlane,bool occlusionAllowed){
            if(planes==null||planes.Length!=6){throw new ArgumentException("Six planes are required.",nameof(planes));}
            this.CameraPosition=cameraPosition;this.Planes=planes;this.ViewProjection=viewProjection;this.NearPlane=nearPlane;this.OcclusionAllowed=occlusionAllowed;
        }
    }

    /// <summary>実行時生成clusterの供給元がcameraごとの選択で受け取る視点の情報。座標はworld空間。</summary>
    public readonly struct VirtualGeometryClusterView{
        public readonly Camera Camera;
        public readonly Vector3 CameraPosition;
        public readonly Plane[] FrustumPlanes;
        /// <summary>透視投影では画面誤差 = world誤差×ProjectionScale/距離。正射影では world誤差×ProjectionScale。</summary>
        public readonly float ProjectionScale;
        public readonly float NearPlane;
        public readonly bool Orthographic;
        /// <summary>world 空間の GPU 用 ViewProjection(HZB の判定に使う)。</summary>
        public readonly Matrix4x4 ViewProjection;

        public VirtualGeometryClusterView(Camera camera,Vector3 cameraPosition,Plane[] frustumPlanes,float projectionScale,float nearPlane,bool orthographic,Matrix4x4 viewProjection){
            this.Camera=camera;this.CameraPosition=cameraPosition;this.FrustumPlanes=frustumPlanes;
            this.ProjectionScale=projectionScale;this.NearPlane=nearPlane;this.Orthographic=orthographic;this.ViewProjection=viewProjection;
        }
    }
}
