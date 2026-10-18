using System;
using UnityEngine;
using UnityEngine.VFX;

namespace Omni.VirtualObject{
    /// <summary>
    /// VFX（<see cref="VisualEffect"/>）を 1 つの段の表現にする。準備で非アクティブな GameObject に VisualEffect を作り、Show で有効にして再生、Hide で停止して無効にする。
    /// 粒子の数や寿命は資産が決める。ここでは資源の大きさの見積もり（<c>byteCount</c>）だけを診断用に受け取る。
    /// </summary>
    public sealed class VfxRepresentation:IVirtualRepresentation{
        private readonly VisualEffectAsset asset;
        private readonly Transform parent;
        private readonly Action<VisualEffect> configure;
        private readonly long byteCount;
        private readonly string name;
        private GameObject host;
        private VisualEffect effect;
        private bool shown;

        /// <param name="asset">再生する VFX 資産（null でも作れる。テストと、後から割り当てる使い方）。</param>
        /// <param name="parent">生成する GameObject の親（null なら Scene の直下）。</param>
        /// <param name="configure">作った直後（非アクティブの間）に呼ぶ。プロパティの初期値を入れる。</param>
        public VfxRepresentation(VisualEffectAsset asset,Transform parent=null,Action<VisualEffect> configure=null,long byteCount=0,string name="VO VFX"){
            this.asset=asset;this.parent=parent;this.configure=configure;this.byteCount=byteCount;this.name=name;
        }

        /// <summary>作った VisualEffect（準備前と破棄後は null）。</summary>
        public VisualEffect Effect=>VirtualObjectUtility.Alive(this.effect)?this.effect:null;

        public bool IsReady=>VirtualObjectUtility.Alive(this.host)&&VirtualObjectUtility.Alive(this.effect);
        public bool IsShown=>this.shown&&this.IsReady;
        public int TriangleCount=>0;
        public long ByteCount=>this.IsReady?this.byteCount:0;

        public void Prepare(){
            if(this.IsReady){return;}
            // 非アクティブで作ってから部品を足す（OnEnable を Show まで走らせない）。
            this.host=new GameObject(this.name);
            this.host.SetActive(false);
            if(this.parent!=null){this.host.transform.SetParent(this.parent,false);}
            this.effect=this.host.AddComponent<VisualEffect>();
            if(this.asset!=null){this.effect.visualEffectAsset=this.asset;}
            this.configure?.Invoke(this.effect);
        }

        public void Show(){
            if(!this.IsReady){throw new InvalidOperationException("VFX の表現を、準備ができる前に Show しました。");}
            this.host.SetActive(true);
            this.effect.Reinit();
            this.effect.Play();
            this.shown=true;
        }

        public void Hide(){
            if(!this.shown){return;}
            this.shown=false;
            if(!VirtualObjectUtility.Alive(this.host)){return;}
            if(VirtualObjectUtility.Alive(this.effect)){this.effect.Stop();}
            this.host.SetActive(false);
        }

        /// <summary>描くのをやめて GameObject を破棄する（対象が不要になったとき）。</summary>
        public void Release(){
            this.shown=false;
            VirtualObjectUtility.Dispose(this.host);
            this.host=null;this.effect=null;
        }
    }
}
