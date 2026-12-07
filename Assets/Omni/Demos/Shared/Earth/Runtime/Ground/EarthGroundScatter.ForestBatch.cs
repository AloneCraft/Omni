using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using VirtualGeometry.Omni;
using L=Omni.Logical;

// まとめ描きのシェーダーは名前で探すので、開発用ビルドのシェーダーの間引きに残させる。
[assembly:Omni.OmniRuntimeShaderLookup(Omni.Earth.EarthGroundScatter.ForestInstancedShaderName,"地球の森のまとめ描き(EarthGroundScatter)が、手続きの木を区画ごとにまとめて描く")]

namespace Omni.Earth{
    /// <summary>
    /// 森の木のまとめ描き(DevelopmentDocs/refactoring-designs/20261122-0230-earth-ground-fixed-tiles.md の B 案)。
    /// 木ごとに GameObject を作って BRG へ登録する代わりに、区画ごとに木の一覧(区画の局所の位置・大きさ・向き・揺れの位相)を GPU に置き、
    /// (形, submesh, 材質) の組ごとに 1 回のインスタンス描画で描く。区画の Radial の値はカメラごとに作る(VG の地表と同じ道具)。
    /// 描く段は、奥行きを先に書く段(depth priming のため。法線の画像があれば奥行きと法線)と、色の段。
    /// </summary>
    public sealed partial class EarthGroundScatter{
        /// <summary>森の木のまとめ描きのシェーダーの名前(ProceduralTreeInstanced.shader)。</summary>
        public const string ForestInstancedShaderName="Omni/ProceduralTree/TreeInstanced";

        /// <summary>森の近くの木をまとめて描くか(false なら 1 本ずつ GameObject を作って BRG で描く。比べるための切り替え)。</summary>
        [SerializeField] private bool forestBatching=true;
        public bool ForestBatching{get=>this.forestBatching;set{if(this.forestBatching==value){return;}this.forestBatching=value;if(this.tiles.Count>0){this.ReleaseAll();}}}

        private struct BatchedTree{
            public int Kind,Variant,Detail;
            public Vector3 Local;
            public float Scale,Yaw,Phase,Jitter;
            public double X,Y,Z;
        }

        private struct BatchedGroup{
            public Mesh Mesh;
            public Material[] Materials;
            public int Start,Count;
        }

        /// <summary>まとめ描きの区画 1 つ分。</summary>
        private sealed class ForestBatch{
            public readonly List<BatchedTree> Trees=new List<BatchedTree>();
            public readonly List<BatchedGroup> Groups=new List<BatchedGroup>();
            public Transform Owner;
            public GraphicsBuffer Buffer;
            public bool Dirty=true;
            /// <summary>区画の局所での、木の根元を囲む球(中心と半径。錐台で区画ごとに省くため)。</summary>
            public Vector3 Center;
            public float Radius;
            public void Release(){this.Buffer?.Release();this.Buffer=null;}
        }

        private readonly Dictionary<long,ForestBatch> forestBatches=new Dictionary<long,ForestBatch>();
        private readonly Stack<ForestBatch> forestBatchPool=new Stack<ForestBatch>();
        private Shader forestInstancedShader;
        private readonly Dictionary<Material,Material> forestInstancedMaterials=new Dictionary<Material,Material>();
        private ForestBatchPass forestPrepass,forestOpaquePass;
        private bool forestCameraHooked;
        private Vector4[] forestUploadScratch=new Vector4[256];
        private readonly List<int> forestSortScratch=new List<int>();
        /// <summary>まとめ描きの区画の数と、木の本数(診断用)。</summary>
        public int ForestBatchTiles=>this.forestBatches.Count;
        public int ForestBatchTrees{get;private set;}

        private static readonly int TreeInstancesId=Shader.PropertyToID("_TreeInstances");
        private static readonly int TreeInstanceOffsetId=Shader.PropertyToID("_TreeInstanceOffset");
        private static readonly int TreeTileWindId=Shader.PropertyToID("_TreeTileWind");
        private static readonly int ProceduralTreeWindId=Shader.PropertyToID("_ProceduralTreeWind");
        private static readonly Unity.Profiling.ProfilerMarker BatchUploadMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.ForestBatch.Upload");
        private static readonly Unity.Profiling.ProfilerMarker BatchRecordMarker=new Unity.Profiling.ProfilerMarker("Earth.Scatter.ForestBatch.Record");

        // まとめ描きが使えるか(シェーダーが見つかる)。使えなければ 1 本ずつの描き方のまま(理由は Status へ)。
        private bool CanBatchForest(){
            if(!this.forestBatching){return false;}
            if(this.forestInstancedShader==null){this.forestInstancedShader=Shader.Find(ForestInstancedShaderName);}
            return this.forestInstancedShader!=null&&this.forestInstancedShader.isSupported;
        }

        // 森の区画を、まとめ描きの一覧として作る(区画の置き物 owner は Logical の位置の正本として残す。木ごとの GameObject は作らない)。
        private void CreateForestBatch(long key,GameObject owner,EarthGroundScatterModel.Frame frame,double ex,double ey,double ez,EarthGroundScatterModel.MeshData shadows){
            ForestBatch batch=this.forestBatchPool.Count>0?this.forestBatchPool.Pop():new ForestBatch();
            batch.Trees.Clear();batch.Groups.Clear();batch.Owner=owner.transform;batch.Dirty=true;
            Vector3 low=new Vector3(float.MaxValue,float.MaxValue,float.MaxValue),high=-low;float tallest=0;
            foreach(EarthGroundScatterModel.Rock tree in this.forestTreeScratch){
                EarthForestLibrary.Pick(in tree,this.speciesHeights,out int kind,out int variant,out double scale);
                Vector3 local=frame.Local(tree.X,tree.Y,tree.Z);
                // 揺れの位相は、1 本ずつ描くときのシェーダーと同じ式(木の Unity の世界の位置から)。置いたときの位置で求める。
                Vector3 originWS=owner.transform.TransformPoint(local);
                float phase=Frac(Vector3.Dot(originWS,new Vector3(0.1317f,0.0731f,0.1093f)));
                float jitter=TreeJitter(tree.X,tree.Z);
                var record=new BatchedTree{Kind=kind,Variant=variant,Local=local,Scale=(float)scale,Yaw=tree.Yaw,Phase=phase,Jitter=jitter,X=tree.X,Y=tree.Y,Z=tree.Z};
                record.Detail=ForestDetailAt(tree.X,tree.Y,tree.Z,jitter,ex,ey,ez,-1);
                batch.Trees.Add(record);
                low=Vector3.Min(low,local);high=Vector3.Max(high,local);
                if(shadows!=null||tallest<=0){
                    Mesh treeMesh;
                    using(TreeMeshMarker.Auto()){treeMesh=this.forestLibrary.Mesh(kind,variant,record.Detail,out _);}
                    tallest=Mathf.Max(tallest,treeMesh.bounds.max.y*(float)scale);
                    if(shadows!=null){EarthForestShadow.Add(shadows,local,treeMesh,(float)scale);}
                }
            }
            if(batch.Trees.Count>0){
                batch.Center=(low+high)*0.5f;
                // 木の高さ(最も高い種類で 1.5 倍の余裕)と枝の広がりを含める
                float spread=Mathf.Max(tallest,30f)*1.5f;
                batch.Radius=(high-low).magnitude*0.5f+spread;
            }
            this.forestBatches[key]=batch;
            this.ForestBatchTrees+=batch.Trees.Count;
            this.HookForestCameras();
        }

        private void ReleaseForestBatch(long key){
            if(!this.forestBatches.TryGetValue(key,out ForestBatch batch)){return;}
            this.forestBatches.Remove(key);
            this.ForestBatchTrees-=batch.Trees.Count;
            // GPU の一覧は、描き終わったかもしれないので、すぐには使い回さず捨てる(Release は GPU が使い終わってから解放される)
            batch.Release();batch.Owner=null;batch.Trees.Clear();batch.Groups.Clear();
            if(this.forestBatchPool.Count<256){this.forestBatchPool.Push(batch);}
        }

        private void ReleaseAllForestBatches(){
            foreach(ForestBatch batch in this.forestBatches.Values){batch.Release();}
            this.forestBatches.Clear();this.forestBatchPool.Clear();this.ForestBatchTrees=0;
        }

        private void DisposeForestBatching(){
            this.ReleaseAllForestBatches();
            this.UnhookForestCameras();
            foreach(Material material in this.forestInstancedMaterials.Values){DestroyNow(material);}
            this.forestInstancedMaterials.Clear();
        }

        // 細部の段を目からの距離で選び直す(1 本ずつのときと同じ式)。段が変わった区画は、次に描く前に GPU の一覧を作り直す。
        private void UpdateForestBatchDetails(double ex,double ey,double ez){
            foreach(ForestBatch batch in this.forestBatches.Values){
                for(int i=0;i<batch.Trees.Count;i++){
                    BatchedTree tree=batch.Trees[i];
                    int detail=ForestDetailAt(tree.X,tree.Y,tree.Z,tree.Jitter,ex,ey,ez,tree.Detail);
                    if(detail==tree.Detail){continue;}
                    tree.Detail=detail;batch.Trees[i]=tree;batch.Dirty=true;
                }
            }
        }

        // 1 本ずつの描き方の ForestDetail と同じ式(木の位置・ずれ・今の段から)。
        private static int ForestDetailAt(double x,double y,double z,float jitter,double ex,double ey,double ez,int current){
            double dx=x-ex,dy=y-ey,dz=z-ez;
            double distance=Math.Sqrt(dx*dx+dy*dy+dz*dz);
            double scale=1.0+DetailJitter*jitter;
            if(current<0){
                for(int i=0;i<ForestDetailDistances.Length;i++){if(distance<ForestDetailDistances[i]*scale){return i;}}
                return ForestDetailDistances.Length;
            }
            int detail=current;
            while(detail>0&&distance<ForestDetailDistances[detail-1]*scale-DetailHysteresis*0.5){detail--;}
            while(detail<ForestDetailDistances.Length&&distance>ForestDetailDistances[detail]*scale+DetailHysteresis*0.5){detail++;}
            return detail;
        }

        private static float Frac(float value){return value-Mathf.Floor(value);}

        // 区画の木を (種類, 種, 段) で並べ替え、GPU の一覧と描く組を作り直す。
        private void UploadForestBatch(ForestBatch batch){
            using var profile=BatchUploadMarker.Auto();
            batch.Groups.Clear();
            int count=batch.Trees.Count;
            if(count==0){batch.Dirty=false;return;}
            List<int> order=this.forestSortScratch;order.Clear();
            for(int i=0;i<count;i++){order.Add(i);}
            List<BatchedTree> trees=batch.Trees;
            order.Sort((a,b)=>{
                BatchedTree ta=trees[a],tb=trees[b];
                int c=ta.Kind.CompareTo(tb.Kind);if(c!=0){return c;}
                c=ta.Variant.CompareTo(tb.Variant);if(c!=0){return c;}
                c=ta.Detail.CompareTo(tb.Detail);if(c!=0){return c;}
                return a.CompareTo(b);
            });
            if(this.forestUploadScratch.Length<count*2){this.forestUploadScratch=new Vector4[Mathf.NextPowerOfTwo(count*2)];}
            Vector4[] data=this.forestUploadScratch;
            int start=0;
            for(int i=0;i<count;i++){
                BatchedTree tree=trees[order[i]];
                // 向きは区画の +Y のまわりに yaw(Quaternion.AngleAxis(yaw, up) と同じ向き。シェーダーの ProceduralTreeRotateToTile)
                data[i*2]=new Vector4(tree.Local.x,tree.Local.y,tree.Local.z,tree.Scale);
                data[i*2+1]=new Vector4(Mathf.Cos(tree.Yaw),Mathf.Sin(tree.Yaw),tree.Phase,0);
                bool last=i==count-1;
                if(!last){
                    BatchedTree next=trees[order[i+1]];
                    if(next.Kind==tree.Kind&&next.Variant==tree.Variant&&next.Detail==tree.Detail){continue;}
                }
                Mesh mesh=this.forestLibrary.Mesh(tree.Kind,tree.Variant,tree.Detail,out Material[] materials);
                batch.Groups.Add(new BatchedGroup{Mesh=mesh,Materials=this.InstancedMaterials(materials),Start=start,Count=i+1-start});
                start=i+1;
            }
            if(batch.Buffer==null||batch.Buffer.count<count*2){
                batch.Buffer?.Release();
                batch.Buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Mathf.NextPowerOfTwo(count*2),16){name="EarthForestBatch"};
            }
            batch.Buffer.SetData(data,0,0,count*2);
            batch.Dirty=false;
        }

        // 1 本ずつの描き方の材質(Omni/ProceduralTree/Tree)と同じ値の、まとめ描きの材質。
        private Material[] InstancedMaterials(Material[] source){
            var result=new Material[source.Length];
            for(int i=0;i<source.Length;i++){
                Material material=source[i];
                if(material==null){continue;}
                if(!this.forestInstancedMaterials.TryGetValue(material,out Material instanced)||instanced==null){
                    instanced=new Material(this.forestInstancedShader){name=material.name+" (Batched)",hideFlags=HideFlags.DontSave};
                    instanced.CopyPropertiesFromMaterial(material);
                    instanced.shaderKeywords=material.shaderKeywords;
                    this.forestInstancedMaterials[material]=instanced;
                }
                result[i]=instanced;
            }
            return result;
        }

        private void HookForestCameras(){
            if(this.forestCameraHooked){return;}
            this.forestPrepass??=new ForestBatchPass(this,true);
            this.forestOpaquePass??=new ForestBatchPass(this,false);
            RenderPipelineManager.beginCameraRendering+=this.BeginForestCamera;
            this.forestCameraHooked=true;
        }

        private void UnhookForestCameras(){
            if(!this.forestCameraHooked){return;}
            RenderPipelineManager.beginCameraRendering-=this.BeginForestCamera;
            this.forestCameraHooked=false;
        }

        private void BeginForestCamera(ScriptableRenderContext context,Camera camera){
            if(this.forestBatches.Count==0||camera==null){return;}
            if(camera.cameraType!=CameraType.Game&&camera.cameraType!=CameraType.SceneView){return;}
            if((camera.cullingMask&(1<<this.gameObject.layer))==0){return;}
            var data=camera.GetUniversalAdditionalCameraData();
            if(data==null||data.scriptableRenderer==null){return;}
            data.scriptableRenderer.EnqueuePass(this.forestPrepass);
            data.scriptableRenderer.EnqueuePass(this.forestOpaquePass);
        }

        private struct BatchDraw{
            public ForestBatch Batch;
            public Omni.Rendering.Radial.DrawTransform Transform;
            public Vector4 Wind;
        }

        /// <summary>森のまとめ描きの描画の段(奥行きを先に書く段、または色の段)。</summary>
        private sealed class ForestBatchPass:ScriptableRenderPass{
            private readonly EarthGroundScatter owner;
            private readonly bool prepass;
            private readonly List<BatchDraw> draws=new List<BatchDraw>();
            private readonly MaterialPropertyBlock properties=new MaterialPropertyBlock();
            private readonly Plane[] planes=new Plane[6];
            private sealed class PassData{
                public ForestBatchPass Pass;public string ShaderPass;public Omni.Rendering.Radial.GpuFrame Frame;
            }
            private Omni.Rendering.Radial.GpuFrame frame;

            public ForestBatchPass(EarthGroundScatter owner,bool prepass){
                this.owner=owner;this.prepass=prepass;
                this.renderPassEvent=prepass?RenderPassEvent.AfterRenderingPrePasses:RenderPassEvent.AfterRenderingOpaques;
                this.profilingSampler=new ProfilingSampler(prepass?"Earth Forest Batch Prepass":"Earth Forest Batch");
            }

            public override void RecordRenderGraph(RenderGraph renderGraph,ContextContainer frameData){
                using var profile=BatchRecordMarker.Auto();
                var resources=frameData.Get<UniversalResourceData>();
                var cameraData=frameData.Get<UniversalCameraData>();
                Camera camera=cameraData.camera;
                this.draws.Clear();
                if(!this.Collect(camera)){return;}
                string shaderPass;
                bool normals=this.prepass&&resources.cameraNormalsTexture.IsValid();
                if(this.prepass){shaderPass=normals?"DepthNormals":"DepthOnly";}else{shaderPass="ForwardLit";}
                using var builder=renderGraph.AddRasterRenderPass<PassData>(this.prepass?"Earth Forest Batch Prepass":"Earth Forest Batch",out PassData data,this.profilingSampler);
                data.Pass=this;data.ShaderPass=shaderPass;data.Frame=this.frame;
                if(this.prepass){
                    if(normals){builder.SetRenderAttachment(resources.cameraNormalsTexture,0,AccessFlags.Write);}
                }else{
                    builder.SetRenderAttachment(resources.activeColorTexture,0,AccessFlags.Write);
                }
                builder.SetRenderAttachmentDepth(resources.activeDepthTexture,AccessFlags.Write);
                builder.AllowPassCulling(false);
                builder.AllowGlobalStateModification(false);
                builder.SetRenderFunc(static (PassData d,RasterGraphContext context)=>d.Pass.Execute(context,d.ShaderPass,in d.Frame));
            }

            // このカメラで描く区画と、区画ごとの Radial の値を集める。カメラの Radial の値が無ければ描かない(根拠のない位置に描かない)。
            private bool Collect(Camera camera){
                if(camera==null||!OmniRadialCull.TryGetSnapshot(camera,out Omni.Rendering.Radial.ViewSnapshot snapshot,out float near,out _)){return false;}
                this.frame=snapshot.GpuFrame;
                OmniRadialCull.BuildPlanes(in snapshot,near,this.planes);
                Vector4 wind=Shader.GetGlobalVector(ProceduralTreeWindId);
                Vector3 windWS=wind.x*wind.x+wind.y*wind.y+wind.z*wind.z>1e-6f?new Vector3(wind.x,wind.y,wind.z).normalized:Vector3.right;
                foreach(ForestBatch batch in this.owner.forestBatches.Values){
                    if(batch.Owner==null||batch.Trees.Count==0){continue;}
                    if(!L.RenderPose.TryResolve(batch.Owner,out L.RenderPose pose)){continue;}
                    if(!Omni.Rendering.Radial.DrawTransform.TryCreate(snapshot.WarpCenter,in pose,out Omni.Rendering.Radial.DrawTransform transform)){continue;}
                    // 錐台(目が原点の世界の軸)で区画ごとに省く。区画の中心は Logical で目との差を取ってから float にする。
                    if(OmniRadialCull.TryToMatrix(in pose.Basis,out Matrix4x4 basis)&&
                       L.Position3.TryDifference(pose.Position,snapshot.Eye,out L.Vector3 fromEye)&&fromEye.TryToFloat3(out Unity.Mathematics.float3 relative)){
                        Vector3 center=(Vector3)relative+basis.MultiplyVector(batch.Center);
                        float radius=batch.Radius*Mathf.Max(basis.GetColumn(0).magnitude,Mathf.Max(basis.GetColumn(1).magnitude,basis.GetColumn(2).magnitude));
                        if(!GeometryUtility.TestPlanesAABB(this.planes,new Bounds(center,Vector3.one*(radius*2f)))){continue;}
                    }
                    if(batch.Dirty){this.owner.UploadForestBatch(batch);}
                    if(batch.Groups.Count==0||batch.Buffer==null){continue;}
                    // 1 本ずつのときのシェーダーの UNITY_MATRIX_I_M × 世界の風と同じ向き(区画の Unity の回転の逆。木の向きはシェーダーで戻す)
                    Vector3 windTile=Quaternion.Inverse(batch.Owner.rotation)*windWS;
                    this.draws.Add(new BatchDraw{Batch=batch,Transform=transform,Wind=new Vector4(windTile.x,windTile.y,windTile.z,0)});
                }
                return this.draws.Count>0;
            }

            private void Execute(RasterGraphContext context,string shaderPass,in Omni.Rendering.Radial.GpuFrame gpuFrame){
                foreach(BatchDraw draw in this.draws){
                    MaterialPropertyBlock block=this.properties;
                    block.Clear();
                    Omni.RadialGlobalRenderSystem.WriteRadialTransformParameters(block,in draw.Transform);
                    Omni.RadialGlobalRenderSystem.WriteGpuFrameParameters(block,in gpuFrame);
                    block.SetBuffer(TreeInstancesId,draw.Batch.Buffer);
                    block.SetVector(TreeTileWindId,draw.Wind);
                    foreach(BatchedGroup group in draw.Batch.Groups){
                        block.SetInt(TreeInstanceOffsetId,group.Start);
                        int submeshes=Mathf.Min(group.Mesh.subMeshCount,group.Materials.Length);
                        for(int submesh=0;submesh<submeshes;submesh++){
                            Material material=group.Materials[submesh];
                            if(material==null){continue;}
                            int pass=material.FindPass(shaderPass);
                            if(pass<0){continue;}
                            context.cmd.DrawMeshInstancedProcedural(group.Mesh,submesh,material,pass,group.Count,block);
                        }
                    }
                }
            }
        }
    }
}
