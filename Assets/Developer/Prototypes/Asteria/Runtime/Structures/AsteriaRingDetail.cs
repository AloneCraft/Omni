using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.VirtualObject;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// リング 1 区画の詳細（<see cref="AsteriaRingDetailModel"/> の部材）を、Virtual Object の表現（段 1）として BRG へ出し入れする。
    /// Prepare でメッシュを作り（1 回の呼出しで 1 つ）、Show で登録、Hide で外す（GameObject の破棄は <paramref name="retire"/> に任せる）。
    /// </summary>
    public sealed class AsteriaRingTileDetail:IVirtualRepresentation{
        private readonly string name;
        private readonly Transform parent;
        private readonly AsteriaRingPiece frame;
        private readonly Material material;
        private readonly double width,thickness,bay,centerX;
        private readonly int chords;
        private readonly Action<GameObject> retire;
        private readonly Func<Mesh> meshFactory;
        private Mesh mesh;
        private GameObject owner;
        private MeshRenderer renderer;
        private RadialBatchInstanceHandle handle;

        /// <param name="meshFactory">null なら AsteriaRingDetailModel の部材のメッシュ。キットの区画は、キットのメッシュを区画の大きさへ拡大するメッシュを返す。</param>
        public AsteriaRingTileDetail(string name,Transform parent,AsteriaRingPiece frame,Material material,AsteriaRing ring,double bay,double centerX,int chords,Action<GameObject> retire,Func<Mesh> meshFactory=null){
            this.name=name;this.parent=parent;this.frame=frame;this.material=material;
            this.width=ring.Width;this.thickness=ring.Thickness;this.bay=bay;this.centerX=centerX;this.chords=chords;this.retire=retire;this.meshFactory=meshFactory;
        }

        public bool IsReady=>this.mesh!=null;
        public bool IsShown=>this.owner!=null&&this.handle.IsValid;
        public int TriangleCount=>this.mesh!=null?(int)(this.mesh.GetIndexCount(0)/3):0;
        public long ByteCount=>this.mesh!=null?(long)this.mesh.vertexCount*(12+12+8+8+16)+(long)this.mesh.GetIndexCount(0)*4:0;
        /// <summary>区画の中心の位置（惑星の中心からの天体座標、m）。</summary>
        public Vector3d Center=>new(this.frame.X,this.frame.Y,this.frame.Z);
        /// <summary>区画の枠（位置と局所の軸。天体座標）。</summary>
        public AsteriaRingPiece Frame=>this.frame;

        /// <summary>最後にメッシュを作るのにかかった時間（ミリ秒、診断用）。</summary>
        public double LastBuildMilliseconds{get;private set;}

        public void Prepare(){
            if(this.mesh!=null){return;}
            var watch=System.Diagnostics.Stopwatch.StartNew();
            this.mesh=this.meshFactory!=null?this.meshFactory():AsteriaRingDetailModel.Build(this.name,this.width,this.thickness,this.bay,this.centerX,this.chords);
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        public void Show(){
            if(this.IsShown){return;}
            if(this.mesh==null){throw new InvalidOperationException("区画の詳細のメッシュを作っていません: "+this.name);}
            var go=new GameObject(this.name){hideFlags=HideFlags.DontSave};
            // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
            var pose=go.AddComponent<L.Transform>();
            go.transform.SetParent(this.parent,false);
            pose.LocalPosition=AsteriaMath.Vector(this.frame.X,this.frame.Y,this.frame.Z);
            var forward=new Vector3((float)this.frame.RadialX,(float)this.frame.RadialY,(float)this.frame.RadialZ);
            var up=new Vector3((float)this.frame.NormalX,(float)this.frame.NormalY,(float)this.frame.NormalZ);
            pose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(forward,up));
            pose.SyncUnityTransform();
            go.AddComponent<MeshFilter>().sharedMesh=this.mesh;
            var meshRenderer=go.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial=this.material;
            meshRenderer.shadowCastingMode=ShadowCastingMode.Off;
            meshRenderer.receiveShadows=false;
            this.handle=RadialBatchRendererRegistry.Register(meshRenderer);
            this.owner=go;
            this.renderer=meshRenderer;
        }

        public void Hide(){
            if(this.owner==null){return;}
            if(this.handle.IsValid){RadialBatchRendererRegistry.Unregister(this.handle);}
            if(this.renderer!=null){this.renderer.enabled=false;}
            this.retire?.Invoke(this.owner);
            this.owner=null;
            this.renderer=null;
            this.handle=default;
        }

        /// <summary>メッシュを捨てる（Hide 済みのとき）。</summary>
        public void Release(){
            this.Hide();
            if(this.mesh!=null){UnityEngine.Object.Destroy(this.mesh);this.mesh=null;}
        }

        /// <summary>倍精度の 3 成分。</summary>
        public readonly struct Vector3d{
            public readonly double X,Y,Z;
            public Vector3d(double x,double y,double z){this.X=x;this.Y=y;this.Z=z;}
        }
    }

    /// <summary>
    /// 軌道リングの詳細の試験（Virtual Object 層の最初の適用。DevelopmentDocs/Plans/AsteriaVirtualObject.md「リングの詳細」）。
    /// リング A の 1° 区間のうち、中心の隣り合う 3 区画だけを実物化する。区画ごとに <see cref="VirtualObjectController"/> を持ち、
    /// 区画の長さ（節の間隔）が画面で <see cref="EnterPixels"/> 画素以上になったら詳細へ上がる（VG の ScreenError と同じ尺度）。
    /// 基材（1° 区間の中実の角柱）はそのまま描き続け、詳細はその表面に足す（上がる・下がるで基材は変わらない）。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaRingDetail:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>試験の区画: リング A（寸法表の最初）の、1° 区間 120（中心の角度 120.5°）の中心の両隣と中心。</summary>
        public const int TrialRing=0,TrialSegment=120;
        public static readonly int[] TrialBays={-1,0,1};
        /// <summary>区画の長さが何画素になったら詳細へ上がるか（0.5 画素の弦材の幅が見えてくる大きさ）。</summary>
        public const double EnterPixels=24;
        /// <summary>キットの区画（Blender 製のトラスの 1 区画を実物の大きさへ拡大したもの。弦材・節・斜材・側面の柱・板）へ上がる大きさ（画素）。詳細の 3 分の 1 の大きさ（3 倍遠く）から、粗いトラスの立体が見える。</summary>
        public const double KitEnterPixels=8;
        /// <summary>キットの区画の辺の最大の長さ（m）。Radial の対数圧縮は頂点ごとなので、長い辺は途中で形がずれる。この段は 125〜370 km 先（辺 1 km は 3〜8 画素）から見るので、詳細の弦材（400 m）より粗い。400 m だと 1 区画 約 41,000 三角形で、詳細（約 7,000）より重かった。</summary>
        public const float KitMaxEdge=1000f;
        private const int DeferredDestructionFrames=30;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material[] m_RingMaterials=Array.Empty<Material>();
        [SerializeField]private L.Transform m_Viewer;
        // キットの区画（DevelopmentDocs/Plans/AsteriaBlenderKit.md「統合」）。ビルドでは preloaded のティアの採用結果（AsteriaKitCatalog.Current）が優先される。
        [SerializeField]private AsteriaKitCatalog m_KitCatalog;

        private sealed class Tile{
            public AsteriaRingTileDetail Detail;
            public AsteriaRingTileDetail Kit;
            public VirtualObjectController Controller;
        }

        private readonly List<Tile> m_Tiles=new();
        private readonly Queue<(int Frame,GameObject Owner)> m_Deferred=new();
        private Camera m_ViewerCamera;
        private double m_Bay;

        /// <summary>false にすると、全ての区画が基材だけの段 0 へ戻る（A/B の比較用）。</summary>
        public bool DetailEnabled{get;set;}=true;
        /// <summary>false にすると、キットの区画の段を飛ばす（基材 → 詳細の 2 段へ戻る。A/B の比較用）。切り替えると段の梯子を作り直す。</summary>
        public bool KitEnabled{
            get=>this.m_KitEnabled;
            set{
                if(this.m_KitEnabled==value){return;}
                this.m_KitEnabled=value;
                foreach(Tile tile in this.m_Tiles){tile.Controller.ReleaseAll();tile.Controller=this.MakeController(tile);}
            }
        }
        private bool m_KitEnabled=true;

        /// <summary>段 0 基材だけ → 段 1 キットの区画（粗いトラスの立体）→ 段 2 詳細（弦材・梁・斜材・標識灯）。段 1 と 2 は同じ区画の別の表現で、同時には描かない。キットが無い・切ってあるときは 2 段。</summary>
        private VirtualObjectController MakeController(Tile tile){
            if(tile.Kit!=null&&this.m_KitEnabled){
                return new VirtualObjectController(new VirtualObjectSelector(new[]{KitEnterPixels,EnterPixels},1.25),new IVirtualRepresentation[]{null,tile.Kit,tile.Detail});
            }
            return new VirtualObjectController(new VirtualObjectSelector(new[]{EnterPixels},1.25),new IVirtualRepresentation[]{null,tile.Detail});
        }
        /// <summary>キットの区画が使えるか（カタログに RingBay のメッシュがある）。</summary>
        public bool KitAvailable{get;private set;}
        /// <summary>キットの区画を描いている区画の数と三角形の合計（診断用）。</summary>
        public int KitShownCount{get{int n=0;foreach(Tile t in this.m_Tiles){if(t.Kit!=null&&t.Kit.IsShown){n++;}}return n;}}
        public int KitTriangleCount{get{int n=0;foreach(Tile t in this.m_Tiles){if(t.Kit!=null&&t.Kit.IsShown){n+=t.Kit.TriangleCount;}}return n;}}
        /// <summary>採用しているカタログのティア（無ければ null）。</summary>
        public string KitTier=>this.m_Catalog?.Tier;
        private AsteriaKitCatalog m_Catalog;
        /// <summary>試験の区画の数。</summary>
        public int TileCount=>this.m_Tiles.Count;
        /// <summary>詳細を描いている区画の数。</summary>
        public int ShownCount{get{int n=0;foreach(Tile t in this.m_Tiles){if(t.Detail.IsShown){n++;}}return n;}}
        /// <summary>詳細が描いている三角形の合計。</summary>
        public int TriangleCount{get{int n=0;foreach(Tile t in this.m_Tiles){if(t.Detail.IsShown){n+=t.Detail.TriangleCount;}}return n;}}
        /// <summary>区画のメッシュを作るのにかかった時間の最大（ミリ秒、診断用）。</summary>
        public double LastBuildMilliseconds{get{double m=0;foreach(Tile t in this.m_Tiles){m=Math.Max(m,t.Detail.LastBuildMilliseconds);}return m;}}
        /// <summary>全区画の資源の合計（バイト）。</summary>
        public long ResidentBytes{get{long n=0;foreach(Tile t in this.m_Tiles){n+=t.Controller.ResidentBytes;}return n;}}
        /// <summary>直近の Tick の、いちばん近い区画の画面上の大きさ（区画の長さ、画素）。</summary>
        public double NearestPixels{get;private set;}

        private const int FrameWindow=600;
        private readonly float[] m_FrameMilliseconds=new float[FrameWindow];
        private int m_FrameCount;

        /// <summary>直近 600 フレームの時間（ms。アプリ全体のフレーム。詳細の有効・無効の A/B を同じ視点で比べる診断用）。窓が空なら count = 0。</summary>
        public (int Count,double Mean,double P95,double P99,double Max) FrameStatistics(){
            int count=Math.Min(this.m_FrameCount,FrameWindow);
            if(count==0){return (0,0,0,0,0);}
            var copy=new float[count];
            Array.Copy(this.m_FrameMilliseconds,copy,count);
            Array.Sort(copy);
            double sum=0;
            foreach(float v in copy){sum+=v;}
            double Percentile(double q)=>copy[Math.Min(count-1,(int)(q*count))];
            return (count,sum/count,Percentile(0.95),Percentile(0.99),copy[count-1]);
        }

        /// <summary>フレーム時間の窓を空にする（視点や有効・無効を替えたあと、新しい状態だけを測るため）。</summary>
        public void ResetFrameStatistics(){this.m_FrameCount=0;}

        /// <summary>区画 index の枠（Start の後）。</summary>
        public bool TryGetTileFrame(int index,out AsteriaRingPiece frame){
            if(index<0||index>=this.m_Tiles.Count){frame=default;return false;}
            frame=this.m_Tiles[index].Detail.Frame;
            return true;
        }

        /// <summary>区画 index の詳細が描かれているか。</summary>
        public bool IsTileShown(int index)=>index>=0&&index<this.m_Tiles.Count&&this.m_Tiles[index].Detail.IsShown;

        public void Configure(AsteriaShading shading,Material[] ringMaterials,L.Transform viewer,AsteriaKitCatalog kitCatalog=null){
            this.m_Shading=shading;
            this.m_RingMaterials=ringMaterials??Array.Empty<Material>();
            this.m_Viewer=viewer;
            this.m_KitCatalog=kitCatalog;
        }

        public void CollectBatchMaterialDependencies(List<Material> destination){
            foreach(Material material in this.m_RingMaterials){if(material!=null&&!destination.Contains(material)){destination.Add(material);}}
            if(this.m_KitCatalog!=null&&this.m_KitCatalog.Material!=null&&!destination.Contains(this.m_KitCatalog.Material)){destination.Add(this.m_KitCatalog.Material);}
            AsteriaKitCatalog current=AsteriaKitCatalog.Current;
            if(current!=null&&current.Material!=null&&!destination.Contains(current.Material)){destination.Add(current.Material);}
        }

        private void Start(){
            if(this.m_Shading==null||this.m_Viewer==null){
                Debug.LogError("[Asteria] リングの詳細の参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            var model=new AsteriaRingModel(this.m_Shading.World);
            if(TrialRing>=model.Rings.Length||TrialRing>=this.m_RingMaterials.Length){
                Debug.LogError("[Asteria] リングの詳細の試験のリングがありません。");
                this.enabled=false;
                return;
            }
            AsteriaRing ring=model.Rings[TrialRing];
            this.m_Bay=model.BayFor(ring);
            this.m_ViewerCamera=this.m_Viewer.GetComponent<Camera>();
            this.m_Catalog=AsteriaKitCatalog.Current!=null?AsteriaKitCatalog.Current:this.m_KitCatalog;
            AsteriaKitCatalog.Variant kitVariant=null;
            AsteriaKitCatalog.TypeEntry kitType=this.m_Catalog?.Find("RingBay");
            if(kitType!=null&&kitType.Variants.Count>0&&this.m_Catalog.Material!=null){kitVariant=kitType.Variants[0];}
            Mesh kitSource=AsteriaKitCatalog.PickLod(kitVariant,1);
            this.KitAvailable=kitSource!=null&&kitVariant.RefSize.x>0;
            foreach(int bayIndex in TrialBays){
                double centerX=AsteriaRingDetailModel.CenterX(this.m_Bay,bayIndex);
                double angle=AsteriaRingDetailModel.AngleDeg(ring.Radius,TrialSegment,centerX);
                string name="AsteriaRingDetail"+ring.Id+TrialSegment.ToString("000")+(bayIndex<0?"m":"p")+Math.Abs(bayIndex);
                AsteriaRingPiece frame=ring.Frame(name,angle,ring.Radius);
                var detail=new AsteriaRingTileDetail(name,this.transform,frame,this.m_RingMaterials[TrialRing],ring,this.m_Bay,centerX,model.Chords,go=>this.m_Deferred.Enqueue((Time.frameCount+DeferredDestructionFrames,go)));
                AsteriaRingTileDetail kit=null;
                if(this.KitAvailable){
                    Vector3 scale=AsteriaKitInstance.ScaleFor(new Vector3((float)this.m_Bay,(float)ring.Thickness,(float)ring.Width),kitVariant.RefSize);
                    Mesh source=kitSource;
                    string kitName=name+"Kit";
                    kit=new AsteriaRingTileDetail(kitName,this.transform,frame,this.m_Catalog.Material,ring,this.m_Bay,centerX,model.Chords,go=>this.m_Deferred.Enqueue((Time.frameCount+DeferredDestructionFrames,go)),
                        ()=>AsteriaKitInstance.Scaled(source,scale,KitMaxEdge,kitName));
                }
                var tile=new Tile{Detail=detail,Kit=kit};
                tile.Controller=this.MakeController(tile);
                this.m_Tiles.Add(tile);
            }
        }

        private void Update(){
            this.m_FrameMilliseconds[this.m_FrameCount%FrameWindow]=Time.unscaledDeltaTime*1000f;
            this.m_FrameCount++;
            while(this.m_Deferred.Count>0&&this.m_Deferred.Peek().Frame<=Time.frameCount){
                GameObject owner=this.m_Deferred.Dequeue().Owner;
                if(owner!=null){Destroy(owner);}
            }
            Camera camera=this.m_ViewerCamera;
            if(camera==null||!AsteriaMath.TryGetWorldPosition(this.m_Viewer.transform,out L.Position3 eye)||
               !AsteriaMath.TryGetWorldPosition(this.transform,out L.Position3 origin)||
               !AsteriaMath.TryDifference(eye,origin,out double ex,out double ey,out double ez)){return;}
            double height=AsteriaViewScale.ScreenHeight(camera);
            float scale=VirtualObjectSelector.ProjectionScale(camera.fieldOfView*Mathf.Deg2Rad,(float)(height>0?height:1080));
            double nearest=0;
            foreach(Tile tile in this.m_Tiles){
                AsteriaRingTileDetail.Vector3d c=tile.Detail.Center;
                double dx=ex-c.X,dy=ey-c.Y,dz=ez-c.Z;
                double distance=Math.Sqrt(dx*dx+dy*dy+dz*dz);
                double pixels=distance>0?VirtualObjectSelector.LinearScreenSize((float)this.m_Bay,(float)distance,scale):0;
                if(pixels>nearest){nearest=pixels;}
                tile.Controller.Tick(this.DetailEnabled?pixels:0);
            }
            this.NearestPixels=nearest;
        }

        private void OnDestroy(){
            foreach(Tile tile in this.m_Tiles){tile.Controller.ReleaseAll();tile.Detail.Release();tile.Kit?.Release();}
            this.m_Tiles.Clear();
            while(this.m_Deferred.Count>0){
                GameObject owner=this.m_Deferred.Dequeue().Owner;
                if(owner!=null){Destroy(owner);}
            }
        }
    }
}
