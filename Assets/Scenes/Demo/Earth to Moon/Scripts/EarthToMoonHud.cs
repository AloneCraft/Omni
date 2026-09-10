using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoon の画面UI。日本語字幕、章送り、月面帰還、Logical計測値を表示します。</summary>
    [ExecuteAlways]
    public sealed class EarthToMoonHud:MonoBehaviour{
        [SerializeField]private EarthToMoonDirector m_Director;
        private VisualElement m_Root,m_Telemetry;
        private Label m_Mode,m_Chapter,m_Caption,m_Time,m_Metrics;
        private Slider m_Progress;
        private Font m_Font;
        private double m_NextUpdate;
        public void Configure(EarthToMoonDirector director){this.m_Director=director;}
        private void OnEnable(){this.Build();}
        private void OnDisable(){if(this.m_Font!=null){DestroyImmediate(this.m_Font);}this.m_Root=null;}
        private void Build(){
            UIDocument doc=this.GetComponent<UIDocument>();if(doc==null||this.m_Director==null){return;}
            this.m_Root=doc.rootVisualElement;this.m_Root.Clear();
            this.m_Root.pickingMode=PickingMode.Ignore;
            this.m_Font=Font.CreateDynamicFontFromOSFont(new[]{"Yu Gothic","Meiryo","Arial"},20);
            this.m_Root.style.unityFont=this.m_Font;this.m_Root.style.color=new Color(0.9f,0.94f,0.97f);
            VisualElement top=new VisualElement();top.style.position=Position.Absolute;top.style.left=42;top.style.top=30;
            top.pickingMode=PickingMode.Ignore;this.m_Root.Add(top);
            Label brand=Text("O M N I   /   0 . 1",16);brand.style.color=new Color(0.4f,0.88f,0.86f);top.Add(brand);
            top.Add(Text("EARTH TO MOON",36));top.Add(Text("地球から月へ  /  PRIMITIVE EDITION",14));
            this.m_Mode=Text("CINEMATIC",14);this.m_Mode.style.position=Position.Absolute;this.m_Mode.style.right=42;this.m_Mode.style.top=36;
            this.m_Mode.style.color=new Color(0.4f,0.88f,0.86f);this.m_Root.Add(this.m_Mode);
            Label gate=Text("LUNAR QUALITY GATE",12);gate.style.position=Position.Absolute;gate.style.top=62;gate.style.right=42;this.m_Root.Add(gate);
            this.m_Chapter=Text("",18);this.m_Chapter.style.position=Position.Absolute;this.m_Chapter.style.left=42;this.m_Chapter.style.top=145;this.m_Root.Add(this.m_Chapter);
            this.m_Caption=Text("",24);this.m_Caption.style.position=Position.Absolute;this.m_Caption.style.left=160;this.m_Caption.style.right=160;
            this.m_Caption.style.bottom=155;this.m_Caption.style.unityTextAlign=TextAnchor.MiddleCenter;
            this.m_Caption.style.whiteSpace=WhiteSpace.Normal;this.m_Caption.style.backgroundColor=new Color(0.015f,0.025f,0.04f,0.84f);
            this.m_Caption.style.paddingTop=12;this.m_Caption.style.paddingBottom=12;this.m_Root.Add(this.m_Caption);
            VisualElement bottom=new VisualElement();bottom.style.position=Position.Absolute;bottom.style.left=0;bottom.style.right=0;bottom.style.bottom=0;
            bottom.style.height=128;bottom.style.backgroundColor=new Color(0.015f,0.025f,0.04f,0.93f);bottom.style.paddingLeft=42;bottom.style.paddingRight=42;
            this.m_Root.Add(bottom);
            this.m_Progress=new Slider(0,(float)this.m_Director.Duration);this.m_Progress.style.marginTop=10;this.m_Progress.style.height=18;
            this.m_Progress.RegisterValueChangedCallback(e=>this.m_Director.Seek(e.newValue));bottom.Add(this.m_Progress);
            VisualElement row=new VisualElement();row.style.flexDirection=FlexDirection.Row;row.style.marginTop=8;bottom.Add(row);
            this.AddButton(row,"再生 / 一時停止",()=>this.m_Director.TogglePause());
            this.AddButton(row,"月全景から再生",()=>this.m_Director.Replay());
            this.AddButton(row,"自由カメラ",()=>this.m_Director.EnterFree());
            this.AddButton(row,"月面施設へ戻る",()=>this.m_Director.ReturnToFacility());
            this.AddButton(row,"地球→月 移動確認",()=>this.m_Director.StartDistanceProof());
            this.AddButton(row,"計測値",()=>{this.m_Telemetry.style.display=DisplayStyle.Flex;});
            this.m_Time=Text("",13);this.m_Time.style.marginLeft=18;row.Add(this.m_Time);
            bottom.Add(Text("WASD 移動  ·  Q/E 上下  ·  右ドラッグ 視点  ·  ホイール 速度  ·  Shift 加速  ·  H 月面へ  ·  R 再生",13));
            this.m_Telemetry=new VisualElement();this.m_Telemetry.style.position=Position.Absolute;this.m_Telemetry.style.right=42;this.m_Telemetry.style.top=120;
            this.m_Telemetry.style.backgroundColor=new Color(0.01f,0.02f,0.03f,0.8f);this.m_Telemetry.style.paddingLeft=14;this.m_Telemetry.style.paddingRight=14;
            this.m_Metrics=Text("",14);this.m_Telemetry.Add(this.m_Metrics);this.m_Telemetry.style.display=DisplayStyle.None;this.m_Root.Add(this.m_Telemetry);
        }
        private static Label Text(string value,int size){Label l=new Label(value);l.style.fontSize=size;l.pickingMode=PickingMode.Ignore;return l;}
        private void AddButton(VisualElement row,string title,Action action){
            Button b=new Button(action){text=title};b.style.height=32;b.style.marginRight=7;b.style.paddingLeft=13;b.style.paddingRight=13;
            b.style.backgroundColor=new Color(0.08f,0.16f,0.2f);b.style.color=Color.white;b.style.fontSize=13;row.Add(b);
        }
        private void Update(){
            if(this.m_Director==null){return;}if(this.m_Root==null||this.m_Root.childCount==0){this.Build();}
            if(this.m_Root==null||UnityEngine.Time.realtimeSinceStartupAsDouble<this.m_NextUpdate){return;}
            this.m_NextUpdate=UnityEngine.Time.realtimeSinceStartupAsDouble+0.1;
            EarthToMoonDefinition d=this.m_Director.Definition;int index=d.IndexAt(this.m_Director.TimeSeconds);
            this.m_Chapter.text=$"{index+1:00}  /  {d.Shots[index].Title}";
            this.m_Mode.text="CINEMATIC";this.m_Caption.text=d.Shots[index].Caption;
            if(this.m_Director.Free){this.m_Mode.text="FREE CAMERA";this.m_Caption.text="ここからは自由に観察できます。月面から宇宙まで、同じ論理空間です。";}
            if(this.m_Director.Transit){this.m_Mode.text="DISTANCE PROOF";this.m_Caption.text="地球と月の中心間距離は384,400 km。移動時間だけを短縮しています。";}
            this.m_Progress.SetValueWithoutNotify((float)this.m_Director.TimeSeconds);
            this.m_Time.text=$"{this.m_Director.TimeSeconds:000.0} / {d.Duration:000} s";
            this.m_Metrics.text=$"LOGICAL WORLD\n月面から {this.m_Director.Altitude:N2} m\n地球中心から {this.m_Director.DistanceFromEarth/1000:N1} km\n操作速度 {this.m_Director.Speed:N2} m/s\n固定配置 / 仮地形 / SF施設";
        }
    }
}
