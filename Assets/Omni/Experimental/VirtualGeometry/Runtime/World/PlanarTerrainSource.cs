using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualizedGeometry;

namespace VirtualGeometry.World{
    /// <summary>
    /// 平らな(または <see cref="IPlanarHeightField"/> が高さを与える)地面の Layer。一辺 <see cref="Extent"/> の正方形の平面(局所座標の XZ、原点が正方形の中心、法線 +Y)を、
    /// 球と同じ Cell の四分木(<see cref="PlanetCellSelector.CreatePlane"/>)で分けて、頂点を実行時に CPU で生成する(<see cref="PlanarCellMeshBuilder"/>)。
    /// Cell の原点は Logical で正確に求め(<see cref="PlanetCellFrame.TryCreatePlane"/>)、頂点は Cell の原点からの相対位置なので、
    /// 平面が大きくても(Extent が 2^25 m でも)、Cell の中の頂点の精度は Cell の大きさに比例する。
    /// 選択・生成・退避・配置は <see cref="PlanetLayerSource"/>。先読み(<see cref="PlanetLayerSource.Prefetch"/>)は未対応。
    /// </summary>
    [ExecuteAlways]
    public sealed class PlanarTerrainSource:PlanetLayerSource{
        /// <summary>既定の一辺(2^25 m。float で quad の長さまで正確に表せる 2 のべき乗)。</summary>
        public const float DefaultExtent=33554432f;
        private static readonly int PlanetCellUpId=Shader.PropertyToID("_PlanetCellUp");

        [SerializeField,Min(1)] private float extent=DefaultExtent;

        private IPlanarHeightField heightField;
        private PlanarCellMeshBuilder builder;
        private VirtualGeometryPackedVertex[] scratch;

        /// <summary>平面の一辺(m)。</summary>
        public float Extent=>this.extent;
        /// <summary>球の半径の代わりに、平面の一辺の半分を返す(選択は <see cref="CreateSelector"/> で平面にする)。</summary>
        public override float Radius=>this.extent*0.5f;
        protected override float SelectionAmplitude=>this.heightField==null?0f:Mathf.Max(0f,this.heightField.MaximumAbsoluteHeightMeters);
        protected override string GeneratorResource=>null;

        /// <summary>高さの供給元(実行時の設定。無ければ高さ 0)。</summary>
        public IPlanarHeightField HeightField=>this.heightField;

        /// <summary>高さの供給元を設定する。有効なまま変えた場合は無効化して作り直す。</summary>
        public void SetHeightField(IPlanarHeightField field){
            this.heightField=field;
            this.Rebuild();
        }

        /// <summary>形の設定を変える。有効なまま変えた場合は無効化して作り直す。</summary>
        public void Configure(float extent,int maximumLevel,float targetPixels){
            this.extent=extent;
            this.ConfigureSelection(maximumLevel,targetPixels);
            this.Rebuild();
        }

        /// <summary>局所座標の XZ に一辺 <see cref="Extent"/> の正方形(原点が中心)。高さは 0(高さの供給元があれば、その振幅を含める)。</summary>
        public override bool TryGetNavigationLocalBounds(out Bounds localBounds){
            float amplitude=this.SelectionAmplitude;
            localBounds=new Bounds(Vector3.zero,new Vector3(this.extent,amplitude*2f,this.extent));
            return this.extent>0f&&!float.IsNaN(this.extent)&&!float.IsInfinity(this.extent);
        }

        protected override void OnEnable(){
            base.OnEnable();
            this.builder=new PlanarCellMeshBuilder(CellQuads);
            this.scratch=new VirtualGeometryPackedVertex[this.builder.SlotVertexCount];
        }

        protected override void OnDisable(){
            base.OnDisable();
            this.builder=null;this.scratch=null;
        }

        protected override PlanetCellSelector CreateSelector(int maximumLevel,float skirtQuads){
            return PlanetCellSelector.CreatePlane(this.extent,this.SelectionAmplitude,CellQuads,maximumLevel,skirtQuads);
        }

        // 球の値(原点の方向、R+H)ではなく、平面の法線(0,1,0)を渡す。
        protected override void WriteCellProperties(MaterialPropertyBlock block,int slot,in PlanetCellFrame frame){
            base.WriteCellProperties(block,slot,in frame);
            block.SetVector(PlanetCellUpId,new Vector4(0,1,0,0));
        }

        // 頂点は CPU で作り、そのまま pool へ写す。Cell の bounds も CPU が設定する(GPU からの読み戻しを待たない)。
        protected override void RecordGeneration(CommandBuffer commands,GraphicsBuffer poolVertices,IReadOnlyList<int> slots){
            int count=this.builder.SlotVertexCount;
            for(int i=0;i<slots.Count;i++){
                int slot=slots[i];
                if(!this.TryGetSlotFrame(slot,out PlanetCellFrame frame)){continue;}
                PlanetCellKey key=frame.Key;
                float quadLength=this.Selector.QuadArc(key.Level);
                float skirt=this.Selector.SkirtDepth(key.Level);
                PlanetCellSelector.FaceRange(in key,out float s0,out float t0,out float size);
                frame.Origin.X.TryToDouble(out double centerX);frame.Origin.Z.TryToDouble(out double centerZ);
                // 高さが有限でない Cell は書かない(slot は空のまま。bounds は解析的な値のままで、描画は欠ける)。
                if(!this.builder.Build(this.heightField,centerX,centerZ,quadLength,skirt,new Vector4(s0,t0,size,0),this.scratch,0,out Vector4 bounds)){continue;}
                poolVertices.SetData(this.scratch,0,slot*count,count);
                this.SetSlotBounds(slot,bounds);
            }
        }

        // bounds は CPU が設定したので、GPU からの読み戻しをしない。
        protected override void OnSlotsGenerated(IReadOnlyList<int> slots){
        }

        protected override void BindGeneration(CommandBuffer commands,ComputeShader shader,int kernel){
        }

        protected override void BindCell(CommandBuffer commands,ComputeShader shader,int slot,in PlanetCellFrame frame){
        }
    }
}
