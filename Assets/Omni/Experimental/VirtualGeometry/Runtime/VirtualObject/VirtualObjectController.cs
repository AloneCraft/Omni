using System;

namespace Omni.VirtualObject{
    /// <summary>
    /// Virtual Object 1 つの状態（今の段）と、表現の切り替え。段の選択は <see cref="VirtualObjectSelector"/>（画素基準・ヒステリシス）に任せ、
    /// ここでは「上がるときは準備ができた表現だけ」「新しい表現を先に出し、古い表現を後で外す」を守る。
    /// 表現の配列 levels[i] が段 i。null は「その段では何も描かない」（準備不要・常に描ける）。
    /// 失敗は Fail Closed: Show が例外を投げたら今の表現を描き続け、<see cref="LastFailure"/> に残す。
    /// </summary>
    public sealed class VirtualObjectController{
        private readonly VirtualObjectSelector selector;
        private readonly IVirtualRepresentation[] levels;
        private int level;
        private bool started;

        public VirtualObjectController(VirtualObjectSelector selector,IVirtualRepresentation[] levels){
            if(selector==null){throw new ArgumentNullException(nameof(selector));}
            if(levels==null){throw new ArgumentNullException(nameof(levels));}
            if(levels.Length!=selector.LevelCount){throw new ArgumentException("表現の数は段の数 "+selector.LevelCount+" と同じにします。",nameof(levels));}
            this.selector=selector;
            this.levels=(IVirtualRepresentation[])levels.Clone();
        }

        /// <summary>いま描いている段（Tick の前は 0）。</summary>
        public int Level=>this.level;

        /// <summary>最後の Tick で望まれた段（準備待ちで Level より高いことがある）。</summary>
        public int DesiredLevel{get;private set;}

        /// <summary>段が替わった回数（最初に描き始めた Tick は数えない）。</summary>
        public int Transitions{get;private set;}

        /// <summary>最後の Show の失敗（なければ null）。</summary>
        public Exception LastFailure{get;private set;}

        /// <summary>いま描いている表現の三角形の数（まだ何も描いていないとき、null の段は 0）。</summary>
        public int ShownTriangleCount=>this.started?(this.levels[this.level]?.TriangleCount??0):0;

        /// <summary>全ての表現が持つ資源の合計（バイト）。</summary>
        public long ResidentBytes{get{long sum=0;foreach(IVirtualRepresentation r in this.levels){sum+=r?.ByteCount??0;}return sum;}}

        /// <summary>
        /// 対象の画面上の大きさ（画素）から段を決め、表現を切り替える。毎フレーム 1 回呼ぶ。
        /// 最初の Tick は理想の段（ヒステリシスなし）から始め、準備ができた中でいちばん高い段を描く（どれも描けなければ何も描かない = 段 0 が null なら空）。
        /// 上がるとき: 望まれた段までの準備できていない表現の Prepare を呼び、準備できた中でいちばん高い段へ上がる。
        /// 下がるとき: 望まれた段より上で、準備できた中でいちばん低い段へ下がる（準備できていなければ今の段のまま）。
        /// </summary>
        public void Tick(double pixels){
            int desired=this.started?this.selector.Select(pixels,this.level):this.selector.Ideal(pixels);
            this.DesiredLevel=desired;
            int next=this.started?this.level:-1;
            if(!this.started||desired>this.level){
                int from=this.started?this.level+1:0;
                for(int l=from;l<=desired;l++){
                    IVirtualRepresentation r=this.levels[l];
                    if(r!=null&&!r.IsReady){r.Prepare();}
                }
                for(int l=desired;l>=from;l--){
                    if(Ready(this.levels[l])){next=l;break;}
                }
            }else if(desired<this.level){
                IVirtualRepresentation target=this.levels[desired];
                if(target!=null&&!target.IsReady){target.Prepare();}
                for(int l=desired;l<this.level;l++){
                    if(Ready(this.levels[l])){next=l;break;}
                }
            }
            if(next<0){return;}
            if(this.started&&next==this.level){return;}
            this.Switch(next);
        }

        /// <summary>描いている表現を外す（対象が不要になったとき）。</summary>
        public void ReleaseAll(){
            foreach(IVirtualRepresentation r in this.levels){
                if(r!=null&&r.IsShown){r.Hide();}
            }
            this.started=false;
            this.level=0;
        }

        private static bool Ready(IVirtualRepresentation r)=>r==null||r.IsReady;

        private void Switch(int next){
            IVirtualRepresentation incoming=this.levels[next];
            int previous=this.started?this.level:-1;
            try{
                // 新しい表現を先に出す。例外なら古い表現はそのまま描き続ける（まだ外していない）
                incoming?.Show();
            }catch(Exception exception){
                this.LastFailure=exception;
                return;
            }
            if(previous>=0){this.levels[previous]?.Hide();}
            // 初回に前の段が無いとき、ほかの段が描かれていれば外す（外部が先に Show したときの保険）
            if(previous<0){
                for(int l=0;l<this.levels.Length;l++){
                    if(l!=next&&this.levels[l]!=null&&this.levels[l].IsShown){this.levels[l].Hide();}
                }
            }
            this.LastFailure=null;
            this.level=next;
            this.started=true;
            if(previous>=0){this.Transitions++;}
        }
    }
}
