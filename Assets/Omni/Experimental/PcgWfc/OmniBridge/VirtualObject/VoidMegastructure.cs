using System;
using System.Collections.Generic;
using System.Text;
using Omni.VirtualObject;
using PcgWfc;
using PcgWfc.Pcg;
using Unity.Mathematics;
using UnityEngine;
using LogicalPosition3=Omni.Logical.Position3;
using LogicalQuaternion=Omni.Logical.Quaternion;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalTransform=Omni.Logical.Transform;
using LogicalVector3=Omni.Logical.Vector3;

namespace Omni.PcgWfc.VirtualObject{
    /// <summary>
    /// 見本「虚空に浮かぶ入れ子の巨大構造物」。PcgWfc の入れ子の分割(<see cref="SubdivideNode"/>)で箱を作り、区画ごとに VO 1 つとして見せる。
    /// 区画は層(<see cref="Tier"/>)ごとの大きさを持つ。層 t の区画の vo数 k の表現は、区画の箱を extraDivisions[k] 回さらに割った形。
    /// 最後の層以外では、いちばん細かい vo数が「次の層の小さな区画の集まり」(<see cref="RegionSetRepresentation"/>)になる。近い所だけ細かい区画に分かれる。
    /// 区画の位置は Logical が正本(区画の中心を Logical の位置として持ち、メッシュは中心からの差で作る)。
    /// 箱や三角形が上限を超えた区画の表現は、理由を残して作らない(VO はひとつ粗い vo数のまま)。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VoidMegastructure:MonoBehaviour{
        private const uint SubdivideNodeId=1;

        /// <summary>区画の大きさの層。</summary>
        [Serializable]
        public sealed class Tier{
            [Tooltip("区画(VO 1 つ)にする箱の分割数。")]
            [Range(0,20)] public int regionDivision;
            [Tooltip("vo数ごとに、区画の箱をさらに割る回数(vo0 から順に、増えていく値)。最後の層以外では、この後に「次の層の区画の集まり」の vo数が 1 つ付く。")]
            public int[] extraDivisions;
            [Tooltip("vo数を 1 つ上げる画面上の大きさ(画素)。長さは vo数の数 - 1。")]
            public double[] enterPixels;
        }

        [Header("世界の鍵")]
        [SerializeField] private uint version=1;
        [SerializeField] private long seed=20261122;

        [Header("入れ子の分割")]
        [Tooltip("分割数 0 の箱の辺(m)。")]
        [SerializeField,Min(1)] private double cellSize=4096;
        [Tooltip("割る回数の上限。分割数 13 で 4096 m の箱は 0.5 m。")]
        [SerializeField,Range(0,20)] private int maxDivision=13;
        [Tooltip("区画の層。上から順に細かくなる。")]
        [SerializeField] private Tier[] tiers={
            new Tier{regionDivision=3,extraDivisions=new[]{2,4},enterPixels=new double[]{300,1200}},
            new Tier{regionDivision=6,extraDivisions=new[]{4,6,7},enterPixels=new double[]{400,1500}},
        };
        [SerializeField,Min(1f)] private float hysteresis=1.25f;

        [Header("範囲と上限")]
        [Tooltip("原点のまわりに区画を作る範囲(各軸の半分の幅、m)。")]
        [SerializeField,Min(1)] private double viewExtent=4096;
        [SerializeField,Min(1)] private int maxBoxesPerRegion=150_000;
        [SerializeField,Min(1)] private int maxTrianglesPerRegion=1_500_000;
        [SerializeField,Min(2)] private int trianglesPerPrepare=60_000;
        [Tooltip("小さな区画の集まりを準備するとき、1 回に確かめる小さな区画の数。")]
        [SerializeField,Min(1)] private int probesPerPrepare=64;
        [Tooltip("小さな区画の集まりを準備するとき、1 回に形を進める小さな区画の数。")]
        [SerializeField,Min(1)] private int meshesPerPrepare=4;

        [Header("見た目")]
        [SerializeField] private Material material;
        [SerializeField] private Camera viewCamera;

        private GridLayout3D layout;
        private SubdivisionRules rules;
        private TierRuntime[] runtimes;
        private readonly List<Region> regions=new List<Region>();
        private string failure;
        private int reportedFailures;
        private readonly List<Bounds> suppressBounds=new List<Bounds>();

        /// <summary>組み立てに失敗した理由(なければ null)。</summary>
        public string Failure=>failure;
        /// <summary>いま作ってある区画(VO)の数(小さな区画も含む)。</summary>
        public int RegionCount=>regions.Count;
        /// <summary>理由つきで作るのをやめた表現の数。</summary>
        public int FailedRepresentationCount{get;private set;}
        /// <summary>今描いている表現の三角形の合計。</summary>
        public long ShownTriangles{get;private set;}

        /// <summary>
        /// 望まれた vo数をまだ描けていない区画の数(作りかけ)。望まれた表現が理由つきで止まった区画は数えない(それ以上は待っても変わらないため)。
        /// 集まりの準備中で、まだ動かしていない小さな区画は数えない(親が作りかけとして数える)。撮影で、形ができあがるのを待つのに使う。
        /// </summary>
        public int PendingCount{
            get{
                int pending=0;
                foreach(Region region in regions){
                    if(region.Vo==null||!region.Vo.enabled){continue;}
                    VirtualObjectController controller=region.Vo.Controller;
                    if(controller==null){pending++;continue;}
                    if(controller.Level==controller.DesiredLevel){continue;}
                    if(region.LevelFailure(controller.DesiredLevel)!=null){continue;}
                    pending++;
                }
                return pending;
            }
        }

        /// <summary>
        /// 世界の座標の範囲 bounds と重なる最上位の区画を、描かない(別のもの、例えばブロックのチャンクが、その範囲を代わりに描くとき)。
        /// 作る前に呼んでもよい(作るときに当てる)。
        /// </summary>
        public void SuppressRegions(Bounds bounds){
            suppressBounds.Add(bounds);
            ApplySuppression();
        }

        private void ApplySuppression(){
            if(layout.CellSize<=0||suppressBounds.Count==0){return;}
            foreach(Region region in regions){
                if(region.Tier!=0||region.Suppressed){continue;}
                RegionBounds box=layout.Bounds(region.Id);
                var min=new Vector3((float)box.Min.x,(float)box.Min.y,(float)box.Min.z);
                var max=new Vector3((float)box.Max.x,(float)box.Max.y,(float)box.Max.z);
                var regionBox=new Bounds((min+max)*0.5f,max-min);
                foreach(Bounds b in suppressBounds){
                    if(!regionBox.Intersects(b)){continue;}
                    region.Suppressed=true;
                    if(region.Vo!=null){
                        region.Vo.Controller?.ReleaseAll();
                        region.Vo.enabled=false;
                    }
                    break;
                }
            }
        }

        /// <summary>層ごと・vo数ごとの、いま描いている区画の数(診断用)。例: 「t0=420,253,8 t1=30,5,2」。</summary>
        public string ShownSummary(){
            if(runtimes==null){return "-";}
            var counts=new int[runtimes.Length][];
            for(int t=0;t<runtimes.Length;t++){counts[t]=new int[runtimes[t].LevelCount];}
            foreach(Region region in regions){
                if(region.Vo==null||!region.Vo.enabled){continue;}
                VirtualObjectController controller=region.Vo.Controller;
                if(controller!=null&&controller.Level>=0&&controller.Level<counts[region.Tier].Length){counts[region.Tier][controller.Level]++;}
            }
            var text=new StringBuilder();
            for(int t=0;t<counts.Length;t++){
                if(t>0){text.Append(' ');}
                text.Append('t').Append(t).Append('=').Append(string.Join(",",counts[t]));
            }
            return text.ToString();
        }

        public GenerationKey Key=>new GenerationKey(version,unchecked((ulong)seed));
        public Camera ViewCamera{get=>viewCamera;set=>viewCamera=value;}
        public Material Material{get=>material;set=>material=value;}

        private void Start(){
            Build();
        }

        private void OnDestroy(){
            Release();
        }

        private void Update(){
            long triangles=0;int failed=0;
            foreach(Region region in regions){
                foreach(RegionRepresentation mesh in region.Meshes){
                    if(mesh.IsShown){triangles+=mesh.TriangleCount;}
                    if(mesh.Failure!=null){
                        failed++;
                        if(failed>reportedFailures){Debug.LogWarning("[VoidMegastructure] 区画の形を作るのをやめました: "+mesh.Failure,this);}
                    }
                }
                if(region.Set!=null&&region.Set.Failure!=null){
                    failed++;
                    if(failed>reportedFailures){Debug.LogWarning("[VoidMegastructure] 小さな区画の集まりを作るのをやめました: "+region.Set.Failure,this);}
                }
            }
            reportedFailures=Math.Max(reportedFailures,failed);
            FailedRepresentationCount=failed;ShownTriangles=triangles;
        }

        /// <summary>区画を作り直す(前の区画は捨てる)。失敗したら <see cref="Failure"/> に理由を残して false。</summary>
        public bool Build(){
            Release();
            failure=Validate();
            if(failure!=null){Debug.LogError("[VoidMegastructure] "+failure,this);return false;}
            layout=new GridLayout3D(cellSize);
            rules=SubdivisionRules.Megastructure();
            runtimes=new TierRuntime[tiers.Length];
            for(int t=0;t<tiers.Length;t++){
                Tier tier=tiers[t];
                var runtime=new TierRuntime{
                    Probe=new PcgGenerator(new PcgGraph(new SubdivideNode(SubdivideNodeId,layout,rules,maxDivision,0,maxBoxesPerRegion)),PcgExecutionMode.Inline,16),
                    Generators=new PcgGenerator[tier.extraDivisions.Length],
                    HasSet=t<tiers.Length-1,
                };
                for(int k=0;k<runtime.Generators.Length;k++){
                    var node=new SubdivideNode(SubdivideNodeId,layout,rules,maxDivision,tier.extraDivisions[k],maxBoxesPerRegion);
                    runtime.Generators[k]=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline,4096);
                }
                runtimes[t]=runtime;
            }
            int top=tiers[0].regionDivision;
            double size=layout.RegionSize(top);
            long n=(long)Math.Ceiling(viewExtent/size);
            for(long z=-n;z<n;z++){
                for(long y=-n;y<n;y++){
                    for(long x=-n;x<n;x++){
                        RegionId region=layout.Region(top,x,y,z);
                        if(!TryProbe(0,region,out double radius)){
                            if(failure!=null){Debug.LogError("[VoidMegastructure] "+failure,this);return false;}
                            continue;
                        }
                        if(CreateRegion(0,region,radius,true)==null){return false;}
                    }
                }
            }
            ApplySuppression();
            return true;
        }

        private string Validate(){
            if(tiers==null||tiers.Length==0){return "区画の層が 1 つもありません。";}
            for(int t=0;t<tiers.Length;t++){
                Tier tier=tiers[t];
                if(tier==null||tier.extraDivisions==null||tier.extraDivisions.Length==0){return "層 "+t+" に vo数が 1 つもありません。";}
                for(int k=0;k<tier.extraDivisions.Length;k++){
                    if(tier.extraDivisions[k]<0){return "層 "+t+" の vo"+k+" の割る回数が負です。";}
                    if(k>0&&tier.extraDivisions[k]<=tier.extraDivisions[k-1]){return "層 "+t+" の vo数の割る回数は、増えていく値にします(vo"+k+")。";}
                }
                bool hasSet=t<tiers.Length-1;
                int levelCount=tier.extraDivisions.Length+(hasSet?1:0);
                if(tier.enterPixels==null||tier.enterPixels.Length!=levelCount-1){return "層 "+t+" の vo数を上げる画素の数は、vo数の数 - 1("+(levelCount-1)+")にします。";}
                if(tier.regionDivision+tier.extraDivisions[tier.extraDivisions.Length-1]>maxDivision){return "層 "+t+" のいちばん細かい形が、割る回数の上限を超えています。";}
                if(hasSet){
                    int step=tiers[t+1].regionDivision-tier.regionDivision;
                    if(step<1||step>4){return "層 "+(t+1)+" の区画の分割数は、層 "+t+" より 1〜4 大きくします。";}
                }
            }
            if(material==null){return "材料(Material)がありません。";}
            return null;
        }

        /// <summary>区画に箱があるか確かめ、VO の大きさ(外接球の半径、区画の中心から)を求める。</summary>
        private bool TryProbe(int tier,in RegionId region,out double radius){
            radius=0;
            PcgGenerator probe=runtimes[tier].Probe;
            probe.Begin(Key,region,layout.Bounds(region));
            if(probe.Step()!=PcgStatus.Ready){failure="区画 "+region+" の確かめに失敗しました: "+probe.FailureReason;return false;}
            PointSet points=probe.Points;
            if(points.Length==0){return false;}
            double3 center=layout.Center(region);
            for(int i=0;i<points.Length;i++){
                radius=Math.Max(radius,math.length(points.World[i]-center)+math.length((double3)points.Scale[i])*0.5);
            }
            return true;
        }

        /// <summary>
        /// 区画の VO を作る。enabled が false なら VO の更新を止めておく(小さな区画の集まりが Show するまで描かない)。
        /// GameObject は止めない(Logical の値は有効になったときに Unity の Transform から読み直されるため、作った直後から動かしておく)。
        /// </summary>
        private Region CreateRegion(int tier,in RegionId id,double radius,bool enabled){
            double3 center=layout.Center(id);
            var go=new GameObject("t"+tier+" Region "+id);
            go.transform.SetParent(transform,false);
            var logical=go.AddComponent<LogicalTransform>();
            if(!TryLogicalPosition(center,out LogicalPosition3 position)||
               !logical.SetWorld(in position,LogicalQuaternion.Identity,new LogicalVector3(LogicalScalar.One,LogicalScalar.One,LogicalScalar.One))){
                DestroyObject(go);
                failure="区画 "+id+" の Logical の位置を決められません。";
                Debug.LogError("[VoidMegastructure] "+failure,this);
                return null;
            }
            logical.SyncUnityTransform();
            TierRuntime runtime=runtimes[tier];
            var region=new Region{Tier=tier,Id=id,Go=go,Meshes=new RegionRepresentation[runtime.Generators.Length]};
            var levels=new IVirtualRepresentation[runtime.LevelCount];
            for(int k=0;k<runtime.Generators.Length;k++){
                var step=new RegionMeshStep(this,tier,k,id,center);
                var mesh=new ProceduralMeshRepresentation(step.Step,material,go.transform,trianglesPerPrepare,maxTrianglesPerRegion,maxTrianglesPerRegion*40L,"t"+tier+" vo"+k+" "+id);
                region.Meshes[k]=new RegionRepresentation(step,mesh);
                levels[k]=region.Meshes[k];
            }
            if(runtime.HasSet){
                region.Set=new RegionSetRepresentation(this,region);
                levels[levels.Length-1]=region.Set;
            }
            var vo=go.AddComponent<VirtualObjectBehaviour>();
            vo.enabled=enabled;
            vo.RadiusMeters=radius;
            vo.ViewCamera=viewCamera;
            vo.Subject=logical;
            vo.SetLevels(new VirtualObjectSelector((double[])tiers[tier].enterPixels.Clone(),hysteresis),levels);
            region.Vo=vo;
            regions.Add(region);
            return region;
        }

        /// <summary>区画の表現を全部手放し、GameObject を壊す(小さな区画の集まりは、その小さな区画も手放す)。</summary>
        private void ReleaseRegion(Region region){
            region.Vo?.Controller?.ReleaseAll();
            region.Set?.Release();
            // メッシュは GameObject を壊しても残るので、先に表現ごとに捨てる。
            foreach(RegionRepresentation mesh in region.Meshes){mesh.Release();}
            DestroyObject(region.Go);
            regions.Remove(region);
        }

        private static void DestroyObject(GameObject go){
            if(go==null){return;}
            if(Application.isPlaying){Destroy(go);}else{DestroyImmediate(go);}
        }

        private static bool TryLogicalPosition(double3 value,out LogicalPosition3 position){
            position=LogicalPosition3.Zero;
            if(!LogicalScalar.TryFromDouble(value.x,out LogicalScalar x)||!LogicalScalar.TryFromDouble(value.y,out LogicalScalar y)||!LogicalScalar.TryFromDouble(value.z,out LogicalScalar z)){return false;}
            position=new LogicalPosition3(new LogicalVector3(x,y,z));
            return true;
        }

        /// <summary>層 tier・vo数 k で、区画の箱を割り、隠れない面を faces に足す。失敗したら理由つきの例外(表現が Failure に残す)。</summary>
        internal void CollectFaces(int tier,int vo,in RegionId region,List<BoxFace> faces){
            PcgGenerator generator=runtimes[tier].Generators[vo];
            generator.Begin(Key,region,layout.Bounds(region));
            if(generator.Step()!=PcgStatus.Ready){throw new InvalidOperationException("区画 "+region+" の t"+tier+" vo"+vo+": "+generator.FailureReason);}
            BoxSurface.CollectFaces(layout,generator.Points,faces);
        }

        private void Release(){
            foreach(Region region in regions.ToArray()){
                if(region.Tier==0&&regions.Contains(region)){ReleaseRegion(region);}
            }
            // 親の無い小さな区画は残らないはずだが、残っていれば手放す。
            foreach(Region region in regions.ToArray()){ReleaseRegion(region);}
            regions.Clear();
            if(runtimes!=null){
                foreach(TierRuntime runtime in runtimes){
                    runtime.Probe?.Dispose();
                    foreach(PcgGenerator g in runtime.Generators){g?.Dispose();}
                }
            }
            runtimes=null;
            reportedFailures=0;FailedRepresentationCount=0;ShownTriangles=0;
        }

        /// <summary>層ごとの生成器。</summary>
        private sealed class TierRuntime{
            public PcgGenerator Probe;
            public PcgGenerator[] Generators;
            public bool HasSet;
            public int LevelCount=>Generators.Length+(HasSet?1:0);
        }

        /// <summary>区画 1 つ(VO 1 つ)。</summary>
        private sealed class Region{
            public int Tier;
            public RegionId Id;
            public GameObject Go;
            public VirtualObjectBehaviour Vo;
            public RegionRepresentation[] Meshes;
            /// <summary>いちばん細かい vo数(小さな区画の集まり)。最後の層では null。</summary>
            public RegionSetRepresentation Set;
            /// <summary>別のものが代わりに描くので、描かない(<see cref="SuppressRegions"/>)。</summary>
            public bool Suppressed;

            /// <summary>vo数 k の表現が理由つきで止まっていれば、その理由。</summary>
            public string LevelFailure(int k){
                if(k>=0&&k<Meshes.Length){return Meshes[k].Failure;}
                return Set?.Failure;
            }
        }

        /// <summary>
        /// 次の層の小さな区画の集まり(最後の層以外の、いちばん細かい vo数)。
        /// 準備: 小さな区画を決まった数ずつ確かめ、箱のある物だけ VO を作る(VO の更新は止めておく)。全部確かめたら、それぞれの vo0 の形を作る。
        /// 表示: 小さな区画の VO を動かし、その場で 1 回更新する(親の形を外したフレームに、穴が開かないように)。
        /// 隠す: 小さな区画を手放す(近づき直したら作り直す)。小さな区画の vo0 が理由つきで止まったら、集まりも止まる。
        /// </summary>
        private sealed class RegionSetRepresentation:IVirtualRepresentation{
            private readonly VoidMegastructure owner;
            private readonly Region parent;
            private readonly List<Region> children=new List<Region>();
            private long cursor;
            private bool probed;
            private bool shown;

            public RegionSetRepresentation(VoidMegastructure owner,Region parent){this.owner=owner;this.parent=parent;}

            public string Failure{get;private set;}

            public bool IsReady{
                get{
                    if(Failure!=null||!probed){return false;}
                    foreach(Region child in children){if(!child.Meshes[0].IsReady){return false;}}
                    return true;
                }
            }

            public bool IsShown=>shown;

            public int TriangleCount{
                get{int sum=0;foreach(Region child in children){sum+=child.Vo.Controller?.ShownTriangleCount??0;}return sum;}
            }

            public long ByteCount{
                get{long sum=0;foreach(Region child in children){sum+=child.Vo.Controller?.ResidentBytes??0;}return sum;}
            }

            public void Prepare(){
                if(Failure!=null){return;}
                if(!probed){
                    int childDivision=owner.tiers[parent.Tier+1].regionDivision;
                    int step=childDivision-parent.Id.Level;
                    long side=1L<<step,total=side*side*side;
                    long end=Math.Min(total,cursor+owner.probesPerPrepare);
                    for(;cursor<end;cursor++){
                        long ix=cursor%side,iy=cursor/side%side,iz=cursor/(side*side);
                        RegionId id=owner.layout.Region(childDivision,(parent.Id.A<<step)+ix,(parent.Id.B<<step)+iy,(parent.Id.C<<step)+iz);
                        if(!owner.TryProbe(parent.Tier+1,id,out double radius)){
                            if(owner.failure!=null){Failure=owner.failure;owner.failure=null;return;}
                            continue;
                        }
                        Region child=owner.CreateRegion(parent.Tier+1,id,radius,false);
                        if(child==null){Failure=owner.failure;owner.failure=null;return;}
                        children.Add(child);
                    }
                    if(cursor<total){return;}
                    probed=true;
                }
                int budget=owner.meshesPerPrepare;
                foreach(Region child in children){
                    RegionRepresentation mesh=child.Meshes[0];
                    if(mesh.Failure!=null){Failure="小さな区画 "+child.Id+" の vo0: "+mesh.Failure;return;}
                    if(mesh.IsReady){continue;}
                    mesh.Prepare();
                    if(mesh.Failure!=null){Failure="小さな区画 "+child.Id+" の vo0: "+mesh.Failure;return;}
                    if(--budget<=0){return;}
                }
            }

            public void Show(){
                foreach(Region child in children){
                    child.Vo.enabled=true;
                    child.Vo.Tick();
                }
                shown=true;
            }

            public void Hide(){
                Release();
            }

            public void Release(){
                foreach(Region child in children.ToArray()){owner.ReleaseRegion(child);}
                children.Clear();
                cursor=0;probed=false;shown=false;Failure=null;
            }
        }

        /// <summary>
        /// 区画 1 つ・vo数 1 つの表現。中身は <see cref="ProceduralMeshRepresentation"/>。生成した結果が空なら、準備できた扱いにして何も描かない。
        /// </summary>
        private sealed class RegionRepresentation:IVirtualRepresentation{
            private readonly RegionMeshStep step;
            private readonly ProceduralMeshRepresentation mesh;
            private bool emptyShown;

            public RegionRepresentation(RegionMeshStep step,ProceduralMeshRepresentation mesh){this.step=step;this.mesh=mesh;}

            /// <summary>理由つきで作るのをやめたときの理由(なければ null)。</summary>
            public string Failure=>mesh.Failure;
            public bool IsReady=>step.IsEmpty||mesh.IsReady;
            public bool IsShown=>step.IsEmpty?emptyShown:mesh.IsShown;
            public int TriangleCount=>step.IsEmpty?0:mesh.TriangleCount;
            public long ByteCount=>step.IsEmpty?0:mesh.ByteCount;

            public void Prepare(){
                if(step.IsEmpty){return;}
                mesh.Prepare();
            }

            public void Show(){
                if(step.IsEmpty){emptyShown=true;return;}
                mesh.Show();
            }

            public void Hide(){
                emptyShown=false;
                mesh.Hide();
            }

            public void Release(){
                emptyShown=false;
                mesh.Release();
                step.Reset();
            }
        }

        /// <summary>区画 1 つ・vo数 1 つのメッシュを、少しずつ作る。最初の呼び出しで面を集め、以後は予算ぶんずつ三角形にする。</summary>
        private sealed class RegionMeshStep{
            private readonly VoidMegastructure owner;
            private readonly int tier;
            private readonly int vo;
            private readonly RegionId region;
            private readonly double3 origin;
            private List<BoxFace> faces;
            private int cursor;
            private readonly List<float3> vertices=new List<float3>(4);
            private readonly List<float3> normals=new List<float3>(4);
            private readonly List<int> indices=new List<int>(6);

            public RegionMeshStep(VoidMegastructure owner,int tier,int vo,RegionId region,double3 origin){
                this.owner=owner;this.tier=tier;this.vo=vo;this.region=region;this.origin=origin;
            }

            /// <summary>生成した結果、この vo数には箱が 1 つも無い(何も描かないのが正しい)。</summary>
            public bool IsEmpty{get;private set;}

            public void Reset(){faces=null;cursor=0;IsEmpty=false;}

            public bool Step(ProceduralMeshBuffer buffer,int triangleBudget){
                if(buffer.TriangleCount==0&&cursor!=0){cursor=0;faces=null;}
                if(faces==null){
                    faces=new List<BoxFace>();
                    owner.CollectFaces(tier,vo,in region,faces);
                    // 細かく割ると、子が全部空になることがある。失敗ではなく、何も描かない表現になる(RegionRepresentation が扱う)。
                    if(faces.Count==0){faces=null;IsEmpty=true;}
                    return false;
                }
                int limit=Math.Min(faces.Count,cursor+Math.Max(1,triangleBudget/2));
                for(;cursor<limit;cursor++){
                    vertices.Clear();normals.Clear();indices.Clear();
                    BoxFace face=faces[cursor];
                    BoxSurface.AppendFace(in face,origin,vertices,normals,indices);
                    int start=buffer.Vertices.Count;
                    for(int i=0;i<vertices.Count;i++){
                        float3 v=vertices[i],n=normals[i];
                        buffer.Vertices.Add(new Vector3(v.x,v.y,v.z));
                        buffer.Normals.Add(new Vector3(n.x,n.y,n.z));
                    }
                    for(int i=0;i<indices.Count;i++){buffer.Indices.Add(start+indices[i]);}
                }
                if(cursor<faces.Count){return false;}
                faces=null;cursor=0;
                return true;
            }
        }
    }
}
