using System;
using UnityEngine;

namespace Omni.VirtualObject{
    /// <summary>
    /// <see cref="Behaviour"/>（MonoBehaviour など）を 1 つの段の表現にする。描く物を持たず、振る舞い（Script）の有効化だけを段に結びつける:
    /// Show で <c>enabled = true</c> にして開始のコールバック、Hide で終了のコールバックを呼んで <c>enabled = false</c> にする。
    /// 既存の Behaviour を渡すか、準備で作る関数を渡す（作った Behaviour は無効のまま受け取る）。
    /// 開始のコールバックが例外を投げたときは、有効化を取り消して例外を投げ直す（Fail Closed。コントローラが今の段を保つ）。
    /// </summary>
    public sealed class ScriptRepresentation:IVirtualRepresentation{
        private readonly Func<Behaviour> factory;
        private readonly Action<Behaviour> onStart;
        private readonly Action<Behaviour> onStop;
        private Behaviour behaviour;
        private bool shown;

        public ScriptRepresentation(Behaviour behaviour,Action<Behaviour> onStart=null,Action<Behaviour> onStop=null){
            this.behaviour=behaviour!=null?behaviour:throw new ArgumentNullException(nameof(behaviour));
            this.onStart=onStart;this.onStop=onStop;
            if(behaviour.enabled&&!this.shown){behaviour.enabled=false;}
        }

        public ScriptRepresentation(Func<Behaviour> factory,Action<Behaviour> onStart=null,Action<Behaviour> onStop=null){
            this.factory=factory??throw new ArgumentNullException(nameof(factory));
            this.onStart=onStart;this.onStop=onStop;
        }

        public Behaviour Behaviour=>VirtualObjectUtility.Alive(this.behaviour)?this.behaviour:null;

        public bool IsReady=>VirtualObjectUtility.Alive(this.behaviour);
        public bool IsShown=>this.shown&&this.IsReady;
        public int TriangleCount=>0;
        public long ByteCount=>0;

        public void Prepare(){
            if(this.IsReady||this.factory==null){return;}
            Behaviour made=this.factory();
            if(made==null){return;}
            made.enabled=false;
            this.behaviour=made;
        }

        public void Show(){
            if(!this.IsReady){throw new InvalidOperationException("Script の表現を、準備ができる前に Show しました。");}
            this.behaviour.enabled=true;
            try{
                this.onStart?.Invoke(this.behaviour);
            }catch{
                if(VirtualObjectUtility.Alive(this.behaviour)){this.behaviour.enabled=false;}
                throw;
            }
            this.shown=true;
        }

        public void Hide(){
            if(!this.shown){return;}
            this.shown=false;
            if(!VirtualObjectUtility.Alive(this.behaviour)){return;}
            try{
                this.onStop?.Invoke(this.behaviour);
            }finally{
                if(VirtualObjectUtility.Alive(this.behaviour)){this.behaviour.enabled=false;}
            }
        }
    }
}
