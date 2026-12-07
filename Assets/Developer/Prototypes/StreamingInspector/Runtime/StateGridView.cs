using System;
using System.Collections.Generic;
using Omni.Streaming;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.StreamingInspector{
    /// <summary>
    /// 四分木の全階層(0〜最大)を、キーごとに 1 画素の格子として色分けして見せる(<see cref="StateColors"/>)。
    /// 階層ごとに 1 枚の Texture2D(点補間、CPU で書いて Apply。同期の読み戻しはしない)。視野の枠(カメラ)と、ポインタ操作
    /// (ドラッグで中心を動かす、ホイールで拡大縮小)を持つ。更新は一定間隔(全キーの <see cref="StreamingHost.TryGetInfo"/> を呼ぶ)。
    /// </summary>
    public sealed class StateGridView{
        private sealed class LevelView{
            public int Level;
            public Texture2D Texture;
            public Color32[] Pixels;
            public VisualElement Frame;
            public VisualElement ViewRect;
            public VisualElement Tile;
            public Label Caption;
        }

        private readonly InspectorSetup setup;
        private readonly InterestDriver driver;
        private readonly List<LevelView> levels=new List<LevelView>();
        private float nextUpdate;
        private bool dragging;
        public readonly VisualElement Root=new VisualElement();
        public float UpdateInterval=0.1f;
        public long Updates{get;private set;}
        public int[] StateCounts=new int[6];
        public readonly Label Hover;

        public StateGridView(InspectorSetup setup,InterestDriver driver,float displaySize){
            this.setup=setup;this.driver=driver;
            this.Root.style.flexDirection=FlexDirection.Row;
            this.Root.style.flexWrap=Wrap.Wrap;
            if(Application.platform==RuntimePlatform.WebGLPlayer){this.UpdateInterval=0.2f;}
            int maximumLevel=setup.MaximumLevel;
            for(int level=0;level<=maximumLevel;level++){
                int side=1<<level;
                var view=new LevelView{Level=level};
                view.Texture=new Texture2D(side,side,TextureFormat.RGBA32,false,true){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,name="StateGrid L"+level};
                view.Pixels=new Color32[side*side];
                for(int i=0;i<view.Pixels.Length;i++){view.Pixels[i]=ToColor(StateColors.Unknown);}
                view.Texture.SetPixels32(view.Pixels);view.Texture.Apply(false);
                var cell=new VisualElement();
                cell.style.marginRight=8;cell.style.marginBottom=8;
                view.Caption=new Label("L"+level+"  "+side+"x"+side);
                view.Caption.style.fontSize=11;view.Caption.style.color=new Color(0.7f,0.85f,0.75f,1f);
                cell.Add(view.Caption);
                view.Frame=new VisualElement();
                view.Frame.style.width=displaySize;view.Frame.style.height=displaySize;
                view.Frame.style.backgroundColor=new Color(0.02f,0.02f,0.03f,1f);
                view.Frame.style.borderTopWidth=1;view.Frame.style.borderBottomWidth=1;view.Frame.style.borderLeftWidth=1;view.Frame.style.borderRightWidth=1;
                Color border=new Color(0.3f,0.35f,0.4f,1f);
                view.Frame.style.borderTopColor=border;view.Frame.style.borderBottomColor=border;view.Frame.style.borderLeftColor=border;view.Frame.style.borderRightColor=border;
                view.Tile=new Image{image=view.Texture,scaleMode=ScaleMode.StretchToFill};
                view.Tile.style.position=Position.Absolute;
                view.Tile.style.left=0;view.Tile.style.top=0;view.Tile.style.right=0;view.Tile.style.bottom=0;
                view.Tile.pickingMode=PickingMode.Ignore;
                view.Frame.Add(view.Tile);
                view.ViewRect=new VisualElement();
                view.ViewRect.style.position=Position.Absolute;
                view.ViewRect.pickingMode=PickingMode.Ignore;
                Color white=new Color(1f,1f,1f,0.95f);
                view.ViewRect.style.borderTopWidth=1;view.ViewRect.style.borderBottomWidth=1;view.ViewRect.style.borderLeftWidth=1;view.ViewRect.style.borderRightWidth=1;
                view.ViewRect.style.borderTopColor=white;view.ViewRect.style.borderBottomColor=white;view.ViewRect.style.borderLeftColor=white;view.ViewRect.style.borderRightColor=white;
                view.Frame.Add(view.ViewRect);
                int captured=level;
                view.Frame.RegisterCallback<PointerDownEvent>(e=>this.OnPointer(captured,e.localPosition,true));
                view.Frame.RegisterCallback<PointerMoveEvent>(e=>{if(this.dragging){this.OnPointer(captured,e.localPosition,false);}});
                view.Frame.RegisterCallback<PointerUpEvent>(e=>this.dragging=false);
                view.Frame.RegisterCallback<PointerLeaveEvent>(e=>this.dragging=false);
                cell.Add(view.Frame);
                this.levels.Add(view);
                this.Root.Add(cell);
            }
            this.Root.RegisterCallback<WheelEvent>(e=>{
                this.driver.ZoomBy(e.delta.y<0?0.25:-0.25);
                e.StopPropagation();
            });
            this.Hover=new Label("");
        }

        public int Levels=>this.levels.Count;

        private void OnPointer(int level,Vector2 local,bool begin){
            if(begin){this.dragging=true;}
            LevelView view=this.levels[level];
            float width=view.Frame.resolvedStyle.width,height=view.Frame.resolvedStyle.height;
            if(width<=0||height<=0){return;}
            // UI の y は下向き、世界の y は上向き。
            double x=Math.Max(0.0,Math.Min(1.0,local.x/width)),y=Math.Max(0.0,Math.Min(1.0,1.0-local.y/height));
            this.driver.SetCenter(x,y);
        }

        /// <summary>間隔をあけて、全階層のキーの状態を色にして Texture へ書く。</summary>
        public void Tick(){
            if(this.setup==null||this.setup.Host==null||Time.unscaledTime<this.nextUpdate){return;}
            this.nextUpdate=Time.unscaledTime+this.UpdateInterval;
            StreamingHost host=this.setup.Host;
            uint layer=this.driver.Layer;
            Array.Clear(this.StateCounts,0,this.StateCounts.Length);
            for(int l=0;l<this.levels.Count;l++){
                LevelView view=this.levels[l];
                int side=1<<view.Level;
                Color32[] pixels=view.Pixels;
                for(int y=0;y<side;y++){
                    for(int x=0;x<side;x++){
                        var key=new StreamKey(layer,SyntheticWorld.Face,view.Level,(uint)x,(uint)y);
                        Rgba color;
                        if(host.TryGetInfo(in key,out KeyInfo info)){
                            color=StateColors.For(in info);
                            this.StateCounts[(int)info.State]++;
                        }else{
                            color=StateColors.Unknown;
                            this.StateCounts[0]++;
                        }
                        pixels[y*side+x]=ToColor(color);
                    }
                }
                view.Texture.SetPixels32(pixels);
                view.Texture.Apply(false);
                this.UpdateViewRect(view);
            }
            this.Updates++;
        }

        private void UpdateViewRect(LevelView view){
            InspectorCamera camera=this.driver.Camera;
            double half=camera.HalfSize;
            bool onViewLevel=view.Level==this.driver.ViewLevel;
            float left=(float)((camera.CenterX-half)*100.0),top=(float)((1.0-(camera.CenterY+half))*100.0),size=(float)(half*2.0*100.0);
            view.ViewRect.style.left=Length.Percent(left);view.ViewRect.style.top=Length.Percent(top);
            view.ViewRect.style.width=Length.Percent(size);view.ViewRect.style.height=Length.Percent(size);
            view.ViewRect.style.opacity=onViewLevel?1f:0.55f;
            view.Caption.style.color=onViewLevel?new Color(1f,1f,0.6f,1f):new Color(0.7f,0.85f,0.75f,1f);
        }

        public void Dispose(){
            for(int i=0;i<this.levels.Count;i++){
                if(this.levels[i].Texture!=null){UnityEngine.Object.Destroy(this.levels[i].Texture);}
            }
            this.levels.Clear();
        }

        private static Color32 ToColor(Rgba c)=>new Color32(c.R,c.G,c.B,c.A);
    }
}
