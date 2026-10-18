using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.VFX;
using LogicalPosition3=Omni.Logical.Position3;
using LogicalQuaternion=Omni.Logical.Quaternion;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalTransform=Omni.Logical.Transform;
using LogicalVector3=Omni.Logical.Vector3;

namespace Omni.VirtualObject{
    /// <summary>
    /// Virtual Object を Scene で組み立てる component。段のリスト（画素の閾値と表現）を持ち、毎フレーム、対象の画面上の大きさ（画素）を
    /// 求めて <see cref="VirtualObjectController.Tick"/> を呼ぶ。位置は Logical が正本: 対象とカメラの Logical 位置の差を固定小数点で引いてから double にし、
    /// 大きさは対象の <see cref="Omni.Logical.INavigationBoundsSource"/>（なければ <c>radiusMeters</c>）の外接球から求める。
    /// 段の表現は、Inspector で選べる種類（GameObject の Prefab、VFX 資産、既存の Behaviour）か、コードから <see cref="SetLevels"/> で渡す
    /// （プロシージャルメッシュ・VG の地形など、関数や供給元が要る表現はコードから）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VirtualObjectBehaviour:MonoBehaviour{
        public enum StageKind{
            /// <summary>この段では何も描かない。</summary>
            None,
            /// <summary>Prefab を生成して SetActive する（<see cref="GameObjectRepresentation"/>）。</summary>
            GameObject,
            /// <summary>VFX 資産を再生する（<see cref="VfxRepresentation"/>）。</summary>
            Vfx,
            /// <summary>既存の Behaviour を有効化する（<see cref="ScriptRepresentation"/>）。</summary>
            Script,
        }

        [Serializable]
        public struct Stage{
            /// <summary>この段へ上がる画素の大きさ（段 0 では使わない）。段ごとに昇順。</summary>
            public double enterPixels;
            public StageKind kind;
            public GameObject prefab;
            public VisualEffectAsset vfx;
            public Behaviour script;
            /// <summary>GameObject の段で、描くのをやめたときに破棄するか（false なら非アクティブにして持つ）。</summary>
            public bool destroyOnHide;
        }

        [SerializeField] private Stage[] stages=new Stage[0];
        [SerializeField,Min(1f)] private float hysteresis=1.25f;
        [SerializeField,Min(0f)] private double radiusMeters=1;
        [SerializeField] private Camera viewCamera;
        [SerializeField] private LogicalTransform subject;

        private VirtualObjectController controller;
        private IVirtualRepresentation[] levels;
        private IVirtualRepresentationFrame[] frameLevels;
        private string failure;

        /// <summary>対象の大きさの供給元がないときの外接球の半径（m）。</summary>
        public double RadiusMeters{get=>this.radiusMeters;set=>this.radiusMeters=Math.Max(0,value);}
        public Camera ViewCamera{get=>this.viewCamera;set=>this.viewCamera=value;}
        public LogicalTransform Subject{get=>this.subject;set=>this.subject=value;}
        public Stage[] Stages{get=>this.stages;set{this.ReleaseLevels();this.stages=value??new Stage[0];this.failure=null;}}

        public VirtualObjectController Controller=>this.controller;
        /// <summary>最後に求めた画面上の大きさ（画素）。求められなかったときは 0。</summary>
        public double LastPixels{get;private set;}
        /// <summary>組み立てや大きさの計算に失敗した理由（なければ null）。</summary>
        public string Failure=>this.failure;
        /// <summary>
        /// 最後に測った、カメラから対象への向き（world 軸の単位ベクトル）と物理距離（m）。<see cref="HasView"/> が false なら無効。
        /// Radial の写像は向きを変えない（視点から対象への光線の上で距離だけを写す）ので、この向きは対数描画でも標準描画でも画面の位置を決める
        /// （デバッグの表示用。大きな値は float にできず、向きが求められないことがある）。
        /// </summary>
        public Vector3 LastDirection{get;private set;}
        public double LastDistance{get;private set;}
        public bool HasView{get;private set;}

        /// <summary>
        /// 表現をコードから渡す（Inspector の段を使わない）。段の数は <c>selector.LevelCount</c> と同じ。frame の世話が要る表現
        /// （<see cref="IVirtualRepresentationFrame"/>）は、毎フレーム Tick の後に呼ぶ。
        /// </summary>
        public void SetLevels(VirtualObjectSelector selector,IVirtualRepresentation[] representations){
            this.ReleaseLevels();
            this.controller=new VirtualObjectController(selector,representations);
            this.levels=(IVirtualRepresentation[])representations.Clone();
            this.CollectFrameLevels();
            this.failure=null;
        }

        private void CollectFrameLevels(){
            var list=new List<IVirtualRepresentationFrame>();
            foreach(IVirtualRepresentation level in this.levels){
                if(level is IVirtualRepresentationFrame frame){list.Add(frame);}
            }
            this.frameLevels=list.ToArray();
        }

        private bool BuildFromStages(){
            if(this.stages==null||this.stages.Length==0){this.failure="段が空です。";return false;}
            var enter=new double[this.stages.Length-1];
            for(int i=1;i<this.stages.Length;i++){enter[i-1]=this.stages[i].enterPixels;}
            VirtualObjectSelector selector;
            try{
                selector=new VirtualObjectSelector(enter,this.hysteresis);
            }catch(ArgumentException exception){
                this.failure="段の画素の閾値が不正です: "+exception.Message;return false;
            }
            var representations=new IVirtualRepresentation[this.stages.Length];
            for(int i=0;i<this.stages.Length;i++){
                Stage stage=this.stages[i];
                switch(stage.kind){
                    case StageKind.None:
                        representations[i]=null;break;
                    case StageKind.GameObject:
                        if(stage.prefab==null){this.failure="段 "+i+" の Prefab がありません。";return false;}
                        representations[i]=new GameObjectRepresentation(new PrefabInstantiationSource(stage.prefab,this.transform),stage.destroyOnHide?VirtualHideMode.Destroy:VirtualHideMode.Deactivate);
                        break;
                    case StageKind.Vfx:
                        if(stage.vfx==null){this.failure="段 "+i+" の VFX 資産がありません。";return false;}
                        representations[i]=new VfxRepresentation(stage.vfx,this.transform);
                        break;
                    case StageKind.Script:
                        if(stage.script==null){this.failure="段 "+i+" の Behaviour がありません。";return false;}
                        representations[i]=new ScriptRepresentation(stage.script);
                        break;
                }
            }
            this.SetLevels(selector,representations);
            return true;
        }

        private void Update(){
            this.Tick();
        }

        /// <summary>
        /// 1 回ぶんの更新（Update が毎フレーム呼ぶ。EditMode のテストと、手動の更新にも使える）。大きさを測って段を更新できたら true。
        /// 段がまだ組み立てられていなければ、Inspector の段から組み立てる（失敗したら <see cref="Failure"/> に理由を残して false）。
        /// </summary>
        public bool Tick(){
            if(this.controller==null){
                if(this.failure!=null||!this.BuildFromStages()){return false;}
            }
            if(!this.TryMeasurePixels(out double pixels)){
                return false;
            }
            this.LastPixels=pixels;
            this.controller.Tick(pixels);
            foreach(IVirtualRepresentationFrame frame in this.frameLevels){frame.OnFrame();}
            return true;
        }

        private static readonly List<VirtualObjectBehaviour> ActiveList=new List<VirtualObjectBehaviour>();

        /// <summary>
        /// 有効な VirtualObjectBehaviour の一覧（デバッグの可視化用）。DontSaveInEditor の階層の物は FindObjectsByType で見つからないので、自分で登録する。
        /// </summary>
        public static IReadOnlyList<VirtualObjectBehaviour> Active=>ActiveList;

        private void OnEnable(){
            if(!ActiveList.Contains(this)){ActiveList.Add(this);}
        }

        private void OnDisable(){
            ActiveList.Remove(this);
            this.controller?.ReleaseAll();
        }

        private void OnDestroy(){
            this.ReleaseLevels();
        }

        private void ReleaseLevels(){
            this.controller?.ReleaseAll();
            if(this.levels==null){return;}
            foreach(IVirtualRepresentation level in this.levels){
                switch(level){
                    case GameObjectRepresentation g:g.Release();break;
                    case VfxRepresentation v:v.Release();break;
                    case ProceduralMeshRepresentation p:p.Release();break;
                }
            }
            this.levels=null;this.frameLevels=null;this.controller=null;
        }

        private bool TryMeasurePixels(out double pixels){
            pixels=0;
            Camera camera=this.viewCamera!=null?this.viewCamera:Camera.main;
            if(camera==null){this.failure="カメラがありません。";return false;}
            LogicalTransform subjectTransform=this.subject!=null?this.subject:this.GetComponent<LogicalTransform>();
            if(!TryWorldPosition(subjectTransform,this.transform,out LogicalPosition3 subjectPosition,out double scale)||
                !TryWorldPosition(camera.GetComponent<LogicalTransform>(),camera.transform,out LogicalPosition3 cameraPosition,out double _)){
                this.failure="対象またはカメラの Logical 位置を求められません。";return false;
            }
            if(!TryDistance(in subjectPosition,in cameraPosition,out double distance)){
                this.failure="対象とカメラの距離を求められません。";return false;
            }
            this.LastDistance=distance;
            this.HasView=false;
            if(LogicalPosition3.TryDifference(in subjectPosition,in cameraPosition,out LogicalVector3 toSubject)&&toSubject.TryToFloat3(out Unity.Mathematics.float3 relative)){
                float length=Unity.Mathematics.math.length(relative);
                if(length>0f&&!float.IsInfinity(length)&&!float.IsNaN(length)){
                    Unity.Mathematics.float3 unit=relative/length;
                    this.LastDirection=new Vector3(unit.x,unit.y,unit.z);this.HasView=true;
                }
            }
            double radius=this.radiusMeters;
            var bounds=this.GetComponent<Omni.Logical.INavigationBoundsSource>();
            if(bounds!=null&&bounds.TryGetNavigationLocalBounds(out Bounds local)){radius=local.extents.magnitude*scale;}
            pixels=VirtualObjectSelector.ProjectedPixels(radius,distance,camera.fieldOfView*Mathf.Deg2Rad,camera.pixelHeight);
            this.failure=null;
            return true;
        }

        private static bool TryWorldPosition(LogicalTransform logical,Transform unity,out LogicalPosition3 position,out double scale){
            scale=1;
            if(logical!=null){
                if(!logical.TryGetWorld(out position,out LogicalQuaternion _,out LogicalScalar worldScale)){return false;}
                return worldScale.TryToDouble(out scale);
            }
            Vector3 p=unity.position;
            return LogicalPosition3.TryFromFloat3(new Unity.Mathematics.float3(p.x,p.y,p.z),out position);
        }

        /// <summary>2 つの Logical 位置の距離（m、double）。差は固定小数点で引く。</summary>
        public static bool TryDistance(in LogicalPosition3 a,in LogicalPosition3 b,out double meters){
            meters=0;
            if(!LogicalPosition3.TryDifference(in a,in b,out LogicalVector3 difference)){return false;}
            if(!LogicalVector3.TryLength(in difference,out LogicalScalar length)){return false;}
            return length.TryToDouble(out meters);
        }
    }
}
