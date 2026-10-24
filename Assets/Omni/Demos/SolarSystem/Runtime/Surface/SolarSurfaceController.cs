using System;
using Omni.SolarSystem.Ephemeris;
using Omni.Streaming.Unity;
using UnityEngine;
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
    public sealed class SolarSurfaceController:MonoBehaviour,ISolarSurfaceProbe{
        public const double EyeHeight=2.0;
        private static readonly int SolarBodyId=Shader.PropertyToID("_SolarBody");
        private static readonly int TilesId=Shader.PropertyToID("_SolarTerrainTiles");

        [SerializeField]private SolarSystemDirector m_Director;
        [SerializeField]private SolarSystemShading m_Shading;
        [SerializeField]private GameObject m_Rig;
        [SerializeField]private Material m_TerrainMaterial;

        private readonly SolarSurfaceSwitch m_Switch=new SolarSurfaceSwitch();
        private PlanetHeightTerrainSource m_Terrain;
        private L.Transform m_RigPose;
        private StreamingBehaviour m_Driver;
        private StreamedTerrainConnector m_Connector;
        // 今の地表の資源(Warm 以上の間だけ)。
        private SolarSurfaceDefinition m_Definition;
        private SolarSurfaceStreaming m_Streaming;
        private CellTileCache m_Tiles;
        private IPlanetHeightProvider m_Heights;
        private Material m_Material;
        private bool? m_Validated;
        private SolarBody? m_ShrunkBody;
        private SolarSurfaceState m_LastLoggedState=SolarSurfaceState.Far;
        // 地面の近くでは小天体の点と軌道線を隠す(巨大な距離を圧縮した描画が、空に筋になって流れる)。元の表示は戻すとき復元する。
        private bool m_HidingOverlays,m_SavedOrbits,m_SavedMinorBodies;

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
            if(this.m_Rig!=null){
                this.m_Terrain=this.m_Rig.GetComponent<PlanetHeightTerrainSource>();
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
            if(!Application.isPlaying){return;}
            if(this.m_Director!=null&&this.m_Director.CameraController.Surface==(ISolarSurfaceProbe)this){this.m_Director.CameraController.Surface=null;}
            this.EndSession();
            this.m_Switch.Reset();
            if(this.m_HidingOverlays&&this.m_Director!=null){this.m_Director.OrbitsVisible=this.m_SavedOrbits;this.m_Director.MinorBodiesVisible=this.m_SavedMinorBodies;this.m_HidingOverlays=false;}
        }

        private void Update(){
            if(!Application.isPlaying||this.m_Director==null||!this.m_Director.Started||this.m_Rig==null||this.m_Terrain==null){return;}
            SolarBody? candidate=this.Candidate(out double altitudeRadii,out SolarSurfaceDefinition candidateDefinition);
            bool shadingValid=this.m_Shading!=null&&this.m_Shading.isActiveAndEnabled&&this.m_Shading.Valid;
            bool ready=this.TerrainReady();
            double warm=candidateDefinition!=null?candidateDefinition.WarmAltitudeRadii:10;
            double cool=candidateDefinition!=null?candidateDefinition.CoolAltitudeRadii:14;
            if(this.m_Definition!=null){warm=this.m_Definition.WarmAltitudeRadii;cool=this.m_Definition.CoolAltitudeRadii;}
            this.m_Switch.Step(new SolarSurfaceSwitch.Input(candidate,altitudeRadii,warm,cool,ready,shadingValid,this.m_Director.CompareActive||this.Failure!=null&&candidate==this.FailedBody));

            if(this.m_Switch.TerrainActive&&this.m_Definition==null){
                if(!this.BeginSession(this.m_Switch.Body.Value)){this.m_Switch.Reset();}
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
            foreach(SolarSurfaceDefinition candidate in SolarSurfaceCatalog.All){
                if(camera.CurrentMode!=SolarSystemCameraController.Mode.Free&&camera.Target!=candidate.Body){continue;}
                double radius=this.m_Director.Radius(candidate.Body);
                double altitude=(SolarSystemMath.Difference(camera.Position,this.m_Director.Position(candidate.Body)).Length-radius)/radius;
                if(altitude<altitudeRadii){altitudeRadii=altitude;best=candidate.Body;definition=candidate;}
            }
            return best;
        }

        private bool BeginSession(SolarBody body){
            if(!SolarSurfaceCatalog.TryGet(body,out SolarSurfaceDefinition definition)){return false;}
            if(this.m_TerrainMaterial==null){this.Fail(body,"地形の Material がありません。");return false;}
            try{
                this.m_Definition=definition;this.m_Validated=null;
                this.m_Streaming=SolarSurfaceStreaming.Create(definition);
                this.m_Connector.Connect(this.m_Terrain,this.m_Streaming.Host,definition.HeightLayer,definition.PackMaximumLevel);
                this.m_Tiles=new CellTileCache(definition.TileCacheSlices,definition.AlbedoTileSize);
                this.m_Connector.ConnectTiles(this.m_Streaming.Host,definition.AlbedoLayer,definition.AlbedoMaximumLevel,this.m_Tiles,definition.AlbedoBorder);
                // 高さ = 焼いた階層までの実データ + それより細かい細部(遮断は焼いた階層の 2 quad)+ 波長 1 m 以下の砂。届いていない所は NaN(偽の高さで埋めない)。
                var streamed=new StreamedPlanetHeightProvider(this.m_Connector.Source,definition.HeightMaximumMeters);
                double radius=definition.ReferenceRadiusMeters;
                var detail=new PlanetAmplifiedHeightProvider(streamed,radius,2*definition.QuadArcMeters(definition.PackMaximumLevel),definition.DetailAmplitudeMeters,
                    definition.DetailHurst,definition.MinimumWavelengthMeters,definition.DetailSeed);
                this.m_Heights=new PlanetAmplifiedHeightProvider(detail,radius,definition.RegolithWavelengthMeters,definition.RegolithAmplitudeMeters,
                    definition.RegolithHurst,definition.MinimumWavelengthMeters,definition.RegolithSeed);
                // 天体ごとの値は Material に置く(global にしない: 天体ごとにタイルの配列が違う)。
                this.m_Material=new Material(this.m_TerrainMaterial){name=this.m_TerrainMaterial.name+" ("+body+")"};
                this.m_Material.SetVector(SolarBodyId,new Vector4((int)body,0,definition.ReceivesRefractedLight?1:0,0));
                this.m_Material.SetTexture(TilesId,this.m_Tiles.Texture);
                this.m_Terrain.Material=this.m_Material;
                this.m_Terrain.BuildMillisecondsPerFrame=4f;
                this.m_Terrain.Configure(this.m_Heights,(float)radius,definition.MaximumLevel,definition.TargetPixels);
                this.m_Driver.Attach(this.m_Streaming.Host,this.m_Streaming.FrameBudget);
                this.m_Driver.BackgroundPump=true;
                this.ApplyPose();
                // ここで pool を 1 回だけ確保する(非アクティブの間に全部を設定してから有効にする)。
                this.m_Rig.SetActive(true);
                Debug.Log("[SolarSurface] "+body+": streaming from "+this.m_Streaming.Location);
                return true;
            }catch(Exception error){
                Debug.LogException(error);
                this.EndSession();
                this.Fail(body,error.Message);
                return false;
            }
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
            if(this.m_Rig!=null){this.m_Rig.SetActive(false);}
            if(this.m_Connector!=null){this.m_Connector.Disconnect();}
            // StreamingBehaviour.Attach は前の host を破棄する。
            if(this.m_Driver!=null){this.m_Driver.BackgroundPump=false;this.m_Driver.Attach(null,this.m_Driver.Budget);}
            this.m_Streaming=null;
            this.m_Tiles?.Dispose();this.m_Tiles=null;
            if(this.m_Material!=null){Destroy(this.m_Material);this.m_Material=null;}
            this.m_Heights=null;this.m_Definition=null;this.m_Validated=null;
        }

        // 地形の準備: 高さの pack が定義と一致し、6 面のルートの Cell ができ、描いた Cell がある。
        private bool TerrainReady(){
            if(this.m_Definition==null||this.m_Validated!=true||!this.m_Terrain.isActiveAndEnabled){return false;}
            for(int face=0;face<6;face++){if(!this.m_Terrain.IsReady(PlanetCellKey.Root(face))){return false;}}
            return this.m_Terrain.LastDrawnCells>0;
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
            if(!shrink.HasValue||!SolarSurfaceCatalog.TryGet(shrink.Value,out SolarSurfaceDefinition definition)){return;}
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
            if(renderer!=null&&renderer.enabled!=visible){renderer.enabled=visible;}
            Double3 radii=SolarSystemEphemeris.RadiiMeters(body);
            target.Pose.LocalScale=SolarSystemMath.Vector(radii.X*2*scale,radii.Z*2*scale,radii.Y*2*scale);
            target.Pose.SyncUnityTransform();
        }

        // ---- ISolarSurfaceProbe ----
        public bool CanLand(SolarBody body)=>SolarSurfaceCatalog.TryGet(body,out _);
        public double MeanAlbedo(SolarBody body)=>SolarSurfaceCatalog.TryGet(body,out SolarSurfaceDefinition definition)?definition.MeanAlbedo:0.3;
        public bool Settled{get{
            if(this.m_Definition==null||this.m_Terrain==null||!this.m_Terrain.isActiveAndEnabled){return true;}
            // 要求した Cell の生成待ち（高さ・pool の slot 待ち）が無く、選んだ Cell に未準備のものが無い。
            return this.m_Terrain.LastNotReadyCells==0&&this.m_Terrain.PendingGeneration==0;
        }}
        public bool IsSurfaceBody(SolarBody body)=>this.m_Definition!=null&&this.m_Definition.Body==body&&this.m_Validated==true&&this.m_Switch.TerrainActive;

        public bool TryGroundRadius(SolarBody body,Double3 direction,out double radius){
            if(!SolarSurfaceCatalog.TryGet(body,out SolarSurfaceDefinition definition)){radius=0;return false;}
            radius=definition.ReferenceRadiusMeters+definition.HeightMaximumMeters;
            if(this.m_Heights==null||this.m_Definition!=definition){return false;}
            double length=direction.Length;
            if(!(length>0)){return false;}
            double height=this.m_Heights.SampleHeightMeters(direction.X/length,direction.Y/length,direction.Z/length,0.05);
            if(double.IsNaN(height)||double.IsInfinity(height)){return false;}
            radius=definition.ReferenceRadiusMeters+height;
            return true;
        }
    }
}
