using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.PcgWfc.Dots{
    /// <summary>
    /// 動くブロックの描画。Entities Graphics は使わない(Omni 0.1 の Guard が、Entities Graphics の描画 Entity を止めるため)。
    /// 位置(float4)と向き(float4)の配列を GraphicsBuffer へ送り、<see cref="Graphics.RenderMeshIndirect"/> 1 回で全部描く(シェーダーが SV_InstanceID で引く)。
    /// </summary>
    public sealed class IndirectDebrisRenderer:IDebrisRenderer{
        private static readonly int PositionsId=Shader.PropertyToID("_DebrisPositions");
        private static readonly int RotationsId=Shader.PropertyToID("_DebrisRotations");

        private readonly Mesh mesh;
        private readonly Material material;
        private readonly MaterialPropertyBlock block=new MaterialPropertyBlock();
        private readonly GraphicsBuffer arguments;
        private readonly GraphicsBuffer.IndirectDrawIndexedArgs[] argumentData=new GraphicsBuffer.IndirectDrawIndexedArgs[1];
        private GraphicsBuffer positions;
        private GraphicsBuffer rotations;
        private int capacity;

        /// <summary>最後の描画で、送った量(バイト)。</summary>
        public long UploadedBytes{get;private set;}
        /// <summary>最後の描画で、送るのにかかった時間(ms。主スレッドの時間)。</summary>
        public double UploadMilliseconds{get;private set;}

        public IndirectDebrisRenderer(Material material){
            this.material=material??throw new ArgumentNullException(nameof(material));
            mesh=CreateCube(0.5f);
            arguments=new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments,1,GraphicsBuffer.IndirectDrawIndexedArgs.size);
        }

        /// <summary>1 辺 size(m)の立方体(原点が中心、面ごとに頂点 4 つ。回り方は BoxSurface と同じで外向き)。</summary>
        public static Mesh CreateCube(float size){
            float h=size*0.5f;
            int3[] normals={new int3(1,0,0),new int3(-1,0,0),new int3(0,1,0),new int3(0,-1,0),new int3(0,0,1),new int3(0,0,-1)};
            int3[] axisU={new int3(0,1,0),new int3(0,0,1),new int3(0,0,1),new int3(1,0,0),new int3(1,0,0),new int3(0,1,0)};
            int3[] axisV={new int3(0,0,1),new int3(0,1,0),new int3(1,0,0),new int3(0,0,1),new int3(0,1,0),new int3(1,0,0)};
            var vertices=new Vector3[24];var cubeNormals=new Vector3[24];var indices=new int[36];
            for(int d=0;d<6;d++){
                float3 n=normals[d],u=(float3)axisU[d]*h,v=(float3)axisV[d]*h,c=n*h;
                int s=d*4;
                vertices[s]=c-u-v;vertices[s+1]=c+u-v;vertices[s+2]=c+u+v;vertices[s+3]=c-u+v;
                for(int k=0;k<4;k++){cubeNormals[s+k]=n;}
                int i=d*6;
                indices[i]=s;indices[i+1]=s+1;indices[i+2]=s+2;indices[i+3]=s;indices[i+4]=s+2;indices[i+5]=s+3;
            }
            var mesh=new Mesh{name="DebrisCube",vertices=vertices,normals=cubeNormals,triangles=indices};
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one*size);
            return mesh;
        }

        private void EnsureCapacity(int count){
            if(count<=capacity&&positions!=null){return;}
            positions?.Dispose();rotations?.Dispose();
            capacity=Mathf.Max(count,Mathf.Max(1024,capacity*2));
            positions=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity,16);
            rotations=new GraphicsBuffer(GraphicsBuffer.Target.Structured,capacity,16);
        }

        private int uploadedCount;
        /// <summary>動くブロックが影を落とすか(落とすと、影の描画で、ブロックの数だけ重くなる)。</summary>
        public bool CastShadows{get;set;}=true;
        /// <summary>描画を積んだ回数(診断用)。</summary>
        public int SubmitCount{get;private set;}
        public string LastSubmitInfo{get;private set;}="-";
        public Material Material=>material;

        /// <summary>count 個のブロックの位置と向きを、GraphicsBuffer へ送る(フレームに 1 回)。描くのは <see cref="Submit"/>。</summary>
        public unsafe void Upload(in UnsafeList<float4> positionList,in UnsafeList<float4> rotationList,int count){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            // UnsafeList の中身を、そのまま NativeArray として見る(コピーしない)。
            NativeArray<float4> positionData=CollectionHelper.ConvertExistingDataToNativeArray<float4>(positionList.Ptr,positionList.Length,Allocator.None,true);
            NativeArray<float4> rotationData=CollectionHelper.ConvertExistingDataToNativeArray<float4>(rotationList.Ptr,rotationList.Length,Allocator.None,true);
            uploadedCount=Mathf.Max(0,count);
            if(uploadedCount==0){UploadedBytes=0;UploadMilliseconds=0;return;}
            EnsureCapacity(uploadedCount);
            positions.SetData(positionData,0,0,uploadedCount);
            rotations.SetData(rotationData,0,0,uploadedCount);
            argumentData[0]=new GraphicsBuffer.IndirectDrawIndexedArgs{
                indexCountPerInstance=mesh.GetIndexCount(0),instanceCount=(uint)uploadedCount,startIndex=mesh.GetIndexStart(0),
                baseVertexIndex=mesh.GetBaseVertex(0),startInstance=0,
            };
            arguments.SetData(argumentData);
            UploadedBytes=(long)uploadedCount*32;
            UploadMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        /// <summary>
        /// 送ったブロックを、描画に積む。カメラが描き始める合図(RenderPipelineManager.beginCameraRendering)の中で、カメラごとに呼ぶ。
        /// bounds は全ブロックを含む範囲。
        /// </summary>
        public void Submit(Bounds bounds,Camera camera=null){
            if(uploadedCount<=0||positions==null){return;}
            block.SetBuffer(PositionsId,positions);
            block.SetBuffer(RotationsId,rotations);
            var renderParams=new RenderParams(material){
                worldBounds=bounds,matProps=block,shadowCastingMode=CastShadows?ShadowCastingMode.On:ShadowCastingMode.Off,receiveShadows=true,layer=0,
            };
            Graphics.RenderMeshIndirect(renderParams,mesh,arguments,1);
            SubmitCount++;
            LastSubmitInfo="instances="+uploadedCount+" indexCount="+mesh.GetIndexCount(0)+" bounds="+bounds.center.ToString("F0")+"/"+bounds.size.ToString("F0");
        }

        public void Dispose(){
            positions?.Dispose();rotations?.Dispose();arguments?.Dispose();
            positions=null;rotations=null;
            if(mesh!=null){if(Application.isPlaying){UnityEngine.Object.Destroy(mesh);}else{UnityEngine.Object.DestroyImmediate(mesh);}}
        }
    }
}
