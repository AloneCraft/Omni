using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// 精度デモ（月の接触、平面）の HUD。UI Toolkit（UIDocument）で、左上に見出しと数値の欄、その下にボタンの列を出す。
    /// 画面の 1 画素 = パネルの 1 画素（ConstantPixelSize）なので、ボタンの画面上の位置（<see cref="TryGetButtonScreenCenter"/>）を実入力の試験に使える。
    /// パネル資産は作らず、実行時に作る（Scene に保存しない）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PrecisionHud:MonoBehaviour{
        public const string PanelName="PrecisionHudPanel";
        public const string BodyName="PrecisionHudBody";
        [SerializeField] private ThemeStyleSheet theme;
        [SerializeField] private int sortingOrder=100;
        [SerializeField] private int fontSize=16;

        private PanelSettings panelSettings;
        private GameObject uiObject;
        private UIDocument document;
        private Label titleLabel;
        private Label bodyLabel;
        private VisualElement panel;
        private readonly Dictionary<string,Button> buttons=new Dictionary<string,Button>();

        public ThemeStyleSheet Theme{get=>this.theme;set=>this.theme=value;}
        public bool IsBuilt=>this.document!=null&&this.panel!=null;
        public string BodyText=>this.bodyLabel!=null?this.bodyLabel.text:string.Empty;
        public VisualElement PanelElement=>this.panel;

        /// <summary>パネルを組み立てる（再び呼ぶと作り直す）。buttons は (表示名, 押したときの処理)。名前は <see cref="ClickButton"/> の探索に使う。</summary>
        /// <param name="descriptions">ボタンのマウスオーバー説明（buttonSpecs と同じ順。null か足りない分は説明なし）。</param>
        public void Build(string title,IReadOnlyList<KeyValuePair<string,Action>> buttonSpecs,IReadOnlyList<string> descriptions=null){
            this.pendingTitle=title;this.pendingButtons=buttonSpecs;this.pendingDescriptions=descriptions;this.pending=true;
            this.TryConstruct();
        }

        private string pendingTitle;
        private IReadOnlyList<KeyValuePair<string,Action>> pendingButtons;
        private IReadOnlyList<string> pendingDescriptions;
        private global::Omni.OmniHudTooltip tooltip;
        private bool pending;

        // UIDocument の根が使えるまで（panel が作られるまで）待つ。使えるようになった frame に組み立てる。
        private void Update(){
            if(this.pending){this.TryConstruct();}
        }

        private void TryConstruct(){
            string title=this.pendingTitle;
            IReadOnlyList<KeyValuePair<string,Action>> buttonSpecs=this.pendingButtons;
            IReadOnlyList<string> descriptions=this.pendingDescriptions;
            this.Teardown();
            this.panelSettings=ScriptableObject.CreateInstance<PanelSettings>();
            this.panelSettings.name="Precision HUD Panel";
            this.panelSettings.hideFlags=HideFlags.DontSave;
            this.panelSettings.themeStyleSheet=this.theme;
            this.panelSettings.sortingOrder=this.sortingOrder;
            this.panelSettings.scaleMode=PanelScaleMode.ConstantPixelSize;
            this.panelSettings.scale=1f;
            this.uiObject=new GameObject("Precision HUD UI"){hideFlags=HideFlags.DontSave};
            this.uiObject.transform.SetParent(this.transform,false);
            this.document=this.uiObject.AddComponent<UIDocument>();
            this.document.panelSettings=this.panelSettings;
            VisualElement root=this.document.rootVisualElement;
            if(root==null){return;}
            this.pending=false;
            root.pickingMode=PickingMode.Ignore;
            // ボタンのマウスオーバー説明（button.tooltip）を出す。root を作り直すたびに付け直す。
            this.tooltip=global::Omni.OmniHudTooltip.Attach(root,fontSize:this.fontSize-2);
            this.panel=new VisualElement{name=PanelName};
            this.panel.style.position=Position.Absolute;
            this.panel.style.left=12;this.panel.style.top=12;
            this.panel.style.maxWidth=620;
            this.panel.style.paddingLeft=12;this.panel.style.paddingRight=12;this.panel.style.paddingTop=8;this.panel.style.paddingBottom=8;
            this.panel.style.backgroundColor=new Color(0.02f,0.03f,0.05f,0.78f);
            this.panel.style.borderTopLeftRadius=6;this.panel.style.borderTopRightRadius=6;this.panel.style.borderBottomLeftRadius=6;this.panel.style.borderBottomRightRadius=6;
            root.Add(this.panel);
            this.titleLabel=this.MakeLabel(title,this.fontSize+4);
            this.titleLabel.style.color=new Color(0.55f,0.9f,0.6f,1f);
            this.titleLabel.style.unityFontStyleAndWeight=FontStyle.Bold;
            this.panel.Add(this.titleLabel);
            this.bodyLabel=this.MakeLabel(string.Empty,this.fontSize);
            this.bodyLabel.name=BodyName;
            this.bodyLabel.enableRichText=true;
            this.bodyLabel.style.marginTop=4;
            this.buttons.Clear();
            if(buttonSpecs!=null&&buttonSpecs.Count>0){
                var row=new VisualElement();
                row.style.flexDirection=FlexDirection.Row;row.style.flexWrap=Wrap.Wrap;row.style.marginTop=8;
                this.panel.Add(row);
                int specIndex=0;
                foreach(KeyValuePair<string,Action> spec in buttonSpecs){
                    Action action=spec.Value;
                    var button=new Button(()=>action?.Invoke()){text=spec.Key,name="Button:"+spec.Key};
                    button.style.fontSize=this.fontSize;
                    button.style.marginRight=6;button.style.marginBottom=4;
                    button.style.paddingLeft=10;button.style.paddingRight=10;button.style.paddingTop=4;button.style.paddingBottom=4;
                    button.style.unityTextAlign=TextAnchor.MiddleCenter;
                    if(descriptions!=null&&specIndex<descriptions.Count){button.tooltip=descriptions[specIndex];}
                    specIndex++;
                    row.Add(button);
                    this.buttons[spec.Key]=button;
                }
            }
            // 本文は行数が変わる（接触の組で行が増減する）ので、ボタンの列より下に置く。ボタンの位置を動かさない（実入力の押す位置が変わらない）。
            this.panel.Add(this.bodyLabel);
        }

        private Label MakeLabel(string text,int size){
            var label=new Label(text);
            label.pickingMode=PickingMode.Ignore;
            label.style.fontSize=size;
            label.style.color=new Color(0.92f,0.95f,0.98f,1f);
            label.style.whiteSpace=WhiteSpace.Normal;
            return label;
        }

        public void SetBody(string text){
            if(this.bodyLabel!=null&&this.bodyLabel.text!=text){this.bodyLabel.text=text;}
        }

        /// <summary>ボタンを押す（Clickable の経路。UI の試験用。実入力の試験は画面の位置へ OS 入力を送る）。</summary>
        public bool ClickButton(string label){
            if(!this.buttons.TryGetValue(label,out Button button)){return false;}
            using(var down=NavigationSubmitEvent.GetPooled()){
                down.target=button;
                button.SendEvent(down);
            }
            return true;
        }

        /// <summary>ボタンの中心の、画面上の位置（画素。左上が原点、y は下向き）。まだレイアウトされていなければ false。</summary>
        public bool TryGetButtonScreenCenter(string label,out Vector2 center){
            center=default;
            if(!this.buttons.TryGetValue(label,out Button button)){return false;}
            Rect bound=button.worldBound;
            if(float.IsNaN(bound.width)||bound.width<=0||bound.height<=0){return false;}
            center=bound.center;
            return true;
        }

        /// <summary>パネル全体の画面上の矩形（画素。左上が原点）。レイアウト前は false。</summary>
        public bool TryGetPanelRect(out Rect rect){
            rect=default;
            if(this.panel==null){return false;}
            rect=this.panel.worldBound;
            return rect.width>0&&rect.height>0;
        }

        private void OnDisable(){
            this.Teardown();
        }

        private void Teardown(){
            if(this.uiObject!=null){
                if(Application.isPlaying){Destroy(this.uiObject);}else{DestroyImmediate(this.uiObject);}
            }
            if(this.panelSettings!=null){
                if(Application.isPlaying){Destroy(this.panelSettings);}else{DestroyImmediate(this.panelSettings);}
            }
            this.tooltip=null;
            this.uiObject=null;this.panelSettings=null;this.document=null;this.panel=null;this.titleLabel=null;this.bodyLabel=null;
            this.buttons.Clear();
        }
    }
}
