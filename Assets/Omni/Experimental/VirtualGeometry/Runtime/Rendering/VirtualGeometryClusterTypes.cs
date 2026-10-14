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

    /// <summary>実行時生成clusterの頂点・bounds・cluster配置を持つGPU pool。slotは供給元が割り当てる。</summary>
    internal sealed class VirtualGeometryClusterPool:IDisposable{
        public readonly VirtualGeometryGridLayout Layout;
        public readonly int Capacity;
        public readonly GraphicsBuffer Vertices;
        public readonly GraphicsBuffer ClusterBounds;
        public readonly GraphicsBuffer TemplateRanges;
        public readonly GraphicsBuffer TemplateIndices;
        private readonly Stack<int> free=new Stack<int>();

        public VirtualGeometryClusterPool(VirtualGeometryGridLayout layout,int capacity){
            this.Layout=layout;this.Capacity=capacity;
            try{
                this.Vertices=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(capacity*layout.SlotVertexCount),VirtualGeometryPackedVertex.Stride);
                this.ClusterBounds=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(capacity*layout.SlotClusterCount),16);
                this.TemplateRanges=new GraphicsBuffer(GraphicsBuffer.Target.Structured,layout.SlotClusterCount,8);
                this.TemplateIndices=new GraphicsBuffer(GraphicsBuffer.Target.Structured,layout.TemplateIndices.Length,4);
                this.TemplateRanges.SetData(layout.TemplateRanges);this.TemplateIndices.SetData(layout.TemplateIndices);
            }catch{
                this.Dispose();
                throw;
            }
            for(int slot=capacity-1;slot>=0;slot--){this.free.Push(slot);}
        }

        public int FreeCount=>this.free.Count;
        public long Bytes=>(long)this.Capacity*this.Layout.SlotVertexCount*VirtualGeometryPackedVertex.Stride+(long)this.Capacity*this.Layout.SlotClusterCount*16;

        public bool TryAllocate(out int slot){
            if(this.free.Count==0){
                slot=-1;
                return false;
            }
            slot=this.free.Pop();
            return true;
        }

        public void Release(int slot){
            this.free.Push(slot);
        }

        public void Dispose(){
            this.Vertices?.Dispose();this.ClusterBounds?.Dispose();this.TemplateRanges?.Dispose();this.TemplateIndices?.Dispose();
        }
    }

    /// <summary>cull 空間への変換(アフィンの3行)、可視 index の出力先、bounds の拡大率。GPU の VGClusterDrawRecord と同じ並び。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct VirtualGeometryClusterDrawRecord{
        public const int Stride=64;
        public Vector4 Row0;
        public Vector4 Row1;
        public Vector4 Row2;
        public uint OutputStart;
        public float Scale;
        public uint Padding0;
        public uint Padding1;
    }

    /// <summary>実行時生成clusterの供給元×cameraの描画状態(候補slot、draw、可視index、indirect args、統計)。</summary>
    internal sealed class VirtualGeometryClusterCameraState:IDisposable{
        public readonly GraphicsBuffer Candidates;
        public readonly GraphicsBuffer DrawRecords;
        public readonly GraphicsBuffer VisibleIndices;
        public readonly GraphicsBuffer Arguments;
        public readonly GraphicsBuffer Statistics;
        /// <summary>候補ごとに (slot, draw)。</summary>
        public readonly uint[] CandidateData;
        public readonly VirtualGeometryClusterDrawRecord[] RecordData;
        public readonly Matrix4x4[] DrawObjectToWorld;
        public readonly MaterialPropertyBlock[] DrawProperties;
        public readonly Vector4[] PlaneData=new Vector4[6];
        public readonly VirtualGeometryClusterDraws Draws=new VirtualGeometryClusterDraws();
        public int CandidateCount;
        public int DrawCount;
        public VirtualGeometryClusterCullSpace CullSpace;
        /// <summary>この camera の今の描画で、prepass の段が cull を済ませたか(forward の段はその結果を描き、印を消す)。</summary>
        public bool CulledInPrepass;

        public VirtualGeometryClusterCameraState(VirtualGeometryGridLayout layout,int maximumDrawSlots){
            try{
                this.Candidates=new GraphicsBuffer(GraphicsBuffer.Target.Structured,maximumDrawSlots,8);
                this.DrawRecords=new GraphicsBuffer(GraphicsBuffer.Target.Structured,maximumDrawSlots,VirtualGeometryClusterDrawRecord.Stride);
                this.VisibleIndices=new GraphicsBuffer(GraphicsBuffer.Target.Structured,checked(maximumDrawSlots*layout.SlotIndexCount),4);
                this.Arguments=new GraphicsBuffer(GraphicsBuffer.Target.Raw|GraphicsBuffer.Target.IndirectArguments,checked(maximumDrawSlots*4),4);
                this.Statistics=new GraphicsBuffer(GraphicsBuffer.Target.Structured,4,4);
                var arguments=new uint[maximumDrawSlots*4];
                for(int i=0;i<maximumDrawSlots;i++){arguments[i*4+1]=1;}
                this.Arguments.SetData(arguments);this.Statistics.SetData(new uint[4]);
            }catch{
                this.Dispose();
                throw;
            }
            this.CandidateData=new uint[maximumDrawSlots*2];
            this.RecordData=new VirtualGeometryClusterDrawRecord[maximumDrawSlots];
            this.DrawObjectToWorld=new Matrix4x4[maximumDrawSlots];
            this.DrawProperties=new MaterialPropertyBlock[maximumDrawSlots];
        }

        public void Dispose(){
            this.Candidates?.Dispose();this.DrawRecords?.Dispose();this.VisibleIndices?.Dispose();this.Arguments?.Dispose();this.Statistics?.Dispose();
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

    /// <summary>
    /// 供給元が camera ごとに組み立てる draw の一覧。draw ごとに、描画行列(unity_ObjectToWorld)、cull 空間への行列、
    /// MaterialPropertyBlock(null なら共有)を持ち、その draw で描く slot を足す。
    /// </summary>
    public sealed class VirtualGeometryClusterDraws{
        internal readonly List<int> Slots=new List<int>();
        internal readonly List<int> SlotDraw=new List<int>();
        internal readonly List<Matrix4x4> ObjectToWorld=new List<Matrix4x4>();
        internal readonly List<Matrix4x4> ObjectToCull=new List<Matrix4x4>();
        internal readonly List<MaterialPropertyBlock> Properties=new List<MaterialPropertyBlock>();

        /// <summary>cull を行う空間。既定は world(この camera の値)。</summary>
        public VirtualGeometryClusterCullSpace CullSpace{get;set;}
        public int DrawCount=>this.ObjectToWorld.Count;

        /// <summary>新しい draw を始める。以後の <see cref="Add"/> はこの draw に入る。</summary>
        public void Begin(Matrix4x4 objectToWorld,Matrix4x4 objectToCull,MaterialPropertyBlock properties){
            this.ObjectToWorld.Add(objectToWorld);this.ObjectToCull.Add(objectToCull);this.Properties.Add(properties);
        }

        public void Add(int slot){
            if(this.ObjectToWorld.Count==0){throw new InvalidOperationException("Begin must be called before Add.");}
            this.Slots.Add(slot);this.SlotDraw.Add(this.ObjectToWorld.Count-1);
        }

        internal void Reset(VirtualGeometryClusterCullSpace space){
            this.Slots.Clear();this.SlotDraw.Clear();this.ObjectToWorld.Clear();this.ObjectToCull.Clear();this.Properties.Clear();
            this.CullSpace=space;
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
