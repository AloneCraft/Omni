using System;
using Omni.BatchRendering;
using Omni.PlanetSurface;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.EarthToMoon{
    /// <summary>
    /// 月面の近くの岩。月の地形(VG)とは別に、視点の近く(<see cref="DrawDistanceMeters"/>以内)の岩を、月面の高さ正本の上へ決定的に置いた2つのMeshで描きます
    /// (旧PlanetSurfaceLodの岩の層と同じ候補の規則・Mesh生成で、地形のLODには依存しません)。2つのMeshは交互に作り直し、作り終えた方だけを見せます。
    /// 岩は地表材質の複製(_E2LunarRock=1)で描くので、LunarSurfaceLitが岩の面を見分けられます。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EarthToMoonMoonRocks:MonoBehaviour{
        /// <summary>岩の描画距離(メートル)。</summary>
        public const double DrawDistanceMeters=150;
        /// <summary>1フレームに岩の生成へ使うミリ秒の上限。</summary>
        public const double BudgetMilliseconds=1.0;
        private const int MaximumRocks=1024;
        private IProceduralSurfaceHeightSource heights;
        private PlanetSurfaceDefinition definition;
        private L.Transform viewer;
        private SurfaceRockField field;
        private SurfaceRockQuery query;
        private SurfaceRockSelection selection;
        private SurfaceRockMeshBuilder workspace,builder;
        private SurfaceVector requested,published;
        private bool hasRequest,hasPublished;
        private readonly GameObject[] owners=new GameObject[2];
        private readonly L.Transform[] poses=new L.Transform[2];
        private readonly MeshRenderer[] renderers=new MeshRenderer[2];
        private readonly Mesh[] meshes=new Mesh[2];
        private readonly RadialBatchInstanceHandle[] handles=new RadialBatchInstanceHandle[2];
        private Material rockMaterial;
        private int backBuffer,publishedBuffer=-1;
        private readonly System.Diagnostics.Stopwatch timer=new System.Diagnostics.Stopwatch();

        /// <summary>見えている岩の数です。</summary>
        public int VisibleRockCount{get;private set;}
        /// <summary>作り終えて公開した回数です。</summary>
        public int CompletedUpdates{get;private set;}
        /// <summary>岩の作業の段階(idle・query・build・upload…)です。</summary>
        public string WorkStage{get;private set;}="idle";

        /// <param name="heights">描画・接地と同じ月面の高さ正本。</param>
        /// <param name="definition">月の定義(半径・生成の種・岩の設定)。</param>
        /// <param name="material">月面の材質(LunarSurfaceLit)。複製して_E2LunarRock=1にします。</param>
        /// <param name="viewer">Main CameraのLogical Transform(月と同じ親空間)。</param>
        /// <param name="shapeTemplates">岩の型。nullなら20面体です。</param>
        public void Initialize(IProceduralSurfaceHeightSource heights,PlanetSurfaceDefinition definition,Material material,L.Transform viewer,Vector3[][] shapeTemplates){
            this.heights=heights;this.definition=definition;this.viewer=viewer;
            this.field=new SurfaceRockField(definition.RadiusMeters,definition.Generation.Seed,definition.Rocks);
            this.workspace=new SurfaceRockMeshBuilder(MaximumRocks,definition.RadiusMeters,heights){ShapeTemplates=shapeTemplates};
            this.selection=new SurfaceRockSelection(new SurfaceVector(1,0,0),definition.RadiusMeters,MaximumRocks);
            this.rockMaterial=new Material(material){name=material.name+" Rocks",hideFlags=HideFlags.DontSave};
            this.rockMaterial.SetFloat(EarthToMoonMoonSurface.RockFlagProperty,1);
            for(int i=0;i<2;i++){
                this.meshes[i]=new Mesh{name="Moon Nearby Rocks "+i,hideFlags=HideFlags.DontSave};
                this.meshes[i].MarkDynamic();
                this.workspace.PrepareTarget(this.meshes[i]);
                this.owners[i]=new GameObject("Moon Nearby Rocks "+i){hideFlags=HideFlags.DontSave};
                this.owners[i].transform.SetParent(this.transform,false);
                this.poses[i]=this.owners[i].AddComponent<L.Transform>();
                this.owners[i].AddComponent<MeshFilter>().sharedMesh=this.meshes[i];
                this.renderers[i]=this.owners[i].AddComponent<MeshRenderer>();
                this.renderers[i].sharedMaterial=this.rockMaterial;this.renderers[i].enabled=false;
                this.renderers[i].shadowCastingMode=ShadowCastingMode.On;this.renderers[i].receiveShadows=true;
            }
        }

        /// <summary>岩の作業が空か(描画距離の外、または要求した岩を公開し終えた)。</summary>
        public bool IsIdle=>this.field==null||this.WorkStage=="far"||(this.hasRequest&&this.query==null&&this.builder==null);

        private void Update(){
            if(this.field==null||this.viewer==null){return;}
            var pose=this.GetComponent<L.Transform>();
            if(!EarthToMoonMath.TryToLocal(this.viewer.LocalPosition,pose,out double x,out double y,out double z)){return;}
            var point=new SurfaceVector(x,y,z);
            double length=point.Length;
            if(length==0){return;}
            double altitude=SurfaceHeightContact.GetClearanceMeters(point,this.heights,this.definition.RadiusMeters);
            var direction=new SurfaceVector(point.X/length,point.Y/length,point.Z/length);
            this.timer.Restart();
            this.Work(direction,altitude);
        }

        private void Work(SurfaceVector direction,double altitude){
            if(altitude>DrawDistanceMeters){
                this.WorkStage="far";this.SetVisible(false);this.query=null;this.builder=null;this.hasRequest=false;return;
            }
            double radius=this.definition.RadiusMeters;
            if(this.hasPublished&&((direction-this.published)*radius).Length>DrawDistanceMeters){this.SetVisible(false);}
            double moved=((direction-this.requested)*radius).Length;
            if(SurfaceRockUpdatePolicy.ShouldRestart(this.hasRequest,this.query!=null||this.builder!=null,moved,DrawDistanceMeters)){
                this.requested=direction;this.hasRequest=true;this.builder=null;
                this.query=this.field.Query(direction,DrawDistanceMeters);
                this.selection.Reset(direction);
            }
            while(this.timer.Elapsed.TotalMilliseconds<BudgetMilliseconds){
                if(this.query!=null){
                    if(!this.query.IsComplete){
                        this.WorkStage="query";
                        if(this.query.Step(out var rock)&&SurfaceRockField.IsAllowedBySurface(this.heights,rock)){this.selection.Consider(rock);}
                        continue;
                    }
                    double height=this.heights.SampleHeightMeters(this.requested.X,this.requested.Y,this.requested.Z);
                    this.builder=this.workspace;
                    this.builder.ResetFromSelection(this.selection,this.requested*(radius+height));
                    this.query=null;return;
                }
                if(this.builder==null){this.WorkStage="idle";return;}
                if(!this.builder.IsComplete){this.WorkStage="build";this.builder.Step();continue;}
                Mesh mesh=this.meshes[this.backBuffer];
                if(!this.builder.IsUploadComplete){
                    this.builder.UploadStep(mesh);
                    this.WorkStage=this.builder.LastUploadStage;
                    if(this.WorkStage=="upload-vertices"||this.WorkStage=="upload-indices"){return;}
                    continue;
                }
                this.Publish();return;
            }
        }

        private void Publish(){
            this.WorkStage="publish";
            int index=this.backBuffer;
            SurfaceVector origin=this.builder.Origin;
            this.poses[index].LocalPosition=EarthToMoonMath.Local(origin.X,origin.Y,origin.Z);
            this.poses[index].SyncUnityTransform();
            this.VisibleRockCount=this.builder.CompletedRocks;
            for(int i=0;i<2;i++){
                bool visible=i==index&&this.VisibleRockCount>0;
                this.renderers[i].enabled=visible;
                if(!this.handles[i].IsValid&&visible){this.handles[i]=RadialBatchRendererRegistry.Register(this.renderers[i]);}
                else if(this.handles[i].IsValid){
                    RadialBatchDirtyFlags flags=RadialBatchDirtyFlags.Visibility;
                    if(i==index){flags|=RadialBatchDirtyFlags.MeshVertexData|RadialBatchDirtyFlags.Transform;}
                    RadialBatchRendererRegistry.MarkDirty(this.handles[i],flags);
                }
            }
            this.publishedBuffer=this.VisibleRockCount>0?index:-1;
            this.published=this.requested;this.hasPublished=true;
            this.CompletedUpdates++;
            this.backBuffer=1-this.backBuffer;this.builder=null;
        }

        private void SetVisible(bool visible){
            for(int i=0;i<2;i++){
                bool next=visible&&i==this.publishedBuffer&&this.VisibleRockCount>0;
                if(this.renderers[i]==null||this.renderers[i].enabled==next){continue;}
                this.renderers[i].enabled=next;
                if(this.handles[i].IsValid){RadialBatchRendererRegistry.MarkDirty(this.handles[i],RadialBatchDirtyFlags.Visibility);}
            }
            if(!visible){this.VisibleRockCount=0;this.publishedBuffer=-1;}
        }

        private void OnDestroy(){
            for(int i=0;i<2;i++){
                if(this.handles[i].IsValid){RadialBatchRendererRegistry.Unregister(this.handles[i]);this.handles[i]=default;}
                if(this.owners[i]!=null){if(Application.isPlaying){Destroy(this.owners[i]);}else{DestroyImmediate(this.owners[i]);}}
                if(this.meshes[i]!=null){if(Application.isPlaying){Destroy(this.meshes[i]);}else{DestroyImmediate(this.meshes[i]);}}
            }
            if(this.rockMaterial!=null){if(Application.isPlaying){Destroy(this.rockMaterial);}else{DestroyImmediate(this.rockMaterial);}}
        }
    }
}
