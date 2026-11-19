using System;
using System.Collections.Generic;
using Omni.SolarSystem.Ephemeris;
using Omni.Streaming.Unity;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualGeometry.Streaming;
using VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.SolarSystem.Surface{
    /// <summary>
    /// SolarSystem の地表(軌道から地上数 m まで)。地表の定義(<see cref="SolarSurfaceCatalog"/>)を持つ天体へカメラが近づくと、
    /// 1 つだけの地表リグ(LogicalWorld 直下、倍率 1 の L.Transform + <see cref="PlanetHeightTerrainSource"/> + OmniPlanetPlacement)をその天体へ付け替えて
    /// VG の地形を描き、離れると外す(pool を持つのは近づいている天体だけ)。メッシュ球との切替は <see cref="SolarSurfaceSwitch"/>。
    /// 地形の姿勢は、Director が天体へ書いたのと同じフレームの同じ暦の値(位置・姿勢)。照明は shader が天体固定座標の _SolarSun から求める。
    /// カメラには <see cref="ISolarSurfaceProbe"/> として地面の高さを答える(地面までのズーム、地面基準の最低高度)。
    /// </summary>
    [DefaultExecutionOrder(-95)]
    public sealed partial class SolarSurfaceController:MonoBehaviour,ISolarSurfaceProbe,ISolarMeshSurfaceProbe{
        public const double EyeHeight=2.0;
        private static readonly int SolarBodyId=Shader.PropertyToID("_SolarBody");
        private static readonly int TilesId=Shader.PropertyToID("_SolarTerrainTiles");
        private static readonly int GlobalMapFallbackId=Shader.PropertyToID("_SolarGlobalMapFallback");

        [SerializeField]private SolarSystemDirector m_Director;
        [SerializeField]private SolarSystemShading m_Shading;
        [SerializeField]private GameObject m_Rig;
        [SerializeField]private Material m_TerrainMaterial;
        [SerializeField]private TextAsset m_EarthHeights;
        /// <summary>Sceneの地球標高を設定する。SolarSystemLiveCheckの準備処理が既存GEBCO08資産を配線する。</summary>
        public void ConfigureEarthHeights(TextAsset heights){this.m_EarthHeights=heights;}
        /// <summary>デモ共通の地球の地域の標高(アルプス)の資産。設定されていれば、地球の高さに実在の標高を混ぜる(Demos/Shared/Earth の Data)。省略した資産は混ぜない。</summary>
        [SerializeField]private TextAsset m_EarthRegionCoarse,m_EarthRegionFine,m_EarthRegionLakes,m_EarthRegionRivers;
        public void ConfigureEarthRegion(TextAsset coarse,TextAsset fine,TextAsset lakes,TextAsset rivers){this.m_EarthRegionCoarse=coarse;this.m_EarthRegionFine=fine;this.m_EarthRegionLakes=lakes;this.m_EarthRegionRivers=rivers;this.m_EarthFactory=null;}
        private ISolarEarthHeightFactory m_EarthFactory;
        /// <summary>地球の高さを GEBCO08 の格子の代わりに作る供給元(デモ共通の地球の高さ)を設定する。null で既定の GEBCO08 に戻る。事前準備と局所セッションの両方で使う。</summary>
        public void ConfigureEarthFactory(ISolarEarthHeightFactory factory){this.m_EarthFactory=factory;this.m_Prewarm.EarthFactory=factory;}
        /// <summary>
        /// 地球の高さの供給元(工場)を、まだ無く、地域の標高の資産が設定されていれば、資産から作る(メインスレッド。資産のバイトはここで読む)。
        /// 事前準備(別スレッド)と局所セッションが、同じ工場を使う。資産が無い・標高が合わなければ null のまま(既定の GEBCO08)。
        /// </summary>
        private ISolarEarthHeightFactory EnsureEarthFactory(){
            if(this.m_EarthFactory!=null||this.m_EarthRegionCoarse==null){return this.m_EarthFactory;}
            ISolarEarthHeightFactory made=SolarSharedEarthHeights.Capture(this.m_EarthHeights,this.m_EarthRegionCoarse,this.m_EarthRegionFine,this.m_EarthRegionLakes,this.m_EarthRegionRivers);
            if(made!=null){this.ConfigureEarthFactory(made);}
            return this.m_EarthFactory;
        }



#if UNITY_EDITOR
        // 専用 Editor 検証の間だけ、このインスタンスに未受入定義を注入する。
        private SolarSurfaceDefinition m_EditorValidationDefinition;
        private object m_EditorValidationOwner;

        private static bool IsPendingStreamedEditorBody(SolarBody body)=>body==SolarBody.Europa||body==SolarBody.Ganymede||body==SolarBody.Callisto||body==SolarBody.Enceladus||body==SolarBody.Tethys||body==SolarBody.Dione||body==SolarBody.Rhea||body==SolarBody.Iapetus||body==SolarBody.Ariel||body==SolarBody.Titania||body==SolarBody.Triton||body==SolarBody.Ceres||body==SolarBody.Pluto||body==SolarBody.Charon;
        private static bool IsPendingLocalEditorBody(SolarBody body)=>body==SolarBody.Io||body==SolarBody.Titan||body==SolarBody.Miranda||body==SolarBody.Umbriel||body==SolarBody.Oberon;
        /// <summary>Play 中の停止済み Controller にだけ未受入定義を設定する。カタログは変更しない。</summary>
        public IDisposable SetEditorValidationDefinition(SolarSurfaceDefinition definition){
            if(!Application.isPlaying||this.m_Definition!=null||this.m_Switch.State!=SolarSurfaceState.Far){throw new InvalidOperationException("Validation injection requires a Far controller in Play mode.");}
            bool streamed=definition!=null&&!definition.LocalTerrain&&IsPendingStreamedEditorBody(definition.Body);
            bool local=definition!=null&&definition.LocalTerrain&&IsPendingLocalEditorBody(definition.Body);
            if(definition==null||definition.Ready||(!streamed&&!local)){throw new ArgumentException("Expected a whitelisted pending streamed or local definition.",nameof(definition));}
            if(this.m_EditorValidationDefinition!=null){throw new InvalidOperationException("Validation definition already installed.");}
            if(!SolarSurfaceCatalog.TryGetForBake(definition.Body,out var pending)||pending==null||pending.Ready||pending.LocalTerrain!=definition.LocalTerrain||SolarSurfaceCatalog.TryGet(definition.Body,out _)){throw new InvalidOperationException("Validation body must match a pending catalog definition type.");}
            this.m_EditorValidationDefinition=definition;this.m_EditorValidationOwner=new object();
            this.m_LandingSites.Remove(definition.Body);
            return new EditorValidationLease(this,this.m_EditorValidationOwner);
        }

        private sealed class EditorValidationLease:IDisposable{
            private SolarSurfaceController m_Controller;private readonly object m_Owner;
            public EditorValidationLease(SolarSurfaceController controller,object owner){this.m_Controller=controller;this.m_Owner=owner;}
            public void Dispose(){
                if(this.m_Controller==null){return;}
                this.m_Controller.ClearEditorValidationDefinition(this.m_Owner);this.m_Controller=null;
            }
        }
        private void ClearEditorValidationDefinition(object owner){
            if(!ReferenceEquals(owner,this.m_EditorValidationOwner)){return;}
            if(this.m_Definition!=null||this.m_Switch.State!=SolarSurfaceState.Far){throw new InvalidOperationException("Stop the session and reach Far before clearing.");}
            this.InvalidateEditorValidationDefinition();
        }
        private void InvalidateEditorValidationDefinition(){
            if(this.m_EditorValidationDefinition!=null){this.m_LandingSites.Remove(this.m_EditorValidationDefinition.Body);}
            this.m_EditorValidationDefinition=null;this.m_EditorValidationOwner=null;
        }
#endif
        private bool TryDefinition(SolarBody body,out SolarSurfaceDefinition definition){
#if UNITY_EDITOR
            if(this.m_EditorValidationDefinition!=null&&this.m_EditorValidationDefinition.Body==body){definition=this.m_EditorValidationDefinition;return true;}
#endif
            return SolarSurfaceCatalog.TryGet(body,out definition);
        }
        private IEnumerable<SolarSurfaceDefinition> Definitions(){
            foreach(SolarSurfaceDefinition definition in SolarSurfaceCatalog.All){yield return definition;}
#if UNITY_EDITOR
            if(this.m_EditorValidationDefinition!=null){yield return this.m_EditorValidationDefinition;}
#endif
        }

        private readonly SolarSurfaceSwitch m_Switch=new SolarSurfaceSwitch();
        private readonly Dictionary<SolarBody,SolarMeshSourceSnapshot> m_MeshSessions=new Dictionary<SolarBody,SolarMeshSourceSnapshot>();
        private readonly Dictionary<SolarBody,MeshFailure> m_MeshFailures=new Dictionary<SolarBody,MeshFailure>();
        private long m_MeshRevision=1;
        // 失敗した静的入力が同じ間は高価な作成を繰り返さない。明示 invalidation や参照・尺度・bounds・scene の変更で再試行する。
        private struct MeshStamp{
            public SolarSystemBody Body;public SolarBody BodyId;public L.Transform Pose;public MeshFilter Filter;public MeshRenderer Renderer;public Mesh Mesh;public Transform Parent;
            public L.Vector3 Scale;public Bounds Bounds;public int Vertices,Submeshes;public bool Readable;public ulong Scene;public long Revision;
            public static MeshStamp Capture(SolarSystemBody body,long revision){
                var stamp=new MeshStamp{Body=body,Revision=revision};if(body==null)return stamp;
                stamp.Parent=body.transform.parent;stamp.Scene=body.gameObject.scene.handle.GetRawData();stamp.BodyId=body.Body;stamp.Pose=body.Pose;
                if(stamp.Pose!=null)stamp.Scale=stamp.Pose.LocalScale;
                stamp.Filter=body.GetComponent<MeshFilter>();stamp.Renderer=body.GetComponent<MeshRenderer>();stamp.Mesh=stamp.Filter!=null?stamp.Filter.sharedMesh:null;
                if(stamp.Mesh!=null){stamp.Vertices=stamp.Mesh.vertexCount;stamp.Submeshes=stamp.Mesh.subMeshCount;stamp.Bounds=stamp.Mesh.bounds;stamp.Readable=stamp.Mesh.isReadable;}
                return stamp;
            }
            public bool Same(MeshStamp x)=>this.Body==x.Body&&this.BodyId==x.BodyId&&this.Pose==x.Pose&&this.Readable==x.Readable&&this.Filter==x.Filter&&this.Renderer==x.Renderer&&this.Mesh==x.Mesh&&this.Parent==x.Parent&&this.Scale.Equals(x.Scale)&&this.Bounds.Equals(x.Bounds)&&this.Vertices==x.Vertices&&this.Submeshes==x.Submeshes&&this.Scene==x.Scene&&this.Revision==x.Revision;
        }
        private sealed class MeshFailure{public MeshStamp Stamp;public string Reason;}
        internal string MeshFailureReason(SolarBody body)=>this.m_MeshFailures.TryGetValue(body,out var failure)?failure.Reason:null;
        // 静的meshの所有側がin-place編集する場合は編集前に必ず呼ぶ。
        internal void InvalidateMeshGeometry(SolarBody body){if(this.m_MeshSessions.TryGetValue(body,out var session)){session.Dispose();this.m_MeshSessions.Remove(body);}this.m_MeshFailures.Remove(body);this.m_MeshRevision++;}
        private SolarMeshSourceSnapshot MeshSession(SolarBody body){
            if(!SolarBodies.HasRealShape(body)||!Application.isPlaying||this.m_Director==null||!this.m_Director.Started)return null;
            if(this.m_MeshSessions.TryGetValue(body,out var cached)){
                if(cached.IsCurrent(this.m_MeshRevision))return cached;
                cached.Dispose();this.m_MeshSessions.Remove(body);
            }
            var bodies=this.m_Director.Bodies;var source=bodies!=null&&(int)body>=0&&(int)body<bodies.Length?bodies[(int)body]:null;
            var stamp=MeshStamp.Capture(source,this.m_MeshRevision);
            if(this.m_MeshFailures.TryGetValue(body,out var failure)&&failure.Stamp.Same(stamp))return null;
            if(source==null||source.Body!=body){this.m_MeshFailures[body]=new MeshFailure{Stamp=stamp,Reason="Body mesh owner unavailable or mismatched"};return null;}
            try{var created=SolarMeshSourceSnapshot.Create(source,this.m_MeshRevision);this.m_MeshSessions.Add(body,created);this.m_MeshFailures.Remove(body);return created;}
            catch(Exception error){this.m_MeshFailures[body]=new MeshFailure{Stamp=stamp,Reason=error.GetType().Name+": "+error.Message};return null;}
        }
        public bool IsMeshBody(SolarBody body)=>SolarBodies.HasRealShape(body);
        internal SolarMeshSourceSnapshot MeshDiagnostic(SolarBody body)=>this.MeshSession(body);
        public bool TryMeshUpperBound(SolarBody body,out double radius){
            radius=double.NaN;var session=this.MeshSession(body);if(session!=null&&session.TryUpperBound(this.m_MeshRevision,out radius))return true;
            var bodies=this.m_Director!=null?this.m_Director.Bodies:null;
            if(bodies!=null&&(int)body>=0&&(int)body<bodies.Length&&bodies[(int)body]!=null&&bodies[(int)body].Body==body&&SolarMeshSourceSnapshot.TryBoundsUpper(bodies[(int)body],out radius))return true;
            radius=double.NaN;return false;
        }
        public SolarMeshGroundStatus SampleMesh(SolarBody body,Double3 direction,out double radius){
            radius=double.NaN;var session=this.MeshSession(body);if(session==null){this.TryMeshUpperBound(body,out radius);return SolarMeshGroundStatus.Unavailable;}
            var status=session.Sample(this.m_MeshRevision,direction,out radius);
            if(status!=MeshGroundResult.Hit&&!session.TryUpperBound(this.m_MeshRevision,out radius))radius=double.NaN;
            return status==MeshGroundResult.Hit?SolarMeshGroundStatus.Hit:status==MeshGroundResult.Miss?SolarMeshGroundStatus.Miss:SolarMeshGroundStatus.Unavailable;
        }
        private PlanetHeightTerrainSource m_Terrain;
        private L.Transform m_RigPose;
        private StreamingBehaviour m_Driver;
        private StreamedTerrainConnector m_Connector;
        // 今の地表の資源(Warm 以上の間だけ)。
        private SolarSurfaceDefinition m_Definition;
        private SolarSurfaceStreaming m_Streaming;
        private CellTileCache m_Tiles;
        private IPlanetHeightProvider m_Heights;
        /// <summary>生成クレーターの場(月だけ。無い天体は null)。高さの層と Cell ごとの陰影の値が同じ場を使う。</summary>
        private PlanetCraterField m_CraterField;
        private Material m_Material;
        private bool? m_Validated;
        private SolarBody? m_ShrunkBody;
        private SolarSurfaceState m_LastLoggedState=SolarSurfaceState.Far;
        // 地面の近くでは小天体の点と軌道線を隠す(巨大な距離を圧縮した描画が、空に筋になって流れる)。元の表示は戻すとき復元する。
        private bool m_HidingOverlays,m_SavedOrbits,m_SavedMinorBodies;
        private SolarSurfaceReadiness m_NavigationReadiness;
        private int m_NavigationFrame=-1000;
        private Camera m_NavigationCamera;
        private SolarSurfaceDefinition m_NavigationDefinition;

        public SolarSurfaceState State=>this.m_Switch.State;
        public SolarBody? ActiveBody=>this.m_Switch.Body;
        public PlanetHeightTerrainSource Terrain=>this.m_Terrain;
        public SolarSurfaceStreaming Streaming=>this.m_Streaming;
        /// <summary>地表を使えなかった理由(pack の不一致など)。使えていれば null。</summary>
        public string Failure{get;private set;}
        public double EyeHeightMeters=>EyeHeight;

        /// <summary>SolarSystemSceneBuilder が同じ Scene の参照を設定します。</summary>
        public void Configure(SolarSystemDirector director,SolarSystemShading shading,GameObject rig,Material terrainMaterial){
            this.m_Director=director;this.m_Shading=shading;this.m_Rig=rig;this.m_TerrainMaterial=terrainMaterial;
        }

        private void OnEnable(){
            if(!Application.isPlaying){return;}
            RenderPipelineManager.endCameraRendering+=this.ObserveNavigationCut;
            if(this.m_Rig!=null){
                this.m_Terrain=this.m_Rig.GetComponent<PlanetHeightTerrainSource>();
                if(this.m_Terrain!=null){
                    this.m_Terrain.VisibleGenerationFirst=true;
                    // 近接frameの反復比較が未合格の間はLegacyを既定とする。Jobsは明示指定で検証できる。
                    if(Application.platform==RuntimePlatform.WindowsEditor){this.ProgressiveExplorationEnabled=true;this.m_Terrain.UseLocalHeightBounds=true;this.m_Terrain.CpuBuildBackend=PlanetCpuBuildBackend.Legacy;}
                }
                this.m_RigPose=this.m_Rig.GetComponent<L.Transform>();
                this.m_Rig.SetActive(false);
                // ストリーミングの部品は実行時に付ける(クラス名とファイル名が違い、Scene に保存すると MonoScript が引けない)。
                this.m_Driver=this.m_Rig.GetComponent<StreamingBehaviour>();
                if(this.m_Driver==null){this.m_Driver=this.m_Rig.AddComponent<StreamingBehaviour>();}
                this.m_Connector=this.m_Rig.GetComponent<StreamedTerrainConnector>();
                if(this.m_Connector==null){this.m_Connector=this.m_Rig.AddComponent<StreamedTerrainConnector>();}
            }
            if(this.m_Director!=null){this.m_Director.CameraController.Surface=this;}
        }

        private void OnDisable(){
            this.CancelPrewarm();
            RenderPipelineManager.endCameraRendering-=this.ObserveNavigationCut;
            this.m_NavigationFrame=-1000;
            if(!Application.isPlaying&&this.m_Definition==null&&this.m_Streaming==null&&this.m_MeshSessions.Count==0&&!this.m_HidingOverlays)return;
            if(this.m_Director!=null&&this.m_Director.CameraController.Surface==(ISolarSurfaceProbe)this){this.m_Director.CameraController.Surface=null;}
            this.EndSession();
            foreach(var meshSession in this.m_MeshSessions.Values)meshSession.Dispose();this.m_MeshSessions.Clear();this.m_MeshFailures.Clear();this.m_MeshRevision++;
            this.m_Switch.Reset();
#if UNITY_EDITOR
            this.InvalidateEditorValidationDefinition();
#endif
            if(this.m_HidingOverlays&&this.m_Director!=null){this.m_Director.OrbitsVisible=this.m_SavedOrbits;this.m_Director.MinorBodiesVisible=this.m_SavedMinorBodies;this.m_HidingOverlays=false;}
        }

        private void Update(){
            if(!Application.isPlaying||this.m_Director==null||!this.m_Director.Started||this.m_Rig==null||this.m_Terrain==null){return;}
            this.m_Prewarm.Poll();
            if(this.m_PrewarmInterest!=null&&this.m_Validated==true&&this.SurfaceRootsReady()){this.m_PrewarmInterest.Dispose();this.m_PrewarmInterest=null;}
            SolarBody? candidate=this.Candidate(out double altitudeRadii,out SolarSurfaceDefinition candidateDefinition);
            bool shadingValid=this.m_Shading!=null&&this.m_Shading.isActiveAndEnabled&&this.m_Shading.Valid;
            bool ready=this.TerrainReady();
            double warm=candidateDefinition!=null?candidateDefinition.WarmAltitudeRadii:10;
            double cool=candidateDefinition!=null?candidateDefinition.CoolAltitudeRadii:14;
            if(this.m_Definition!=null){warm=this.m_Definition.WarmAltitudeRadii;cool=this.m_Definition.CoolAltitudeRadii;}
            this.m_Switch.Step(new SolarSurfaceSwitch.Input(candidate,altitudeRadii,warm,cool,ready,shadingValid,this.m_Director.CompareActive||this.Failure!=null&&candidate==this.FailedBody));

            if(this.m_Switch.TerrainActive&&this.m_Definition==null){
                if(this.BeginSession(this.m_Switch.Body.Value)==SolarSurfaceSessionStart.Failed){this.m_Switch.Reset();}
            }
            if(this.m_Definition!=null){
                this.ApplyPose();
                if(this.m_Validated==null){this.Validate();}
            }
            this.ApplyMesh();
            this.ApplyOverlays(altitudeRadii);
            if(!this.m_Switch.TerrainActive&&this.m_Definition!=null){this.EndSession();}
            if(this.m_Switch.State!=this.m_LastLoggedState){
                Debug.Log("[SolarSurface] "+(this.m_Switch.Body?.ToString()??"-")+": "+this.m_LastLoggedState+" -> "+this.m_Switch.State+" (altitude "+altitudeRadii.ToString("0.###")+" R)");
                this.m_LastLoggedState=this.m_Switch.State;
            }
        }

        private SolarBody? FailedBody{get;set;}

        // 地形だけを描いている間（Near）で、天体の半径より低い所では、小天体の点と軌道線を隠す。離れたら元の表示へ戻す。
        private void ApplyOverlays(double altitudeRadii){
            bool hide=this.m_Switch.State==SolarSurfaceState.Near&&altitudeRadii<1.0;
            if(hide&&!this.m_HidingOverlays){
                this.m_SavedOrbits=this.m_Director.OrbitsVisible;this.m_SavedMinorBodies=this.m_Director.MinorBodiesVisible;
                this.m_Director.OrbitsVisible=false;this.m_Director.MinorBodiesVisible=false;this.m_HidingOverlays=true;
            }else if(!hide&&this.m_HidingOverlays){
                this.m_Director.OrbitsVisible=this.m_SavedOrbits;this.m_Director.MinorBodiesVisible=this.m_SavedMinorBodies;this.m_HidingOverlays=false;
            }
        }

        // 地表の候補: 追従・移動中ならその天体、自由飛行なら最も近い天体(地表の定義のあるものだけ)。高度は赤道半径に対する比。
        private SolarBody? Candidate(out double altitudeRadii,out SolarSurfaceDefinition definition){
            altitudeRadii=double.PositiveInfinity;definition=null;
            SolarSystemCameraController camera=this.m_Director.CameraController;
            SolarBody? best=null;
            foreach(SolarSurfaceDefinition candidate in this.Definitions()){
                if(camera.CurrentMode!=SolarSystemCameraController.Mode.Free&&camera.Target!=candidate.Body){continue;}
                double radius=this.m_Director.Radius(candidate.Body);
                double altitude=(SolarSystemMath.Difference(camera.Position,this.m_Director.Position(candidate.Body)).Length-radius)/radius;
                if(altitude<altitudeRadii){altitudeRadii=altitude;best=candidate.Body;definition=candidate;}
            }
            return best;
        }

        private SolarSurfaceSessionStart BeginSession(SolarBody body){
            if(!this.TryDefinition(body,out SolarSurfaceDefinition definition)){return SolarSurfaceSessionStart.Failed;}
            if(this.m_TerrainMaterial==null){this.Fail(body,"地形の Material がありません。");return SolarSurfaceSessionStart.Failed;}
            var take=this.TakePrewarm(definition,out var prepared);
            if(take==SolarPrewarmTake.Pending)return SolarSurfaceSessionStart.Pending;
            try{
                this.m_Definition=definition;this.m_Validated=null;
                if(definition.LocalTerrain){this.m_PreparedHeights=prepared?.Heights;return this.BeginLocalSession(definition)?SolarSurfaceSessionStart.Started:SolarSurfaceSessionStart.Failed;}
                this.m_Streaming=prepared?.Streaming;
                if(this.m_Streaming==null){
                    var verification=string.IsNullOrEmpty(this.PrewarmCacheRoot)?null:SolarSurfaceStreaming.CaptureLocal(definition,this.PrewarmCacheRoot);
                    if(verification!=null){this.m_Streaming=SolarSurfaceStreaming.CreateLocal(verification);this.m_Streaming.Promote(verification);}
                    else this.m_Streaming=SolarSurfaceStreaming.Create(definition);
                }
                this.m_PrewarmInterest=prepared?.Interest;
                this.m_Connector.Connect(this.m_Terrain,this.m_Streaming.Host,definition.HeightLayer,definition.PackMaximumLevel);
                this.m_Tiles=new CellTileCache(definition.TileCacheSlices,definition.AlbedoTileSize);
                this.m_Connector.ConnectTiles(this.m_Streaming.Host,definition.AlbedoLayer,definition.AlbedoMaximumLevel,this.m_Tiles,definition.AlbedoBorder);
                // 高さ = 焼いた階層までの実データ + それより細かい細部(遮断は焼いた階層の 2 quad)+ 波長 1 m 以下の砂。届いていない所は NaN(偽の高さで埋めない)。
                var streamed=new StreamedPlanetHeightProvider(this.m_Connector.Source,definition.HeightMaximumMeters);
                double radius=definition.ReferenceRadiusMeters;
                // 生成クレーター(月だけ。EarthToMoon・Moon と同じ共通部品・値)。増幅の層の下に置く(画素法線の部品が増幅の層を一番上に要るため)。
                this.m_CraterField=CreateCraterField(definition);
                IPlanetHeightProvider measured=this.m_CraterField!=null?PlanetCraterHeightProvider.Create(streamed,this.m_CraterField,CraterMinimumSpacingMeters):streamed;
                var detail=new PlanetAmplifiedHeightProvider(measured,radius,2*definition.QuadArcMeters(definition.PackMaximumLevel),definition.DetailAmplitudeMeters,
                    definition.DetailHurst,definition.MinimumWavelengthMeters,definition.DetailSeed);
                this.m_Heights=new PlanetAmplifiedHeightProvider(detail,radius,definition.RegolithWavelengthMeters,definition.RegolithAmplitudeMeters,
                    definition.RegolithHurst,definition.MinimumWavelengthMeters,definition.RegolithSeed);
                // 天体ごとの値は Material に置く(global にしない: 天体ごとにタイルの配列が違う)。
                this.m_Material=new Material(this.m_TerrainMaterial){name=this.m_TerrainMaterial.name+" ("+body+")"};
                this.m_Material.SetVector(SolarBodyId,new Vector4((int)body,0,definition.ReceivesRefractedLight?1:0,0));
                SolarSystemBody sphereOwner=this.m_Director.Bodies!=null&&(int)body>=0&&(int)body<this.m_Director.Bodies.Length?this.m_Director.Bodies[(int)body]:null;
                MeshRenderer sphereRenderer=sphereOwner!=null&&sphereOwner.Body==body?sphereOwner.GetComponent<MeshRenderer>():null;
                if(!ConfigureStreamedGlobalMapFallback(body,definition,this.m_Material,sphereOwner,sphereRenderer,out string fallbackReason)&&HasSphereMapFallbackContract(body)){
                    Debug.LogWarning("[SolarSurface] "+body+" sphere-map fallback is disabled ("+fallbackReason+"); streamed terrain will use resident tiles or the legacy gray albedo while no tile is available.");
                }
                this.m_Material.SetTexture(TilesId,this.m_Tiles.Texture);
                this.m_Terrain.Material=this.m_Material;
                this.m_Terrain.BuildMillisecondsPerFrame=4f;
                this.ConfigureSurfaceDetails(definition);
                this.m_Terrain.Configure(this.m_Heights,(float)radius,definition.MaximumLevel,definition.TargetPixels);
                this.m_Driver.Attach(this.m_Streaming.Host,this.m_Streaming.FrameBudget);
                this.m_Driver.BackgroundPump=true;
                this.ApplyPose();
                // ここで pool を 1 回だけ確保する(非アクティブの間に全部を設定してから有効にする)。
                this.m_Rig.SetActive(true);
                Debug.Log("[SolarSurface] "+body+": streaming from "+this.m_Streaming.Location);
                return SolarSurfaceSessionStart.Started;
            }catch(Exception error){
                Debug.LogException(error);
                prepared?.Dispose();this.EndSession();
                this.Fail(body,error.Message);
                return SolarSurfaceSessionStart.Failed;
            }
        }

        /// <summary>既存の球 BaseMap を未resident tileの表示に使う対象body。source IDはbody別に固定する。</summary>
        private static bool TryGetSphereMapFallbackSource(SolarBody body,out string sourceId){
            switch(body){
                case SolarBody.Mercury:sourceId="mercury-usgs-messenger-colour665";return true;
                case SolarBody.Mars:sourceId="mars-esa-omega-albedo-r1080";return true;
                case SolarBody.Moon:sourceId="moon-lroc-svs4720-16k";return true;
                case SolarBody.Europa:sourceId="europa-deshaded-dfd760d0bab63326";return true;
                case SolarBody.Ganymede:sourceId="ganymede-deshaded-7a5496b4622d";return true;
                case SolarBody.Callisto:sourceId="callisto-deshaded-9c8c4dc8b920";return true;
                case SolarBody.Enceladus:sourceId="enceladus-deshaded-c1ce1913d5be";return true;
                case SolarBody.Tethys:sourceId="tethys-deshaded-53ac9a12af8e";return true;
                case SolarBody.Dione:sourceId="dione-deshaded-875fb69b19fb";return true;
                default:sourceId=null;return false;
            }
        }
        internal static bool HasSphereMapFallbackContract(SolarBody body)=>TryGetSphereMapFallbackSource(body,out _);
        private static bool IsWhiteFallbackTint(Color color)=>Mathf.Abs(color.r-1f)<=1e-4f&&Mathf.Abs(color.g-1f)<=1e-4f&&Mathf.Abs(color.b-1f)<=1e-4f;
        private static bool IsFinite(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value);
        internal static bool ConfigureStreamedGlobalMapFallback(SolarBody body,SolarSurfaceDefinition definition,Material terrainMaterial,SolarSystemBody sphereOwner,MeshRenderer sphereRenderer,out string unavailableReason){
            unavailableReason=null;
            if(terrainMaterial==null||!terrainMaterial.HasProperty("_SolarGlobalMapFallback")){unavailableReason="terrain material lacks _SolarGlobalMapFallback";return false;}
            terrainMaterial.SetFloat(GlobalMapFallbackId,0f);
            if(!TryGetSphereMapFallbackSource(body,out string expectedSourceId)){unavailableReason="body is outside the verified fallback scope";return false;}
            if(definition==null||definition.Body!=body||definition.LocalTerrain||!string.Equals(definition.AlbedoSourceId,expectedSourceId,StringComparison.Ordinal)){unavailableReason="surface definition/source ID does not match the body contract";return false;}
            if(sphereOwner==null||sphereOwner.Body!=body||sphereRenderer==null||sphereRenderer.gameObject!=sphereOwner.gameObject){unavailableReason="sphere renderer owner does not match the target body";return false;}
            if(!terrainMaterial.HasProperty("_SolarGlobalMap")||!terrainMaterial.HasProperty("_BaseColor")){unavailableReason="terrain material lacks required map or tint property";return false;}
            Material globeMaterial=sphereRenderer.sharedMaterial;
            if(globeMaterial==null||globeMaterial.shader==null||!string.Equals(globeMaterial.shader.name,"Omni/SolarSystem/SolarBodyLit",StringComparison.Ordinal)||!globeMaterial.HasProperty("_BaseMap")||!globeMaterial.HasProperty("_BaseColor")){unavailableReason="sphere material shader or required properties do not match the fallback contract";return false;}
            Texture map=globeMaterial.GetTexture("_BaseMap");
            if(map==null){unavailableReason="sphere _BaseMap is missing";return false;}
            if(!(map is Texture2D map2D)){unavailableReason="sphere _BaseMap is not a Texture2D";return false;}
            if(!string.Equals(map2D.name,body.ToString(),StringComparison.Ordinal)){unavailableReason="sphere _BaseMap name does not match the target body";return false;}
            if(map2D.wrapModeU!=TextureWrapMode.Repeat||map2D.wrapModeV!=TextureWrapMode.Clamp){unavailableReason="sphere _BaseMap wrap modes do not match the equirectangular map contract";return false;}
            Vector2 mapScale=globeMaterial.GetTextureScale("_BaseMap"),mapOffset=globeMaterial.GetTextureOffset("_BaseMap");
            if(!IsFinite(mapScale.x)||!IsFinite(mapScale.y)||!IsFinite(mapOffset.x)||!IsFinite(mapOffset.y)){unavailableReason="sphere _BaseMap scale/offset is non-finite";return false;}
            if(Mathf.Abs(mapScale.x-1f)>1e-6f||Mathf.Abs(mapScale.y-1f)>1e-6f||Mathf.Abs(mapOffset.x)>1e-6f||Mathf.Abs(mapOffset.y)>1e-6f){unavailableReason="sphere _BaseMap scale/offset is not identity";return false;}
            // _BaseColor multiplies resident tile pixels too. Only use the fallback while both materials are white.
            if(!IsWhiteFallbackTint(globeMaterial.GetColor("_BaseColor"))||!IsWhiteFallbackTint(terrainMaterial.GetColor("_BaseColor"))){unavailableReason="sphere or terrain _BaseColor is not white";return false;}
            terrainMaterial.SetTexture("_SolarGlobalMap",map2D);
            terrainMaterial.SetTextureScale("_SolarGlobalMap",mapScale);
            terrainMaterial.SetTextureOffset("_SolarGlobalMap",mapOffset);
            terrainMaterial.SetFloat(GlobalMapFallbackId,1f);
            return true;
        }

        // Earth/Venusも描画と接地は同じ高さ供給元を使う。架空のpackを作らない。
        private bool BeginLocalSession(SolarSurfaceDefinition definition){
            double radius=definition.ReferenceRadiusMeters;
            if(this.m_PreparedHeights!=null){this.m_Heights=this.m_PreparedHeights;this.m_PreparedHeights=null;}
            else if(definition.Body==SolarBody.Earth&&this.EnsureEarthFactory()!=null&&(this.m_Heights=this.m_EarthFactory.Create(radius,()=>false))!=null){
                // デモ共通の地球の高さ(アルプスの実在の標高)。事前準備を通らない開始では、ここ(メインスレッド)で作る。
            }
            else if(definition.Body==SolarBody.Earth){
                if(this.m_EarthHeights==null){throw new InvalidOperationException("Earth GEBCO08 height data is not configured");}
                byte[] bytes=this.m_EarthHeights.bytes;
                if(bytes.Length!=2880*1440*4){throw new InvalidOperationException("Earth height grid size mismatch");}
                float[] heights=new float[2880*1440];Buffer.BlockCopy(bytes,0,heights,0,bytes.Length);
                for(int i=0;i<heights.Length;i++){heights[i]=Math.Max(0,heights[i]);}
                this.m_Heights=new PlanetEquirectangularHeightProvider(heights,2880,1440,radius);
            }else{
                // Venusと追加5体の近景は説明付きの手続き地形。実測DEMとして扱わない。
                uint seed=definition.Body==SolarBody.Venus?20261025u:definition.DetailSeed;
                this.m_Heights=new PlanetAmplifiedHeightProvider(new SolarLevelHeight(),radius,200000,1800,0.87,0.1,seed);
            }
            this.m_Material=new Material(this.m_TerrainMaterial){name="Solar local surface "+definition.Body};
            bool earth=definition.Body==SolarBody.Earth;
            this.m_Material.SetVector(SolarBodyId,new Vector4((int)definition.Body,earth?2:1,0,0));
            var renderer=this.m_Director.Bodies[(int)definition.Body].GetComponent<MeshRenderer>();
            Material globe=renderer!=null?renderer.sharedMaterial:null;
            Texture map=globe!=null?globe.GetTexture("_BaseMap"):null;
            if(map==null){throw new InvalidOperationException("Global colour map unavailable: "+definition.Body);}
            this.m_Material.SetTexture("_SolarGlobalMap",map);
            if(earth){
                this.m_Material.SetTextureScale("_SolarGlobalMap",globe.GetTextureScale("_BaseMap"));
                this.m_Material.SetTextureOffset("_SolarGlobalMap",globe.GetTextureOffset("_BaseMap"));
                this.m_Material.SetColor("_BaseColor",globe.GetColor("_BaseColor"));
                // SolarSystem の地球では球と局所地形が同じ地図・大気設定を参照する。
                foreach(string property in new[]{"_LandMask","_CloudMap","_NightMap"}){
                    Texture texture=globe.GetTexture(property);
                    if(texture==null){throw new InvalidOperationException("Earth map unavailable: "+property);}
                    this.m_Material.SetTexture(property,texture);
                }
                this.m_Material.SetVector("_SolarEarth",globe.GetVector("_SolarEarth"));
            }
            this.m_Terrain.Material=this.m_Material;this.m_Terrain.BuildMillisecondsPerFrame=4f;
            this.ConfigureSurfaceDetails(definition);
            this.m_Terrain.Configure(this.m_Heights,(float)radius,definition.MaximumLevel,definition.TargetPixels);
            this.m_Validated=true;this.ApplyPose();this.m_Rig.SetActive(true);
            Debug.Log("[SolarSurface] "+definition.Credits);
            return true;
        }

        private void Validate(){
            bool? valid=this.m_Streaming.ValidateHeights(this.m_Definition,out string reason);
            if(valid==null){return;}
            this.m_Validated=valid;
            if(valid==false){
                // 違う pack を正しい天体のものとして描かない: 地形をやめてメッシュ球に戻す。
                this.Fail(this.m_Definition.Body,reason);
                this.m_Switch.Reset();
            }
        }

        private void Fail(SolarBody body,string reason){
            this.Failure=reason;this.FailedBody=body;
            Debug.LogError("[SolarSurface] "+body+": the surface is disabled ("+reason+")");
        }

        private void EndSession(){
            this.m_CraterField=null;
            this.ReleaseProgressiveContact();
            this.CancelMotion();
            this.m_NavigationFrame=-1000;this.m_NavigationCamera=null;this.m_NavigationDefinition=null;
            if(this.m_Rig!=null){this.m_Rig.SetActive(false);}
            if(this.m_Connector!=null){this.m_Connector.Disconnect();}
            // StreamingBehaviour.Attach は前の host を破棄する。
            if(this.m_Driver!=null){this.m_Driver.BackgroundPump=false;this.m_Driver.Attach(null,this.m_Driver.Budget);}
            this.m_PrewarmInterest?.Dispose();this.m_PrewarmInterest=null;
            this.m_Streaming?.Dispose();this.m_Streaming=null;this.m_PreparedHeights=null;
            if(this.m_Terrain!=null)this.m_Terrain.CellProperties=null;
            this.m_Tiles?.Dispose();this.m_Tiles=null;
            if(this.m_Material!=null){Destroy(this.m_Material);this.m_Material=null;}
            this.m_Heights=null;this.m_Definition=null;this.m_Validated=null;
        }

        // 地形の準備: 高さの pack が定義と一致し、6 面のルートの Cell ができ、描いた Cell がある。
        private bool TerrainReady(){
            return this.SurfaceRootsReady()&&this.m_Terrain.LastDrawnCells>0;
        }
        private bool SurfaceRootsReady(){
            if(this.m_Definition==null||this.m_Validated!=true||!this.m_Terrain.isActiveAndEnabled){return false;}
            for(int face=0;face<6;face++){if(!this.m_Terrain.IsReady(PlanetCellKey.Root(face))){return false;}}
            return true;
        }

        // Director が天体へ書いたのと同じ暦の値で、リグの Logical の位置と姿勢を書く(倍率 1)。
        private void ApplyPose(){
            SolarBody body=this.m_Definition.Body;
            this.m_RigPose.LocalPosition=this.m_Director.Simulation.Position(body);
            this.m_RigPose.LocalRotation=this.m_Director.Simulation.Rotation(body);
            this.m_RigPose.SyncUnityTransform();
        }

        // メッシュ球の表示と縮小。地形と一緒に描く間は、地面の最も低い所より内側へ縮める(地形が届いた所は深度で地形が勝つ)。
        private void ApplyMesh(){
            SolarBody? shrink=this.m_Switch.MeshShrunk?this.m_Switch.Body:null;
            if(this.m_ShrunkBody.HasValue&&this.m_ShrunkBody!=shrink){this.SetMesh(this.m_ShrunkBody.Value,true,1.0);this.m_ShrunkBody=null;}
            if(!shrink.HasValue||!this.TryDefinition(shrink.Value,out SolarSurfaceDefinition definition)){return;}
            Double3 radii=SolarSystemEphemeris.RadiiMeters(shrink.Value);
            double largest=Math.Max(radii.X,Math.Max(radii.Y,radii.Z));
            double factor=(definition.ReferenceRadiusMeters-definition.HeightMaximumMeters)/largest;
            this.SetMesh(shrink.Value,this.m_Switch.MeshVisible,factor);
            this.m_ShrunkBody=shrink;
        }

        private void SetMesh(SolarBody body,bool visible,double scale){
            SolarSystemBody[] bodies=this.m_Director.Bodies;
            if(bodies==null||(int)body>=bodies.Length||bodies[(int)body]==null){return;}
            SolarSystemBody target=bodies[(int)body];
            var renderer=target.GetComponent<MeshRenderer>();
            if(renderer!=null&&renderer.enabled!=visible){
                renderer.enabled=visible;
                Omni.BatchRendering.RadialSceneBatchRendererService.NotifyRendererVisibilityChanged(renderer);
            }
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            target.Pose.LocalScale=SolarSystemMath.Vector(radii.X*2*scale,radii.Z*2*scale,radii.Y*2*scale);
            target.Pose.SyncUnityTransform();
        }

        // ---- ISolarSurfaceProbe ----
        public bool CanLand(SolarBody body)=>SolarBodies.HasRealShape(body)?this.MeshSession(body)!=null:this.TryDefinition(body,out _);
        public double MeanAlbedo(SolarBody body)=>this.TryDefinition(body,out SolarSurfaceDefinition definition)?definition.MeanAlbedo:0.3;
        // Scene Viewの後に変わる共有診断値をUpdateで直接読まず、実Game Cameraの描画終了時に保存する。
        private void ObserveNavigationCut(ScriptableRenderContext context,Camera camera){
            if(this.m_Director==null||camera!=this.m_Director.RenderCamera||this.m_Terrain==null){return;}
            bool fresh=this.m_Terrain.LastSelectFrame==Time.frameCount;
            this.m_NavigationReadiness=new SolarSurfaceReadiness(
                fresh&&this.m_Definition!=null&&this.m_Validated==true&&this.m_Terrain.isActiveAndEnabled,
                this.SurfaceRootsReady(),this.m_Terrain.LastDrawnCells,this.m_Terrain.LastNotReadyCells,
                this.m_Terrain.PendingGeneration,this.m_Terrain.DroppedClusters,this.m_Terrain.LastDescribeFailedCells);
            this.m_NavigationCamera=camera;this.m_NavigationDefinition=this.m_Definition;this.m_NavigationFrame=Time.frameCount;
        }
        /// <summary>直近の実Game Cameraの描画cut。Camera置換・地表セッション変更・描画停止後は古い値を使わない。</summary>
        public SolarSurfaceReadiness Readiness=>this.m_Director!=null&&this.m_NavigationCamera==this.m_Director.RenderCamera&&
            this.m_Definition!=null&&this.m_NavigationDefinition==this.m_Definition&&Time.frameCount>=this.m_NavigationFrame&&Time.frameCount-this.m_NavigationFrame<=1?this.m_NavigationReadiness:default;
        public bool NavigationReady=>this.m_Director!=null&&SolarBodies.HasRealShape(this.m_Director.CameraController.Target)?this.MeshSession(this.m_Director.CameraController.Target)!=null:this.Readiness.NavigationReady;
        public bool Settled{get{
            if(this.m_Definition==null||this.m_Terrain==null||!this.m_Terrain.isActiveAndEnabled){return true;}
            // 要求した Cell の生成待ち（高さ・pool の slot 待ち）が無く、選んだ Cell に未準備のものが無い。
            return this.Readiness.Settled;
        }}
        // 着陸地点の候補(緯度・経度の度 → 天体固定座標の単位方向)。天体ごとに一度だけ作る。
        private readonly Dictionary<SolarBody,Double3[]> m_LandingSites=new Dictionary<SolarBody,Double3[]>();
        public IReadOnlyList<Double3> LandingSites(SolarBody body){
            if(this.m_LandingSites.TryGetValue(body,out Double3[] cached)){return cached;}
            Double3[] sites=null;
            if(this.TryDefinition(body,out SolarSurfaceDefinition definition)&&definition.LandingSites!=null&&definition.LandingSites.Length>=2){
                sites=new Double3[definition.LandingSites.Length/2];
                for(int i=0;i<sites.Length;i++){
                    double latitude=definition.LandingSites[2*i]*Math.PI/180,longitude=definition.LandingSites[2*i+1]*Math.PI/180;
                    sites[i]=new Double3(Math.Cos(latitude)*Math.Cos(longitude),Math.Sin(latitude),Math.Cos(latitude)*Math.Sin(longitude));
                }
            }
            this.m_LandingSites[body]=sites;
            return sites;
        }
        public bool IsSurfaceBody(SolarBody body)=>SolarBodies.HasRealShape(body)?this.MeshSession(body)!=null:this.m_Definition!=null&&this.m_Definition.Body==body&&this.m_Validated==true&&this.m_Switch.TerrainActive;

        public bool TryGroundRadius(SolarBody body,Double3 direction,out double radius){
            using var measure=SolarExecutionMarkers.Ground.Auto();
            if(SolarBodies.HasRealShape(body))return this.SampleMesh(body,direction,out radius)==SolarMeshGroundStatus.Hit;
            if(!this.TryDefinition(body,out SolarSurfaceDefinition definition)){radius=0;return false;}
            radius=definition.ReferenceRadiusMeters+definition.HeightMaximumMeters;
            if(this.m_Heights==null||this.m_Definition!=definition){return false;}
            double length=direction.Length;
            if(!(length>0)){return false;}
            double height=this.m_Heights.SampleHeightMeters(direction.X/length,direction.Y/length,direction.Z/length,0.05);
            if(double.IsNaN(height)||double.IsInfinity(height)){return false;}
            if(this.ProgressiveExplorationEnabled&&this.m_Director.ExplorationRunning&&this.m_ContactDefinition==definition){
                if(!this.TryProgressiveGround(direction*(1/length),out double meshHeight))return false;
                height=Math.Max(height,meshHeight);
            }
            radius=definition.ReferenceRadiusMeters+height;
            return true;
        }
    }
}

namespace Omni.SolarSystem.Surface{
    /// <summary>Venusの説明付き手続き地形の基準面。実測標高を意味しない。</summary>
    internal sealed class SolarLevelHeight:VirtualGeometry.World.IThreadSafePlanetHeightProvider,VirtualGeometry.World.IPlanetHeightBoundsSource{
        public double MaximumAbsoluteHeightMeters=>0;
        public bool TryGetHeightRange(in VirtualGeometry.World.PlanetCellFrame frame,double spacing,out double minimum,out double maximum){minimum=maximum=0;return true;}
        public double SampleHeightMeters(double x,double y,double z,double spacingMeters)=>0;
    }
}
