using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace VirtualizedGeometry{
    internal sealed class VirtualGeometrySharedGpuPart{
        internal readonly string PageId;internal readonly int VertexBase;internal readonly uint[] Indices;
        internal VirtualGeometrySharedGpuPart(string pageId,int vertexBase,uint[] indices){
            if(string.IsNullOrEmpty(pageId)||vertexBase<0||indices==null||indices.Length==0||indices.Length%3!=0){throw new ArgumentException("Invalid indexed draw part.");}
            PageId=pageId;VertexBase=vertexBase;Indices=(uint[])indices.Clone();
        }
    }
    public readonly struct VirtualGeometrySharedAttribute{
        public readonly uint PositionSlot;
        public readonly Vector3 Normal;
        public readonly Vector2 Uv;
        public VirtualGeometrySharedAttribute(uint positionSlot,Vector3 normal,Vector2 uv){PositionSlot=positionSlot;Normal=normal;Uv=uv;}
    }
    /// <summary>GPUへ渡したfloat位置と同じ局所三角形。Logical原点は精度を保ったまま別に返す。</summary>
    public readonly struct VirtualGeometrySharedLocalTriangle{
        public readonly long Generation;
        public readonly int Lod;
        public readonly uint A,B,C;
        public readonly L.Vector3 Origin;
        public readonly Vector3 PositionA,PositionB,PositionC;
        internal VirtualGeometrySharedLocalTriangle(in VirtualGeometrySharedTriangle canonical,in L.Vector3 origin,Vector3 a,Vector3 b,Vector3 c){
            Generation=canonical.Generation;Lod=canonical.Lod;A=canonical.A;B=canonical.B;C=canonical.C;Origin=origin;PositionA=a;PositionB=b;PositionC=c;
        }
    }
    /// <summary>
    /// 一つのLogical描画原点で一度だけ評価した共有位置を、通常VG pageへ渡すimmutableなview。
    /// 呼出し側は全参加領域へ同じ配置を使い、全描画を提出してからAfterSubmissionを同じgraphics queueで呼ぶ。
    /// </summary>
    internal sealed class VirtualGeometrySharedGpuView:IDisposable{
        // Retiring or unproven owners must not become eligible for buffer finalizers before a proven GPU completion.
        private static readonly HashSet<VirtualGeometrySharedGpuView> owners=new HashSet<VirtualGeometrySharedGpuView>();
        private static bool watchingReload;
        internal static int LiveOwnerCount=>owners.Count;
        internal readonly struct Part{
            internal readonly VirtualGeometryGpuPage Page;internal readonly int VertexBase;
            internal Part(VirtualGeometryGpuPage page,int vertexBase){Page=page;VertexBase=vertexBase;}
        }
        private readonly List<Part> parts=new List<Part>();
        internal IReadOnlyList<Part> Parts=>parts;
        internal VirtualGeometryGpuPage Page=>parts.Count>0?parts[0].Page:null;
        internal GraphicsBuffer PositionWords=>positions;
        private readonly VirtualGeometrySharedSnapshot snapshot;
        private readonly L.Vector3 origin;
        private readonly Dictionary<uint,Vector3> relativePositions;
        private readonly object camera;
        private readonly long submission,reserved;
        private GraphicsBuffer attributes,positions,receipt;
        private AsyncGPUReadbackRequest request;
        private VirtualGeometrySharedDrawReceipt draw;
        private bool recorded,completed,retired,released,failed;
        public bool Released=>released;
        public long GeometryBytes{get;}
        public long IndexTemplateBytes{get;}
        internal long OwnedGpuBytes{
            get{
                var buffers=new HashSet<GraphicsBuffer>();
                void Add(GraphicsBuffer buffer){if(buffer!=null&&buffer.IsValid()){buffers.Add(buffer);}}
                Add(attributes);Add(positions);Add(receipt);long batches=0;
                foreach(var part in parts){var p=part.Page;Add(p.IndexBuffer);Add(p.ClusterBuffer);Add(p.NodeBuffer);Add(p.GroupLinkBuffer);Add(p.LevelNodeBuffer);Add(p.ChunkBuffer);Add(p.LevelStartBuffer);Add(p.MaterialRangeBuffer);Add(p.PageResidencyBuffer);Add(p.PageTableBuffer);Add(p.LegacyDebugBuffer);Add(p.ArgumentsBuffer);batches+=p.BatchBytes;}
                foreach(var buffer in buffers){batches+=(long)buffer.count*buffer.stride;}return batches;
            }
        }
        public double MaximumPositionErrorMeters{get;private set;}
        private static uint Word(float value)=>unchecked((uint)BitConverter.SingleToInt32Bits(value));
        private VirtualGeometrySharedGpuView(VirtualGeometrySharedVertexPool pool,VirtualGeometrySharedSnapshot snapshot,in L.Vector3 origin,
            object camera,long submission,VirtualGeometrySharedAttribute[] input,uint[] indices,long budget,double maximumPositionError,VirtualGeometrySharedGpuPart[] splitParts=null){
            if(pool==null||snapshot==null||snapshot.Retired||camera==null||input==null||input.Length==0||(splitParts==null&&(indices==null||indices.Length!=snapshot.IndexCount||indices.Length==0))||submission<1||!double.IsFinite(maximumPositionError)||maximumPositionError<=0){throw new ArgumentException("A prepared snapshot, matching topology, camera identity and finite precision bound are required.");}
            this.snapshot=snapshot;this.camera=camera;this.submission=submission;this.origin=origin;
            var used=new HashSet<uint>(snapshot.Indices.ToArray());var relative=new Dictionary<uint,Vector3>();
            relativePositions=relative;
            // GPU表は公開頂点だけを詰める。CPUのslot identityと寿命はsnapshotに残す。
            var gpuSlots=new Dictionary<uint,uint>(used.Count);
            var words=new uint[checked(used.Count*3)];
            foreach(uint slot in used){
                var canonicalPosition=pool.Position(slot);
                if(!L.Vector3.TrySubtract(in canonicalPosition,in origin,out var exact)||!exact.TryToFloat3(out Unity.Mathematics.float3 finite)||!exact.X.TryToDouble(out double x)||!exact.Y.TryToDouble(out double y)||!exact.Z.TryToDouble(out double z)){throw new InvalidOperationException("Shared position difference is unavailable.");}
                Vector3 p=finite;
                double error=Math.Max(Math.Abs(x-p.x),Math.Max(Math.Abs(y-p.y),Math.Abs(z-p.z)));MaximumPositionErrorMeters=Math.Max(MaximumPositionErrorMeters,error);
                if(error>maximumPositionError){throw new InvalidOperationException("The shared view origin exceeds its permitted position error.");}
                uint dense=(uint)gpuSlots.Count;gpuSlots.Add(slot,dense);relative.Add(slot,p);int at=checked((int)dense*3);words[at]=Word(p.x);words[at+1]=Word(p.y);words[at+2]=Word(p.z);
            }
            var template=new VirtualGeometryPackedVertex[input.Length];
            for(int i=0;i<input.Length;i++){
                var a=input[i];if(!relative.TryGetValue(a.PositionSlot,out Vector3 p)||!VirtualGeometryConnection.Finite(a.Normal)||!float.IsFinite(a.Uv.x)||!float.IsFinite(a.Uv.y)||a.Normal.sqrMagnitude==0){throw new ArgumentException("Invalid shared corner attribute.");}
                template[i]=new VirtualGeometryPackedVertex(p,a.Normal,a.Uv);
            }
            var canonical=snapshot.Indices;var descriptions=new List<(uint[] indices,int vertexBase,int first)>();
            if(splitParts==null){descriptions.Add((indices,0,0));}
            else{
                int covered=0;var pages=new HashSet<string>(StringComparer.Ordinal);
                foreach(var part in splitParts){
                    if(part==null||!pages.Add(part.PageId)||!snapshot.TryPageRange(part.PageId,out int first,out int count)||count!=part.Indices.Length){throw new ArgumentException("Draw parts must match complete snapshot pages.");}
                    covered=checked(covered+count);descriptions.Add((part.Indices,part.VertexBase,first));
                }
                if(covered!=snapshot.IndexCount){throw new ArgumentException("Draw parts do not cover the complete snapshot.");}
            }
            var topologies=new List<VirtualGeometryPage>();var uniqueTemplates=new List<uint[]>();
            foreach(var part in descriptions){
                uint maximum=0;
                for(int i=0;i<part.indices.Length;i++){
                    uint index=part.indices[i];long address=(long)part.vertexBase+index;
                    if(address>=input.Length||input[address].PositionSlot!=canonical[part.first+i]){throw new ArgumentException("Draw and contact triangles disagree.");}
                    maximum=Math.Max(maximum,index);
                }
                var localTemplate=new VirtualGeometryPackedVertex[checked((int)maximum+1)];Array.Copy(template,part.vertexBase,localTemplate,0,localTemplate.Length);
                Vector3 low=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue),high=-low;
                foreach(uint index in part.indices){Vector3 p=localTemplate[index].Position;low=Vector3.Min(low,p);high=Vector3.Max(high,p);}Vector3 center=(low+high)*.5f;float radius=0;
                foreach(uint index in part.indices){radius=Math.Max(radius,Vector3.Distance(center,localTemplate[index].Position));}
                var cluster=new VirtualGeometryCluster{BoundsCenter=center,BoundsRadius=radius,FirstIndex=0,IndexCount=(uint)part.indices.Length,PageId=0,MaterialSlot=0,Parent=-1,ChildStart=0};
                var node=new VirtualGeometryHierarchyNode{BoundsCenter=center,BoundsRadius=radius,FirstCluster=0,ClusterCount=1,PageId=0,MaterialSlot=0,Level=0};
                topologies.Add(new VirtualGeometryPage(localTemplate,(uint[])part.indices.Clone(),new[]{cluster},new[]{node},Array.Empty<uint>(),new uint[]{0},1,new Bounds(center,high-low)));
                bool found=false;foreach(var prior in uniqueTemplates){if(prior.AsSpan().SequenceEqual(part.indices)){found=true;break;}}
                if(!found){uniqueTemplates.Add(part.indices);IndexTemplateBytes=checked(IndexTemplateBytes+(long)part.indices.Length*4);}
            }
            var uvMinimums=new Vector2[topologies.Count];var uvExtents=new float[topologies.Count];var attributeParts=new int[input.Length];Array.Fill(attributeParts,-1);bool uvPacked=true;
            for(int part=0;part<topologies.Count;part++){
                VirtualGeometryVertexCompression.GetUvRange(topologies[part].Vertices,out uvMinimums[part],out uvExtents[part]);
                uvPacked&=VirtualGeometryVertexCompression.CanPackUv(uvExtents[part]);
                for(int vertex=0;vertex<topologies[part].Vertices.Length;vertex++){
                    int address=descriptions[part].vertexBase+vertex;
                    if(attributeParts[address]>=0&&attributeParts[address]!=part){uvPacked=false;}attributeParts[address]=part;
                }
            }
            foreach(int part in attributeParts){if(part<0){uvPacked=false;}}
            int attributeStride=uvPacked?3:4;var attributeWords=new uint[checked(input.Length*attributeStride)];
            for(int i=0;i<input.Length;i++){
                var a=input[i];int at=i*attributeStride;attributeWords[at]=VirtualGeometryVertexCompression.EncodeNormal(a.Normal);
                if(uvPacked){int part=attributeParts[i];attributeWords[at+1]=VirtualGeometryVertexCompression.QuantizeUv(a.Uv.x,uvMinimums[part].x,uvExtents[part])|(VirtualGeometryVertexCompression.QuantizeUv(a.Uv.y,uvMinimums[part].y,uvExtents[part])<<16);}
                else{attributeWords[at+1]=Word(a.Uv.x);attributeWords[at+2]=Word(a.Uv.y);}
                attributeWords[at+attributeStride-1]=gpuSlots[a.PositionSlot];
            }
            GeometryBytes=checked((long)words.Length*4+(long)attributeWords.Length*4+IndexTemplateBytes);
            if(GeometryBytes>budget||!VirtualGeometryGpuBudget.TryReserve((long)(words.Length+attributeWords.Length+1)*4,(long)(words.Length+attributeWords.Length+1)*4,out reserved)){throw new InvalidOperationException("Shared view geometry budget is exhausted.");}
            try{
                attributes=new GraphicsBuffer(GraphicsBuffer.Target.Structured,attributeWords.Length,4);attributes.SetData(attributeWords);
                positions=new GraphicsBuffer(GraphicsBuffer.Target.Structured,words.Length,4);positions.SetData(words);
                receipt=new GraphicsBuffer(GraphicsBuffer.Target.Structured,1,4);receipt.SetData(new uint[]{1});
                for(int i=0;i<topologies.Count;i++){
                    var page=VirtualGeometryGpuPage.LoadShared(topologies[i],attributes,positions,uvMinimums[i],uvExtents[i],uvPacked);page.AssetBuilderVersion=VirtualGeometryMeshAsset.IndependentCutBuilderVersion;
                    parts.Add(new Part(page,descriptions[i].vertexBase));
                }
                draw=snapshot.BeginDraw(camera,submission);
                owners.Add(this);
#if UNITY_EDITOR
                if(!watchingReload){UnityEditor.AssemblyReloadEvents.beforeAssemblyReload+=DrainOwners;watchingReload=true;}
#endif
            }catch{foreach(var part in parts){part.Page.Dispose();}attributes?.Dispose();positions?.Dispose();receipt?.Dispose();VirtualGeometryGpuBudget.Release(reserved);throw;}
        }
        internal static VirtualGeometrySharedGpuView Create(VirtualGeometrySharedVertexPool pool,VirtualGeometrySharedSnapshot snapshot,in L.Vector3 origin,
            object camera,long submission,VirtualGeometrySharedAttribute[] attributes,uint[] indices,long maximumGeometryBytes,double maximumPositionErrorMeters)=>new VirtualGeometrySharedGpuView(pool,snapshot,in origin,camera,submission,attributes,indices,maximumGeometryBytes,maximumPositionErrorMeters);
        internal static VirtualGeometrySharedGpuView CreateParts(VirtualGeometrySharedVertexPool pool,VirtualGeometrySharedSnapshot snapshot,in L.Vector3 origin,
            object camera,long submission,VirtualGeometrySharedAttribute[] attributes,VirtualGeometrySharedGpuPart[] parts,long maximumGeometryBytes,double maximumPositionErrorMeters)=>new VirtualGeometrySharedGpuView(pool,snapshot,in origin,camera,submission,attributes,null,maximumGeometryBytes,maximumPositionErrorMeters,parts);
        internal bool TryGetLocalTriangle(string pageId,int triangle,out VirtualGeometrySharedLocalTriangle value){
            value=default;
            if(retired||released||!snapshot.TryGetTriangle(pageId,triangle,out var canonical)){return false;}
            value=new VirtualGeometrySharedLocalTriangle(in canonical,in origin,relativePositions[canonical.A],relativePositions[canonical.B],relativePositions[canonical.C]);return true;
        }
        public void AfterSubmission(){
            if(recorded||retired){throw new InvalidOperationException("The shared view cannot be submitted twice or after retirement.");}
            if(!SystemInfo.supportsAsyncGPUReadback){throw new NotSupportedException("Shared view completion requires an accepted GPU receipt backend.");}
            recorded=true;request=AsyncGPUReadback.Request(receipt,r=>Complete(!r.hasError));
        }
        private void Complete(bool success){
            if(completed){return;}completed=true;failed=!success;draw?.Complete(success);
            if(failed){Debug.LogError("Shared VG GPU completion is unproven; the view and its buffers remain quarantined.");}
            TryRelease();
        }
        public void Dispose(){
            if(retired){return;}
            // A caller may retire a drawn view before explicitly requesting completion.
            // Queue the receipt after its prior submissions; absence of a receipt is not proof of no GPU use.
            if(!recorded){AfterSubmission();}
            retired=true;TryRelease();
        }
        // Reload/owner teardown drains only this view's already submitted receipt.
        public void Drain(){if(released){return;}Dispose();if(recorded&&!completed){request.WaitForCompletion();Complete(!request.hasError);}}
        private static void DrainOwners(){foreach(var owner in new List<VirtualGeometrySharedGpuView>(owners)){owner.Drain();}}
        private void TryRelease(){
            if(!retired||released||failed||(recorded&&!completed)){return;}
            released=true;foreach(var part in parts){part.Page.Dispose();}attributes.Dispose();positions.Dispose();receipt.Dispose();VirtualGeometryGpuBudget.Release(reserved);owners.Remove(this);
        }
    }
}
