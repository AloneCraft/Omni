using System;
using System.Collections.Generic;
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
    /// 区画は分割数 <see cref="regionDivision"/> の箱。vo数 k の表現は、区画の箱を <see cref="voExtraDivisions"/>[k] 回さらに割った形。
    /// 区画の位置は Logical が正本(区画の中心を Logical の位置として持ち、メッシュは中心からの差で作る)。
    /// 箱や三角形が上限を超えた区画の表現は、理由を残して作らない(VO はひとつ粗い vo数のまま)。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VoidMegastructure:MonoBehaviour{
        private const uint SubdivideNodeId=1;

        [Header("世界の鍵")]
        [SerializeField] private uint version=1;
        [SerializeField] private long seed=20261122;

        [Header("入れ子の分割")]
        [Tooltip("分割数 0 の箱の辺(m)。")]
        [SerializeField,Min(1)] private double cellSize=4096;
        [Tooltip("割る回数の上限。分割数 10 で 4096 m の箱は 4 m。")]
        [SerializeField,Range(0,20)] private int maxDivision=10;
        [Tooltip("区画(VO 1 つ)にする箱の分割数。")]
        [SerializeField,Range(0,12)] private int regionDivision=3;
        [Tooltip("vo数ごとに、区画の箱をさらに割る回数(vo0 から順に、増えていく値)。")]
        [SerializeField] private int[] voExtraDivisions={2,4,7};
        [Tooltip("vo数を 1 つ上げる画面上の大きさ(画素)。長さは vo数の数 - 1。")]
        [SerializeField] private double[] voEnterPixels={300,1200};
        [SerializeField,Min(1f)] private float hysteresis=1.25f;

        [Header("範囲と上限")]
        [Tooltip("原点のまわりに区画を作る範囲(各軸の半分の幅、m)。")]
        [SerializeField,Min(1)] private double viewExtent=4096;
        [SerializeField,Min(1)] private int maxBoxesPerRegion=150_000;
        [SerializeField,Min(1)] private int maxTrianglesPerRegion=1_500_000;
        [SerializeField,Min(2)] private int trianglesPerPrepare=60_000;

        [Header("見た目")]
        [SerializeField] private Material material;
        [SerializeField] private Camera viewCamera;

        private GridLayout3D layout;
        private SubdivisionRules rules;
        private PcgGenerator probe;
        private PcgGenerator[] generators;
        private readonly List<GameObject> regionObjects=new List<GameObject>();
        private readonly List<RegionRepresentation> representations=new List<RegionRepresentation>();
        private readonly List<VirtualObjectBehaviour> objects=new List<VirtualObjectBehaviour>();
        private string failure;
        private int reportedFailures;

        /// <summary>組み立てに失敗した理由(なければ null)。</summary>
        public string Failure=>failure;
        /// <summary>作った区画(VO)の数。</summary>
        public int RegionCount=>regionObjects.Count;
        /// <summary>理由つきで作るのをやめた表現の数。</summary>
        public int FailedRepresentationCount{get;private set;}
        /// <summary>今描いている表現の三角形の合計。</summary>
        public long ShownTriangles{get;private set;}

        /// <summary>
        /// 望まれた vo数をまだ描けていない区画の数(作りかけ)。望まれた表現が理由つきで止まった区画は数えない(それ以上は待っても変わらないため)。
        /// 撮影で、形ができあがるのを待つのに使う。
        /// </summary>
        public int PendingCount{
            get{
                int pending=0;
                foreach(VirtualObjectBehaviour vo in objects){
                    VirtualObjectController controller=vo!=null?vo.Controller:null;
                    if(controller==null){pending++;continue;}
                    if(controller.Level==controller.DesiredLevel){continue;}
                    int index=regionObjects.IndexOf(vo.gameObject)*generators.Length+controller.DesiredLevel;
                    if(index>=0&&index<representations.Count&&representations[index].Failure!=null){continue;}
                    pending++;
                }
                return pending;
            }
        }

        /// <summary>vo数ごとの、いま描いている区画の数(診断用)。</summary>
        public int[] ShownPerVo(){
            var counts=new int[generators?.Length??0];
            foreach(VirtualObjectBehaviour vo in objects){
                VirtualObjectController controller=vo!=null?vo.Controller:null;
                if(controller!=null&&controller.Level>=0&&controller.Level<counts.Length){counts[controller.Level]++;}
            }
            return counts;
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
            foreach(RegionRepresentation representation in representations){
                if(representation.IsShown){triangles+=representation.TriangleCount;}
                if(representation.Failure!=null){
                    failed++;
                    if(failed>reportedFailures){Debug.LogWarning("[VoidMegastructure] 区画の形を作るのをやめました: "+representation.Failure,this);}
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
            probe=new PcgGenerator(new PcgGraph(new SubdivideNode(SubdivideNodeId,layout,rules,maxDivision,0,maxBoxesPerRegion)),PcgExecutionMode.Inline,16);
            generators=new PcgGenerator[voExtraDivisions.Length];
            for(int k=0;k<generators.Length;k++){
                var node=new SubdivideNode(SubdivideNodeId,layout,rules,maxDivision,voExtraDivisions[k],maxBoxesPerRegion);
                generators[k]=new PcgGenerator(new PcgGraph(node),PcgExecutionMode.Inline,4096);
            }
            double size=layout.RegionSize(regionDivision);
            long n=(long)Math.Ceiling(viewExtent/size);
            for(long z=-n;z<n;z++){
                for(long y=-n;y<n;y++){
                    for(long x=-n;x<n;x++){
                        RegionId region=layout.Region(regionDivision,x,y,z);
                        if(!TryProbe(region,out double radius)){
                            if(failure!=null){Debug.LogError("[VoidMegastructure] "+failure,this);return false;}
                            continue;
                        }
                        CreateRegion(region,radius);
                    }
                }
            }
            return true;
        }

        private string Validate(){
            if(voExtraDivisions==null||voExtraDivisions.Length==0){return "vo数が 1 つもありません。";}
            for(int k=0;k<voExtraDivisions.Length;k++){
                if(voExtraDivisions[k]<0){return "vo"+k+" の割る回数が負です。";}
                if(k>0&&voExtraDivisions[k]<=voExtraDivisions[k-1]){return "vo数の割る回数は増えていく値にします(vo"+k+")。";}
            }
            if(voEnterPixels==null||voEnterPixels.Length!=voExtraDivisions.Length-1){return "vo数を上げる画素の数は、vo数の数 - 1 にします。";}
            if(regionDivision>maxDivision){return "区画の分割数が、割る回数の上限を超えています。";}
            if(material==null){return "材料(Material)がありません。";}
            return null;
        }

        /// <summary>区画に箱があるか確かめ、VO の大きさ(外接球の半径、区画の中心から)を求める。</summary>
        private bool TryProbe(in RegionId region,out double radius){
            radius=0;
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

        private void CreateRegion(in RegionId region,double radius){
            double3 center=layout.Center(region);
            var go=new GameObject("Region "+region);
            go.transform.SetParent(transform,false);
            var logical=go.AddComponent<LogicalTransform>();
            if(!TryLogicalPosition(center,out LogicalPosition3 position)||
               !logical.SetWorld(in position,LogicalQuaternion.Identity,new LogicalVector3(LogicalScalar.One,LogicalScalar.One,LogicalScalar.One))){
                Destroy(go);
                Debug.LogError("[VoidMegastructure] 区画 "+region+" の Logical の位置を決められません。",this);
                return;
            }
            logical.SyncUnityTransform();
            var levels=new IVirtualRepresentation[generators.Length];
            for(int k=0;k<generators.Length;k++){
                var step=new RegionMeshStep(this,k,region,center);
                var mesh=new ProceduralMeshRepresentation(step.Step,material,go.transform,trianglesPerPrepare,maxTrianglesPerRegion,maxTrianglesPerRegion*40L,"vo"+k+" "+region);
                var representation=new RegionRepresentation(step,mesh);
                levels[k]=representation;
                representations.Add(representation);
            }
            var vo=go.AddComponent<VirtualObjectBehaviour>();
            vo.RadiusMeters=radius;
            vo.ViewCamera=viewCamera;
            vo.Subject=logical;
            vo.SetLevels(new VirtualObjectSelector((double[])voEnterPixels.Clone(),hysteresis),levels);
            regionObjects.Add(go);objects.Add(vo);
        }

        private static bool TryLogicalPosition(double3 value,out LogicalPosition3 position){
            position=LogicalPosition3.Zero;
            if(!LogicalScalar.TryFromDouble(value.x,out LogicalScalar x)||!LogicalScalar.TryFromDouble(value.y,out LogicalScalar y)||!LogicalScalar.TryFromDouble(value.z,out LogicalScalar z)){return false;}
            position=new LogicalPosition3(new LogicalVector3(x,y,z));
            return true;
        }

        /// <summary>vo数 k で、区画の箱を割り、隠れない面を faces に足す。失敗したら理由つきの例外(表現が Failure に残す)。</summary>
        internal void CollectFaces(int vo,in RegionId region,List<BoxFace> faces){
            PcgGenerator generator=generators[vo];
            generator.Begin(Key,region,layout.Bounds(region));
            if(generator.Step()!=PcgStatus.Ready){throw new InvalidOperationException("区画 "+region+" の vo"+vo+": "+generator.FailureReason);}
            BoxSurface.CollectFaces(layout,generator.Points,faces);
        }

        private void Release(){
            // メッシュは GameObject を壊しても残るので、先に表現ごとに捨てる。
            foreach(RegionRepresentation representation in representations){representation.Release();}
            foreach(GameObject go in regionObjects){
                if(go!=null){Destroy(go);}
            }
            regionObjects.Clear();representations.Clear();objects.Clear();
            probe?.Dispose();probe=null;
            if(generators!=null){foreach(PcgGenerator g in generators){g?.Dispose();}}
            generators=null;
            reportedFailures=0;FailedRepresentationCount=0;ShownTriangles=0;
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
            private readonly int vo;
            private readonly RegionId region;
            private readonly double3 origin;
            private List<BoxFace> faces;
            private int cursor;
            private readonly List<float3> vertices=new List<float3>(4);
            private readonly List<float3> normals=new List<float3>(4);
            private readonly List<int> indices=new List<int>(6);

            public RegionMeshStep(VoidMegastructure owner,int vo,RegionId region,double3 origin){
                this.owner=owner;this.vo=vo;this.region=region;this.origin=origin;
            }

            /// <summary>生成した結果、この vo数には箱が 1 つも無い(何も描かないのが正しい)。</summary>
            public bool IsEmpty{get;private set;}

            public void Reset(){faces=null;cursor=0;IsEmpty=false;}

            public bool Step(ProceduralMeshBuffer buffer,int triangleBudget){
                if(buffer.TriangleCount==0&&cursor!=0){cursor=0;faces=null;}
                if(faces==null){
                    faces=new List<BoxFace>();
                    owner.CollectFaces(vo,in region,faces);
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
