using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// Asteria.unity の Rings（惑星の中心の Logical Transform、回転なし）に付き、寸法表の軌道リング A/B/C を実行時に作ります（Scene には保存しない）。
    /// 1° ごとのトラスの区間と軌道都市を Logical の子として置き、BRG に登録します（Radial のカメラは BRG の視錐台カリングをしないので、
    /// どの区間も常に登録したまま。数は約 1,000）。欠けた区間には何も置きません。
    /// はずみ車のリング（B・C）の欠けた区間の端は、平らな隔壁で閉じます（解体の跡。AsteriaRingModel.HasBulkheads）。
    /// 区間の局所座標は、原点が中心線の上、X が接線（天体座標の左右の約束で符号は問わない）、Y が面の法線、Z が外向きです。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaRings:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>1° の区間の分割（長さ方向・幅方向）。三角形を十分に細かくして、Radial の対数圧縮で辺がずれないようにします。</summary>
        public const int Along=16,Across=4;

        [SerializeField]private AsteriaShading m_Shading;
        /// <summary>リングごとの材質（寸法表の rings.items と同じ順）。区切りの間隔と幅がリングごとに違うため。</summary>
        [SerializeField]private Material[] m_RingMaterials=Array.Empty<Material>();
        [SerializeField]private Material m_CityMaterial;
        /// <summary>欠けた区間の端の隔壁の材質（軌道都市と同じ種類の板）。</summary>
        [SerializeField]private Material m_BulkheadMaterial;

        private readonly List<GameObject> m_Pieces=new();
        private readonly List<RadialBatchInstanceHandle> m_Handles=new();
        private readonly List<Mesh> m_Meshes=new();

        /// <summary>作った区間の数（隔壁を含む）。</summary>
        public int PieceCount=>this.m_Pieces.Count;
        /// <summary>作った隔壁の数。</summary>
        public int BulkheadCount{get;private set;}

        /// <summary>AsteriaSceneBuilder から参照を設定します。</summary>
        public void Configure(AsteriaShading shading,Material[] ringMaterials,Material cityMaterial,Material bulkheadMaterial){
            this.m_Shading=shading;
            this.m_RingMaterials=ringMaterials??Array.Empty<Material>();
            this.m_CityMaterial=cityMaterial;
            this.m_BulkheadMaterial=bulkheadMaterial;
        }

        /// <summary>実行時に作る区間の材質を、ビルド時の BRG 依存収集へ知らせます。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            foreach(Material material in this.m_RingMaterials){if(material!=null){destination.Add(material);}}
            if(this.m_CityMaterial!=null){destination.Add(this.m_CityMaterial);}
            if(this.m_BulkheadMaterial!=null){destination.Add(this.m_BulkheadMaterial);}
        }

        private void Start(){
            if(this.m_Shading==null||this.m_CityMaterial==null){
                Debug.LogError("[Asteria] 軌道リングの参照が不足しています。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            var model=new AsteriaRingModel(this.m_Shading.World);
            if(this.m_RingMaterials.Length!=model.Rings.Length){
                Debug.LogError($"[Asteria] 軌道リングの材質の数（{this.m_RingMaterials.Length}）が寸法表のリングの数（{model.Rings.Length}）と違います。AsteriaSceneBuilder を実行してください。");
                this.enabled=false;
                return;
            }
            for(int r=0;r<model.Rings.Length;r++){
                AsteriaRing ring=model.Rings[r];
                double step=AsteriaRing.SegmentDeg*(Math.PI/180);
                Mesh truss=this.Keep(AsteriaMeshes.RingSector("AsteriaRing"+ring.Id,ring.Radius,ring.Width,ring.Thickness,step,Along,Across));
                var cityMeshes=new Mesh[ring.CityCount];
                for(int c=0;c<ring.CityCount;c++){
                    ring.City(c,out _,out double length);
                    int along=Math.Max(Along,(int)Math.Ceiling(length/5000));
                    cityMeshes[c]=this.Keep(AsteriaMeshes.RingSector("AsteriaOrbitalCity"+ring.Id+c,ring.Radius,model.CityWidth,model.CityHeight,length/ring.Radius,along,Across*2));
                }
                int city=0;
                foreach(AsteriaRingPiece piece in ring.Pieces()){
                    Mesh mesh=piece.City?cityMeshes[city++]:truss;
                    this.Create(piece,mesh,piece.City?this.m_CityMaterial:this.m_RingMaterials[r]);
                }
                if(!model.HasBulkheads(r)){continue;}
                if(this.m_BulkheadMaterial==null){
                    Debug.LogWarning("[Asteria] 隔壁の材質がありません（AsteriaSceneBuilder を実行してください）。リング "+ring.Id+" の欠けた区間の端は閉じずに描きます。");
                    continue;
                }
                Mesh bulkhead=this.Keep(BulkheadMesh(ring));
                foreach(AsteriaRingPiece piece in ring.Bulkheads(AsteriaRingModel.BulkheadThickness)){
                    this.Create(piece,bulkhead,this.m_BulkheadMaterial);
                    this.BulkheadCount++;
                }
            }
        }

        /// <summary>隔壁の板（局所 X = 接線の向きの厚さ、Y = 面の法線、Z = 外向き。トラスの断面より一回り大きい）。</summary>
        private static Mesh BulkheadMesh(AsteriaRing ring){
            var kit=new AsteriaMeshKit{MaxEdge=1000};
            var size=new Vector3((float)AsteriaRingModel.BulkheadThickness,
                (float)(ring.Thickness+2*AsteriaRingModel.BulkheadMarginHeight),(float)(ring.Width+2*AsteriaRingModel.BulkheadMarginWidth));
            kit.Box(Vector3.zero,size,AsteriaPart.Structure);
            return kit.Build("AsteriaRingBulkhead"+ring.Id,0);
        }

        private Mesh Keep(Mesh mesh){this.m_Meshes.Add(mesh);return mesh;}

        private void Create(AsteriaRingPiece piece,Mesh mesh,Material material){
            var owner=new GameObject(piece.Name){hideFlags=HideFlags.DontSave};
            // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
            var pose=owner.AddComponent<L.Transform>();
            owner.transform.SetParent(this.transform,false);
            pose.LocalPosition=AsteriaMath.Vector(piece.X,piece.Y,piece.Z);
            var forward=new Vector3((float)piece.RadialX,(float)piece.RadialY,(float)piece.RadialZ);
            var up=new Vector3((float)piece.NormalX,(float)piece.NormalY,(float)piece.NormalZ);
            pose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(forward,up));
            pose.SyncUnityTransform();
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            this.m_Pieces.Add(owner);
            this.m_Handles.Add(RadialBatchRendererRegistry.Register(renderer));
        }

        private void OnDestroy(){
            foreach(RadialBatchInstanceHandle handle in this.m_Handles){if(handle.IsValid){RadialBatchRendererRegistry.Unregister(handle);}}
            this.m_Handles.Clear();
            foreach(GameObject piece in this.m_Pieces){if(piece!=null){Destroy(piece);}}
            this.m_Pieces.Clear();
            foreach(Mesh mesh in this.m_Meshes){if(mesh!=null){Destroy(mesh);}}
            this.m_Meshes.Clear();
        }
    }
}
