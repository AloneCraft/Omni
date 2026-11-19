using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.VFX;
using Omni.VirtualObject;
using VirtualGeometry.World;
using LogicalTransform=Omni.Logical.Transform;
using RadialCamera=Omni.RadialCamera;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// VirtualObjectLadder（VO 層の検証 Scene）。7 つのステーションを並べ、それぞれ <see cref="VirtualObjectBehaviour"/> が画面上の大きさ（画素）から段を選ぶ様子を、画面と数値（HUD の表）で見る。
    /// カメラは見たいステーションの手前 D m から +Z へ向く（近づく・遠ざかる・往復）。段は 4 つで、段 1 青・段 2 紫・段 3 橙（<see cref="VirtualObjectLadderLayout"/>）。
    /// ステーション: GameObject（遅れて生成）、VFX、ProceduralMesh（何フレームもかけて作る）、Script（開始と終了の回数）、VgCell（VG の地形の Cell の準備待ち。
    /// 描くのは VG 自身で、VO の Show / Hide は描画を切り替えない）、Fail Closed（Show を失敗させられる）、ヒステリシス（画素を境の前後で揺らす）。
    /// この component は camera（Logical.Transform・RadialCamera・PrecisionHud を持つ）に付ける。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VirtualObjectLadderDemo:MonoBehaviour{
        public const int SlowDelayFrames=90;
        public const double ApproachFactor=1.25;
        public const double HysteresisAmplitude=0.15;
        public const double AutoSecondsPerWay=20;
        public const int ProceduralTrianglesPerPrepare=256;

        [SerializeField] private Material flatTemplate;
        [SerializeField] private Mesh sphereMesh;
        [SerializeField] private VisualEffectAsset vfxAsset;
        [SerializeField] private PlanarTerrainSource vgPlate;
        [SerializeField] private PrecisionHud hud;

        /// <summary>1 つのステーションの状態（HUD の 1 行と、確認の記録）。</summary>
        public sealed class Station{
            public int Index;
            public string Name;
            public LadderStationKind Kind;
            public GameObject Root;
            public VirtualObjectBehaviour Vo;
            public IVirtualRepresentation[] Reps;
            public bool Enabled;
            public string DisabledReason;
            public int IdealFlips;
            public int LastIdeal=-1;
            public FlakyRepresentation Flaky;
            public LadderScriptToggle[] Toggles;
            public ProceduralMeshRepresentation[] Procedurals;
        }

        private readonly List<Station> stations=new List<Station>();
        private Camera viewCamera;
        private LogicalTransform cameraLogical;
        private int focus=3;
        private double distance=60;
        private bool autoRun;
        private double autoPhase;
        private bool slowPrepare;
        private bool wide=true;
        private bool initialized;
        private string failure;
        private float hudTime;

        public IReadOnlyList<Station> Stations=>this.stations;
        public int Focus=>this.focus;
        public double Distance=>this.distance;
        public bool AutoRun=>this.autoRun;
        public bool SlowPrepare=>this.slowPrepare;
        public bool IsInitialized=>this.initialized;
        public string Failure=>this.failure;
        public double FovDegrees=>this.viewCamera!=null?this.viewCamera.fieldOfView:VirtualObjectLadderLayout.DefaultFovDegrees;
        public PrecisionHud Hud=>this.hud;
        public Camera ViewCamera=>this.viewCamera;
        public Material FlatTemplate{get=>this.flatTemplate;set=>this.flatTemplate=value;}
        public Mesh SphereMesh{get=>this.sphereMesh;set=>this.sphereMesh=value;}
        public VisualEffectAsset VfxAsset{get=>this.vfxAsset;set=>this.vfxAsset=value;}
        public PlanarTerrainSource VgPlate{get=>this.vgPlate;set=>this.vgPlate=value;}
        public PrecisionHud HudComponent{get=>this.hud;set=>this.hud=value;}

        private void Start(){
            this.Initialize();
        }

        private void Update(){
            if(!this.initialized&&!this.Initialize()){return;}
            if(this.autoRun){this.StepAuto(Time.deltaTime);}
            this.Apply();
            this.hudTime-=Time.deltaTime;
            if(this.hudTime<=0f){
                this.hudTime=0.1f;
                this.RefreshHud();
            }
        }

        /// <summary>ステーションを作り、HUD を組み立てる。</summary>
        public bool Initialize(){
            this.initialized=false;this.failure=null;
            this.viewCamera=this.GetComponent<Camera>();
            this.cameraLogical=this.GetComponent<LogicalTransform>();
            if(this.viewCamera==null||this.cameraLogical==null||this.flatTemplate==null||this.sphereMesh==null){
                this.failure="Camera・Logical.Transform・材質の雛形・球のメッシュが必要です。";return false;
            }
            this.DestroyStations();
            for(int i=0;i<VirtualObjectLadderLayout.StationCount;i++){this.stations.Add(this.BuildStation(i));}
            this.BuildHud();
            this.SetView(3,60);
            this.initialized=true;
            this.Apply();
            return true;
        }

        private void DestroyStations(){
            foreach(Station station in this.stations){
                if(station.Root!=null){
                    if(Application.isPlaying){Destroy(station.Root);}else{DestroyImmediate(station.Root);}
                }
            }
            this.stations.Clear();
        }

        // ---- ステーションの組み立て ----

        private Station BuildStation(int index){
            var station=new Station{Index=index,Name=VirtualObjectLadderLayout.StationNames[index],Kind=(LadderStationKind)index,Enabled=true};
            // 実行時に作る表現（材質も Mesh も保存されない）は、Scene BRG の対象にしない。DontSaveInEditor の階層は BRG の収集から外れ、
            // 保存されていない材質で Play の準備が失敗する（"Scene Material is not a persistent asset"）のを避ける。
            var root=new GameObject("Station "+index+" "+station.Name){hideFlags=HideFlags.DontSaveInEditor};
            root.transform.SetParent(this.transform.parent,false);
            var logical=root.AddComponent<LogicalTransform>();
            DemoLogical.TrySetPosition(logical,VirtualObjectLadderLayout.StationPosition(index));
            logical.LocalRotation=global::Omni.Logical.Quaternion.Identity;
            logical.SyncUnityTransform();
            station.Root=root;
            var vo=root.AddComponent<VirtualObjectBehaviour>();
            vo.RadiusMeters=VirtualObjectLadderLayout.Radius;
            vo.ViewCamera=this.viewCamera;
            vo.Subject=logical;
            station.Vo=vo;
            var reps=new IVirtualRepresentation[VirtualObjectLadderLayout.LevelCount];
            switch(station.Kind){
                case LadderStationKind.GameObject:
                case LadderStationKind.Hysteresis:
                    for(int level=1;level<reps.Length;level++){
                        int captured=level;
                        reps[level]=new GameObjectRepresentation(
                            new DelayedGameObjectSource(()=>this.MakeSphereObject(root.transform,captured),()=>this.slowPrepare&&station.Kind==LadderStationKind.GameObject?SlowDelayFrames:0),
                            station.Kind==LadderStationKind.GameObject?VirtualHideMode.Destroy:VirtualHideMode.Deactivate,triangleCount:this.sphereMesh.triangles.Length/3,byteCount:this.sphereMesh.vertexCount*32L);
                    }
                    break;
                case LadderStationKind.Vfx:
                    if(this.vfxAsset==null){station.Enabled=false;station.DisabledReason="VFX 資産が設定されていません";break;}
                    for(int level=1;level<reps.Length;level++){
                        reps[level]=new VfxRepresentation(this.vfxAsset,root.transform,null,64*1024,"VO VFX "+level);
                    }
                    break;
                case LadderStationKind.ProceduralMesh:{
                    int[] longitudes={8,24,64},latitudes={4,12,32};
                    station.Procedurals=new ProceduralMeshRepresentation[reps.Length];
                    for(int level=1;level<reps.Length;level++){
                        var stepper=new SphereMeshStepper(longitudes[level-1],latitudes[level-1],(float)VirtualObjectLadderLayout.Radius);
                        Material material=this.MakeMaterial(VirtualObjectLadderLayout.LevelColors[level]);
                        var rep=new ProceduralMeshRepresentation(stepper.Step,material,root.transform,ProceduralTrianglesPerPrepare,stepper.TotalTriangles+ProceduralTrianglesPerPrepare,64L*1024*1024,"VO Procedural "+level);
                        station.Procedurals[level]=rep;reps[level]=rep;
                    }
                    break;
                }
                case LadderStationKind.Script:{
                    station.Toggles=new LadderScriptToggle[reps.Length];
                    for(int level=1;level<reps.Length;level++){
                        var holder=new GameObject("Script level "+level);
                        holder.transform.SetParent(root.transform,false);
                        GameObject visual=this.MakeSphereObject(holder.transform,level);
                        visual.SetActive(false);
                        var toggle=holder.AddComponent<LadderScriptToggle>();
                        toggle.Visual=visual;
                        toggle.enabled=false;
                        station.Toggles[level]=toggle;
                        reps[level]=new ScriptRepresentation(toggle);
                    }
                    break;
                }
                case LadderStationKind.VgCell:
                    if(this.vgPlate==null){station.Enabled=false;station.DisabledReason="VG の平面が設定されていません";break;}
                    // 段ごとに必要な Cell の階層の深さを増やす（準備待ちが段の上がりを遅らせる）。描くのは VG 自身。
                    reps[1]=new VgCellRepresentation(this.vgPlate,()=>ChainKeys(1),1f);
                    reps[2]=new VgCellRepresentation(this.vgPlate,()=>ChainKeys(3),2f);
                    reps[3]=new VgCellRepresentation(this.vgPlate,()=>ChainKeys(5),3f);
                    break;
                case LadderStationKind.FailClosed:
                    reps[1]=new GameObjectRepresentation(new DelayedGameObjectSource(()=>this.MakeSphereObject(root.transform,1),()=>0));
                    station.Flaky=new FlakyRepresentation(new GameObjectRepresentation(new DelayedGameObjectSource(()=>this.MakeSphereObject(root.transform,2),()=>0)));
                    reps[2]=station.Flaky;
                    reps[3]=new GameObjectRepresentation(new DelayedGameObjectSource(()=>this.MakeSphereObject(root.transform,3),()=>0));
                    break;
            }
            station.Reps=reps;
            if(station.Enabled){vo.SetLevels(new VirtualObjectSelector(VirtualObjectLadderLayout.EnterPixels,VirtualObjectLadderLayout.Hysteresis),reps);}
            else{vo.enabled=false;}
            return station;
        }

        private static IReadOnlyList<PlanetCellKey> ChainKeys(int depth){
            var keys=new List<PlanetCellKey>(depth);
            PlanetCellKey key=PlanetCellKey.Root(0);
            keys.Add(key);
            for(int i=1;i<depth;i++){key=key.Child(3);keys.Add(key);}
            return keys;
        }

        private Material MakeMaterial(Color32 color){
            var material=new Material(this.flatTemplate){name="Ladder "+color.r+","+color.g+","+color.b};
            material.SetFloat("_FlatColor",1f);
            material.SetColor("_FlatTint",color);
            material.SetColor("_BaseColor",color);
            return material;
        }

        private GameObject MakeSphereObject(Transform parent,int level){
            var sphere=new GameObject("Sphere level "+level);
            sphere.transform.SetParent(parent,false);
            sphere.AddComponent<MeshFilter>().sharedMesh=this.sphereMesh;
            MeshRenderer renderer=sphere.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=this.MakeMaterial(VirtualObjectLadderLayout.LevelColors[level]);
            renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            // CosmicSphere は直径 1 の球（半径 0.5）。外接球の半径 Radius に合わせる。
            sphere.transform.localScale=Vector3.one*(float)(2*VirtualObjectLadderLayout.Radius);
            return sphere;
        }

        // ---- 視点 ----

        /// <summary>ステーション station の手前 distance m へ視点を置く。</summary>
        public void SetView(int station,double distance){
            this.focus=Math.Max(0,Math.Min(VirtualObjectLadderLayout.StationCount-1,station));
            this.distance=Math.Max(VirtualObjectLadderLayout.NearestDistance,Math.Min(VirtualObjectLadderLayout.FarthestDistance,distance));
            this.Apply();
        }

        public void SetFov(double degrees){
            if(this.viewCamera!=null){this.viewCamera.fieldOfView=(float)degrees;}
        }

        public void ToggleFov(){
            this.wide=!this.wide;
            this.SetFov(this.wide?50:30);
        }

        public void Approach(){this.SetView(this.focus,this.distance/ApproachFactor);}
        public void Retreat(){this.SetView(this.focus,this.distance*ApproachFactor);}
        public void NextStation(){this.SetView((this.focus+1)%VirtualObjectLadderLayout.StationCount,this.distance);}
        public void ToggleAuto(){this.autoRun=!this.autoRun;}

        /// <summary>対数描画（RadialCamera が有効）か。false なら標準描画。</summary>
        public bool RadialActive{get{RadialCamera radial=this.GetComponent<RadialCamera>();return radial!=null&&radial.enabled;}}

        /// <summary>
        /// 対数描画と標準描画を切り替える（Omni の RadialCameraToggle と同じく RadialCamera の有効／無効）。VO は描画方式を知らないので何もしない。
        /// VG の床は、Radial の配置（OmniPlanetPlacement。Radial の視点情報が要る）を付けたまま標準描画にすると描かれないので、
        /// 標準描画では配置を外して（Unity の world 空間の既定の配置になる）、床の source を入れ直す。
        /// </summary>
        public bool SetRadial(bool on){
            RadialCamera radial=this.GetComponent<RadialCamera>();
            if(radial==null){return false;}
            radial.enabled=on;
            if(this.vgPlate!=null){
                OmniPlanetPlacement placement=this.vgPlate.GetComponent<OmniPlanetPlacement>();
                if(placement!=null){placement.enabled=on;}
                this.vgPlate.enabled=false;this.vgPlate.enabled=true;
            }
            return true;
        }

        public void ToggleRadial(){this.SetRadial(!this.RadialActive);}

        /// <summary>VO 置換の枠とラベル（<see cref="VirtualObjectDebugOverlay"/>。開発ビルドと Editor だけ）。</summary>
        public bool OverlayShown{get{
#if UNITY_EDITOR || UNITY_INCLUDE_INSTRUMENTATION
            return this.overlay!=null&&this.overlay.Show;
#else
            return false;
#endif
        }}

        public void ToggleOverlay(){
#if UNITY_EDITOR || UNITY_INCLUDE_INSTRUMENTATION
            if(this.overlay==null){this.overlay=this.GetComponent<VirtualObjectDebugOverlay>();if(this.overlay==null){this.overlay=this.gameObject.AddComponent<VirtualObjectDebugOverlay>();}}
            this.overlay.ViewCamera=this.viewCamera;
            this.overlay.Show=!this.overlay.Show;
#endif
        }

#if UNITY_EDITOR || UNITY_INCLUDE_INSTRUMENTATION
        private VirtualObjectDebugOverlay overlay;
        public VirtualObjectDebugOverlay Overlay=>this.overlay;
#endif

        public void ToggleSlowPrepare(){this.slowPrepare=!this.slowPrepare;}

        /// <summary>Fail Closed のステーションの段 2 の Show を失敗させる／戻す。</summary>
        public void ToggleFailure(){
            Station station=this.stations.Count>5?this.stations[5]:null;
            if(station?.Flaky!=null){station.Flaky.FailShow=!station.Flaky.FailShow;}
        }

        public bool FailureActive=>this.stations.Count>5&&this.stations[5].Flaky!=null&&this.stations[5].Flaky.FailShow;

        // 遠い側から近い側へ、log 空間で往復する。
        private void StepAuto(float dt){
            this.autoPhase+=dt/AutoSecondsPerWay;
            double t=this.autoPhase%2;if(t>1){t=2-t;}
            double near=VirtualObjectLadderLayout.NearestDistance,far=VirtualObjectLadderLayout.FarthestDistance;
            this.distance=far*Math.Pow(near/far,t);
        }

        /// <summary>カメラを Logical に置き、ヒステリシスのステーションの半径を更新する（Update が呼ぶ。EditMode の試験も使える）。</summary>
        public bool Apply(){
            if(this.cameraLogical==null||this.viewCamera==null){return false;}
            double3 position=VirtualObjectLadderLayout.CameraPosition(this.focus,this.distance);
            if(!DemoLogical.TrySetPosition(this.cameraLogical,position)||!DemoLogical.TrySetRotation(this.cameraLogical,UnityEngine.Quaternion.LookRotation(Vector3.forward,Vector3.up))){
                this.failure="視点の位置または向きを Logical にできません。";return false;
            }
            this.cameraLogical.SyncUnityTransform();
            if(this.stations.Count>6){
                Station jitter=this.stations[6];
                // 画素を境（段 1 へ上がる画素）の前後で揺らす。振幅が (ヒステリシス − 1) 未満なので、段は行き来しない。
                double target=VirtualObjectLadderLayout.EnterPixels[0]*(1+HysteresisAmplitude*Math.Sin(Time.timeAsDouble*6));
                double d=math.length(VirtualObjectLadderLayout.StationPosition(6)-position);
                jitter.Vo.RadiusMeters=VirtualObjectLadderLayout.RadiusForPixels(target,d,this.FovDegrees,this.viewCamera.pixelHeight);
            }
            foreach(Station station in this.stations){
                if(!station.Enabled||station.Vo.Controller==null){continue;}
                int ideal=VirtualObjectLadderLayout.IdealLevel(station.Vo.LastPixels);
                if(station.LastIdeal>=0&&ideal!=station.LastIdeal){station.IdealFlips++;}
                station.LastIdeal=ideal;
            }
            return true;
        }

        // ---- 表の値と HUD ----

        public sealed class Row{
            public string Name;
            public bool Enabled;
            public string DisabledReason;
            public double Pixels;
            public int Ideal,Desired,Level;
            public bool DesiredReady;
            public int Transitions;
            public string Failure;
            public int Triangles;
            public long Bytes;
            public int IdealFlips;
        }

        public Row ReadRow(int index){
            Station station=this.stations[index];
            var row=new Row{Name=station.Name,Enabled=station.Enabled,DisabledReason=station.DisabledReason,IdealFlips=station.IdealFlips};
            if(!station.Enabled||station.Vo.Controller==null){return row;}
            VirtualObjectController c=station.Vo.Controller;
            row.Pixels=station.Vo.LastPixels;row.Ideal=VirtualObjectLadderLayout.IdealLevel(row.Pixels);
            row.Desired=c.DesiredLevel;row.Level=c.Level;
            IVirtualRepresentation desired=station.Reps[Math.Max(0,Math.Min(station.Reps.Length-1,row.Desired))];
            row.DesiredReady=desired==null||desired.IsReady;
            row.Transitions=c.Transitions;
            row.Failure=c.LastFailure!=null?c.LastFailure.Message:ProceduralFailure(station);
            row.Triangles=c.ShownTriangleCount;row.Bytes=c.ResidentBytes;
            return row;
        }

        private static string ProceduralFailure(Station station){
            if(station.Procedurals==null){return null;}
            foreach(ProceduralMeshRepresentation p in station.Procedurals){
                if(p!=null&&p.Failure!=null){return p.Failure;}
            }
            return null;
        }

        /// <summary>いま描かれている表現の数（段 1〜3 のうち IsShown のもの）。1 以下が不変条件（同時に 2 つ描かない）。</summary>
        public int ShownCount(int index){
            Station station=this.stations[index];
            int count=0;
            if(station.Reps==null){return 0;}
            foreach(IVirtualRepresentation rep in station.Reps){if(rep!=null&&rep.IsShown){count++;}}
            return count;
        }

        private void BuildHud(){
            if(this.hud==null){this.hud=this.GetComponent<PrecisionHud>();}
            if(this.hud==null){return;}
            string[] names=VirtualObjectLadderLayout.ButtonNames;
            var buttons=new List<KeyValuePair<string,Action>>{
                new KeyValuePair<string,Action>(names[0],this.Approach),
                new KeyValuePair<string,Action>(names[1],this.Retreat),
                new KeyValuePair<string,Action>(names[2],this.ToggleAuto),
                new KeyValuePair<string,Action>(names[3],this.ToggleFailure),
                new KeyValuePair<string,Action>(names[4],this.ToggleSlowPrepare),
                new KeyValuePair<string,Action>(names[5],this.ToggleFov),
                new KeyValuePair<string,Action>(names[6],this.NextStation),
                new KeyValuePair<string,Action>(names[7],this.ToggleRadial),
                new KeyValuePair<string,Action>(names[8],this.ToggleOverlay),
            };
            this.hud.Build("VirtualObject の段（対数描画）",buttons,VirtualObjectLadderLayout.ButtonDescriptions);
        }

        private void RefreshHud(){
            if(this.hud==null||!this.hud.IsBuilt){return;}
            var text=new StringBuilder();
            text.Append("見ている台 ").Append(this.focus).Append(" ").Append(VirtualObjectLadderLayout.StationNames[this.focus]);
            text.Append("   距離 ").Append(this.distance.ToString("0.0",CultureInfo.InvariantCulture)).Append(" m   画角 ").Append(this.FovDegrees.ToString("0",CultureInfo.InvariantCulture)).Append("°");
            text.Append("   描画 ").Append(this.RadialActive?"対数":"標準").Append("  枠 ").Append(this.OverlayShown?"ON":"OFF").Append("   往復 ").Append(this.autoRun?"ON":"OFF").Append("  準備 ").Append(this.slowPrepare?"遅い":"通常").Append("  失敗 ").Append(this.FailureActive?"ON":"OFF").Append('\n');
            text.Append("段の色: <color=#5a82ff>段1 青</color> <color=#e050d0>段2 紫</color> <color=#ff9028>段3 橙</color>  上がる画素 ")
                .Append(string.Join("/",Array.ConvertAll(VirtualObjectLadderLayout.EnterPixels,v=>v.ToString("0",CultureInfo.InvariantCulture)))).Append("（ヒステリシス ×").Append(VirtualObjectLadderLayout.Hysteresis.ToString("0.##",CultureInfo.InvariantCulture)).Append("）\n");
            for(int i=0;i<this.stations.Count;i++){
                Row row=this.ReadRow(i);
                string mark=i==this.focus?"▶":"　";
                if(!row.Enabled){text.Append(mark).Append(row.Name).Append("  <color=#9aa0a8>無効: ").Append(row.DisabledReason).Append("</color>\n");continue;}
                text.Append(mark).Append(VirtualObjectLadderLayout.FormatRow(row.Name,row.Pixels,row.Ideal,row.Desired,row.Level,row.DesiredReady,row.Transitions,row.Failure,row.Triangles,row.Bytes));
                if(this.stations[i].Kind==LadderStationKind.Hysteresis){text.Append("  ヒステリシス無しなら ").Append(row.IdealFlips).Append(" 回");}
                if(this.stations[i].Toggles!=null){
                    int starts=0,stops=0;
                    foreach(LadderScriptToggle t in this.stations[i].Toggles){if(t!=null){starts+=t.Starts;stops+=t.Stops;}}
                    text.Append("  開始").Append(starts).Append(" 終了").Append(stops);
                }
                text.Append('\n');
            }
            if(this.failure!=null){text.Append("<color=#ff8080>").Append(this.failure).Append("</color>");}
            this.hud.SetBody(text.ToString());
        }

        private void OnDestroy(){
            this.DestroyStations();
        }
    }
}
