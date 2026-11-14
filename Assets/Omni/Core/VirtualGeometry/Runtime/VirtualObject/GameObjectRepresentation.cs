using System;
using UnityEngine;

namespace Omni.VirtualObject{
    /// <summary><see cref="GameObjectRepresentation"/> が、描くのをやめたときに instance をどうするか。</summary>
    public enum VirtualHideMode{
        /// <summary>SetActive(false) にして持ち続ける（再び上がるときは準備が要らない。メモリは残る）。</summary>
        Deactivate,
        /// <summary>破棄する（メモリは返る。再び上がるときは準備し直す）。</summary>
        Destroy,
    }

    /// <summary>GameObject のインスタンスの供給元。準備（生成）を非同期にしたいときに、表現から切り離す。</summary>
    public interface IGameObjectSource{
        /// <summary>生成を始める（冪等）。</summary>
        void Begin();

        /// <summary>
        /// 生成が終わっていれば instance を渡して true（所有は呼び出し側へ移る。次の Begin は新しく作る）。まだなら false。
        /// instance は非アクティブにして受け取ること（表現が SetActive(false) を保証する）。
        /// </summary>
        bool TryTake(out GameObject instance);

        /// <summary>準備中の生成を捨てる（冪等）。</summary>
        void Cancel();
    }

    /// <summary>delegate で同期に作る供給元（Begin で作り、すぐ TryTake できる）。EditMode のテストと、軽い生成に使う。</summary>
    public sealed class DelegateGameObjectSource:IGameObjectSource{
        private readonly Func<GameObject> factory;
        private GameObject made;

        public DelegateGameObjectSource(Func<GameObject> factory){
            this.factory=factory??throw new ArgumentNullException(nameof(factory));
        }

        public void Begin(){
            if(this.made==null){this.made=this.factory();}
        }

        public bool TryTake(out GameObject instance){
            instance=this.made;this.made=null;
            return instance!=null;
        }

        public void Cancel(){
            VirtualObjectUtility.Dispose(this.made);this.made=null;
        }
    }

    /// <summary>
    /// Prefab を <c>Object.InstantiateAsync</c> で非同期に生成する供給元。Play 中の準備向け（Edit Mode ではフレームが進まず終わらないことがある）。
    /// Prefab のルートを非アクティブにしておくと、Show まで Awake / OnEnable が走らない。そうでなければ、完了を見つけた時点で非アクティブにする
    /// （それまでの 1 フレームは Awake が走りうる）。
    /// </summary>
    public sealed class PrefabInstantiationSource:IGameObjectSource{
        private readonly GameObject prefab;
        private readonly Transform parent;
        private AsyncInstantiateOperation<GameObject> operation;

        public PrefabInstantiationSource(GameObject prefab,Transform parent=null){
            this.prefab=prefab!=null?prefab:throw new ArgumentNullException(nameof(prefab));
            this.parent=parent;
        }

        public void Begin(){
            if(this.operation==null){this.operation=this.parent!=null?UnityEngine.Object.InstantiateAsync(this.prefab,this.parent):UnityEngine.Object.InstantiateAsync(this.prefab);}
        }

        public bool TryTake(out GameObject instance){
            instance=null;
            if(this.operation==null||!this.operation.isDone){return false;}
            GameObject[] result=this.operation.Result as GameObject[];
            this.operation=null;
            if(result==null||result.Length==0){return false;}
            instance=result[0];
            return instance!=null;
        }

        public void Cancel(){
            if(this.operation==null){return;}
            this.operation.Cancel();
            this.operation=null;
        }
    }

    /// <summary>
    /// GameObject を 1 つの段の表現にする。準備は供給元（<see cref="IGameObjectSource"/>）が生成し、Show で SetActive(true)、Hide で非アクティブか破棄。
    /// 三角形と資源の大きさは診断用の見積もりを渡す（実測ではない）。
    /// </summary>
    public sealed class GameObjectRepresentation:IVirtualRepresentation{
        private readonly IGameObjectSource source;
        private readonly VirtualHideMode hideMode;
        private readonly int triangleCount;
        private readonly long byteCount;
        private GameObject instance;
        private bool shown;

        public GameObjectRepresentation(IGameObjectSource source,VirtualHideMode hideMode=VirtualHideMode.Deactivate,int triangleCount=0,long byteCount=0){
            this.source=source??throw new ArgumentNullException(nameof(source));
            this.hideMode=hideMode;this.triangleCount=triangleCount;this.byteCount=byteCount;
        }

        /// <summary>生成済みのインスタンス（準備前と破棄後は null）。</summary>
        public GameObject Instance=>VirtualObjectUtility.Alive(this.instance)?this.instance:null;

        public bool IsReady=>VirtualObjectUtility.Alive(this.instance);
        public bool IsShown=>this.shown&&VirtualObjectUtility.Alive(this.instance);
        public int TriangleCount=>this.triangleCount;
        public long ByteCount=>this.IsReady?this.byteCount:0;

        public void Prepare(){
            if(this.IsReady){return;}
            this.source.Begin();
            if(this.source.TryTake(out GameObject made)){
                this.instance=made;
                made.SetActive(false);
            }
        }

        public void Show(){
            if(!this.IsReady){throw new InvalidOperationException("GameObject の表現を、準備ができる前に Show しました。");}
            this.instance.SetActive(true);
            this.shown=true;
        }

        public void Hide(){
            if(!this.shown){return;}
            this.shown=false;
            if(!VirtualObjectUtility.Alive(this.instance)){this.instance=null;return;}
            if(this.hideMode==VirtualHideMode.Destroy){
                VirtualObjectUtility.Dispose(this.instance);this.instance=null;
            }else{
                this.instance.SetActive(false);
            }
        }

        /// <summary>描くのをやめ、準備中の生成も捨てて、資源を返す（対象が不要になったとき）。</summary>
        public void Release(){
            this.shown=false;
            this.source.Cancel();
            VirtualObjectUtility.Dispose(this.instance);this.instance=null;
        }
    }
}
