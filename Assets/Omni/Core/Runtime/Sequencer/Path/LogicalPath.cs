using System;
using System.Collections.Generic;
using L=Omni.Logical;

namespace Omni.Sequencer.Path{
    /// <summary>意図の錨。座標の意味は利用者(アプリ)の解決器が決める。Core は天体を知らない。</summary>
    public enum LogicalPathAnchorKind{
        /// <summary>絶対座標。<see cref="LogicalPathIntent.Offset"/> がそのまま位置になる。</summary>
        Absolute,
        /// <summary>錨(例: 天体)と一緒に回る座標系。</summary>
        AnchorFixed,
        /// <summary>錨の位置にだけ追従し、向きは絶対座標のまま。</summary>
        AnchorRelative,
    }
    /// <summary>錨に対する位置の表し方。</summary>
    public enum LogicalPathPlacement{
        /// <summary>錨からの相対オフセット(<see cref="LogicalPathIntent.Offset"/>)。</summary>
        Offset,
        /// <summary>錨の表面の方向(<see cref="LogicalPathIntent.Direction"/>、単位ベクトル)と、地面からの高度。地面の高さは解決器が当てはめる。</summary>
        SurfaceAltitude,
    }

    /// <summary>
    /// 経路のある時刻の「意図」。地面の高さや錨の現在姿勢を含まない(後から届いて変わる値は解決器が当てはめる)。
    /// 時刻だけで決まり、経路の開始後に変わらない。
    /// </summary>
    public readonly struct LogicalPathIntent:IEquatable<LogicalPathIntent>{
        public readonly LogicalPathAnchorKind AnchorKind;
        /// <summary>アプリが決める錨の番号(例: 天体)。Absolute では使わない。</summary>
        public readonly int Anchor;
        public readonly LogicalPathPlacement Placement;
        public readonly L.Vector3 Offset;
        public readonly L.Vector3 Direction;
        public readonly L.Scalar Altitude;
        /// <summary>錨の座標系での向き。</summary>
        public readonly L.Quaternion Rotation;
        /// <summary>縦の画角(度)。0 は変えない。</summary>
        public readonly float FieldOfView;

        private LogicalPathIntent(LogicalPathAnchorKind kind,int anchor,LogicalPathPlacement placement,in L.Vector3 offset,in L.Vector3 direction,in L.Scalar altitude,in L.Quaternion rotation,float fieldOfView){
            if(!float.IsFinite(fieldOfView)||fieldOfView<0||fieldOfView>=180)throw new ArgumentOutOfRangeException(nameof(fieldOfView));
            this.AnchorKind=kind;this.Anchor=anchor;this.Placement=placement;this.Offset=offset;this.Direction=direction;this.Altitude=altitude;this.Rotation=rotation;this.FieldOfView=fieldOfView;
        }
        public static LogicalPathIntent AtOffset(LogicalPathAnchorKind kind,int anchor,in L.Vector3 offset,in L.Quaternion rotation,float fieldOfView=0)=>
            new LogicalPathIntent(kind,anchor,LogicalPathPlacement.Offset,offset,L.Vector3.Zero,L.Scalar.Zero,rotation,fieldOfView);
        public static LogicalPathIntent AtSurface(LogicalPathAnchorKind kind,int anchor,in L.Vector3 direction,in L.Scalar altitude,in L.Quaternion rotation,float fieldOfView=0){
            if(kind==LogicalPathAnchorKind.Absolute)throw new ArgumentException("Surface placement needs an anchor.",nameof(kind));
            return new LogicalPathIntent(kind,anchor,LogicalPathPlacement.SurfaceAltitude,L.Vector3.Zero,direction,altitude,rotation,fieldOfView);
        }
        public bool Equals(LogicalPathIntent other)=>this.AnchorKind==other.AnchorKind&&this.Anchor==other.Anchor&&this.Placement==other.Placement&&this.Offset.Equals(other.Offset)&&this.Direction.Equals(other.Direction)&&this.Altitude.Equals(other.Altitude)&&this.Rotation.Equals(other.Rotation)&&this.FieldOfView.Equals(other.FieldOfView);
        public override bool Equals(object obj)=>obj is LogicalPathIntent other&&this.Equals(other);
        public override int GetHashCode()=>HashCode.Combine(this.AnchorKind,this.Anchor,this.Placement,this.Offset,this.Direction,this.Altitude,this.Rotation,this.FieldOfView);
    }

    /// <summary>解決済みの姿勢。位置・回転は Logical の raw を正本にする。</summary>
    public readonly struct LogicalPose{
        public readonly L.Position3 Position;
        public readonly L.Quaternion Rotation;
        /// <summary>縦の画角(度)。0 は変えない。</summary>
        public readonly float FieldOfView;
        public LogicalPose(in L.Position3 position,in L.Quaternion rotation,float fieldOfView=0){this.Position=position;this.Rotation=rotation;this.FieldOfView=fieldOfView;}
    }

    /// <summary>時刻(秒) → 意図。開始時に確定し、途中で変えない純関数。</summary>
    public interface ILogicalPath{
        double Duration{get;}
        bool TryEvaluate(double seconds,out LogicalPathIntent intent);
    }
    /// <summary>意図 → Logical の姿勢。予測と配置が同じ解決器を通る。</summary>
    public interface ILogicalPathResolver{
        bool TryResolve(in LogicalPathIntent intent,out LogicalPose pose);
    }
    /// <summary>移動の許可。要求した秒数のうち、今回進めてよい秒数を返す。</summary>
    public interface ILogicalPathGate{
        LogicalPathPermit Request(ILogicalPath path,double pathSeconds,double requestedSeconds);
    }
    public readonly struct LogicalPathPermit{
        public readonly double AllowedSeconds;
        /// <summary>null なら成功。値があれば経路を有限に終える理由。</summary>
        public readonly string Failure;
        public LogicalPathPermit(double allowedSeconds,string failure=null){
            if(!double.IsFinite(allowedSeconds)||allowedSeconds<0)throw new ArgumentOutOfRangeException(nameof(allowedSeconds));
            this.AllowedSeconds=allowedSeconds;this.Failure=failure;
        }
        public static LogicalPathPermit Allow(double seconds)=>new LogicalPathPermit(seconds);
        public static LogicalPathPermit Fail(string reason)=>new LogicalPathPermit(0,string.IsNullOrEmpty(reason)?"failed":reason);
    }
    /// <summary>先読みの受け口。要点を予算内で処理し、処理しきれなかった数を返す。</summary>
    public interface ILogicalPathLookahead{
        int Offer(IReadOnlyList<LogicalPathKeypoint> keypoints);
    }

    /// <summary>先読みの要点。</summary>
    public readonly struct LogicalPathKeypoint{
        public readonly double Seconds;
        public readonly LogicalPathIntent Intent;
        /// <summary>再生位置から、この要点の時刻までの余裕(秒)。差し出すときに更新する。</summary>
        public readonly double Slack;
        /// <summary>画面への寄与の目安(大きいほど先に読む)。</summary>
        public readonly double Contribution;
        public readonly bool Arrival;
        public LogicalPathKeypoint(double seconds,in LogicalPathIntent intent,double slack,double contribution,bool arrival){this.Seconds=seconds;this.Intent=intent;this.Slack=slack;this.Contribution=contribution;this.Arrival=arrival;}
        public LogicalPathKeypoint WithSlack(double slack)=>new LogicalPathKeypoint(this.Seconds,this.Intent,slack,this.Contribution,this.Arrival);
    }

    /// <summary>
    /// 経路を解析して先読みの要点を作る。区切りは時間の等分ではなく、高度が半分(または倍)になるごと、
    /// 視線が画角の1/4回るごと、錨が変わるごと。解析だけに double を使い、要点の意図は経路の値をそのまま持つ。
    /// </summary>
    public static class LogicalPathKeypointPlanner{
        public const int DefaultSamples=512,DefaultMaximumKeypoints=256;
        public const float DefaultFieldOfView=60;

        public static List<LogicalPathKeypoint> Plan(ILogicalPath path,int samples=DefaultSamples,int maximumKeypoints=DefaultMaximumKeypoints,float defaultFieldOfView=DefaultFieldOfView){
            if(path==null)throw new ArgumentNullException(nameof(path));
            if(samples<2)throw new ArgumentOutOfRangeException(nameof(samples));
            if(maximumKeypoints<2)throw new ArgumentOutOfRangeException(nameof(maximumKeypoints));
            double duration=path.Duration;
            if(!double.IsFinite(duration)||duration<0)throw new ArgumentOutOfRangeException(nameof(path),"Path duration must be finite and non-negative.");
            var result=new List<LogicalPathKeypoint>();
            if(!path.TryEvaluate(0,out var first))throw new InvalidOperationException("Path cannot be evaluated at 0 s.");
            Add(result,0,first,false);
            var last=first;
            for(int i=1;i<samples;i++){
                double seconds=duration*i/(samples-1);
                if(!path.TryEvaluate(seconds,out var intent))throw new InvalidOperationException(FormattableString.Invariant($"Path cannot be evaluated at {seconds} s."));
                bool end=i==samples-1;
                if(end||Boundary(last,intent,defaultFieldOfView)){Add(result,seconds,intent,end);last=intent;}
            }
            if(result.Count>maximumKeypoints)result=Thin(result,maximumKeypoints);
            return result;
        }

        private static void Add(List<LogicalPathKeypoint> list,double seconds,in LogicalPathIntent intent,bool arrival)=>list.Add(new LogicalPathKeypoint(seconds,intent,seconds,Contribution(intent),arrival));

        /// <summary>地面に近いほど画面の変化が大きい。高度を持たない意図は 0。</summary>
        private static double Contribution(in LogicalPathIntent intent){
            if(intent.Placement!=LogicalPathPlacement.SurfaceAltitude||!intent.Altitude.TryToDouble(out double altitude))return 0;
            return 1/(1+Math.Max(0,altitude));
        }

        internal static bool Boundary(in LogicalPathIntent from,in LogicalPathIntent to,float defaultFieldOfView){
            if(from.AnchorKind!=to.AnchorKind||from.Anchor!=to.Anchor||from.Placement!=to.Placement)return true;
            if(to.Placement==LogicalPathPlacement.SurfaceAltitude&&from.Altitude.TryToDouble(out double a)&&to.Altitude.TryToDouble(out double b)){
                double low=Math.Max(Math.Min(a,b),1e-3),high=Math.Max(Math.Max(a,b),1e-3);
                if(high>=2*low)return true;
            }
            float fov=to.FieldOfView>0?to.FieldOfView:from.FieldOfView>0?from.FieldOfView:defaultFieldOfView;
            return AngleDegrees(from.Rotation,to.Rotation)>=fov/4;
        }

        /// <summary>2つの向きの間の角度(度)。要点の区切りの判定だけに使う(位置の計算には使わない)。</summary>
        internal static double AngleDegrees(in L.Quaternion a,in L.Quaternion b){
            if(!a.TryToFloat4(out float ax,out float ay,out float az,out float aw)||!b.TryToFloat4(out float bx,out float by,out float bz,out float bw))return 180;
            double dot=Math.Abs((double)ax*bx+(double)ay*by+(double)az*bz+(double)aw*bw);
            return 2*Math.Acos(Math.Min(1,dot))*180/Math.PI;
        }

        /// <summary>多すぎる要点を、始点・到着・錨の変化を残して等間隔に間引く。</summary>
        private static List<LogicalPathKeypoint> Thin(List<LogicalPathKeypoint> list,int maximum){
            var keep=new List<LogicalPathKeypoint>(maximum);
            double step=(list.Count-1)/(double)(maximum-1);
            for(int i=0;i<maximum;i++)keep.Add(list[(int)Math.Round(i*step)]);
            return keep;
        }
    }

    /// <summary>
    /// 経路の再生器(Unity に依存しない)。時計はゲートが許可した秒数だけ進む。先行カーソルは再生位置から
    /// <see cref="HorizonSeconds"/> 先までの要点を、期限の近い順・画面への寄与が大きい順に差し出す。時計が止まっている間も差し出し続ける。
    /// 失敗(ゲートの理由、経路の評価失敗)は有限に終える。
    /// </summary>
    public sealed class LogicalPathPlayer{
        private readonly ILogicalPath m_Path;
        private readonly ILogicalPathGate m_Gate;
        private readonly ILogicalPathLookahead m_Lookahead;
        private readonly List<LogicalPathKeypoint> m_Keypoints;
        private readonly bool[] m_Done;
        private readonly List<LogicalPathKeypoint> m_Offer=new List<LogicalPathKeypoint>();
        private double m_Horizon=1;

        public LogicalPathPlayer(ILogicalPath path,ILogicalPathGate gate,ILogicalPathLookahead lookahead=null,IReadOnlyList<LogicalPathKeypoint> keypoints=null){
            this.m_Path=path??throw new ArgumentNullException(nameof(path));
            this.m_Gate=gate??throw new ArgumentNullException(nameof(gate));
            this.m_Lookahead=lookahead;
            this.m_Keypoints=keypoints!=null?new List<LogicalPathKeypoint>(keypoints):LogicalPathKeypointPlanner.Plan(path);
            this.m_Done=new bool[this.m_Keypoints.Count];
        }

        public ILogicalPath Path=>this.m_Path;
        public double Elapsed{get;private set;}
        public bool Finished=>this.Failure!=null||this.Elapsed>=this.m_Path.Duration;
        public string Failure{get;private set;}
        public IReadOnlyList<LogicalPathKeypoint> Keypoints=>this.m_Keypoints;
        /// <summary>直前の差し出しで処理されなかった要点の数。</summary>
        public int PendingKeypoints{get;private set;}
        /// <summary>先読みする長さ(秒)。生成の遅れの実測から伸び縮みさせる。</summary>
        public double HorizonSeconds{
            get=>this.m_Horizon;
            set{if(!double.IsFinite(value)||value<0)throw new ArgumentOutOfRangeException(nameof(value));this.m_Horizon=value;}
        }

        /// <summary>要点が処理済みか(テスト・診断用)。</summary>
        public bool IsKeypointDone(int index)=>this.m_Done[index];

        /// <summary>実時間 <paramref name="deltaSeconds"/> 分を要求し、許可された秒数だけ進める。進んだ秒数を返す。</summary>
        public double Advance(double deltaSeconds){
            if(!double.IsFinite(deltaSeconds)||deltaSeconds<0)throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            if(this.Finished)return 0;
            this.OfferKeypoints();
            double remaining=this.m_Path.Duration-this.Elapsed,requested=Math.Min(deltaSeconds,remaining);
            if(requested<=0)return 0;
            var permit=this.m_Gate.Request(this.m_Path,this.Elapsed,requested);
            if(permit.Failure!=null){this.Failure=permit.Failure;return 0;}
            double step=Math.Min(permit.AllowedSeconds,requested);
            this.Elapsed=step>=remaining?this.m_Path.Duration:this.Elapsed+step;
            this.OfferKeypoints();
            return step;
        }

        /// <summary>現在の再生位置の意図。</summary>
        public bool TryCurrentIntent(out LogicalPathIntent intent)=>this.m_Path.TryEvaluate(this.Elapsed,out intent);

        /// <summary>経路を外から止める(操作による中断など)。</summary>
        public void Abort(string reason){if(this.Failure==null)this.Failure=string.IsNullOrEmpty(reason)?"aborted":reason;}

        private void OfferKeypoints(){
            if(this.m_Lookahead==null){this.PendingKeypoints=0;return;}
            this.m_Offer.Clear();var indices=new List<int>();
            double limit=this.Elapsed+this.m_Horizon;
            for(int i=0;i<this.m_Keypoints.Count;i++){
                if(this.m_Done[i])continue;
                var point=this.m_Keypoints[i];
                // 通り過ぎた要点は読まない。到着地点は最初から読む(足元を早く揃える)。
                if(point.Seconds<this.Elapsed&&!point.Arrival){this.m_Done[i]=true;continue;}
                if(!point.Arrival&&point.Seconds>limit)continue;
                indices.Add(i);
            }
            indices.Sort((a,b)=>Compare(this.m_Keypoints[a],this.m_Keypoints[b]));
            foreach(int i in indices)this.m_Offer.Add(this.m_Keypoints[i].WithSlack(Math.Max(0,this.m_Keypoints[i].Seconds-this.Elapsed)));
            if(this.m_Offer.Count==0){this.PendingKeypoints=0;return;}
            int unprocessed=Math.Clamp(this.m_Lookahead.Offer(this.m_Offer),0,this.m_Offer.Count);
            for(int k=0;k<this.m_Offer.Count-unprocessed;k++)this.m_Done[indices[k]]=true;
            this.PendingKeypoints=unprocessed;
        }

        /// <summary>到着地点が最優先。次に期限の近い順、同じなら寄与の大きい順、最後に時刻順(決定的)。</summary>
        private static int Compare(in LogicalPathKeypoint a,in LogicalPathKeypoint b){
            if(a.Arrival!=b.Arrival)return a.Arrival?-1:1;
            int bySeconds=a.Seconds.CompareTo(b.Seconds);
            if(bySeconds!=0)return bySeconds;
            return b.Contribution.CompareTo(a.Contribution);
        }
    }
}
