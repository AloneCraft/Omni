using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoonの操作HUDを、固定解像度と狭い実ウィンドウの両方で操作可能に保ちます。</summary>
    internal static class EarthToMoonHudLayout{
        internal const float ButtonWidth=156;
        internal const float ButtonHeight=34;

        internal static void ConfigureFooter(VisualElement footer,VisualElement row,Label help){
            if(footer==null){throw new ArgumentNullException(nameof(footer));}
            if(row==null){throw new ArgumentNullException(nameof(row));}
            if(help==null){throw new ArgumentNullException(nameof(help));}
            // ボタンが複数行になった分だけ上へ伸び、短いGame Viewでも全操作を画面内へ残します。
            footer.style.position=Position.Absolute;footer.style.left=0;footer.style.right=0;footer.style.bottom=0;
            footer.style.height=StyleKeyword.Auto;footer.style.minHeight=128;footer.style.maxHeight=Length.Percent(100);
            footer.style.paddingLeft=Length.Percent(2.2f);footer.style.paddingRight=Length.Percent(2.2f);
            footer.style.paddingBottom=8;
            row.style.flexDirection=FlexDirection.Row;row.style.flexWrap=Wrap.Wrap;row.style.alignItems=Align.FlexStart;row.style.flexShrink=0;
            help.style.whiteSpace=WhiteSpace.Normal;help.style.flexShrink=0;help.style.marginBottom=4;
        }

        internal static void ConfigureProgress(VisualElement progress){
            if(progress==null){throw new ArgumentNullException(nameof(progress));}
            progress.style.width=Length.Percent(100);progress.style.alignSelf=Align.Stretch;
            progress.style.flexGrow=1;progress.style.flexShrink=0;
        }

        internal static void ConfigureButton(Button button){
            if(button==null){throw new ArgumentNullException(nameof(button));}
            // 全ボタンを同じ固定クリック領域にし、幅不足は親rowの折り返しで処理します。
            button.style.width=ButtonWidth;button.style.minWidth=ButtonWidth;button.style.maxWidth=ButtonWidth;
            button.style.height=ButtonHeight;button.style.minHeight=ButtonHeight;button.style.maxHeight=ButtonHeight;
            button.style.flexGrow=0;button.style.flexShrink=0;button.style.whiteSpace=WhiteSpace.NoWrap;button.style.marginBottom=7;
        }
    }

    /// <summary>EarthToMoon の画面UI。日本語字幕、章送り、月面帰還、Logical計測値を表示します。</summary>
    [ExecuteAlways]
    public sealed class EarthToMoonHud:MonoBehaviour{
        [SerializeField]private EarthToMoonDirector m_Director;
        private VisualElement m_Root,m_Telemetry;
        private Label m_Mode,m_Chapter,m_Caption,m_Time,m_Metrics,m_Fps;
        private EarthToMoonPointerSeek m_Progress;
        private Button m_Sequence;
        private EarthToMoonLunarSurface m_LunarSurface;
        private Font m_Font;
        private double m_NextUpdate,m_NextFpsUpdate,m_FpsReadyAt;
        private float m_SmoothedFrameSeconds;
        public void Configure(EarthToMoonDirector director){this.m_Director=director;}
        private void OnEnable(){this.Build();}
        private void OnDisable(){if(this.m_Director!=null){this.m_Director.FreeCameraEntered-=this.BlurSeek;}if(this.m_Font!=null){DestroyImmediate(this.m_Font);}this.m_Root=null;}
        private void BlurSeek(){this.m_Progress?.Blur();}
        private void Build(){
            UIDocument doc=this.GetComponent<UIDocument>();if(doc==null||this.m_Director==null){return;}
            this.m_LunarSurface=UnityEngine.Object.FindFirstObjectByType<EarthToMoonLunarSurface>(FindObjectsInactive.Include);
            this.m_Director.FreeCameraEntered-=this.BlurSeek;this.m_Director.FreeCameraEntered+=this.BlurSeek;
            this.m_Root=doc.rootVisualElement;if(this.m_Root==null){return;}this.m_Root.Clear();
            this.m_Root.pickingMode=PickingMode.Ignore;
            this.m_Font=Font.CreateDynamicFontFromOSFont(new[]{"Yu Gothic","Meiryo","Arial"},20);
            this.m_Root.style.unityFont=this.m_Font;this.m_Root.style.color=new Color(0.9f,0.94f,0.97f);
            VisualElement top=new VisualElement();top.style.position=Position.Absolute;top.style.left=42;top.style.top=30;
            top.pickingMode=PickingMode.Ignore;this.m_Root.Add(top);
            Label brand=Text("O M N I   /   0 . 1",16);brand.style.color=new Color(0.4f,0.88f,0.86f);top.Add(brand);
            string edition="地球から月へ  /  PRIMITIVE EDITION",gateText="PRIMITIVE / GATE A・B";
            if(this.m_Director.GetComponent<EarthToMoonSurfaceDetail>()!=null){edition="地球から月へ  /  月面512m試作";gateText="NASA + PROCEDURAL / GATE C";}
            top.Add(Text("EARTH TO MOON",36));top.Add(Text(edition,14));
            this.m_Mode=Text("CINEMATIC",14);this.m_Mode.style.position=Position.Absolute;this.m_Mode.style.right=42;this.m_Mode.style.top=36;
            this.m_Mode.style.color=new Color(0.4f,0.88f,0.86f);this.m_Root.Add(this.m_Mode);
            Label gate=Text(gateText,12);gate.style.position=Position.Absolute;gate.style.top=62;gate.style.right=42;this.m_Root.Add(gate);
            this.m_Fps=Text("FPS  --\nFRAME  -- ms",13);this.m_Fps.style.position=Position.Absolute;this.m_Fps.style.top=86;this.m_Fps.style.right=42;
            this.m_Fps.style.unityTextAlign=TextAnchor.UpperRight;this.m_Fps.style.color=new Color(0.4f,0.88f,0.86f);this.m_Root.Add(this.m_Fps);
            this.m_SmoothedFrameSeconds=0;this.m_FpsReadyAt=UnityEngine.Time.realtimeSinceStartupAsDouble+1;this.m_NextFpsUpdate=this.m_FpsReadyAt;
            this.m_Chapter=Text("",18);this.m_Chapter.style.position=Position.Absolute;this.m_Chapter.style.left=42;this.m_Chapter.style.top=145;this.m_Root.Add(this.m_Chapter);
            this.m_Caption=Text("",24);this.m_Caption.style.position=Position.Absolute;this.m_Caption.style.left=160;this.m_Caption.style.right=160;
            this.m_Caption.style.bottom=155;this.m_Caption.style.unityTextAlign=TextAnchor.MiddleCenter;
            this.m_Caption.style.whiteSpace=WhiteSpace.Normal;this.m_Caption.style.backgroundColor=new Color(0.015f,0.025f,0.04f,0.84f);
            this.m_Caption.style.paddingTop=12;this.m_Caption.style.paddingBottom=12;this.m_Root.Add(this.m_Caption);
            VisualElement bottom=new VisualElement();
            bottom.style.backgroundColor=new Color(0.015f,0.025f,0.04f,0.93f);
            this.m_Root.Add(bottom);
            this.m_Progress=new EarthToMoonPointerSeek((float)this.m_Director.Duration);this.m_Progress.style.marginTop=10;this.m_Progress.style.height=18;
            EarthToMoonHudLayout.ConfigureProgress(this.m_Progress);
            this.m_Progress.Requested=seconds=>this.m_Director.PointerSeek(seconds);
            this.m_Progress.DragChanged=drag=>this.m_Director.PointerSeeking=drag;bottom.Add(this.m_Progress);
            bottom.RegisterCallback<PointerEnterEvent>(e=>this.m_Director.PointerOverUi=true);
            bottom.RegisterCallback<PointerLeaveEvent>(e=>this.m_Director.PointerOverUi=false);
            VisualElement row=new VisualElement();row.style.marginTop=8;bottom.Add(row);
            this.AddButton(row,"再生 / 一時停止",()=>this.m_Director.TogglePause());
            this.AddButton(row,"最初から再生",()=>this.m_Director.Replay());
            this.AddButton(row,"自由カメラ / 浮遊",()=>this.m_Director.EnterFree());
            this.AddButton(row,"演出へ復帰",()=>this.m_Director.ResumeCinematic());
            this.m_Sequence=this.AddButton(row,"月面試作を確認",()=>{this.m_Director.SelectSequence(!this.m_Director.Definition.LunarPreview);this.m_Progress.highValue=(float)this.m_Director.Duration;});
            this.AddButton(row,"計測値",()=>{this.m_Telemetry.style.display=DisplayStyle.Flex;});
            this.m_Time=Text("",13);this.m_Time.style.marginLeft=18;this.m_Time.style.flexShrink=0;this.m_Time.style.marginBottom=7;row.Add(this.m_Time);
            Label help=Text("WASD 移動  ·  Q/E 上下  ·  右ドラッグ 視点  ·  ホイール 速度  ·  Shift 加速  ·  Space 再生/停止  ·  R 最初から",13);
            bottom.Add(help);EarthToMoonHudLayout.ConfigureFooter(bottom,row,help);
            bottom.RegisterCallback<GeometryChangedEvent>(e=>{
                if(float.IsFinite(e.newRect.height)&&e.newRect.height>0){this.m_Caption.style.bottom=Mathf.Max(155,e.newRect.height+27);}
            });
            this.m_Telemetry=new VisualElement();this.m_Telemetry.style.position=Position.Absolute;this.m_Telemetry.style.right=42;this.m_Telemetry.style.top=165;
            this.m_Telemetry.style.backgroundColor=new Color(0.01f,0.02f,0.03f,0.8f);this.m_Telemetry.style.paddingLeft=14;this.m_Telemetry.style.paddingRight=14;
            this.m_Metrics=Text("",14);this.m_Telemetry.Add(this.m_Metrics);this.m_Telemetry.style.display=DisplayStyle.None;this.m_Root.Add(this.m_Telemetry);
        }
        private static Label Text(string value,int size){Label l=new Label(value);l.style.fontSize=size;l.pickingMode=PickingMode.Ignore;return l;}
        private Button AddButton(VisualElement row,string title,Action action){
            Button b=new Button(action){text=title};b.focusable=false;b.tabIndex=-1;b.style.marginRight=7;b.style.paddingLeft=13;b.style.paddingRight=13;
            b.style.backgroundColor=new Color(0.08f,0.16f,0.2f);b.style.color=Color.white;b.style.fontSize=13;
            EarthToMoonHudLayout.ConfigureButton(b);row.Add(b);return b;
        }
        private void Update(){
            if(this.m_Director==null){return;}if(this.m_Root==null||this.m_Root.childCount==0){this.Build();}
            this.UpdateFrameRate();
            if(this.m_Root==null||UnityEngine.Time.realtimeSinceStartupAsDouble<this.m_NextUpdate){return;}
            this.m_NextUpdate=UnityEngine.Time.realtimeSinceStartupAsDouble+0.1;
            EarthToMoonDefinition d=this.m_Director.Definition;int index=d.IndexAt(this.m_Director.TimeSeconds);
            this.m_Chapter.text=$"{index+1:00}  /  {d.Shots[index].Title}";
            if(this.m_Sequence!=null){this.m_Sequence.text=d.LunarPreview?"本編へ戻る":"月面試作を確認";}
            this.m_Mode.text="本編 / 自動移動";if(d.LunarPreview){this.m_Mode.text="月側確認 / 自動移動";}this.m_Caption.text=d.Shots[index].Caption;
            if(!this.m_Director.Playing){this.m_Mode.text=d.LunarPreview?"月側確認 / 一時停止":"本編 / 一時停止";}
            if(this.m_Director.Free){this.m_Mode.text="自由カメラ / 浮遊";this.m_Caption.text="WASD・Q/Eで室内から外へ浮遊できます。「演出へ復帰」で同じ経路を戻ります。";}
            if(this.m_Director.Returning){this.m_Mode.text="演出へ復帰中";this.m_Caption.text="記録した経路を戻っています。";}
            if(this.m_Director.Transit){this.m_Mode.text="DISTANCE PROOF";this.m_Caption.text="地球と月の中心間距離は384,400 km。移動時間だけを短縮しています。";}
            this.m_Progress.SetValueWithoutNotify((float)this.m_Director.TimeSeconds);
            this.m_Time.text=$"{this.m_Director.TimeSeconds:000.0} / {d.Duration:000} s";
            string surface=string.Empty;if(this.m_LunarSurface!=null){var lod=this.m_LunarSurface.Diagnostics;surface=$"\nCube-sphere LOD {lod.DeepestLevel}/{lod.DesiredLevel}  葉 {lod.LeafCount}  Renderer {lod.RendererCount}";}
            this.m_Metrics.text=$"LOGICAL WORLD\n月面から {this.m_Director.Altitude:N2} m\n地球中心から {this.m_Director.DistanceFromEarth/1000:N1} km\n操作速度 {this.m_Director.Speed:N2} m/s{surface}\n固定配置 / 実測標高＋造成 / SF施設";
        }
        /// <summary>瞬間値のちらつきを避けるため、非スケール時間を0.5秒の指数移動平均で表示します。</summary>
        private void UpdateFrameRate(){
            if(this.m_Fps==null||!Application.isPlaying){return;}
            float delta=UnityEngine.Time.unscaledDeltaTime;if(delta<=0||!float.IsFinite(delta)){return;}
            float alpha=1-Mathf.Exp(-delta/0.5f);this.m_SmoothedFrameSeconds=this.m_SmoothedFrameSeconds<=0?delta:Mathf.Lerp(this.m_SmoothedFrameSeconds,delta,alpha);
            double now=UnityEngine.Time.realtimeSinceStartupAsDouble;if(now<this.m_NextFpsUpdate){return;}this.m_NextFpsUpdate=now+0.25;
            if(now<this.m_FpsReadyAt||this.m_SmoothedFrameSeconds<=0){this.m_Fps.text="FPS  --\nFRAME  -- ms";return;}
            float fps=1/this.m_SmoothedFrameSeconds,ms=this.m_SmoothedFrameSeconds*1000;
            string environment=Application.isEditor?"EDITOR / ":string.Empty;
            string value=$"FPS  {fps:0.0}\nFRAME  {ms:0.0} ms\n{environment}{this.m_Director.FramePacingLabel}";
            if(this.m_Fps.text!=value){this.m_Fps.text=value;}
            this.m_Fps.style.color=fps>=59.5f?new Color(0.4f,0.88f,0.86f):fps>=55?new Color(1f,0.78f,0.25f):new Color(1f,0.34f,0.3f);
        }
    }
}
