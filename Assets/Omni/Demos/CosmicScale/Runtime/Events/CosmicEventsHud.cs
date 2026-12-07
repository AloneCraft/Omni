using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicEvents.unity の HUD（"CosmicEvents HUD" の UIDocument、UI Toolkit を C# で組みます）。配置・色・文字の大きさは CosmicHierarchy の HUD と同じです
    /// （DevelopmentDocs/Plans/CosmicEventsDesign.md）: 左上に題と状態、左下に場面の見出し・説明・時計・注記、最下段にシークバー（場面の目盛りと名前、今の位置のつまみ）、
    /// F3 の技術情報。場面の境目の暗転は全画面の黒の板で描きます（<see cref="CosmicEventsDirector.Fade"/>）。
    /// 文字は緑系に暗い輪郭（宇宙に存在しにくい色。色を増やすときは緑 → 青 → 白 → 赤 → 黒の順、2026-10-05 のユーザー指示）。
    /// シークバーのマウス操作は Play 中だけで、EventSystem に頼らず LateUpdate でマウスの位置をパネルの座標へ移して判定します（CosmicHierarchy と同じ）。
    /// </summary>
    [ExecuteAlways]
    public sealed class CosmicEventsHud:MonoBehaviour{
        [SerializeField]private CosmicEventsDirector m_Director;
        private VisualElement m_Root,m_Ui,m_Tech,m_Wipe,m_Black,m_Seek,m_SeekTrack;
        private Omni.OmniHudTooltip m_Tooltip;
        private Label m_Brand,m_Title,m_Subtitle,m_State,m_Heading,m_Body,m_Clock,m_Elapsed,m_Note,m_TechText;
        private readonly List<Label> m_SeekLabels=new List<Label>();
        private readonly List<double> m_SeekLabelFractions=new List<double>();
        private float m_SeekFraction,m_SeekLaidOutWidth=-1,m_SeekDrawnFraction=-1;
        private bool m_SeekDragging,m_SeekWasPlaying,m_SeekDrawnDragging,m_Built,m_LanguageResolved;
        /// <summary>Edit Mode の左ドラッグ: 0 = なし、1 = シークバー、2 = 視点を回す。</summary>
        private int m_EditDrag;
        private int m_CaptionScene=-1;
        /// <summary>場面の進め役のラベル（目印の円と名前）の数。</summary>
        public const int LabelCount=4;
        private readonly List<VisualElement> m_Markers=new List<VisualElement>();
        private readonly List<Label> m_Names=new List<Label>();
        private VisualElement m_LabelLayer;
        private string m_ClockText,m_ElapsedText;

        private static readonly Color Accent=new Color(0.42f,1f,0.55f);
        private static readonly Color Soft=new Color(0.82f,1f,0.84f,0.95f);
        private static readonly Color Warm=new Color(0.48f,0.74f,1f,0.95f);
        private static readonly Color NoteColor=new Color(0.94f,0.97f,1f,0.95f);
        private static readonly Color Muted=new Color(0.55f,0.78f,0.6f,0.85f);
        public const int TitleSize=64,HeadingSize=56,BodySize=32,DetailSize=28,NoteSize=26,SmallSize=22,BrandSize=20;
        public const float SeekHeight=52,SeekTrackY=40,RightReservedWidth=40;
        /// <summary>題と副題を出す再生位置（実時間の秒、最初の場面の始め）。</summary>
        public const double TitleSeconds=7;

        public void Configure(CosmicEventsDirector director){this.m_Director=director;}
        public VisualElement Root=>this.m_Root;

        // 言語の切り替えの購読は、無効にして戻したとき（Domain Reload や Edit Mode の Inspector のボタンも使う）にも続くよう OnEnable でも行います
        // （Start は最初の 1 回だけ。CosmicScaleHud と同じ形）。
        private void OnEnable(){this.m_Built=false;this.SubscribeLanguage();}
        private void OnDisable(){this.m_Root=null;this.m_Built=false;if(this.m_Director!=null){this.m_Director.LanguageToggleRequested-=this.ToggleLanguage;}}
        private void Start(){this.SubscribeLanguage();}

        private void SubscribeLanguage(){
            if(this.m_Director==null){return;}
            this.m_Director.LanguageToggleRequested-=this.ToggleLanguage;this.m_Director.LanguageToggleRequested+=this.ToggleLanguage;
        }

        private void ToggleLanguage(){
            if(CosmicFonts.IsWeb){return;}
            CosmicLanguage next=CosmicStrings.Language==CosmicLanguage.Japanese?CosmicLanguage.English:CosmicLanguage.Japanese;
            if(next==CosmicLanguage.Japanese&&!CosmicFonts.JapaneseAvailable){return;}
            CosmicStrings.Language=next;this.m_Built=false;
        }

        private void ResolveLanguage(){
            if(this.m_LanguageResolved){return;}
            this.m_LanguageResolved=true;
            string argument=CosmicScaleDirector.FindArgument(CosmicStrings.LanguageArgument,Environment.GetCommandLineArgs(),Application.absoluteURL);
            CosmicStrings.Language=CosmicStrings.Resolve(argument,Omni.Localization.OmniL10n.IsJapaneseEnvironment(),!CosmicFonts.IsWeb&&CosmicFonts.JapaneseAvailable);
        }

        private void Build(){
            UIDocument document=this.GetComponent<UIDocument>();
            if(document==null||this.m_Director==null){return;}
            this.m_Root=document.rootVisualElement;if(this.m_Root==null){return;}
            this.m_Tooltip=Omni.OmniHudTooltip.Attach(this.m_Root,fontSize:20);
            this.ResolveLanguage();
            this.m_Root.Clear();this.m_Root.pickingMode=PickingMode.Ignore;
            this.m_Root.style.unityFontDefinition=CosmicFonts.DefinitionFor(CosmicStrings.Language);
            this.m_Root.style.color=Soft;
            this.m_LabelLayer=Layer();this.m_Root.Add(this.m_LabelLayer);
            this.m_Markers.Clear();this.m_Names.Clear();
            for(int i=0;i<LabelCount;i++){
                var marker=new VisualElement{pickingMode=PickingMode.Ignore};
                marker.style.position=Position.Absolute;
                marker.style.borderLeftWidth=2f;marker.style.borderRightWidth=2f;marker.style.borderTopWidth=2f;marker.style.borderBottomWidth=2f;
                marker.style.borderLeftColor=Warm;marker.style.borderRightColor=Warm;marker.style.borderTopColor=Warm;marker.style.borderBottomColor=Warm;
                Label name=Text("",SmallSize);name.style.position=Position.Absolute;name.style.color=Warm;
                this.m_LabelLayer.Add(marker);this.m_LabelLayer.Add(name);this.m_Markers.Add(marker);this.m_Names.Add(name);
            }
            this.m_Ui=Layer();this.m_Root.Add(this.m_Ui);
            var top=new VisualElement{pickingMode=PickingMode.Ignore};top.style.position=Position.Absolute;top.style.left=40;top.style.top=28;top.style.maxWidth=1300;this.m_Ui.Add(top);
            this.m_Brand=Text(CosmicEventsStrings.Get("ev.brand"),BrandSize);this.m_Brand.style.color=Accent;top.Add(this.m_Brand);
            this.m_Title=Text(CosmicEventsStrings.Get("ev.title"),TitleSize);top.Add(this.m_Title);
            this.m_Subtitle=Text(CosmicEventsStrings.Get("ev.subtitle"),NoteSize);this.m_Subtitle.style.whiteSpace=WhiteSpace.Normal;top.Add(this.m_Subtitle);
            this.m_State=Text("",NoteSize);this.m_State.style.marginTop=8;this.m_State.style.color=Warm;top.Add(this.m_State);
            var bottom=new VisualElement{pickingMode=PickingMode.Ignore};bottom.style.position=Position.Absolute;bottom.style.left=40;bottom.style.bottom=62;bottom.style.maxWidth=1250;this.m_Ui.Add(bottom);
            this.m_Heading=Text("",HeadingSize);bottom.Add(this.m_Heading);
            this.m_Body=Text("",BodySize);this.m_Body.style.whiteSpace=WhiteSpace.Normal;this.m_Body.style.marginTop=4;bottom.Add(this.m_Body);
            this.m_Clock=Text("",DetailSize);this.m_Clock.style.color=Accent;this.m_Clock.style.marginTop=6;bottom.Add(this.m_Clock);
            this.m_Elapsed=Text("",NoteSize);this.m_Elapsed.style.color=Accent;bottom.Add(this.m_Elapsed);
            this.m_Note=Text("",NoteSize);this.m_Note.style.whiteSpace=WhiteSpace.Normal;this.m_Note.style.color=NoteColor;this.m_Note.style.marginTop=2;bottom.Add(this.m_Note);
            this.m_Seek=new VisualElement{pickingMode=PickingMode.Ignore};
            this.m_Seek.style.position=Position.Absolute;this.m_Seek.style.left=40;this.m_Seek.style.right=RightReservedWidth;this.m_Seek.style.bottom=6;this.m_Seek.style.height=SeekHeight;
            this.m_SeekTrack=Layer();this.m_SeekTrack.generateVisualContent+=this.DrawSeekBar;this.m_Seek.Add(this.m_SeekTrack);
            this.m_SeekLabels.Clear();this.m_SeekLabelFractions.Clear();
            double total=CosmicEventsScript.TotalSeconds;
            for(int i=0;i<CosmicEventsScript.Count;i++){
                CosmicEventScene scene=CosmicEventsScript.Scenes[i];
                if(!scene.Major){continue;}
                // 名前は場面の区間の始めの目盛りに左を合わせます。
                this.AddSeekLabel(CosmicEventsStrings.Get(scene.SeekId),CosmicEventsScript.SceneStart(i)/total);
            }
            this.m_Ui.Add(this.m_Seek);
            this.m_Tech=new VisualElement{pickingMode=PickingMode.Ignore};this.m_Tech.style.position=Position.Absolute;this.m_Tech.style.right=40;this.m_Tech.style.top=28;
            this.m_Tech.style.backgroundColor=new Color(0.01f,0.02f,0.04f,0.82f);this.m_Tech.style.paddingLeft=12;this.m_Tech.style.paddingRight=12;this.m_Tech.style.paddingTop=8;this.m_Tech.style.paddingBottom=8;
            this.m_Tech.Add(Text(CosmicStrings.Get("tech.title"),NoteSize));this.m_TechText=Text("",SmallSize);this.m_Tech.Add(this.m_TechText);this.m_Ui.Add(this.m_Tech);
            float wipe=CosmicScaleHud.WipeArea*100f;
            this.m_Wipe=new VisualElement{pickingMode=PickingMode.Ignore};this.m_Wipe.style.position=Position.Absolute;
            this.m_Wipe.style.right=0;this.m_Wipe.style.bottom=0;this.m_Wipe.style.width=Length.Percent(wipe);this.m_Wipe.style.height=Length.Percent(wipe);
            var wipeColor=new Color(Muted.r,Muted.g,Muted.b,0.55f);
            this.m_Wipe.style.borderLeftWidth=1;this.m_Wipe.style.borderTopWidth=1;this.m_Wipe.style.borderLeftColor=wipeColor;this.m_Wipe.style.borderTopColor=wipeColor;
            Label caption=Text(CosmicStrings.Get("wipe.overview"),SmallSize);caption.style.color=Muted;caption.style.marginLeft=8;caption.style.marginTop=5;
            this.m_Wipe.Add(caption);this.m_Ui.Add(this.m_Wipe);
            // 場面の境目の暗転（HUD の文字の下、景色の上）。
            this.m_Black=Layer();this.m_Black.style.backgroundColor=Color.black;this.m_Black.style.opacity=0;this.m_Root.Insert(0,this.m_Black);
            this.m_CaptionScene=-1;this.m_SeekLaidOutWidth=-1;
            this.m_Built=true;
        }

        private void AddSeekLabel(string text,double fraction){
            Label label=Text(text,SmallSize);label.style.position=Position.Absolute;label.style.top=0;label.style.color=Muted;
            this.m_Seek.Add(label);this.m_SeekLabels.Add(label);this.m_SeekLabelFractions.Add(fraction);
        }

        private void LateUpdate(){
            if(this.m_Director==null||!this.m_Director.Started){return;}
            if(!this.m_Built){this.Build();if(!this.m_Built){return;}}
            CosmicEventsDirector d=this.m_Director;
            bool hidden=d.UiHidden;
            this.m_Ui.style.display=hidden?DisplayStyle.None:DisplayStyle.Flex;
            this.m_Black.style.opacity=(float)d.Fade;
            this.m_Wipe.style.display=d.Observer!=null&&d.Observer.activeInHierarchy?DisplayStyle.Flex:DisplayStyle.None;
            this.m_Tech.style.display=d.TechVisible?DisplayStyle.Flex:DisplayStyle.None;
            bool opening=d.Position<TitleSeconds;
            this.m_Title.style.display=opening?DisplayStyle.Flex:DisplayStyle.None;
            this.m_Subtitle.style.display=opening?DisplayStyle.Flex:DisplayStyle.None;
            this.UpdateCaption(d);
            this.UpdateLabels(d,hidden);
            if(d.TechVisible){this.UpdateTech(d);}
            this.UpdateSeekBar(hidden);
            this.m_State.text=!Application.isPlaying?CosmicEventsStrings.Get("ev.editmode"):d.Playing?"":CosmicEventsStrings.Get("ev.paused");
        }

        private void UpdateCaption(CosmicEventsDirector d){
            CosmicEventScene scene=CosmicEventsScript.Scenes[d.Scene];
            if(d.Scene!=this.m_CaptionScene){
                this.m_CaptionScene=d.Scene;
                this.m_Heading.text=CosmicEventsStrings.Get(scene.TitleId);
                this.m_Body.text=CosmicEventsStrings.Get(scene.BodyId);
                this.m_Note.text=CosmicEventsStrings.Get(scene.NoteId)
                    +(Omni.BatchRendering.OmniForwardLightingNotice.IsActive?"  "+Omni.BatchRendering.OmniForwardLightingNotice.Text(CosmicStrings.Language==CosmicLanguage.Japanese):"");
            }
            // 文字列は変わったときだけ書きます（毎フレーム書くと配置の計算が走る）。
            string clock=CosmicEventsStrings.Clock(d.Rate);
            if(clock!=this.m_ClockText){this.m_ClockText=clock;this.m_Clock.text=clock;}
            string elapsed=CosmicEventsStrings.Elapsed(d.EventTime);
            if(elapsed!=this.m_ElapsedText){this.m_ElapsedText=elapsed;this.m_Elapsed.text=elapsed;}
        }

        /// <summary>場面の進め役のラベルを、主カメラの姿勢から画面へ投影して出します（円は目印の半径、最小 10 画素）。</summary>
        private void UpdateLabels(CosmicEventsDirector d,bool hidden){
            float width=this.m_Root.layout.width,height=this.m_Root.layout.height;
            int count=hidden||!(width>0&&height>0)?0:Math.Min(d.Labels.Count,LabelCount);
            double tanHalf=Math.Tan(CosmicEventsDirector.VerticalFovDegrees*Math.PI/360);
            Quaternion inverse=Quaternion.Inverse(d.CameraRotation.ToUnity());
            for(int i=0;i<LabelCount;i++){
                bool show=false;
                if(i<count){
                    CosmicEventLabel label=d.Labels[i];
                    L.Vector3 target=CosmicMath.Offset(d.StageOrigin,label.Offset);
                    CosmicLabelPlacement p=CosmicLabelProjection.Project(d.CameraPosition,inverse,tanHalf,width,height,target,Math.Max(label.Radius,1e-3),out _,out _);
                    if(p.Visible&&p.X>=0&&p.X<width&&p.Y>=0&&p.Y<height){
                        show=true;
                        float r=Mathf.Clamp(p.RadiusPixels,10,200);
                        VisualElement marker=this.m_Markers[i];
                        marker.style.left=p.X-r;marker.style.top=p.Y-r;marker.style.width=2*r;marker.style.height=2*r;
                        marker.style.borderTopLeftRadius=r;marker.style.borderTopRightRadius=r;marker.style.borderBottomLeftRadius=r;marker.style.borderBottomRightRadius=r;
                        Label name=this.m_Names[i];
                        if(name.text!=label.Text){name.text=label.Text;}
                        // 名前は目印の右上に出します（右に並べると、明るいジェットなどの上に重なって読めなかった）。
                        name.style.left=p.X+r*0.7f+4;name.style.top=p.Y-r*0.7f-34;
                    }
                }
                DisplayStyle display=show?DisplayStyle.Flex:DisplayStyle.None;
                this.m_Markers[i].style.display=display;this.m_Names[i].style.display=display;
            }
        }

        private void UpdateTech(CosmicEventsDirector d){
            CosmicEventScene scene=CosmicEventsScript.Scenes[d.Scene];
            this.m_TechText.text=string.Format(CultureInfo.InvariantCulture,
                "scene={0} ({1}/{2})  progress={3:0.000}\nposition={4:0.0}/{5:0.0} s  rate={6:G4}  eventTime={7:G4} s\ndistance={8:G4} m  ev={9:0.00}  fade={10:0.00}\nSpace pause  <- -> scene  Home restart  drag rotate\nH HUD  F3 tech  L language  M sound  O wipe",
                scene.Id,d.Scene+1,CosmicEventsScript.Count,d.Progress,d.Position,CosmicEventsScript.TotalSeconds,d.Rate,d.EventTime,d.CameraDistance,d.ExposureEv,d.Fade);
        }

        /// <summary>シークバー: クリック・ドラッグでその位置へ跳び、ドラッグ中は止め、離したら元の再生の状態へ戻します（CosmicHierarchy と同じ）。</summary>
        private void UpdateSeekBar(bool hidden){
            CosmicEventsDirector d=this.m_Director;
            double total=CosmicEventsScript.TotalSeconds;
            this.m_SeekFraction=(float)(d.Position/total);
            Rect bar=this.m_Seek.worldBound;
            bool over=false;
            Mouse mouse=Mouse.current;
            if(Application.isPlaying&&!hidden&&mouse!=null&&this.m_Seek.panel!=null&&bar.width>0){
                Vector2 screen=mouse.position.ReadValue();
                Vector2 point=RuntimePanelUtils.ScreenToPanel(this.m_Seek.panel,new Vector2(screen.x,Screen.height-screen.y));
                over=point.x>=bar.xMin-8&&point.x<=bar.xMax+8&&point.y>=bar.yMin&&point.y<=bar.yMax+8;
                if(over&&mouse.leftButton.wasPressedThisFrame){this.m_SeekDragging=true;this.m_SeekWasPlaying=d.Playing;d.Playing=false;}
                if(this.m_SeekDragging){
                    if(mouse.leftButton.isPressed){d.Seek(Mathf.Clamp01((point.x-bar.xMin)/bar.width)*total);}
                    else{this.EndSeekDrag();}
                }
            }else if(this.m_SeekDragging){this.EndSeekDrag();}
            d.PointerOnUi=over||this.m_SeekDragging;
            // マウスを自分で読んでいるので、説明の持ち主を直接指す。
            this.m_Seek.tooltip=CosmicEventsStrings.Get("ev.tip.seek");
            this.m_Tooltip?.Hover(over&&!this.m_SeekDragging?this.m_Seek:null);
            float width=this.m_Seek.layout.width;
            if(width>0&&!Mathf.Approximately(width,this.m_SeekLaidOutWidth)){
                this.m_SeekLaidOutWidth=width;
                float right=float.MinValue;
                for(int i=0;i<this.m_SeekLabels.Count;i++){
                    Label label=this.m_SeekLabels[i];
                    Vector2 size=label.MeasureTextSize(label.text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined);
                    float w=float.IsNaN(size.x)?60:size.x;
                    float left=Mathf.Max(0,(float)(this.m_SeekLabelFractions[i]*width)+3);
                    bool show=left>right+10&&left+w<=width;
                    label.style.display=show?DisplayStyle.Flex:DisplayStyle.None;
                    if(show){label.style.left=left;right=left+w;}
                }
                this.m_SeekDrawnFraction=-1;
            }
            if(Mathf.Abs(this.m_SeekFraction-this.m_SeekDrawnFraction)*Mathf.Max(width,1)>=0.5f||this.m_SeekDrawnDragging!=this.m_SeekDragging){
                this.m_SeekDrawnFraction=this.m_SeekFraction;this.m_SeekDrawnDragging=this.m_SeekDragging;
                this.m_SeekTrack.MarkDirtyRepaint();
            }
        }

        private void EndSeekDrag(){this.m_SeekDragging=false;this.m_Director.Playing=this.m_SeekWasPlaying;}

        /// <summary>
        /// Edit Mode（Play していないとき）の操作: Game View の OnGUI のイベントで、シークバーのクリック・ドラッグと、視点を回す左ドラッグを受けます
        /// （CosmicScale の HUD と同じ仕組み。選んだ位置・視点は Scene に保存しません）。キーは届きません。Game View は Play していないとき、
        /// キーのイベントをゲームへ渡さないためです（言語・UI の表示・Home などは Inspector のボタンで）。
        /// </summary>
        private void OnGUI(){
            if(Application.isPlaying||this.m_Director==null||!this.m_Built||this.m_Seek==null||this.m_Seek.panel==null){return;}
            Event e=Event.current;
            if(e==null||this.m_Director.UiHidden){return;}
            Vector2 point=RuntimePanelUtils.ScreenToPanel(this.m_Seek.panel,e.mousePosition);
            Rect bar=this.m_Seek.worldBound;
            double total=CosmicEventsScript.TotalSeconds;
            switch(e.type){
                case EventType.MouseDown:
                    if(e.button!=0||bar.width<=0){break;}
                    if(point.x>=bar.xMin-8&&point.x<=bar.xMax+8&&point.y>=bar.yMin&&point.y<=bar.yMax+8){
                        this.m_EditDrag=1;this.m_Director.ChooseEditModeU(Mathf.Clamp01((point.x-bar.xMin)/bar.width)*total);
                    }else{this.m_EditDrag=2;}
                    e.Use();break;
                case EventType.MouseDrag:
                    if(this.m_EditDrag==1&&bar.width>0){this.m_Director.ChooseEditModeU(Mathf.Clamp01((point.x-bar.xMin)/bar.width)*total);e.Use();}
                    else if(this.m_EditDrag==2){this.m_Director.AddEditModeDrag(e.delta.x,e.delta.y);e.Use();}
                    break;
                case EventType.MouseUp:
                    if(this.m_EditDrag!=0){this.m_EditDrag=0;this.m_SeekDrawnFraction=-1;e.Use();}
                    break;
            }
        }

        private void DrawSeekBar(MeshGenerationContext context){
            float width=this.m_SeekTrack.layout.width;
            if(!(width>0)){return;}
            Painter2D painter=context.painter2D;
            float y=SeekTrackY,thumb=this.m_SeekFraction*width;
            var dim=new Color(Muted.r,Muted.g,Muted.b,0.5f);
            painter.lineWidth=3f;painter.lineCap=LineCap.Round;
            painter.strokeColor=dim;painter.BeginPath();painter.MoveTo(new Vector2(0,y));painter.LineTo(new Vector2(width,y));painter.Stroke();
            painter.strokeColor=Accent;painter.BeginPath();painter.MoveTo(new Vector2(0,y));painter.LineTo(new Vector2(thumb,y));painter.Stroke();
            painter.lineWidth=2f;painter.strokeColor=dim;
            double total=CosmicEventsScript.TotalSeconds;
            for(int i=0;i<CosmicEventsScript.Count;i++){
                float x=(float)(CosmicEventsScript.SceneStart(i)/total*width),h=CosmicEventsScript.Scenes[i].Major?9:5;
                painter.BeginPath();painter.MoveTo(new Vector2(x,y-2));painter.LineTo(new Vector2(x,y+h));painter.Stroke();
            }
            painter.fillColor=Accent;painter.BeginPath();painter.Arc(new Vector2(thumb,y),this.m_SeekDragging?9f:7f,Angle.Degrees(0f),Angle.Degrees(360f));painter.ClosePath();painter.Fill();
        }

        private static VisualElement Layer(){
            var layer=new VisualElement{pickingMode=PickingMode.Ignore};
            layer.style.position=Position.Absolute;layer.style.left=0;layer.style.top=0;layer.style.right=0;layer.style.bottom=0;
            return layer;
        }
        private static Label Text(string text,int size){
            var label=new Label(text){pickingMode=PickingMode.Ignore};
            label.style.fontSize=size;CosmicHudText.Outline(label);label.style.marginLeft=0;label.style.marginRight=0;label.style.paddingLeft=0;label.style.paddingRight=0;
            return label;
        }
    }
}
