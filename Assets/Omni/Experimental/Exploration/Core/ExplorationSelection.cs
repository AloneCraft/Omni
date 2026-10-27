using System;
using System.Collections.Generic;

namespace Omni.Exploration{
    /// <summary>hostごとの選択・操作状態。選択だけではカメラを動かさず、履歴を他Viewと共有しない。</summary>
    public sealed class ExplorationSelection{
        private readonly List<ExplorationTarget> history=new List<ExplorationTarget>();
        private int cursor=-1;
        public event Action Changed;
        public ExplorationTarget Current=>this.cursor>=0?this.history[this.cursor]:null;
        public ExplorationTargetId Selected=>this.Current?.Id??default;
        public bool Moving{get;private set;}
        public ExplorationAction Action{get;private set;}
        public bool CanBack=>this.cursor>0;
        public bool CanForward=>this.cursor+1<this.history.Count;
        public void Select(ExplorationTarget target){
            if(target==null){throw new ArgumentNullException(nameof(target));}
            if(this.Selected==target.Id){return;}
            this.Moving=false;
            if(this.CanForward){this.history.RemoveRange(this.cursor+1,this.history.Count-this.cursor-1);}
            this.history.Add(target);
            if(this.history.Count>64){this.history.RemoveAt(0);}
            this.cursor=this.history.Count-1;this.Changed?.Invoke();
        }
        public bool Back(){if(!this.CanBack){return false;}this.Moving=false;this.cursor--;this.Changed?.Invoke();return true;}
        public bool Forward(){if(!this.CanForward){return false;}this.Moving=false;this.cursor++;this.Changed?.Invoke();return true;}
        public bool BeginMove(ExplorationAction action){if(this.Current==null||action==ExplorationAction.Land&&!this.Current.CanLand){return false;}this.Action=action;this.Moving=true;this.Changed?.Invoke();return true;}
        public void Cancel(){if(!this.Moving){return;}this.Moving=false;this.Changed?.Invoke();}
        public void Complete(){this.Cancel();}
    }
}
