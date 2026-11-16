using System;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;

namespace Omni.Earth{
    /// <summary>
    /// 地球の地表を、汎用の VG(同じ GameObject の <see cref="VirtualGeometryGeometryRenderer"/>)で描く。
    /// 高さは標高の格子(正距円筒、海は 0)を <see cref="PlanetEquirectangularHeightProvider"/> で補間し、格子より短い起伏を足した値
    /// (<see cref="EarthReliefHeightProvider"/>)。一度に読むので、高さのパックは使わない。
    /// 向きは VG と同じ(<see cref="EarthDefinition"/>)。色はシェーダーが方向から画像を引く。
    /// Edit Mode でも用意する。<c>OnDisable</c> と Edit Mode を出るときに片付ける。
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-80)]
    [ExecuteAlways]
    public sealed class EarthSurfaceSetup:MonoBehaviour{
        [SerializeField] private TextAsset baseHeight;
        [SerializeField] private int heightWidth=EarthDefinition.HeightWidth,heightRows=EarthDefinition.HeightRows;
        [SerializeField] private Material material;

        private VirtualGeometryGeometryRenderer geometryRenderer;
        private PlanetMeshGeometrySource source;
        private IThreadSafePlanetHeightProvider heights;
        private bool initializeFailed;
        private double editModeBusyUntil;
        private int editModeProgress=-1;

        /// <summary>地表を描く部品(用意の前は null)。</summary>
        public VirtualGeometryGeometryRenderer GeometryRenderer=>this.geometryRenderer;
        /// <summary>Cell の形の供給元(用意の前は null)。</summary>
        public PlanetMeshGeometrySource Source=>this.source;
        /// <summary>高さの正本(描画と接地が共有する。用意の前は null)。</summary>
        public IThreadSafePlanetHeightProvider Heights=>this.heights;
        public bool Initialized=>this.source!=null;
        /// <summary>用意できなかった理由(なければ null)。</summary>
        public string Failure{get;private set;}

        public void Configure(TextAsset height,int width,int rows,Material terrainMaterial){
            this.baseHeight=height;this.heightWidth=width;this.heightRows=rows;this.material=terrainMaterial;
        }

        private void Awake(){
            if(Application.isPlaying){this.Initialize();}
        }

        // Enter Play Mode の Scene 再読み込みを無効にしていると、Awake が設定の復元より前に走ることがある。Start でも(未初期化なら)用意する。
        private void Start(){
            if(Application.isPlaying){this.Initialize();}
        }

        public void Initialize(){
            if(this.source!=null||this.initializeFailed){return;}
            this.geometryRenderer=this.GetComponent<VirtualGeometryGeometryRenderer>();
            var placement=this.GetComponent<global::VirtualGeometry.Omni.OmniPlanetPlacement>();
            if(this.geometryRenderer==null||placement==null){this.Fail("VirtualGeometryGeometryRenderer と OmniPlanetPlacement が必要です。");return;}
            if(this.baseHeight==null||this.material==null){this.Fail("標高のデータと材質が設定されていません。EarthSceneBuilder を実行してください。");return;}
            float[] values=this.baseHeight.GetData<float>().ToArray();
            if(values.Length!=(long)this.heightWidth*this.heightRows){this.Fail("標高の寸法が合いません: "+values.Length+" != "+this.heightWidth+" x "+this.heightRows);return;}
            try{
                // 標高の格子に、格子より短い波長の起伏を足す(海と海岸は足さない)。
                this.heights=new EarthReliefHeightProvider(new PlanetEquirectangularHeightProvider(values,this.heightWidth,this.heightRows,EarthDefinition.RadiusMeters));
                this.source=new PlanetMeshGeometrySource(this.heights,null,null,placement,(float)EarthDefinition.RadiusMeters,EarthDefinition.MaximumLevel,
                    key=>(float)EarthDefinition.QuadArcMeters(key.Level));
                this.source.MaximumPublicationRegions=EarthDefinition.DrawSlots;
                this.geometryRenderer.Configure(this.source,this.material,EarthDefinition.PoolCapacity,EarthDefinition.TargetPixels,maximumDrawGroups:EarthDefinition.DrawSlots);
            }catch(Exception error){
                this.source=null;this.heights=null;
                this.Fail("地表を用意できません: "+error.Message);
                return;
            }
            this.Failure=null;
        }

        private void Fail(string reason){
            this.Failure=reason;this.initializeFailed=true;
            Debug.LogError("[Earth] "+reason,this);
        }

        private void OnEnable(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
            UnityEditor.EditorApplication.playModeStateChanged+=this.OnPlayModeStateChanged;
            if(!Application.isPlaying){this.Initialize();this.KeepEditModeUpdating(3);}
#endif
        }

        private void OnDisable(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
            // Edit Mode: スクリプトの読み直し・Scene を閉じるときは、GPU の資源を Editor に残さない。
            if(!Application.isPlaying){this.Shutdown();}
#endif
        }

#if UNITY_EDITOR
        // Play へ入るとき Scene を読み直さない設定では OnDisable が呼ばれないので、Edit Mode で用意した物をここで片付ける。
        private void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange change){
            if(change==UnityEditor.PlayModeStateChange.ExitingEditMode&&this!=null){this.Shutdown();}
        }
#endif

        private void Update(){
            if(Application.isPlaying){
                if(this.source==null){this.Initialize();}
                return;
            }
#if UNITY_EDITOR
            // Edit Mode: Cell の組み立てが進んでいる間(と、その後の少しの間)だけ次のフレームを頼む。進まなくなったら頼まない。
            if(this.geometryRenderer==null||this.source==null){return;}
            int progress=this.geometryRenderer.PendingGeneration*7+this.geometryRenderer.DrawnCount*3+this.geometryRenderer.SelectedCount;
            if(progress!=this.editModeProgress){this.editModeProgress=progress;this.KeepEditModeUpdating(2);}
            if(UnityEditor.EditorApplication.timeSinceStartup<this.editModeBusyUntil){UnityEditor.EditorApplication.QueuePlayerLoopUpdate();}
#endif
        }

        private void KeepEditModeUpdating(double seconds){
#if UNITY_EDITOR
            if(Application.isPlaying){return;}
            this.editModeBusyUntil=Math.Max(this.editModeBusyUntil,UnityEditor.EditorApplication.timeSinceStartup+seconds);
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
#endif
        }

        /// <summary>用意した物を片付け、もう一度 <see cref="Initialize"/> できる状態へ戻す。</summary>
        private void Shutdown(){
            if(this.geometryRenderer!=null){this.geometryRenderer.ReleaseGeometry();}
            this.source?.Dispose();
            this.source=null;this.heights=null;this.initializeFailed=false;this.Failure=null;
            this.editModeProgress=-1;this.editModeBusyUntil=0;
        }

        private void OnDestroy(){
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged-=this.OnPlayModeStateChanged;
#endif
            this.Shutdown();
        }
    }
}
