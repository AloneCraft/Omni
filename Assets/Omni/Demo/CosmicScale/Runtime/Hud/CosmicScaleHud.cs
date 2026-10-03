using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicScale.unity の HUD（"CosmicScale HUD" の UIDocument、UI Toolkit を C# で組みます）。
    /// 左下に主役の天体の名前・直径・前の段との比・一言の説明と、段階の字幕（比較の並び／実際の位置）、右端にカメラ距離の対数の物差し、
    /// 天体のラベルとマーカー（画面上で小さい天体は円のマーカー）、F3 の技術情報を出します。
    /// 文字の大きさは基準 1920x1080 の画素で、動画サイトの標準の再生枠（約 0.6 倍）でも説明が 19 画素以上になる大きさにします
    /// （題 64、天体名 56、大きさ 34、説明 32、注記・ラベル 26、操作の説明 22）。
    /// 1 画素未満に縮んだ古い段は個別のラベルを出さず、「月 … 木星」のように束ねた1つのラベルにします（ラベルの過密を避ける）。
    /// </summary>
    public sealed class CosmicScaleHud:MonoBehaviour{
        [SerializeField]private CosmicScaleDirector m_Director;
        private VisualElement m_Root,m_LabelLayer,m_Ui,m_RulerLayer,m_Tech,m_Wipe,m_WipeCaption;
        private string[] m_LabelTexts=Array.Empty<string>();
        private string m_AnchorText;
        private Label m_Brand,m_Title,m_Subtitle,m_Name,m_Size,m_Fact,m_Note,m_Phase,m_Hint,m_State,m_TechText,m_Cluster,m_WipeDistance;
        private CosmicObserverView m_ObserverView;
        private int m_WipeDistanceShown=-1;
        private readonly List<VisualElement> m_Markers=new List<VisualElement>();
        private readonly List<Label> m_Names=new List<Label>();
        private readonly List<VisualElement> m_MapMarkers=new List<VisualElement>();
        private readonly List<Label> m_MapNames=new List<Label>();
        private CosmicLabelPlacement[] m_Placements;
        private bool m_Built,m_LanguageResolved;
        private float m_RulerFraction;
        private static readonly Color Accent=new Color(0.55f,0.86f,0.96f);
        private static readonly Color Soft=new Color(0.86f,0.9f,0.95f,0.92f);
        /// <summary>画面上の半径がこの画素数を超えた天体はマーカーを出さず、ラベルだけを円板の上へ置きます。</summary>
        public const float MarkerHideRadiusPixels=14;
        /// <summary>主役より何段前までを個別のラベルにするか。</summary>
        public const int IndividualLabelDepth=1;
        /// <summary>物差しの範囲（log10 メートル）。</summary>
        public const double RulerMinLog10=6,RulerMaxLog10=28;
        /// <summary>対数の物差しの上端と下端（画面の高さに対する比）。右下のワイプ（高さの 28%）とその上の見出しと重ならないよう上へ寄せます。</summary>
        public const float RulerTop=0.1f,RulerBottom=0.6f;
        /// <summary>ワイプの一辺（画面の幅・高さに対する比。シーン生成器が RadialObserverRig に入れる値と同じ）。</summary>
        public const float WipeArea=0.28f;

        public void Configure(CosmicScaleDirector director){this.m_Director=director;}
        public VisualElement Root=>this.m_Root;

        private void OnEnable(){this.m_Built=false;}
        private void OnDisable(){this.m_Root=null;this.m_Built=false;if(this.m_Director!=null){this.m_Director.LanguageToggleRequested-=this.ToggleLanguage;}}

        private void Start(){
            if(this.m_Director!=null){this.m_Director.LanguageToggleRequested+=this.ToggleLanguage;}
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
            bool japanese=Application.systemLanguage==SystemLanguage.Japanese;
            CosmicStrings.Language=CosmicStrings.Resolve(argument,japanese,!CosmicFonts.IsWeb&&CosmicFonts.JapaneseAvailable);
        }

        private void Build(){
            UIDocument document=this.GetComponent<UIDocument>();
            if(document==null||this.m_Director==null){return;}
            this.m_Root=document.rootVisualElement;if(this.m_Root==null){return;}
            this.ResolveLanguage();
            this.m_Root.Clear();this.m_Root.pickingMode=PickingMode.Ignore;
            this.m_Root.style.unityFont=CosmicFonts.For(CosmicStrings.Language);
            this.m_Root.style.color=Soft;
            this.m_LabelLayer=Layer();this.m_Root.Add(this.m_LabelLayer);
            this.m_Markers.Clear();this.m_Names.Clear();this.m_MapMarkers.Clear();this.m_MapNames.Clear();
            // ラベルの文字列は言語を切り替えたときだけ作り直します（毎フレーム作らない）。
            this.m_LabelTexts=new string[CosmicCatalog.Count];
            this.m_AnchorText=CosmicStrings.Name(CosmicCatalog.All[CosmicCatalog.AnchorIndex])+" - "+CosmicStrings.Get("label.here");
            foreach(CosmicEntry entry in CosmicCatalog.All){
                this.m_LabelTexts[this.m_Names.Count]=LabelText(entry);
                VisualElement marker=Marker(Accent);Label name=Text(this.m_LabelTexts[this.m_Names.Count],26);
                name.enableRichText=true;name.style.position=Position.Absolute;name.style.color=Accent;
                this.m_LabelLayer.Add(marker);this.m_LabelLayer.Add(name);this.m_Markers.Add(marker);this.m_Names.Add(name);
            }
            var mapColor=new Color(1f,0.85f,0.55f,0.9f);
            foreach(CosmicMapMarker item in CosmicMapMarker.All){
                VisualElement marker=Marker(mapColor);Label name=Text(CosmicStrings.Name(item),24);name.style.position=Position.Absolute;name.style.color=mapColor;
                this.m_LabelLayer.Add(marker);this.m_LabelLayer.Add(name);this.m_MapMarkers.Add(marker);this.m_MapNames.Add(name);
            }
            this.m_Cluster=Text("",24);this.m_Cluster.style.position=Position.Absolute;this.m_Cluster.style.color=new Color(0.7f,0.78f,0.85f,0.8f);this.m_LabelLayer.Add(this.m_Cluster);
            this.m_Ui=Layer();this.m_Root.Add(this.m_Ui);
            var top=new VisualElement{pickingMode=PickingMode.Ignore};top.style.position=Position.Absolute;top.style.left=40;top.style.top=28;this.m_Ui.Add(top);
            this.m_Brand=Text(CosmicStrings.Get("app.brand"),24);this.m_Brand.style.color=Accent;top.Add(this.m_Brand);
            this.m_Title=Text(CosmicStrings.Get("app.title"),64);top.Add(this.m_Title);
            this.m_Subtitle=Text(CosmicStrings.Get("app.subtitle"),30);top.Add(this.m_Subtitle);
            this.m_State=Text("",28);this.m_State.style.marginTop=10;this.m_State.style.color=new Color(1f,0.85f,0.5f);top.Add(this.m_State);
            var bottom=new VisualElement{pickingMode=PickingMode.Ignore};bottom.style.position=Position.Absolute;bottom.style.left=40;bottom.style.bottom=70;bottom.style.maxWidth=1100;this.m_Ui.Add(bottom);
            this.m_Phase=Text("",28);this.m_Phase.style.color=new Color(0.7f,0.8f,0.88f);this.m_Phase.style.whiteSpace=WhiteSpace.Normal;bottom.Add(this.m_Phase);
            this.m_Name=Text("",56);this.m_Name.style.marginTop=6;bottom.Add(this.m_Name);
            this.m_Size=Text("",34);this.m_Size.style.color=Accent;bottom.Add(this.m_Size);
            this.m_Fact=Text("",32);this.m_Fact.style.whiteSpace=WhiteSpace.Normal;this.m_Fact.style.marginTop=4;bottom.Add(this.m_Fact);
            this.m_Note=Text("",26);this.m_Note.style.whiteSpace=WhiteSpace.Normal;this.m_Note.style.color=new Color(1f,0.8f,0.55f);this.m_Note.style.marginTop=2;bottom.Add(this.m_Note);
            this.m_Hint=Text(CosmicStrings.Get(CosmicFonts.IsWeb?"hint.keys.web":"hint.keys"),22);
            this.m_Hint.style.position=Position.Absolute;this.m_Hint.style.left=40;this.m_Hint.style.bottom=24;this.m_Hint.style.color=new Color(0.6f,0.68f,0.75f);this.m_Ui.Add(this.m_Hint);
            this.m_RulerLayer=Layer();this.m_Ui.Add(this.m_RulerLayer);this.m_RulerLayer.generateVisualContent+=this.DrawRuler;
            this.BuildRulerLabels();
            this.m_Tech=new VisualElement{pickingMode=PickingMode.Ignore};this.m_Tech.style.position=Position.Absolute;this.m_Tech.style.right=150;this.m_Tech.style.top=28;
            this.m_Tech.style.backgroundColor=new Color(0.01f,0.02f,0.04f,0.82f);this.m_Tech.style.paddingLeft=12;this.m_Tech.style.paddingRight=12;this.m_Tech.style.paddingTop=8;this.m_Tech.style.paddingBottom=8;
            this.m_Tech.Add(Text(CosmicStrings.Get("tech.title"),28));this.m_TechText=Text("",24);this.m_Tech.Add(this.m_TechText);this.m_Ui.Add(this.m_Tech);
            // ワイプ（RadialObserverRig、右下）の枠と見出し。背景が黒い区間でもワイプの範囲が分かるようにします。
            float wipe=WipeArea*100f;
            this.m_Wipe=new VisualElement{pickingMode=PickingMode.Ignore};this.m_Wipe.style.position=Position.Absolute;
            this.m_Wipe.style.right=0;this.m_Wipe.style.bottom=0;this.m_Wipe.style.width=Length.Percent(wipe);this.m_Wipe.style.height=Length.Percent(wipe);
            var wipeColor=new Color(0.6f,0.7f,0.78f,0.55f);
            this.m_Wipe.style.borderLeftWidth=1;this.m_Wipe.style.borderTopWidth=1;this.m_Wipe.style.borderLeftColor=wipeColor;this.m_Wipe.style.borderTopColor=wipeColor;
            this.m_Ui.Add(this.m_Wipe);
            // 見出しと凡例はワイプの枠の上に出します（文字を大きくしたので、枠の中に置くとワイプの絵を覆うため）。
            this.m_WipeCaption=new VisualElement{pickingMode=PickingMode.Ignore};this.m_WipeCaption.style.position=Position.Absolute;
            this.m_WipeCaption.style.right=0;this.m_WipeCaption.style.bottom=Length.Percent(wipe);this.m_WipeCaption.style.width=Length.Percent(wipe);
            this.m_WipeCaption.style.paddingLeft=8;this.m_WipeCaption.style.paddingBottom=6;
            Label caption=Text(CosmicStrings.Get("wipe.caption"),22);caption.style.color=new Color(0.7f,0.78f,0.85f,0.9f);caption.style.whiteSpace=WhiteSpace.Normal;
            Label legend=Text(CosmicStrings.Get("wipe.legend"),20);legend.style.color=new Color(0.62f,0.72f,0.8f,0.85f);legend.style.whiteSpace=WhiteSpace.Normal;
            this.m_WipeCaption.Add(caption);this.m_WipeCaption.Add(legend);this.m_Ui.Add(this.m_WipeCaption);
            // ワイプのカメラから主カメラ（模型）までの対数空間の距離。模型の右下に出します（CosmicObserverView が毎フレーム測る）。
            this.m_WipeDistance=Text("",30);this.m_WipeDistance.style.position=Position.Absolute;this.m_WipeDistance.style.color=new Color(0.62f,0.92f,1f);
            this.m_Ui.Add(this.m_WipeDistance);this.m_WipeDistanceShown=-1;
            this.m_Built=true;
        }

        private void BuildRulerLabels(){
            for(int e=(int)RulerMinLog10;e<=(int)RulerMaxLog10;e+=3){
                Label tick=Text("1e"+e.ToString(CultureInfo.InvariantCulture)+" m",20);
                tick.style.position=Position.Absolute;tick.style.right=40;tick.style.color=new Color(0.6f,0.68f,0.75f,0.8f);
                tick.name="ruler-"+e.ToString(CultureInfo.InvariantCulture);
                this.m_RulerLayer.Add(tick);
            }
            Label title=Text(CosmicStrings.Get("ruler.title"),22);title.name="ruler-title";title.style.position=Position.Absolute;title.style.right=22;title.style.color=new Color(0.6f,0.68f,0.75f,0.8f);
            this.m_RulerLayer.Add(title);
        }

        private void LateUpdate(){
            if(this.m_Director==null||!this.m_Director.Started||this.m_Director.State==null){return;}
            // 再生中のドメインの再読み込みで UI の要素が失われたら作り直します。
            if(this.m_Root==null||this.m_Ui==null){this.m_Built=false;}
            if(!this.m_Built){this.Build();if(!this.m_Built){return;}}
            this.m_Ui.style.display=this.m_Director.UiHidden?DisplayStyle.None:DisplayStyle.Flex;
            this.m_Wipe.style.display=this.m_Director.Observer!=null&&this.m_Director.Observer.activeInHierarchy?DisplayStyle.Flex:DisplayStyle.None;
            this.m_WipeCaption.style.display=this.m_Wipe.style.display;
            this.m_LabelLayer.style.display=this.m_Director.UiHidden?DisplayStyle.None:DisplayStyle.Flex;
            this.m_Tech.style.display=this.m_Director.TechVisible?DisplayStyle.Flex:DisplayStyle.None;
            float width=this.m_Root.layout.width,height=this.m_Root.layout.height;
            if(!(width>0&&height>0)){return;}
            CosmicShotState state=this.m_Director.State;
            this.UpdateCaption(state);
            this.UpdateLabels(state,width,height);
            this.UpdateRuler(state,height);
            this.UpdateWipeDistance(width,height);
            if(this.m_Director.TechVisible){this.UpdateTech(state);}
            this.m_State.text=this.m_Director.Playing?"":CosmicStrings.Get("state.paused");
        }

        /// <summary>ワイプの中の距離の数値（模型の右下）。表示する整数が変わったときだけ文字列を作ります。</summary>
        private void UpdateWipeDistance(float width,float height){
            if(this.m_ObserverView==null){this.m_ObserverView=this.m_Director.GetComponent<CosmicObserverView>();}
            bool show=this.m_ObserverView!=null&&this.m_ObserverView.HasView&&this.m_Director.Observer!=null&&this.m_Director.Observer.activeInHierarchy&&Screen.width>0&&Screen.height>0;
            this.m_WipeDistance.style.display=show?DisplayStyle.Flex:DisplayStyle.None;
            if(!show){return;}
            int meters=Mathf.RoundToInt(this.m_ObserverView.Distance);
            if(meters!=this.m_WipeDistanceShown){
                this.m_WipeDistanceShown=meters;
                this.m_WipeDistance.text=CosmicStrings.Format("wipe.distance",meters.ToString("N0",CultureInfo.InvariantCulture));
            }
            Vector2 p=this.m_ObserverView.ModelScreenPosition;
            Rect view=this.m_ObserverView.ViewPixelRect;
            float sx=width/Screen.width,sy=height/Screen.height;
            // 模型の右下へ少し離して置き、ワイプの枠の内側に収めます。
            float left=Mathf.Clamp(p.x+20f/sx,view.xMin+4f,view.xMax-180f/sx)*sx;
            float top=(Screen.height-Mathf.Clamp(p.y-10f/sy,view.yMin+44f/sy,view.yMax-4f))*sy;
            this.m_WipeDistance.style.left=left;this.m_WipeDistance.style.top=top;
        }

        private void UpdateCaption(CosmicShotState state){
            int focus=Math.Clamp(state.Focus,0,CosmicCatalog.Count-1);
            CosmicEntry entry=CosmicCatalog.All[focus];
            this.m_Name.text=CosmicStrings.Name(entry);
            string size=CosmicStrings.Size(entry.DiameterMeters);
            if(focus>0){size+="   "+CosmicStrings.Ratio(entry.DiameterMeters/CosmicCatalog.All[focus-1].DiameterMeters);}
            this.m_Size.text=size;
            this.m_Fact.text=CosmicStrings.Fact(entry);
            var notes=new List<string>();
            if(entry.Kind==CosmicKind.BlackHole){notes.Add(CosmicStrings.Get("caption.horizon"));}
            if(entry.Uncertain){notes.Add(CosmicStrings.Get("caption.uncertain"));}
            // 画像のガイドから形を作った天体は、出典を画面に出します（CC BY 4.0 の表示）。
            if(CosmicVolumeAtlas.TryGetCredit(entry.Id,out string credit,out string license)){notes.Add(CosmicStrings.Format("caption.guide",credit,license));}
            if(entry.Kind==CosmicKind.Structure||entry.Kind==CosmicKind.Universe){notes.Add(CosmicStrings.Get("caption.approximate"));}
            this.m_Note.text=string.Join("  ",notes);
            this.m_Phase.text=CosmicStrings.Get(state.MapWeight>0.5f?"caption.map":"caption.row");
            // 冒頭の題名は最初の数段だけ。
            float title=(float)(1-CosmicMath.SmoothStep(1.5,2.5,state.U));
            this.m_Title.style.opacity=title;this.m_Subtitle.style.opacity=title;
        }

        private void UpdateLabels(CosmicShotState state,float width,float height){
            CosmicLayout layout=this.m_Director.Layout;
            int count=CosmicCatalog.Count;
            if(this.m_Placements==null||this.m_Placements.Length!=count){this.m_Placements=new CosmicLabelPlacement[count];}
            CosmicLabelProjection.ProjectAll(layout,state.CameraPosition,state.CameraRotation,CosmicShot.VerticalFovDegrees,width,height,state.Fade,this.m_Placements);
            int focus=Math.Clamp(state.Focus,0,count-1);
            int firstIndividual=Math.Max(0,focus-IndividualLabelDepth);
            int clusterFirst=-1,clusterLast=-1;
            for(int i=0;i<count;i++){
                CosmicLabelPlacement p=this.m_Placements[i];
                bool individual=i>=firstIndividual&&i<=focus+1;
                // 入れ子の段階では天の川を「あなたはここ」として常に出します。
                bool anchorInMap=state.MapWeight>0.5f&&i==CosmicCatalog.AnchorIndex;
                if(p.Visible&&!individual&&!anchorInMap&&i<firstIndividual&&p.RadiusPixels<MarkerHideRadiusPixels&&state.MapWeight<0.5f){
                    if(clusterFirst<0){clusterFirst=i;}clusterLast=i;
                }
                bool show=p.Visible&&(individual||anchorInMap);
                Place(this.m_Markers[i],this.m_Names[i],p,show,anchorInMap?this.m_AnchorText:this.m_LabelTexts[i]);
            }
            if(clusterFirst>=0){
                CosmicLabelPlacement p=this.m_Placements[clusterLast];
                this.m_Cluster.style.display=DisplayStyle.Flex;
                this.m_Cluster.text=clusterFirst==clusterLast?CosmicStrings.Name(CosmicCatalog.All[clusterFirst]):CosmicStrings.Name(CosmicCatalog.All[clusterFirst])+" ... "+CosmicStrings.Name(CosmicCatalog.All[clusterLast]);
                this.m_Cluster.style.left=p.X+8;this.m_Cluster.style.top=p.Y+6;
            }else{this.m_Cluster.style.display=DisplayStyle.None;}
            // 入れ子の段階の目印（アンドロメダ銀河など）。
            Quaternion inverse=Quaternion.Inverse(state.CameraRotation);
            double tanHalf=Math.Tan(CosmicShot.VerticalFovDegrees*Math.PI/360.0);
            for(int i=0;i<CosmicMapMarker.All.Length;i++){
                CosmicLabelPlacement p=CosmicLabelProjection.Project(state.CameraPosition,inverse,tanHalf,width,height,layout.Marker(i),1,out _,out _);
                Place(this.m_MapMarkers[i],this.m_MapNames[i],p,p.Visible&&state.MapWeight>0.6f,null);
            }
        }

        /// <summary>天体のラベル: 名前の横に直径（主役の説明と同じ単位）を淡い色で添えます。</summary>
        private static string LabelText(CosmicEntry entry)=>CosmicStrings.Name(entry)+"  <color=#A9BDCB>"+CosmicStrings.Size(entry.DiameterMeters)+"</color>";

        private static void Place(VisualElement marker,Label name,CosmicLabelPlacement p,bool show,string overrideText){
            if(!show){marker.style.display=DisplayStyle.None;name.style.display=DisplayStyle.None;return;}
            bool small=p.RadiusPixels<MarkerHideRadiusPixels;
            marker.style.display=small?DisplayStyle.Flex:DisplayStyle.None;
            marker.style.left=p.X-5;marker.style.top=p.Y-5;
            name.style.display=DisplayStyle.Flex;
            if(overrideText!=null&&name.text!=overrideText){name.text=overrideText;}
            name.style.left=p.X+(small?12:-30);
            name.style.top=small?p.Y-16:p.Y-p.RadiusPixels-36;
        }

        private void UpdateRuler(CosmicShotState state,float height){
            double log=Math.Log10(Math.Max(state.Distance,1));
            this.m_RulerFraction=(float)Math.Clamp((log-RulerMinLog10)/(RulerMaxLog10-RulerMinLog10),0,1);
            float top=height*RulerTop,bottom=height*RulerBottom;
            foreach(VisualElement child in this.m_RulerLayer.Children()){
                if(child.name=="ruler-title"){child.style.top=top-44;continue;}
                if(child.name!=null&&child.name.StartsWith("ruler-",StringComparison.Ordinal)
                   &&int.TryParse(child.name.Substring(6),NumberStyles.Integer,CultureInfo.InvariantCulture,out int e)){
                    float f=(float)((e-RulerMinLog10)/(RulerMaxLog10-RulerMinLog10));
                    child.style.top=bottom-(bottom-top)*f-13;
                }
            }
            this.m_RulerLayer.MarkDirtyRepaint();
        }

        private void DrawRuler(MeshGenerationContext context){
            float width=this.m_RulerLayer.layout.width,height=this.m_RulerLayer.layout.height;
            if(!(width>0&&height>0)){return;}
            Painter2D painter=context.painter2D;
            float x=width-26,top=height*RulerTop,bottom=height*RulerBottom;
            painter.strokeColor=new Color(0.6f,0.7f,0.78f,0.5f);painter.lineWidth=1.5f;
            painter.BeginPath();painter.MoveTo(new Vector2(x,top));painter.LineTo(new Vector2(x,bottom));painter.Stroke();
            for(int e=(int)RulerMinLog10;e<=(int)RulerMaxLog10;e++){
                float y=bottom-(bottom-top)*(float)((e-RulerMinLog10)/(RulerMaxLog10-RulerMinLog10));
                float tick=e%3==0?8:4;
                painter.BeginPath();painter.MoveTo(new Vector2(x-tick,y));painter.LineTo(new Vector2(x,y));painter.Stroke();
            }
            float cy=bottom-(bottom-top)*this.m_RulerFraction;
            painter.fillColor=Accent;
            painter.BeginPath();painter.MoveTo(new Vector2(x+2,cy));painter.LineTo(new Vector2(x+12,cy-6));painter.LineTo(new Vector2(x+12,cy+6));painter.ClosePath();painter.Fill();
        }

        private void UpdateTech(CosmicShotState state){
            CosmicVector origin=CosmicMath.Read(state.CameraPosition);
            double fromOrigin=origin.Length;
            // float32 で原点から測った位置を持ったときの量子化誤差（半 ulp）。
            double ulp=fromOrigin>0?Math.Pow(2,Math.Floor(Math.Log(fromOrigin,2))-23)*0.5:0;
            this.m_TechText.text=CosmicStrings.Format("tech.distance",state.Distance.ToString("0.###e0",CultureInfo.InvariantCulture))+"\n"
                +CosmicStrings.Format("tech.origin",fromOrigin.ToString("0.###e0",CultureInfo.InvariantCulture))+"\n"
                +CosmicStrings.Format("tech.float",ulp.ToString("0.##e0",CultureInfo.InvariantCulture))+"\n"
                +CosmicStrings.Get("tech.logical")+"\n"+CosmicStrings.Get("tech.radial")+"\n"
                +CosmicStrings.Format("tech.brg",Omni.BatchRendering.RadialSceneBatchRendererService.BackendState.ToString())
                +"\nu="+state.U.ToString("0.000",CultureInfo.InvariantCulture);
        }

        private static VisualElement Layer(){
            var layer=new VisualElement{pickingMode=PickingMode.Ignore};
            layer.style.position=Position.Absolute;layer.style.left=0;layer.style.top=0;layer.style.right=0;layer.style.bottom=0;
            return layer;
        }
        private static VisualElement Marker(Color color){
            var marker=new VisualElement{pickingMode=PickingMode.Ignore};
            marker.style.position=Position.Absolute;marker.style.width=10;marker.style.height=10;
            marker.style.borderLeftWidth=1.5f;marker.style.borderRightWidth=1.5f;marker.style.borderTopWidth=1.5f;marker.style.borderBottomWidth=1.5f;
            marker.style.borderLeftColor=color;marker.style.borderRightColor=color;marker.style.borderTopColor=color;marker.style.borderBottomColor=color;
            marker.style.borderTopLeftRadius=5;marker.style.borderTopRightRadius=5;marker.style.borderBottomLeftRadius=5;marker.style.borderBottomRightRadius=5;
            return marker;
        }
        private static Label Text(string text,int size){
            var label=new Label(text){pickingMode=PickingMode.Ignore};
            label.style.fontSize=size;label.style.marginLeft=0;label.style.marginRight=0;label.style.paddingLeft=0;label.style.paddingRight=0;
            return label;
        }
    }
}
