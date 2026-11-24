using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using L=Omni.Logical;

namespace VirtualizedGeometry{
    /// <summary>生成メッシュの安定した局所配置と置換単位。IDはsourceのepoch内で再利用しない。</summary>
    public readonly struct VirtualGeometryGeometryGroup{
        public readonly int Id,Parent,DetailLevel;
        public readonly L.Vector3 Origin;
        public readonly Vector3 BoundsCenter;
        public readonly float BoundsRadius,GeometricError;
        public readonly bool CanRefine;
        public VirtualGeometryGeometryGroup(int id,int parent,int detailLevel,in L.Vector3 origin,Vector3 center,float radius,float error,bool canRefine){
            if(id<0||parent==id||radius<0||error<0||!float.IsFinite(radius)||!float.IsFinite(error)){throw new ArgumentException("Invalid geometry group.");}
            Id=id;Parent=parent;DetailLevel=detailLevel;Origin=origin;BoundsCenter=center;BoundsRadius=radius;GeometricError=error;CanRefine=canRefine;
        }
    }

    /// <summary>同じsourceを複数のCameraで選ぶための値。絶対float位置を持たない。</summary>
    public readonly struct VirtualGeometryGeometryView{
        public readonly L.Vector3 Eye;
        public readonly Matrix4x4 LocalToCull;
        public readonly VirtualGeometryCullSpace CullSpace;
        public readonly float Scale,Projection,Near;
        public readonly bool Orthographic;
        public readonly object PlacementState;
        public VirtualGeometryGeometryView(in L.Vector3 eye,Matrix4x4 localToCull,VirtualGeometryCullSpace cull,float scale,float projection,float near,bool orthographic,object placementState=null){
            Eye=eye;LocalToCull=localToCull;CullSpace=cull;Scale=scale;Projection=projection;Near=near;Orthographic=orthographic;PlacementState=placementState;
        }
        public bool TryBounds(in VirtualGeometryGeometryGroup group,out Vector3 center,out float radius){
            center=default;radius=group.BoundsRadius*Scale;
            if(!L.Vector3.TrySubtract(group.Origin,in Eye,out L.Vector3 difference)||!difference.TryToFloat3(out Unity.Mathematics.float3 relative)){return false;}
            center=CullSpace.CameraPosition+LocalToCull.MultiplyVector((Vector3)relative+group.BoundsCenter);
            return true;
        }
        public float ScreenError(in VirtualGeometryGeometryGroup group){
            if(!TryBounds(in group,out Vector3 center,out float radius)){return float.PositiveInfinity;}
            float distance=Orthographic?1:Mathf.Max(Near,Vector3.Distance(CullSpace.CameraPosition,center)-radius);
            return group.GeometricError*Scale*Projection/distance;
        }
        public bool IsVisible(in VirtualGeometryGeometryGroup group){
            if(!TryBounds(in group,out Vector3 center,out float radius)){return true;}
            return InsidePlanes(center,radius);
        }
        /// <summary><see cref="ScreenError"/> と <see cref="IsVisible"/> を、相対位置の計算(Logical の引き算)1 回で同時に求める。答えはそれぞれを呼んだときと同じ。</summary>
        public void Measure(in VirtualGeometryGeometryGroup group,out float screenError,out bool visible){
            if(!TryBounds(in group,out Vector3 center,out float radius)){screenError=float.PositiveInfinity;visible=true;return;}
            float distance=Orthographic?1:Mathf.Max(Near,Vector3.Distance(CullSpace.CameraPosition,center)-radius);
            screenError=group.GeometricError*Scale*Projection/distance;
            visible=InsidePlanes(center,radius);
        }
        private bool InsidePlanes(Vector3 center,float radius){
            var planes=CullSpace.Planes;
            for(int i=0;planes!=null&&i<planes.Length;i++){if(planes[i].GetDistanceToPoint(center)< -radius){return false;}}
            return true;
        }
    }

    /// <summary>静的/手続きmeshを共通page常駐へ供給する口。面・XY・四分木を共通controllerへ持ち込まない。</summary>
    public interface IVirtualGeometryGeometrySource:IVirtualGeometryPageStore,IDisposable{
        int Epoch{get;}
        int CatalogCapacity{get;}
        IReadOnlyList<int> Roots{get;}
        VirtualGeometryPage Topology{get;}
        VirtualGeometryGeometryGroup Describe(int id);
        IReadOnlyList<int> Inputs(int id);
        bool Prepare(int id,float priority);
        bool TryBeginFrame(in VirtualGeometryClusterView view,Transform transform,out VirtualGeometryGeometryView frame);
        bool TryPlace(int id,in VirtualGeometryGeometryView frame,MaterialPropertyBlock properties,out VirtualGeometryInstancePose pose);
        bool IsVisible(int id,in VirtualGeometryGeometryView frame);
    }

    /// <summary>選択とpage常駐の境界。実装は通常meshと同じStreamingControllerを使用する。</summary>
    public interface IVirtualGeometryGeometryResidency{
        bool IsReady(int id);
        void Request(int id,float priority);
        void Touch(int id,float priority);
    }

    internal interface IVirtualGeometryGeometryBoundsSink{
        void SetPublishedBounds(int id,Vector4 bounds);
    }
    public interface IVirtualGeometryProtectedGroups{
        IReadOnlyList<int> ProtectedGroups{get;}
        bool MustRefine(int id);
    }

    /// <summary>
    /// 前のフレームと同じ見え方か(選択・公開・配置の結果が変わらないか)を、source が判断する。
    /// 実装した source だけ、止まったカメラで描画器が選択をやり直さずに前の結果を使い回す。実装しない source は毎フレーム選び直す。
    /// </summary>
    public interface IVirtualGeometryStableView{
        bool SameView(in VirtualGeometryGeometryView previous,in VirtualGeometryGeometryView current);
    }

    /// <summary>可変数の置換入力を扱う、手続きsourceのlazyな完全cut。Cameraごとに履歴と出力を保持する。</summary>
    public sealed class VirtualGeometryGeometryCut{
        private readonly List<Candidate> queue=new List<Candidate>();
        private readonly HashSet<int> cut=new HashSet<int>();
        private readonly HashSet<int> refined=new HashSet<int>();
        private readonly HashSet<int> history=new HashSet<int>();
        private readonly List<int> output=new List<int>();
        private readonly List<int> complete=new List<int>();
        private int epoch=-1;
        private IVirtualGeometryGeometrySource previousSource;
        // 最後の選択で residency へ出した要求と印(Request・Touch)。選択を使い回すフレームでは、これを同じ順に出し直す(Replay)。
        // 出し直さないと、使っている group の「使った」印が古くなり、別のカメラの要求で追い出される。
        private readonly List<int> callIds=new List<int>();
        private readonly List<float> callPriorities=new List<float>();
        private readonly List<bool> callIsRequest=new List<bool>();
        private bool outstanding;
        /// <summary>
        /// 最後の選択が、待ちの無い状態で終わったか(根と、要求した置換入力が全部常駐していて、選択器が足りない group を求めなかった)。診断用。
        /// </summary>
        public bool Settled{get;private set;}
        /// <summary>
        /// 最後の選択で、細かくした group の履歴(ヒステリシス)が前の選択と同じだったか。選択の結果は「見え方」「常駐の答え」「履歴」だけで決まるので、
        /// これが true で、見え方と常駐が変わっていなければ、選び直しても同じ結果になる(待ちが残っていても、出し直す要求は同じ)。
        /// 履歴が変わった直後は、次の選択で結果が変わりうるので、使い回してはいけない。
        /// GPU の枠が満杯で、細かい group が載せられずに待ち続ける間(Earth で 2026-11-21 に確かめた)も、これで止まったカメラの選び直しを省ける。
        /// </summary>
        public bool Stable{get;private set;}
        /// <summary>最後の選択で細かくした group の数と、前の履歴に比べて増えた数・減った数(Stable が false になる理由を数で見る、診断用)。</summary>
        public int LastRefinedCount{get;private set;}
        public int LastRefinedAdded{get;private set;}
        public int LastRefinedRemoved{get;private set;}
        /// <summary>最後の選択で、選べる区画の上限(maximumSelected)のために細かくするのを見送った group があったか(診断用)。</summary>
        public bool LastCapped{get;private set;}
        /// <summary>最後の選択で residency へ出した要求と印の数。</summary>
        public int RecordedCalls=>callIds.Count;
        private readonly struct Candidate{
            public readonly int Id;public readonly float Error;
            public Candidate(int id,float error){Id=id;Error=error;}
        }
        public IReadOnlyList<int> Selected=>output;
        public IReadOnlyList<int> Complete=>complete;
        public void Select(IVirtualGeometryGeometrySource source,in VirtualGeometryGeometryView view,IVirtualGeometryGeometryResidency residency,
            float targetPixels,float hysteresis,int maximumSelected){
            if(source==null||residency==null){throw new ArgumentNullException();}
            if(!(targetPixels>0)||!float.IsFinite(targetPixels)||hysteresis<0||hysteresis>=1||maximumSelected<source.Roots.Count){throw new ArgumentOutOfRangeException();}
            if(!ReferenceEquals(previousSource,source)||epoch!=source.Epoch){history.Clear();epoch=source.Epoch;previousSource=source;}
            queue.Clear();cut.Clear();refined.Clear();output.Clear();complete.Clear();measured.Clear();
            callIds.Clear();callPriorities.Clear();callIsRequest.Clear();outstanding=false;Settled=false;Stable=false;
            bool ready=true;
            // IReadOnlyList を foreach で回すと、列挙子が毎回ヒープに確保される(毎フレーム・Camera ごと)。番号で回す。
            var roots=source.Roots;
            for(int r=0;r<roots.Count;r++){int id=roots[r];Request(residency,id,float.MaxValue);if(!residency.IsReady(id)){ready=false;}}
            if(!ready){return;}
            graph.Reset(source,in view,residency,this);
            for(int r=0;r<roots.Count;r++){Discover(source,in view,residency,roots[r],targetPixels,hysteresis);}
            int prospective=roots.Count;LastCapped=false;
            while(queue.Count>0){
                Candidate candidate=Pop();int id=candidate.Id;IReadOnlyList<int> inputs;using(InputsMarker.Auto()){inputs=source.Inputs(id);}
                if(inputs==null||inputs.Count==0){continue;}
                if(prospective+inputs.Count-1>maximumSelected){LastCapped=true;continue;}
                bool complete=true;
                for(int i=0;i<inputs.Count;i++){
                    int child=inputs[i];var description=source.Describe(child);
                    // 置換入力は最大 4 個ほどなので、集合を作らず前の入力と見比べる(重複は不正)。
                    bool duplicate=false;for(int earlier=0;earlier<i;earlier++){if(inputs[earlier]==child){duplicate=true;break;}}
                    if(duplicate||description.Parent!=id||description.DetailLevel<=source.Describe(id).DetailLevel){throw new InvalidOperationException("Invalid source replacement graph.");}
                    using(RequestMarker.Auto()){Request(residency,child,candidate.Error);}if(!residency.IsReady(child)){complete=false;outstanding=true;}
                }
                if(!complete){continue;}
                graph.Connect(id,inputs);prospective+=inputs.Count-1;
                for(int i=0;i<inputs.Count;i++){Discover(source,in view,residency,inputs[i],targetPixels,hysteresis);}
            }
            VirtualGeometryGroupCut selected;using(SelectorMarker.Auto()){selected=selector.Select(graph,targetPixels,hysteresis,history);}
            complete.AddRange(selected.Groups);
            OutputMarker.Begin();
            foreach(int id in selected.Groups){
                // 見つけたとき(Discover)に測った答えを使う。選ばれる group は必ず Discover を通っている。
                float screenError;bool visible;
                if(measured.TryGetValue(id,out var known)){screenError=known.Error;visible=known.Visible;}
                else{var group=source.Describe(id);view.Measure(in group,out screenError,out bool inView);visible=inView&&source.IsVisible(id,in view);}
                if(!visible){continue;}
                output.Add(id);Touch(residency,id,screenError);
            }
            OutputMarker.End();
            int refinedCount=0,added=0;bool stable=true;
            foreach(int id in selected.Refined){refinedCount++;if(!history.Contains(id)){stable=false;added++;}}
            if(refinedCount!=history.Count){stable=false;}
            LastRefinedCount=refinedCount;LastRefinedAdded=added;LastRefinedRemoved=history.Count-(refinedCount-added);
            history.Clear();foreach(int id in selected.Refined){history.Add(id);}
            Settled=!outstanding;Stable=stable;
        }
        /// <summary>最後の選択で出した要求と印を、同じ順に出し直す(選択を使い回すフレームで、常駐の印を保つ)。</summary>
        public void Replay(IVirtualGeometryGeometryResidency residency){
            for(int i=0;i<callIds.Count;i++){if(callIsRequest[i]){residency.Request(callIds[i],callPriorities[i]);}else{residency.Touch(callIds[i],callPriorities[i]);}}
        }
        private void Request(IVirtualGeometryGeometryResidency residency,int id,float priority){callIds.Add(id);callPriorities.Add(priority);callIsRequest.Add(true);residency.Request(id,priority);}
        private void Touch(IVirtualGeometryGeometryResidency residency,int id,float priority){callIds.Add(id);callPriorities.Add(priority);callIsRequest.Add(false);residency.Touch(id,priority);}
        private readonly SourceGraph graph=new SourceGraph();
        // Discover で測った、group ごとの見え方の誤差と、見えるか(出力の段で同じ計算を繰り返さないため)。
        private readonly struct Measured{public readonly float Error;public readonly bool Visible;public Measured(float error,bool visible){Error=error;Visible=visible;}}
        private readonly Dictionary<int,Measured> measured=new Dictionary<int,Measured>();
        private readonly VirtualGeometryGroupSelector selector=new VirtualGeometryGroupSelector();
        // 選択の中の内訳(2026-11-22、選択が 1 フレーム約 14 ms で、どこが重いかを分けるため)
        private static readonly Unity.Profiling.ProfilerMarker InputsMarker=new Unity.Profiling.ProfilerMarker("VG.Select.Inputs");
        private static readonly Unity.Profiling.ProfilerMarker RequestMarker=new Unity.Profiling.ProfilerMarker("VG.Select.Request");
        private static readonly Unity.Profiling.ProfilerMarker SelectorMarker=new Unity.Profiling.ProfilerMarker("VG.Select.Selector");
        private static readonly Unity.Profiling.ProfilerMarker OutputMarker=new Unity.Profiling.ProfilerMarker("VG.Select.Output");
        private static readonly Unity.Profiling.ProfilerMarker ErrorMarker=new Unity.Profiling.ProfilerMarker("VG.Select.Error");
        private static readonly Unity.Profiling.ProfilerMarker VisibleMarker=new Unity.Profiling.ProfilerMarker("VG.Select.Visible");
        private static readonly Unity.Profiling.ProfilerMarker TouchMarker=new Unity.Profiling.ProfilerMarker("VG.Select.Touch");
        private void Discover(IVirtualGeometryGeometrySource source,in VirtualGeometryGeometryView view,IVirtualGeometryGeometryResidency residency,int id,float target,float hysteresis){
            ErrorMarker.Begin();
            var group=source.Describe(id);bool forced=source is IVirtualGeometryProtectedGroups protection&&protection.MustRefine(id);
            view.Measure(in group,out float screenError,out bool inView);
            float error=forced?float.MaxValue:screenError;graph.Add(id,error);
            ErrorMarker.End();
            bool selfVisible;using(VisibleMarker.Auto()){selfVisible=inView&&source.IsVisible(id,in view);}
            measured[id]=new Measured(screenError,selfVisible);
            if(!(forced||selfVisible)){return;}
            using(TouchMarker.Auto()){Touch(residency,id,error);}
            if(group.CanRefine&&(forced||VirtualGeometryReplacement.WantsRefinement(error,target,hysteresis,history.Contains(id)))){Push(new Candidate(id,error));}
        }
        /// <summary>生成済みの疎な置換graphを、通常mesh DAGと同じ選択器へ渡す。</summary>
        private sealed class SourceGraph:IVirtualGeometryGroupGraph{
            private IVirtualGeometryGeometrySource source;private IVirtualGeometryGeometryResidency residency;private VirtualGeometryGeometryCut owner;
            private readonly List<int> order=new List<int>();private readonly Dictionary<int,float> errors=new Dictionary<int,float>();
            private readonly Dictionary<int,IReadOnlyList<int>> inputs=new Dictionary<int,IReadOnlyList<int>>();private readonly HashSet<int> roots=new HashSet<int>();
            public IReadOnlyList<int> CoarseToFine=>order;
            internal void Reset(IVirtualGeometryGeometrySource source,in VirtualGeometryGeometryView view,IVirtualGeometryGeometryResidency residency,VirtualGeometryGeometryCut owner){
                this.source=source;this.residency=residency;this.owner=owner;order.Clear();errors.Clear();inputs.Clear();roots.Clear();var sourceRoots=source.Roots;for(int r=0;r<sourceRoots.Count;r++){roots.Add(sourceRoots[r]);}
            }
            internal void Add(int id,float error){if(errors.ContainsKey(id)){throw new InvalidOperationException("A source output is discovered twice.");}order.Add(id);errors.Add(id,error);}
            internal void Connect(int id,IReadOnlyList<int> children){inputs.Add(id,children);}
            public int OutputCount(int group)=>1;
            public int OutputId(int group,int output)=>group;
            public int Consumer(int group,int output)=>source.Describe(group).Parent;
            public int InputCount(int group)=>inputs.TryGetValue(group,out var children)?children.Count:0;
            public int Input(int group,int input)=>inputs[group][input];
            public bool IsRoot(int group)=>roots.Contains(group);
            public bool IsResident(int group)=>residency.IsReady(group);
            public float ScreenError(int group)=>errors[group];
            public void Feedback(int group,float priority,bool missing){if(missing){owner.outstanding=true;owner.Request(residency,group,priority);}else{owner.Touch(residency,group,priority);}}
        }
        private static bool Before(Candidate a,Candidate b)=>a.Error>b.Error||(a.Error==b.Error&&a.Id<b.Id);
        private void Push(Candidate value){
            int i=queue.Count;queue.Add(value);
            while(i>0){int p=(i-1)/2;if(!Before(queue[i],queue[p])){break;}(queue[i],queue[p])=(queue[p],queue[i]);i=p;}
        }
        private Candidate Pop(){
            Candidate value=queue[0];int last=queue.Count-1;queue[0]=queue[last];queue.RemoveAt(last);int i=0;
            while(true){int l=i*2+1,r=l+1,b=i;if(l<last&&Before(queue[l],queue[b])){b=l;}if(r<last&&Before(queue[r],queue[b])){b=r;}if(b==i){break;}(queue[i],queue[b])=(queue[b],queue[i]);i=b;}
            return value;
        }
    }

    /// <summary>静的meshのCPU参照と手続きmeshが共有する誤差/ヒステリシス契約。</summary>
    public static class VirtualGeometryReplacement{
        public static bool WantsRefinement(float error,float target,float hysteresis,bool wasRefined){
            if(float.IsNaN(error)||error<0||!float.IsFinite(target)||target<0||hysteresis<0||hysteresis>=1){throw new ArgumentOutOfRangeException();}
            return error>target*(wasRefined?1-hysteresis:1+hysteresis);
        }
    }
}
