using System;
using System.Collections.Generic;

namespace Omni.Exploration{
    public enum ExplorationCommand{Frame,Approach,Land,Back,Forward,Cancel}

    /// <summary>host固有の移動能力。選択と移動開始を別の呼出しにし、編集Viewには実装を渡さない。</summary>
    public interface IExplorationNavigator{
        bool Moving{get;}
        bool CanBegin(ExplorationTarget target,ExplorationAction action);
        void Select(ExplorationTarget target);
        bool Begin(ExplorationTarget target,ExplorationAction action);
        void Cancel();
    }

    /// <summary>現在ページの派生表示。IDとcatalog項目はprofileが変わっても同じ正本を指す。</summary>
    public sealed class ExplorationPage{
        public IReadOnlyList<ExplorationTarget> Items{get;}
        public int TotalMatches{get;}
        public int Offset{get;}
        public int PageSize{get;}
        internal ExplorationPage(List<ExplorationTarget> items,int matches,int offset,int pageSize){this.Items=items.AsReadOnly();this.TotalMatches=matches;this.Offset=offset;this.PageSize=pageSize;}
    }

    /// <summary>Runtimeと各SceneViewで個別に所有する検索/ID選択/履歴/明示command。</summary>
    public interface IExplorationSession:IDisposable{
        event Action Changed;
        ExplorationTarget Current{get;}
        ExplorationProfile Profile{get;}
        string Query{get;}
        ExplorationPage Page{get;}
        /// <summary>現在の条件に一致する全対象。条件変更まで同じ読み取り専用スナップショット。</summary>
        IReadOnlyList<ExplorationTarget> Matches{get;}
        /// <summary>ページ外を含む既知対象を参照し、状態を変更しない。</summary>
        bool TryGetTarget(ExplorationTargetId id,out ExplorationTarget target);
        bool Moving{get;}
        bool CanBack{get;}
        bool CanForward{get;}
        void SetProfile(ExplorationProfile profile);
        void SetQuery(string query);
        void SetPage(int offset);
        bool Select(ExplorationTargetId id);
        bool ActivateTarget(ExplorationTargetId id);
        ExplorationAction? LastActivationAction{get;}
        string NavigationNotice{get;}
        bool CanExecute(ExplorationCommand command);
        bool Execute(ExplorationCommand command);
        void RefreshNavigation();
    }

    /// <summary>全catalogを検索し、一覧は最大100行のページに制限する。選択/履歴はカメラ移動を開始しない。</summary>
    public sealed class ExplorationSession:IExplorationSession{
        private readonly List<ExplorationTarget> all=new List<ExplorationTarget>();
        private readonly Dictionary<ExplorationTargetId,ExplorationTarget> byId=new Dictionary<ExplorationTargetId,ExplorationTarget>();
        private readonly List<ExplorationTargetId> history=new List<ExplorationTargetId>();
        private readonly IExplorationNavigator navigator;
        private readonly int pageSize;
        private int cursor=-1,offset,capabilities;
        private bool disposed;
        private ExplorationTargetId activatedId;
        public ExplorationAction? LastActivationAction{get;private set;}
        public string NavigationNotice{get;private set;}
        public event Action Changed;
        public ExplorationTarget Current=>this.cursor>=0&&!this.history[this.cursor].IsEmpty?this.byId[this.history[this.cursor]]:null;
        public ExplorationProfile Profile{get;private set;}=ExplorationProfile.Representative;
        public string Query{get;private set;}=string.Empty;
        public ExplorationPage Page{get;private set;}
        public IReadOnlyList<ExplorationTarget> Matches{get;private set;}
        public bool Moving=>!this.disposed&&this.navigator!=null&&this.navigator.Moving;
        public bool CanBack=>this.cursor>0;
        public bool CanForward=>this.cursor+1<this.history.Count;
        public bool TryGetTarget(ExplorationTargetId id,out ExplorationTarget target){this.RequireActive();return this.byId.TryGetValue(id,out target);}
        public ExplorationSession(IExplorationCatalog catalog,IExplorationNavigator navigator=null,int pageSize=32){
            if(catalog==null){throw new ArgumentNullException(nameof(catalog));}
            if(pageSize<1||pageSize>100){throw new ArgumentOutOfRangeException(nameof(pageSize));}
            this.navigator=navigator;this.pageSize=pageSize;
            foreach(ExplorationTarget target in catalog.All){this.byId.Add(target.Id,target);this.all.Add(target);}
            this.RebuildMatches();this.RebuildPage();this.capabilities=this.Capabilities();
        }
        public void SetProfile(ExplorationProfile profile){
            if(!Enum.IsDefined(typeof(ExplorationProfile),profile)){throw new ArgumentOutOfRangeException(nameof(profile));}
            this.RequireActive();if(this.Profile==profile){return;}this.Profile=profile;this.offset=0;this.RebuildMatches();this.RebuildPage();this.Notify();
        }
        public void SetQuery(string query){this.RequireActive();query=(query??string.Empty).Trim();if(this.Query==query){return;}this.Query=query;this.offset=0;this.RebuildMatches();this.RebuildPage();this.Notify();}
        public void SetPage(int offset){this.RequireActive();if(offset<0){throw new ArgumentOutOfRangeException(nameof(offset));}this.offset=offset;this.RebuildPage();this.Notify();}
        private bool MatchesTarget(ExplorationTarget target){
            if(this.Query.Length>0){return target.SearchName.IndexOf(this.Query,StringComparison.OrdinalIgnoreCase)>=0||target.Id.Value.IndexOf(this.Query,StringComparison.OrdinalIgnoreCase)>=0;}
            return this.Profile==ExplorationProfile.Full||this.Profile==ExplorationProfile.Standard&&target.LegacyBody>=0||this.Profile==ExplorationProfile.Representative&&target.Representative;
        }
        private void RebuildMatches(){var result=new List<ExplorationTarget>();foreach(var target in this.all){if(this.MatchesTarget(target))result.Add(target);}this.Matches=result.AsReadOnly();}
        private void RebuildPage(){
            int total=this.Matches.Count;
            this.offset=total==0?0:Math.Min(this.offset,((total-1)/this.pageSize)*this.pageSize);
            int index=0;var items=new List<ExplorationTarget>(this.pageSize);
            foreach(ExplorationTarget target in this.Matches){if(index++>=this.offset&&items.Count<this.pageSize){items.Add(target);}}
            this.Page=new ExplorationPage(items,total,this.offset,this.pageSize);
        }
        /// <summary>空IDは選択解除。未知IDは拒否する。profile外の既知IDも選べる。</summary>
        public bool Select(ExplorationTargetId id){
            this.RequireActive();if(!id.IsEmpty&&!this.byId.ContainsKey(id)){return false;}
            ExplorationTargetId previous=this.Current?.Id??default;if(previous==id){return true;}
            if(this.CanForward){this.history.RemoveRange(this.cursor+1,this.history.Count-this.cursor-1);}
            this.history.Add(id);if(this.history.Count>64){this.history.RemoveAt(0);}this.cursor=this.history.Count-1;
            this.activatedId=default;this.LastActivationAction=null;this.NavigationNotice=null;
            this.navigator?.Select(this.Current);this.Notify();return true;
        }
        /// <summary>天体ボタンの確定操作。別対象は全体表示、同じ対象は全体と地表（未対応なら安全な近景）を交互に要求する。</summary>
        public bool ActivateTarget(ExplorationTargetId id){
            this.RequireActive();
            if(id.IsEmpty||!this.byId.ContainsKey(id)){return false;}
            bool same=this.Current?.Id==id&&this.activatedId==id;
            if(!this.Select(id)){return false;}
            ExplorationAction action=same&&this.LastActivationAction==ExplorationAction.Frame
                ?this.navigator!=null&&this.navigator.CanBegin(this.Current,ExplorationAction.Land)?ExplorationAction.Land:ExplorationAction.Approach
                :ExplorationAction.Frame;
            if(this.navigator==null||!this.navigator.CanBegin(this.Current,action)||!this.navigator.Begin(this.Current,action)){
                this.NavigationNotice="Navigation unavailable";this.Notify();return false;
            }
            this.activatedId=id;this.LastActivationAction=action;this.NavigationNotice=null;this.Notify();return true;
        }
        public bool CanExecute(ExplorationCommand command){
            if(this.disposed){return false;}
            if(command==ExplorationCommand.Back){return this.CanBack;}
            if(command==ExplorationCommand.Forward){return this.CanForward;}
            if(command==ExplorationCommand.Cancel){return this.Moving;}
            return this.Current!=null&&this.navigator!=null&&this.TryAction(command,out ExplorationAction action)&&this.navigator.CanBegin(this.Current,action);
        }
        public bool Execute(ExplorationCommand command){
            this.RequireActive();if(!this.CanExecute(command)){return false;}
            if(command==ExplorationCommand.Back||command==ExplorationCommand.Forward){this.cursor+=command==ExplorationCommand.Back?-1:1;this.activatedId=default;this.LastActivationAction=null;this.NavigationNotice=null;
            this.navigator?.Select(this.Current);this.Notify();return true;}
            if(command==ExplorationCommand.Cancel){this.navigator.Cancel();this.Notify();return true;}
            this.TryAction(command,out ExplorationAction action);bool started=this.navigator.Begin(this.Current,action);this.Notify();return started;
        }
        private bool TryAction(ExplorationCommand command,out ExplorationAction action){
            switch(command){case ExplorationCommand.Frame:action=ExplorationAction.Frame;return true;case ExplorationCommand.Approach:action=ExplorationAction.Approach;return true;case ExplorationCommand.Land:action=ExplorationAction.Land;return true;default:action=default;return false;}
        }
        private int Capabilities(){int value=this.Moving?1:0;foreach(ExplorationCommand command in Enum.GetValues(typeof(ExplorationCommand))){if(this.CanExecute(command)){value|=1<<((int)command+1);}}return value;}
        public void RefreshNavigation(){if(this.disposed){return;}int current=this.Capabilities();if(current!=this.capabilities){this.Notify();}}
        private void Notify(){this.capabilities=this.Capabilities();this.Changed?.Invoke();}
        private void RequireActive(){if(this.disposed){throw new ObjectDisposedException(nameof(ExplorationSession));}}
        public void Dispose(){if(this.disposed){return;}this.disposed=true;this.Changed=null;}
    }
}
