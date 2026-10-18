using System;
using UnityEngine;
using Omni.VirtualObject;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// 生成が <c>delayFrames()</c> フレーム遅れて終わる GameObject の供給元（非同期の生成の代わり。準備待ちの間、今の段を描き続けることを見るために使う）。
    /// 遅れの値は呼ぶたびに読み直す（HUD の「準備を遅く」で変えられる）。
    /// </summary>
    public sealed class DelayedGameObjectSource:IGameObjectSource{
        private readonly Func<GameObject> factory;
        private readonly Func<int> delayFrames;
        private int startFrame=-1;

        public DelayedGameObjectSource(Func<GameObject> factory,Func<int> delayFrames){
            this.factory=factory??throw new ArgumentNullException(nameof(factory));
            this.delayFrames=delayFrames??throw new ArgumentNullException(nameof(delayFrames));
        }

        public void Begin(){
            if(this.startFrame<0){this.startFrame=Time.frameCount;}
        }

        public bool TryTake(out GameObject instance){
            instance=null;
            if(this.startFrame<0||Time.frameCount-this.startFrame<this.delayFrames()){return false;}
            this.startFrame=-1;
            instance=this.factory();
            return instance!=null;
        }

        public void Cancel(){
            this.startFrame=-1;
        }
    }

    /// <summary>
    /// 包んだ表現の Show を、<see cref="FailShow"/> が true の間だけ例外にする表現（Fail Closed の確認用）。
    /// コントローラは Show の失敗で今の段を保ち、<see cref="VirtualObjectController.LastFailure"/> に残す。FailShow を戻すと次の Tick で上がる。
    /// </summary>
    public sealed class FlakyRepresentation:IVirtualRepresentation{
        private readonly IVirtualRepresentation inner;

        public FlakyRepresentation(IVirtualRepresentation inner){
            this.inner=inner??throw new ArgumentNullException(nameof(inner));
        }

        public bool FailShow{get;set;}
        public IVirtualRepresentation Inner=>this.inner;

        public bool IsReady=>this.inner.IsReady;
        public bool IsShown=>this.inner.IsShown;
        public int TriangleCount=>this.inner.TriangleCount;
        public long ByteCount=>this.inner.ByteCount;
        public void Prepare()=>this.inner.Prepare();
        public void Hide()=>this.inner.Hide();

        public void Show(){
            if(this.FailShow){throw new InvalidOperationException("検証用の失敗（Show を拒否しています）。");}
            this.inner.Show();
        }
    }

    /// <summary>
    /// Script の段に結びつける振る舞い。有効になると子の球（段の色）を SetActive(true) にし、無効になると SetActive(false) にする。開始と終了の回数を数える。
    /// Scene BRG は実行時の renderer.enabled の切り替えを拾わないので、SetActive で切り替える。
    /// </summary>
    public sealed class LadderScriptToggle:MonoBehaviour{
        public GameObject Visual;
        public int Starts{get;private set;}
        public int Stops{get;private set;}

        private void OnEnable(){
            this.Starts++;
            if(this.Visual!=null){this.Visual.SetActive(true);}
        }

        private void OnDisable(){
            this.Stops++;
            if(this.Visual!=null){this.Visual.SetActive(false);}
        }
    }

    /// <summary>UV 球（半径 <see cref="Radius"/>）を、緯度の帯 1 本ぶんずつ <see cref="ProceduralMeshBuffer"/> へ足す関数。<see cref="ProceduralMeshRepresentation"/> の準備を何フレームにも分けて見るために使う。</summary>
    public sealed class SphereMeshStepper{
        public readonly int Longitudes;
        public readonly int Latitudes;
        public readonly float Radius;

        public SphereMeshStepper(int longitudes,int latitudes,float radius){
            if(longitudes<3||latitudes<2){throw new ArgumentOutOfRangeException(nameof(longitudes));}
            this.Longitudes=longitudes;this.Latitudes=latitudes;this.Radius=radius;
        }

        /// <summary>全体の三角形の数。</summary>
        public int TotalTriangles=>2*this.Longitudes*this.Latitudes;

        /// <summary>1 帯の三角形の数（準備 1 回の予算はこれ以上にする）。</summary>
        public int TrianglesPerBand=>2*this.Longitudes;

        public bool Step(ProceduralMeshBuffer buffer,int triangleBudget){
            int ring=this.Longitudes+1;
            if(buffer.Vertices.Count==0){this.AddRing(buffer,0);}
            int bandsBuilt=buffer.Vertices.Count/ring-1;
            int remaining=triangleBudget;
            while(bandsBuilt<this.Latitudes&&remaining>=this.TrianglesPerBand){
                int band=bandsBuilt+1;
                this.AddRing(buffer,band);
                int upper=(band-1)*ring,lower=band*ring;
                for(int i=0;i<this.Longitudes;i++){
                    // Unity は時計回りが表。外向きの法線に合わせる
                    buffer.Indices.Add(upper+i);buffer.Indices.Add(upper+i+1);buffer.Indices.Add(lower+i);
                    buffer.Indices.Add(upper+i+1);buffer.Indices.Add(lower+i+1);buffer.Indices.Add(lower+i);
                }
                bandsBuilt++;remaining-=this.TrianglesPerBand;
            }
            return bandsBuilt>=this.Latitudes;
        }

        private void AddRing(ProceduralMeshBuffer buffer,int band){
            float theta=Mathf.PI*band/this.Latitudes;
            float y=Mathf.Cos(theta),r=Mathf.Sin(theta);
            for(int i=0;i<=this.Longitudes;i++){
                float phi=2*Mathf.PI*i/this.Longitudes;
                var normal=new Vector3(r*Mathf.Cos(phi),y,r*Mathf.Sin(phi));
                buffer.Vertices.Add(normal*this.Radius);buffer.Normals.Add(normal);
                buffer.Uvs.Add(new Vector2((float)i/this.Longitudes,1f-(float)band/this.Latitudes));
            }
        }
    }
}
