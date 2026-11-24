using System.Collections.Generic;
using UnityEngine;
using VirtualizedGeometry;

namespace VirtualGeometry.World{
    /// <summary>
    /// 地形の Layer(平面・球)が、camera ごとに描く Cell を <see cref="IVirtualGeometryDrawable"/> として渡すための入れ物。
    /// Cell の instance は camera ごとに使い回す(slot の割り当てが frame をまたいで残る)。同じ frame・同じ視点の 2 回目の呼び出し(prepass の段と forward の段)は、選択をやり直さず前回の結果を返す。
    /// </summary>
    internal sealed class PlanetCellDrawSet{
        /// <summary>描く Layer が答えること。</summary>
        internal interface IOwner{
            bool IsOwnerAlive{get;}
            int Layer{get;}
            bool EnableFrustumCulling{get;}
            bool EnableOcclusionCulling{get;}
            /// <summary>共有の page(単位格子)。準備できていなければ false。</summary>
            bool TryGetPage(out VirtualGeometryGpuPage page);
            /// <summary>VG の描画に使う Material と pass。描けなければ false。</summary>
            bool TryGetMaterial(out Material material,out int pass);
        }

        /// <summary>描く Cell 1 つ。選択の frame ごとに、配置と値を書いて渡す。</summary>
        internal sealed class Cell:IVirtualGeometryDrawable{
            private readonly PlanetCellDrawSet set;
            public readonly MaterialPropertyBlock Block=new MaterialPropertyBlock();
            public VirtualGeometryDrawPlacement Placed;
            public bool Active;
            public Cell(PlanetCellDrawSet set){this.set=set;}
            public bool IsAlive=>this.Active&&this.set.owner.IsOwnerAlive;
            public int Layer=>this.set.owner.Layer;
            public bool EnableFrustumCulling=>this.set.owner.EnableFrustumCulling;
            public bool EnableOcclusionCulling=>this.set.owner.EnableOcclusionCulling;
            public float LodErrorThresholdPixels=>1f;
            public float LodHysteresis=>0.1f;
            public VirtualGeometryDebugView DebugView=>VirtualGeometryDebugView.None;
            public bool TryGetDrawPage(Camera camera,out VirtualGeometryGpuPage page){
                page=null;
                return this.IsAlive&&this.set.owner.TryGetPage(out page);
            }
            public bool TryPlace(Camera camera,in VirtualGeometryClusterView view,Plane[] cameraPlanes,out VirtualGeometryDrawPlacement placement){
                placement=this.Placed;return this.IsAlive;
            }
            public bool TryResolveDrawMaterial(int slot,out Material material,out int pass){
                material=null;pass=-1;
                return slot==0&&this.set.owner.TryGetMaterial(out material,out pass);
            }
            public void MarkVirtualDrawn(){}
        }

        /// <summary>camera ごとの選択の履歴と、描く Cell の instance。</summary>
        internal sealed class CameraState{
            public HashSet<PlanetCellKey> History=new HashSet<PlanetCellKey>();
            public HashSet<PlanetCellKey> Scratch=new HashSet<PlanetCellKey>();
            public readonly List<PlanetCellKey> Output=new List<PlanetCellKey>();
            public readonly List<Cell> Cells=new List<Cell>();
            public int Alive;
            /// <summary>この Camera の直近の収集で、描いた Cell の数と、まだ描けなかった Cell の数。別の Camera の収集に上書きされない。</summary>
            public int DrawnCells,NotReadyCells;
            public IVirtualGeometryDrawable Aggregate;
            // 直近に作った frame と視点(同じなら選択をやり直さない)。
            public int LastFrame=-1;
            public float LastTime;
            // cutの公開はFlushRequestsより前。初回/休止復帰でもFinishを待たず退避から保護する。
            public int SelectionFrame=-1;
            public Vector3 LastPosition;
            public Matrix4x4 LastViewProjection;
        }

        private readonly IOwner owner;
        private readonly Dictionary<Camera,CameraState> cameras=new Dictionary<Camera,CameraState>();
        private readonly List<Camera> expired=new List<Camera>();

        public PlanetCellDrawSet(IOwner owner){this.owner=owner;}

        public CameraState GetState(Camera camera){
            if(!this.cameras.TryGetValue(camera,out CameraState state)){state=new CameraState();this.cameras.Add(camera,state);}
            return state;
        }

        /// <summary>直近に描画した全Cameraのcutを、移動先の予約による退避から保護する。</summary>
        public void CollectRecentSelection(HashSet<PlanetCellKey> keys,int oldestFrame){
            foreach(var pair in this.cameras){
                if(pair.Key!=null&&(pair.Value.LastFrame>=oldestFrame||pair.Value.SelectionFrame>=oldestFrame)){keys.UnionWith(pair.Value.Output);}
            }
        }

        private const float EditModeReuseSeconds=0.05f;
        /// <summary>同じ frame・同じ視点で選択済みなら、その Cell を output へ足して true。</summary>
        public bool TryReuse(CameraState state,in VirtualGeometryClusterView view,List<IVirtualGeometryDrawable> output){
            // Edit Mode では Time.frameCount が進まない(Scene View だけで動かすと 1〜2 のまま)ので、同じ値でも同じ frame とは限らない。
            // 進まない値を信じて再利用すると、最初の(区画がまだ無い)結果を返し続け、生成が終わっても Scene View に何も出ない(2026-11-24、Moon)。
            // そのため Edit Mode では、前回の収集から短い時間(同じ描画の中の別の pass)に限って再利用する。
            if(!Application.isPlaying&&Time.realtimeSinceStartup-state.LastTime>EditModeReuseSeconds){return false;}
            if(state.LastFrame!=Time.frameCount||state.LastPosition!=view.CameraPosition||state.LastViewProjection!=view.ViewProjection){return false;}
            if(state.Aggregate!=null){
                if(!state.Aggregate.IsAlive){return false;}
                output.Add(state.Aggregate);return true;
            }
            for(int i=0;i<state.Alive;i++){output.Add(state.Cells[i]);}
            return true;
        }

        /// <summary>i 番目の Cell の instance(足りなければ作る)。</summary>
        public Cell Acquire(CameraState state,int index){
            if(index==state.Cells.Count){state.Cells.Add(new Cell(this));}
            return state.Cells[index];
        }

        /// <summary>この frame に使った Cell の数が決まった。使わなかった分は生きていない印にする。</summary>
        public void Finish(CameraState state,int used,in VirtualGeometryClusterView view,IVirtualGeometryDrawable aggregate=null){
            if(aggregate!=null){used=0;}
            state.Aggregate=aggregate;
            for(int i=used;i<state.Alive;i++){state.Cells[i].Active=false;}
            state.Alive=used;
            state.LastFrame=Time.frameCount;state.LastTime=Time.realtimeSinceStartup;state.LastPosition=view.CameraPosition;state.LastViewProjection=view.ViewProjection;
        }

        /// <summary>破棄された camera の状態を捨てる。</summary>
        public void Sweep(){
            this.expired.Clear();
            foreach(Camera camera in this.cameras.Keys){if(camera==null){this.expired.Add(camera);}}
            for(int i=0;i<this.expired.Count;i++){
                CameraState state=this.cameras[this.expired[i]];
                for(int c=0;c<state.Cells.Count;c++){state.Cells[c].Active=false;}
                this.cameras.Remove(this.expired[i]);
            }
        }

        /// <summary>全部の Cell を生きていない印にして、状態を捨てる。</summary>
        public void Clear(){
            foreach(CameraState state in this.cameras.Values){
                for(int i=0;i<state.Cells.Count;i++){state.Cells[i].Active=false;}
            }
            this.cameras.Clear();
        }

        public void Invalidate(){foreach(var state in this.cameras.Values){state.LastFrame=-1;}}

        public bool TryGetExisting(Camera camera,out CameraState state)=>this.cameras.TryGetValue(camera,out state);

        /// <summary>Cell の姿勢(Describe の結果)から配置を作る。scale は頂点の倍率(単位格子の Cell。動的な頂点の Cell は零ベクトル)。</summary>
        public static VirtualGeometryDrawPlacement MakePlacement(Matrix4x4 objectToWorld,Matrix4x4 objectToCull,in PlanetPlacementFrame frame,MaterialPropertyBlock block,Vector3 scale){
            Matrix4x4 cull=scale!=Vector3.zero?objectToCull*Matrix4x4.Scale(scale):objectToCull;
            VirtualGeometryDrawPlacement placed=default;
            placed.ObjectToWorld=objectToWorld;placed.ObjectToCull=cull;
            placed.CameraPosition=frame.CullSpace.CameraPosition;placed.ViewProjection=frame.CullSpace.ViewProjection;
            placed.Planes=frame.CullSpace.Planes;placed.NearPlane=frame.CullSpace.NearPlane;
            placed.MaximumScale=VirtualGeometryScreenSize.MaximumScale(cull);placed.OcclusionAllowed=frame.CullSpace.OcclusionAllowed;
            placed.Properties=block;placed.VertexScale=scale;
            return placed;
        }
    }
}
