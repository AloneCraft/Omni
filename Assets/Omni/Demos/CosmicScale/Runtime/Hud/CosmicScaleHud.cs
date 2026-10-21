using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicScale.unity の HUD（"CosmicScale HUD" の UIDocument、UI Toolkit を C# で組みます）。
    /// 画面は上下2分割です（俯瞰を表示中は上半分が主カメラ、下半分が俯瞰。隠したときは主カメラが全体。CosmicObserverView）。
    /// 主カメラの画面は横長で左側が空くので、情報は左に集めます: 左上に題、左下（主画面の下端寄り）に主役の天体の名前・直径・前の段との比・
    /// 一言の説明と段階の字幕。主画面の下端の右寄りに、主役までのカメラの距離（論理の値、1e6〜1e27 m の対数）の横の物差し。
    /// 俯瞰の中には、主カメラ（模型）から注視点までの Unity 距離（圧縮後の描画空間の m）を測る縦の定規を、右寄りに立てます
    /// （両者から水平の引き出し線、間隔は距離から動的に選び、目盛りは線分の上の点を投影した遠近の正しい位置）。
    /// 俯瞰の見出しは下半分の左上、操作の説明は左下。天体のラベルとマーカー（画面上で小さい天体は円の
    /// マーカー）は主画面の中に投影し、F3 で技術情報を出します。
    /// 文字の大きさは基準 1920x1080 の画素で、動画サイトの標準の再生枠（約 0.6 倍）でも説明が 19 画素以上になる大きさにします
    /// （題 64、天体名 56、大きさ 34、説明 32、注記・ラベル 26、操作の説明 22）。
    /// 1 画素未満に縮んだ古い段は個別のラベルを出さず、「月 … 木星」のように束ねた1つのラベルにします（ラベルの過密を避ける）。
    /// Edit Mode（Play していないとき）も表示します（2026-10-06 のユーザーの指示。一時停止の表示の代わりに「Edit Mode」）。
    /// </summary>
    [ExecuteAlways]
    public sealed class CosmicScaleHud:MonoBehaviour{
        [SerializeField]private CosmicScaleDirector m_Director;
        private VisualElement m_Root,m_LabelLayer,m_Ui,m_RulerLayer,m_Tech,m_Wipe,m_WipeCaption,m_TopBlock,m_BottomBlock;
        private Omni.OmniHudTooltip m_Tooltip;
        // 俯瞰の画角のスライダー（下半分の右上）。UI Toolkit の Slider はテーマの USS が無いと見えないので、溝とつまみを自分で描きます。
        private VisualElement m_FovControl,m_FovHit,m_FovTrack,m_FovFill,m_FovKnob;
        // 俯瞰の視点のプリセットのボタン（上・左・右・内部）。
        private readonly List<Label> m_PresetButtons=new List<Label>();
        private int m_PresetShown=-1;
        private Label m_FovLabel;
        private float m_FovShown=-1;
        /// <summary>スライダーの溝の幅（パネルの画素）。</summary>
        public const float FovTrackWidth=220f;
        /// <summary>真上の視点で、視点のボタンと画角のスライダーを置く左端（パネルの画素。定規の目盛りの数字の右）。</summary>
        public const float AboveControlLeft=150f;
        /// <summary>スライダーのクリックの判定の帯の高さ（パネルの画素）。見た目の溝（8）より上下に広げます。</summary>
        public const float FovHitHeight=36f;
        /// <summary>
        /// シークバー（2026-10-06 のユーザーの指示「矢印キー入力ではなく CosmicHierarchy のようなスライダーで移動。ラベルには天体の名前」）。
        /// 位置は上のペインの上端、題の右（2026-10-21 のユーザーの指示。幅は画面の残り全部）。狭い画面では題の下。
        /// 再生位置 u（0〜最後の段）を横に並べ、各段に目盛り、天体の名前は重ならない所だけに出します。押してドラッグするとその位置へ跳び、
        /// 離すと元の再生の状態へ戻ります。Play 中は Input System のマウス、Edit Mode は Game View の OnGUI のイベントで受けます
        /// （UI Toolkit の実行時のパネルは Edit Mode では入力を受けないため）。高さ（パネルの画素）と線の位置。
        /// </summary>
        public const float SeekHeight=70f,SeekTrackY=58f;
        /// <summary>シークバーの天体の名前の行の上端（その上の行に左端の「Home」と右端の「End」）。</summary>
        public const float SeekNameTop=18f;
        /// <summary>シークバーと題・操作の説明の間の余白、操作の説明の行の高さ（画素）。シークバーは上のペインの上端（題の下）に置きます。</summary>
        public const float SeekGap=8f,HintHeight=28f;
        /// <summary>題の上端、題とシークバーの間隔、シークバーを題の右に置くのに要る最小の幅（画素）。</summary>
        public const float TitleTop=24f,TitleGap=40f,SeekMinimumWidth=420f;
        /// <summary>題の最大の幅（画面の幅に対する %）。長い題は折り返し、シークバーに画面の半分以上を残します。</summary>
        public const float TitleMaxWidthPercent=42f;
        /// <summary>視点のボタンと画角のスライダーの上端（下のペインの上端から、画素）。右上の遠い面の印の下。</summary>
        public const float FovControlBelowWipe=52f;
        private float m_TitleWidth;

        /// <summary>
        /// シークバーの左端と上端（パネルの画素）。題の右（上端は題の上端）に置き、右に <see cref="SeekMinimumWidth"/> 以上の幅が残らない狭い画面では、題の下（左端 40）に置く。
        /// 題の幅が分からない（0）うちも題の下。
        /// </summary>
        public static void SeekPlacement(float panelWidth,float titleWidth,float titleHeight,out float left,out float top){
            left=40f+titleWidth+TitleGap;
            bool beside=titleWidth>0f&&panelWidth-left-40f>=SeekMinimumWidth;
            top=beside?TitleTop:TitleTop+Mathf.Max(titleHeight,0f)+SeekGap;
            if(!beside){left=40f;}
        }
        private VisualElement m_Seek,m_SeekTrack;
        private readonly List<Label> m_SeekLabels=new List<Label>();
        private float m_SeekFraction,m_SeekLaidOutWidth=-1,m_SeekDrawnFraction=-1;
        private bool m_SeekDragging,m_SeekWasPlaying,m_SeekDrawnDragging;
        /// <summary>Edit Mode の OnGUI でドラッグ中の部品（0 なし、1 シークバー、2 俯瞰の画角）。</summary>
        private int m_EditDrag;
        /// <summary>LateUpdate で読んだゲームの画面の大きさ（画素）。<see cref="PanelToScreen"/> が使います。</summary>
        private Vector2 m_GameScreen;
        private string[] m_LabelTexts=Array.Empty<string>();
        private string m_AnchorText;
        private Label m_Brand,m_Title,m_Subtitle,m_Name,m_Size,m_Fact,m_Note,m_Phase,m_Hint,m_State,m_TechText,m_Cluster,m_RulerTitle,m_UnityTitle,m_UnityValue,m_UnityTarget,m_UnityCamera;
        private readonly List<Label> m_RulerTicks=new List<Label>();
        private readonly List<Label> m_UnityTicks=new List<Label>();
        private float m_MainHeight;
        private bool m_Split;
        // 俯瞰の Unity 距離の定規（パネルの座標）。
        private bool m_UnityVisible;
        private float m_UnityX;
        private Vector2 m_UnityTargetPoint,m_UnityCameraPoint;
        // 俯瞰の far の面の印（パネルの座標）。上端より上にあるときは上端に上向きの三角、俯瞰の中なら線の上に短い横線。
        private Label m_FarLabel;
        private string m_FarText;
        private bool m_FarVisible,m_FarAbove;
        private Vector2 m_FarPoint;
        private static readonly Color FarColor=new Color(0.62f,0.92f,1f,0.95f);
        private readonly float[] m_UnityTickY=new float[CosmicObserverView.MaximumRulerTicks];
        // 目盛りごとに表示中の値（m）。隠れている目盛りも、次に出るときに値が違えば書き直します。
        private readonly float[] m_UnityTickValue=new float[CosmicObserverView.MaximumRulerTicks];
        private int m_UnityTickCount,m_UnityShown=-1,m_UnityFocusShown=-1;
        private CosmicObserverView m_ObserverView;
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
        /// <summary>物差しの範囲（log10 メートル）。最小は梯子の先頭（原子の直径 2×10^-10 m のカメラ距離）まで。</summary>
        public const double RulerMinLog10=-10,RulerMaxLog10=28;
        /// <summary>物差しの最初の数字の目盛り（log10 メートル）。数字は 3 桁ごと（1e-9、1e-6、…、1e0、1e3 …）。</summary>
        public const int RulerFirstLabelLog10=-9;
        /// <summary>横の物差しの左端（画面の幅に対する比。左は情報の領域）と、右端の余白（画素）、境目からの距離（画素）。</summary>
        public const float RulerLeft=0.5f,RulerRightMargin=70f,RulerGap=34f;
        /// <summary>左の情報の幅（画面の幅に対する %）。主役は主画面の上下いっぱいに写るので、その左の縁にかからない幅にします。</summary>
        public const float InfoWidthPercent=36f;
        /// <summary>
        /// 俯瞰の Unity 距離の定規の位置（画面の幅に対する比）。左端に置きます（2026-10-05 のユーザーの指示: 右は天体が明るくて読めない。
        /// 左は天体が小さく空いている）。目盛りの数字と合計は定規の右、両端の表示は定規の上下に置きます。
        /// </summary>
        public const float UnityRulerX=0.03f;
        /// <summary>俯瞰の見出しと凡例の左端（画素）。左端の定規の文字（注視点の名前と目盛りの数字）と重ならない位置です。</summary>
        public const float WipeCaptionLeft=300f;
        /// <summary>ワイプの一辺（画面の幅・高さに対する比。シーン生成器が RadialObserverRig に入れる値と同じ）。</summary>
        public const float WipeArea=0.28f;

        public void Configure(CosmicScaleDirector director){this.m_Director=director;}
        private bool m_HintTouch;
        private string m_HintShown;
        // Edit Mode はキーが届かない（OnGUI の説明）ので、バーと Inspector で段を選ぶ説明にします。
        private string HintKey=>!Application.isPlaying?"hint.edit":this.m_HintTouch?"hint.touch":CosmicFonts.IsWeb?"hint.keys.web":"hint.keys";
        public VisualElement Root=>this.m_Root;

        // 言語の切り替えの購読は、無効にして戻したとき（Edit Mode の Inspector のボタンも使う）にも続くよう OnEnable で行います。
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
            bool japanese=Omni.Localization.OmniL10n.IsJapaneseEnvironment();
            CosmicStrings.Language=CosmicStrings.Resolve(argument,japanese,!CosmicFonts.IsWeb&&CosmicFonts.JapaneseAvailable);
        }

        private void Build(){
            UIDocument document=this.GetComponent<UIDocument>();
            if(document==null||this.m_Director==null){return;}
            this.m_Root=document.rootVisualElement;if(this.m_Root==null){return;}
            this.m_Tooltip=Omni.OmniHudTooltip.Attach(this.m_Root,fontSize:18);
            this.ResolveLanguage();
            this.m_Root.Clear();this.m_Root.pickingMode=PickingMode.Ignore;
            this.m_Root.style.unityFontDefinition=CosmicFonts.DefinitionFor(CosmicStrings.Language);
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
            var top=new VisualElement{pickingMode=PickingMode.Ignore};top.style.position=Position.Absolute;top.style.left=40;top.style.top=24;this.m_Ui.Add(top);this.m_TopBlock=top;
            // ブランドと一時停止の表示は同じ行に置きます（上半分は高さが 540 しかなく、題の下に置くと主役の説明と重なったため）。
            var brandRow=new VisualElement{pickingMode=PickingMode.Ignore};brandRow.style.flexDirection=FlexDirection.Row;brandRow.style.alignItems=Align.Center;top.Add(brandRow);
            this.m_Brand=Text(CosmicStrings.Get("app.brand"),24);this.m_Brand.style.color=Accent;brandRow.Add(this.m_Brand);
            this.m_Title=Text(CosmicStrings.Get("app.title"),64);this.m_Title.style.whiteSpace=WhiteSpace.Normal;top.Add(this.m_Title);
            top.style.maxWidth=Length.Percent(TitleMaxWidthPercent);
            this.m_Subtitle=Text(CosmicStrings.Get("app.subtitle"),30);top.Add(this.m_Subtitle);
            this.m_State=Text("",26);this.m_State.style.marginLeft=28;this.m_State.style.color=new Color(1f,0.85f,0.5f);brandRow.Add(this.m_State);
            // 主役の説明は主画面の下端寄りの左に置き、右の横の物差しと重ならない幅にします（位置は LateUpdate で主画面の高さに合わせる）。
            var bottom=new VisualElement{pickingMode=PickingMode.Ignore};bottom.style.position=Position.Absolute;bottom.style.left=40;bottom.style.bottom=70;bottom.style.maxWidth=Length.Percent(InfoWidthPercent);this.m_Ui.Add(bottom);this.m_BottomBlock=bottom;
            this.m_Phase=Text("",28);this.m_Phase.style.color=new Color(0.7f,0.8f,0.88f);this.m_Phase.style.whiteSpace=WhiteSpace.Normal;bottom.Add(this.m_Phase);
            this.m_Name=Text("",56);this.m_Name.style.marginTop=6;bottom.Add(this.m_Name);
            this.m_Size=Text("",34);this.m_Size.style.color=Accent;bottom.Add(this.m_Size);
            this.m_Fact=Text("",32);this.m_Fact.style.whiteSpace=WhiteSpace.Normal;this.m_Fact.style.marginTop=4;bottom.Add(this.m_Fact);
            this.m_Note=Text("",26);this.m_Note.style.whiteSpace=WhiteSpace.Normal;this.m_Note.style.color=new Color(1f,0.8f,0.55f);this.m_Note.style.marginTop=2;bottom.Add(this.m_Note);
            this.m_HintTouch=this.m_Director.TouchInput;
            this.m_HintShown=this.HintKey;
            this.m_Hint=Text(CosmicStrings.Get(this.m_HintShown),22);
            // 操作の説明はシークバーの上。
            this.m_Hint.style.position=Position.Absolute;this.m_Hint.style.left=40;this.m_Hint.style.right=40;this.m_Hint.style.whiteSpace=WhiteSpace.Normal;this.m_Hint.style.top=0;this.m_Hint.style.color=new Color(0.6f,0.68f,0.75f);this.m_Ui.Add(this.m_Hint);
            this.m_Seek=new VisualElement{pickingMode=PickingMode.Ignore};
            this.m_Seek.style.position=Position.Absolute;this.m_Seek.style.left=40;this.m_Seek.style.right=40;this.m_Seek.style.top=0;this.m_Seek.style.height=SeekHeight;
            this.m_SeekTrack=Layer();this.m_SeekTrack.generateVisualContent+=this.DrawSeekBar;this.m_Seek.Add(this.m_SeekTrack);
            this.m_SeekLabels.Clear();
            foreach(CosmicEntry entry in CosmicCatalog.All){
                Label label=Text(CosmicStrings.Name(entry),16);label.style.position=Position.Absolute;label.style.top=SeekNameTop;label.style.color=new Color(0.6f,0.68f,0.75f);
                this.m_Seek.Add(label);this.m_SeekLabels.Add(label);
            }
            // 左端（陽子）の上に「Home」、右端の上に「End」（キーの名前。2026-10-06 のユーザーの指示）。
            Label home=Text("Home",16);home.style.position=Position.Absolute;home.style.top=0;home.style.left=0;home.style.color=new Color(0.6f,0.68f,0.75f);this.m_Seek.Add(home);
            Label end=Text("End",16);end.style.position=Position.Absolute;end.style.top=0;end.style.right=0;end.style.color=new Color(0.6f,0.68f,0.75f);this.m_Seek.Add(end);
            this.m_Ui.Add(this.m_Seek);
            this.m_SeekLaidOutWidth=-1;this.m_SeekDrawnFraction=-1;
            this.m_RulerLayer=Layer();this.m_Ui.Add(this.m_RulerLayer);this.m_RulerLayer.generateVisualContent+=this.DrawRuler;
            this.BuildRulerLabels();
            this.m_Tech=new VisualElement{pickingMode=PickingMode.Ignore};this.m_Tech.style.position=Position.Absolute;this.m_Tech.style.right=150;this.m_Tech.style.top=28;
            this.m_Tech.style.backgroundColor=new Color(0.01f,0.02f,0.04f,0.82f);this.m_Tech.style.paddingLeft=12;this.m_Tech.style.paddingRight=12;this.m_Tech.style.paddingTop=8;this.m_Tech.style.paddingBottom=8;
            this.m_Tech.Add(Text(CosmicStrings.Get("tech.title"),28));this.m_TechText=Text("",24);this.m_Tech.Add(this.m_TechText);this.m_Ui.Add(this.m_Tech);
            // 上下の境目の線（俯瞰を表示中だけ）。
            this.m_Wipe=new VisualElement{pickingMode=PickingMode.Ignore};this.m_Wipe.style.position=Position.Absolute;
            this.m_Wipe.style.left=0;this.m_Wipe.style.right=0;this.m_Wipe.style.height=1;this.m_Wipe.style.backgroundColor=new Color(0.6f,0.7f,0.78f,0.55f);
            this.m_Ui.Add(this.m_Wipe);
            // 俯瞰の見出しと凡例（下半分の左上。右は float の物差しの領域）。
            this.m_WipeCaption=new VisualElement{pickingMode=PickingMode.Ignore};this.m_WipeCaption.style.position=Position.Absolute;
            // 幅は画面の中央（俯瞰の注視点）にかからない範囲（左 300 画素から幅の 24%）。
            this.m_WipeCaption.style.left=WipeCaptionLeft;this.m_WipeCaption.style.maxWidth=Length.Percent(24f);
            // 下地: 星空の上でも読めるように、また定規の引き出し線（注視点から左の定規へ）が文字の上を横切らないように。
            this.m_WipeCaption.style.backgroundColor=new Color(0.01f,0.02f,0.04f,0.45f);
            this.m_WipeCaption.style.paddingLeft=8;this.m_WipeCaption.style.paddingRight=8;this.m_WipeCaption.style.paddingTop=4;this.m_WipeCaption.style.paddingBottom=6;
            // 俯瞰の説明は 1 文（2026-10-06 のユーザーの指示。以前の模型・視錐台・定規の凡例は外した）。
            Label caption=Text(CosmicStrings.Get("wipe.overview"),24);caption.style.color=new Color(0.7f,0.78f,0.85f,0.92f);caption.style.whiteSpace=WhiteSpace.Normal;
            this.m_WipeCaption.Add(caption);this.m_Ui.Add(this.m_WipeCaption);
            this.BuildFovControl();
            this.m_Built=true;
        }

        private void BuildRulerLabels(){
            var tickColor=new Color(0.6f,0.68f,0.75f,0.85f);
            this.m_RulerTicks.Clear();this.m_UnityTicks.Clear();
            for(int e=RulerFirstLabelLog10;e<=(int)RulerMaxLog10;e+=3){
                Label tick=Text("1e"+e.ToString(CultureInfo.InvariantCulture),18);
                tick.style.position=Position.Absolute;tick.style.color=tickColor;tick.userData=e;
                this.m_RulerLayer.Add(tick);this.m_RulerTicks.Add(tick);
            }
            this.m_RulerTitle=Text(CosmicStrings.Get("ruler.title"),20);this.m_RulerTitle.style.position=Position.Absolute;this.m_RulerTitle.style.color=tickColor;
            this.m_RulerLayer.Add(this.m_RulerTitle);
            // 俯瞰の Unity 距離の定規の文字（目盛りの値は間隔が変わったときだけ書き直す）。
            var unityColor=new Color(1f,0.86f,0.35f);
            for(int i=0;i<CosmicObserverView.MaximumRulerTicks;i++){
                Label tick=Text("",18);tick.style.position=Position.Absolute;tick.style.color=new Color(1f,0.9f,0.6f,0.9f);
                this.m_RulerLayer.Add(tick);this.m_UnityTicks.Add(tick);
            }
            this.m_UnityTitle=Text(CosmicStrings.Get("ruler.unity.title"),20);this.m_UnityTitle.style.position=Position.Absolute;this.m_UnityTitle.style.color=unityColor;
            this.m_UnityValue=Text("",30);this.m_UnityValue.style.position=Position.Absolute;this.m_UnityValue.style.color=unityColor;
            this.m_UnityTarget=Text("",20);this.m_UnityTarget.style.position=Position.Absolute;this.m_UnityTarget.style.color=unityColor;
            this.m_UnityCamera=Text(CosmicStrings.Get("ruler.unity.camera"),20);this.m_UnityCamera.style.position=Position.Absolute;this.m_UnityCamera.style.color=unityColor;
            this.m_RulerLayer.Add(this.m_UnityTitle);this.m_RulerLayer.Add(this.m_UnityValue);this.m_RulerLayer.Add(this.m_UnityTarget);this.m_RulerLayer.Add(this.m_UnityCamera);
            Array.Fill(this.m_UnityTickValue,float.NaN);this.m_UnityShown=-1;this.m_UnityFocusShown=-1;
            this.m_FarLabel=Text("",20);this.m_FarLabel.style.position=Position.Absolute;this.m_FarLabel.style.color=FarColor;this.m_RulerLayer.Add(this.m_FarLabel);this.m_FarText=null;
        }

        private void LateUpdate(){
            if(this.m_Director==null||!this.m_Director.Started||this.m_Director.State==null){return;}
            // 再生中のドメインの再読み込みで UI の要素が失われたら作り直します。
            if(this.m_Root==null||this.m_Ui==null){this.m_Built=false;}
            if(!this.m_Built){this.Build();if(!this.m_Built){return;}}
            this.m_GameScreen=new Vector2(Screen.width,Screen.height);
            this.m_Ui.style.display=this.m_Director.UiHidden?DisplayStyle.None:DisplayStyle.Flex;
            if(this.m_ObserverView==null){this.m_ObserverView=this.m_Director.GetComponent<CosmicObserverView>();}
            this.m_Split=this.m_ObserverView!=null?this.m_ObserverView.OverviewVisible:this.m_Director.Observer!=null&&this.m_Director.Observer.activeInHierarchy;
            DisplayStyle split=this.m_Split?DisplayStyle.Flex:DisplayStyle.None;
            this.m_Wipe.style.display=split;this.m_WipeCaption.style.display=split;
            this.m_FovControl.style.display=split;
            this.m_LabelLayer.style.display=this.m_Director.UiHidden?DisplayStyle.None:DisplayStyle.Flex;
            this.m_Tech.style.display=this.m_Director.TechVisible?DisplayStyle.Flex:DisplayStyle.None;
            float width=this.m_Root.layout.width,height=this.m_Root.layout.height;
            if(!(width>0&&height>0)){return;}
            // 主画面の高さ（俯瞰を表示中は上半分）。主画面は画面の上端から始まります。
            this.m_MainHeight=this.m_Split?height*CosmicObserverView.MainSplitRect.height:height;
            this.m_Wipe.style.top=this.m_MainHeight;
            this.m_WipeCaption.style.top=this.m_MainHeight+16f;
            // シークバーは上のペインの上端、題（ブランド・題・副題）の右に置き、残りの幅いっぱいに広げます（2026-10-21 のユーザーの指示「題の右に。画面の大きさに応じて可変幅」）。
            // 操作の説明は、シークバーのすぐ下に続けます（2026-10-15 のユーザーの指示でシークバーと一緒に動かす）。
            // 題が消える段（題は薄れて表示を外す）でシークバーが動かないよう、題の幅は最大値を覚えます。右の幅が足りない狭い画面では、従来どおり題の下へ置きます。
            this.m_TopBlock.style.top=TitleTop;
            this.m_TitleWidth=Mathf.Max(this.m_TitleWidth,this.m_TopBlock.layout.width);
            SeekPlacement(width,this.m_TitleWidth,this.m_TopBlock.layout.height,out float seekLeft,out float seekTop);
            float hintTop=seekTop+SeekHeight+4f;
            this.m_Seek.style.left=seekLeft;this.m_Seek.style.top=seekTop;this.m_Seek.style.bottom=StyleKeyword.Auto;
            this.m_Hint.style.left=seekLeft;this.m_Hint.style.top=hintTop;this.m_Hint.style.bottom=StyleKeyword.Auto;
            // 視点のボタンと画角のスライダーは、俯瞰（下のペイン）の操作なので下のペインに置きます（2026-10-21 のユーザーの指示「下のカメラに必要な UI が上にあるのはおかしい」）。
            // 下のペインの右上、遠い面の印（右上の文字）の下。左は定規と「注視点」「主カメラ」の文字で埋まるため、右に置きます。
            // 俯瞰の見出しは、真上の視点でも左の列にそろえます。
            bool above=this.m_ObserverView!=null&&this.m_ObserverView.Preset==CosmicObserverView.OverviewPreset.Above;
            this.m_WipeCaption.style.left=above?AboveControlLeft:WipeCaptionLeft;
            this.m_FovControl.style.left=StyleKeyword.Auto;this.m_FovControl.style.right=40;
            this.m_FovControl.style.top=this.m_MainHeight+FovControlBelowWipe;
            this.UpdateFovControl();
            // 主役の説明は主画面の下端寄り（俯瞰を表示中は境目の少し上）。全体のときは画面の下端。
            this.m_BottomBlock.style.bottom=this.m_Split?height-this.m_MainHeight+18f:40f;
            CosmicShotState state=this.m_Director.State;
            this.UpdateCaption(state);
            this.UpdateLabels(state,width,this.m_MainHeight);
            this.UpdateRuler(state,width);
            if(this.m_Director.TechVisible){this.UpdateTech(state);}
            this.UpdateSeekBar();
            this.m_State.text=!Application.isPlaying?CosmicStrings.Get("state.edit"):this.m_Director.Playing?"":CosmicStrings.Get("state.paused");
            // 操作の説明は、最後の操作がタッチかどうかで切り替えます（スマホはスワイプとタップ）。
            this.m_HintTouch=this.m_Director.TouchInput;
            string hint=this.HintKey;
            if(hint!=this.m_HintShown){this.m_HintShown=hint;this.m_Hint.text=CosmicStrings.Get(hint);}
        }

        private void UpdateCaption(CosmicShotState state){
            int focus=Math.Clamp(state.Focus,0,CosmicCatalog.Count-1);
            CosmicEntry entry=CosmicCatalog.All[focus];
            this.m_Name.text=CosmicStrings.Name(entry);
            string size=CosmicStrings.EntrySize(entry);
            // 「前の何倍」は梯子の並びの基準（見た目の直径。ブラックホールは影、円盤のある天体は円盤）どうしの比です。
            if(focus>0){size+="   "+CosmicStrings.Ratio(entry.DisplayDiameterMeters/CosmicCatalog.All[focus-1].DisplayDiameterMeters);}
            this.m_Size.text=size;
            this.m_Fact.text=CosmicStrings.Fact(entry);
            var notes=new List<string>();
            if(Omni.BatchRendering.OmniForwardLightingNotice.IsActive){notes.Add(Omni.BatchRendering.OmniForwardLightingNotice.Text(CosmicStrings.Language==CosmicLanguage.Japanese));}
            // 月へ着地したあとに引く間は、月面からの高さに応じた注記（砂 → 足跡・クレーター → 山 → 地平線の曲がり → 球体）。
            if(state.MoonHeight>=0){notes.Add(CosmicStrings.Format(CosmicMoonApproach.PullbackNoteKey(state.MoonHeight),CosmicStrings.Size(state.MoonHeight)));}
            if(entry.Kind==CosmicKind.BlackHole){notes.Add(CosmicStrings.Get("caption.horizon"));}
            if(entry.Kind==CosmicKind.BlackHole&&entry.HasBrightDisk){notes.Add(CosmicStrings.Get("caption.disk"));}
            if(entry.Kind==CosmicKind.NeutronStar){
                notes.Add(CosmicStrings.NeutronStarCaption(entry));
                notes.Add(CosmicStrings.Get(entry.HasBrightDisk?"caption.accreting":"caption.pulsar"));
            }
            if(entry.StarStyle==CosmicStarStyle.ExtremeUltraviolet){notes.Add(CosmicStrings.Get("caption.euv"));}
            if(entry.RingProfile==1){notes.Add(CosmicStrings.Get("caption.dustRings"));}
            if(entry.Uncertain){notes.Add(CosmicStrings.Get("caption.uncertain"));}
            // 画像のガイドから形を作った天体は、出典を画面に出します（CC BY 4.0 の表示）。
            if(CosmicVolumeAtlas.TryGetCredit(entry.Id,out string credit,out string license)){notes.Add(CosmicStrings.Format("caption.guide",credit,license));}
            if(entry.Kind==CosmicKind.Structure||entry.Kind==CosmicKind.Universe){notes.Add(CosmicStrings.Get("caption.approximate"));}
            this.m_Note.text=string.Join("  ",notes);
            this.m_Phase.text=CosmicStrings.Get(state.MapWeight>0.5f?"caption.map":"caption.row");
            this.FitCaption();
            // 冒頭の題名は最初の数段だけ。
            float title=(float)(1-CosmicMath.SmoothStep(1.5,2.5,state.U));
            this.m_Title.style.opacity=title;this.m_Subtitle.style.opacity=title;
            // 消えた題名は場所も空けます（一時停止の表示が題名の下の空きに残り、主役の説明と重なったため）。
            DisplayStyle titleDisplay=title>0.01f?DisplayStyle.Flex:DisplayStyle.None;
            this.m_Title.style.display=titleDisplay;this.m_Subtitle.style.display=titleDisplay;
            // 俯瞰を表示中（主画面が上半分）は、説明の長い最初の段で主役の説明が題名の下まで伸びるので、重なる間は、段階の字幕の行
            // （副題に重なるとき）と副題（主役の名前が重なるとき。日本語は行が高い）を透明にします。場所は残すので、ほかの文字の位置は
            // 変わらない（前のフレームの配置で判定しても揺れない）。
            bool titleShown=titleDisplay==DisplayStyle.Flex;
            float subtitleBottom=this.m_Subtitle.worldBound.yMax;
            this.m_Phase.style.opacity=titleShown&&this.m_Phase.worldBound.yMin<subtitleBottom?0f:1f;
            if(titleShown&&this.m_Name.worldBound.yMin<subtitleBottom){this.m_Subtitle.style.opacity=0f;}
        }

        /// <summary>主役の説明の文字の大きさの基準（事実の文・注記）。</summary>
        private const int FactFontSize=32,NoteFontSize=26;
        /// <summary>説明が上へ伸びてよい限り（画面の上端から、ブランドの行の下まで）。</summary>
        private const float CaptionTopLimit=100f;
        private string m_FitKey;

        /// <summary>
        /// 主役の説明（事実の文と注記）が長くて、ブランドの行まで伸びるときは、文字を小さくして収めます（下端は固定なので、長いと名前が上へはみ出て
        /// 「OMNI/COSMICSCALE」に重なった。中性子星の段など）。収まるまで 0.92 倍ずつ（0.5 倍まで）小さくし、文字・幅・高さが変わったときだけ測ります。
        /// </summary>
        private void FitCaption(){
            float rootWidth=this.m_Root.layout.width,rootHeight=this.m_Root.layout.height;
            if(!(rootWidth>0&&rootHeight>0)){return;}
            float bottomOffset=this.m_BottomBlock.style.bottom.value.value;
            // 上の限りは、ブランドの行の下か、題（シークバーの下へ下げた場合を含む）の下端のうち大きい方。
            float topLimit=Math.Max(CaptionTopLimit,this.m_TopBlock.layout.yMax+SeekGap);
            float available=rootHeight-bottomOffset-topLimit;
            string key=this.m_Fact.text+"|"+this.m_Note.text+"|"+this.m_Name.text+"|"+(int)rootWidth+"|"+(int)available;
            if(key==this.m_FitKey){return;}
            this.m_FitKey=key;
            float blockWidth=rootWidth*InfoWidthPercent/100f;
            float scale=1f;
            for(int i=0;i<8;i++){
                int fact=Mathf.RoundToInt(FactFontSize*scale),note=Mathf.RoundToInt(NoteFontSize*scale);
                this.m_Fact.style.fontSize=fact;this.m_Note.style.fontSize=note;
                float height=this.m_Phase.MeasureTextSize(this.m_Phase.text,blockWidth,VisualElement.MeasureMode.Exactly,0,VisualElement.MeasureMode.Undefined).y
                    +6+this.m_Name.MeasureTextSize(this.m_Name.text,blockWidth,VisualElement.MeasureMode.Exactly,0,VisualElement.MeasureMode.Undefined).y
                    +this.m_Size.MeasureTextSize(this.m_Size.text,blockWidth,VisualElement.MeasureMode.Exactly,0,VisualElement.MeasureMode.Undefined).y
                    +4+this.m_Fact.MeasureTextSize(this.m_Fact.text,blockWidth,VisualElement.MeasureMode.Exactly,0,VisualElement.MeasureMode.Undefined).y
                    +2+this.m_Note.MeasureTextSize(this.m_Note.text,blockWidth,VisualElement.MeasureMode.Exactly,0,VisualElement.MeasureMode.Undefined).y;
                // 測った高さより実際のレイアウトは少し高いので、余裕を見ます。
                if(height*1.06f<=available||scale<=0.5f){break;}
                scale*=0.92f;
            }
        }

        private void UpdateLabels(CosmicShotState state,float width,float height){
            CosmicLayout layout=this.m_Director.Layout;
            int count=CosmicCatalog.Count;
            if(this.m_Placements==null||this.m_Placements.Length!=count){this.m_Placements=new CosmicLabelPlacement[count];}
            CosmicLabelProjection.ProjectAll(layout,state.CameraPosition,state.CameraRotation,state.VerticalFovDegrees,width,height,state.Fade,this.m_Placements,state);
            int focus=Math.Clamp(state.Focus,0,count-1);
            int firstIndividual=Math.Max(0,focus-IndividualLabelDepth);
            int clusterFirst=-1,clusterLast=-1;
            // 主役の説明（左下）と題（左上）の文字には、天体のラベルを重ねません（通り過ぎた小さな天体は、画面の左の説明の位置に集まる）。
            // 題・シークバー・操作の説明は、上端に帯を成します。天体のラベルは、この帯に重ねません（重なる大きな天体のラベルは帯の下へ下げる）。
            Rect infoRect=this.m_BottomBlock.layout,titleRect=Union(this.m_TopBlock.layout,Union(this.m_Seek.layout,this.m_Hint.layout));
            for(int i=0;i<count;i++){
                CosmicLabelPlacement p=this.m_Placements[i];
                bool individual=i>=firstIndividual&&i<=focus+1;
                // 入れ子の段階では天の川を「あなたはここ」として常に出します。
                bool anchorInMap=state.MapWeight>0.5f&&i==CosmicCatalog.AnchorIndex;
                if(p.Visible&&!individual&&!anchorInMap&&i<firstIndividual&&p.RadiusPixels<MarkerHideRadiusPixels&&state.MapWeight<0.5f){
                    if(clusterFirst<0){clusterFirst=i;}clusterLast=i;
                }
                bool show=p.Visible&&(individual||anchorInMap);
                Place(this.m_Markers[i],this.m_Names[i],p,show,anchorInMap?this.m_AnchorText:this.m_LabelTexts[i],infoRect,titleRect);
            }
            if(clusterFirst>=0){
                CosmicLabelPlacement p=this.m_Placements[clusterLast];
                this.m_Cluster.style.display=DisplayStyle.Flex;
                this.m_Cluster.text=clusterFirst==clusterLast?CosmicStrings.Name(CosmicCatalog.All[clusterFirst]):CosmicStrings.Name(CosmicCatalog.All[clusterFirst])+" ... "+CosmicStrings.Name(CosmicCatalog.All[clusterLast]);
                this.m_Cluster.style.left=p.X+8;this.m_Cluster.style.top=p.Y+6;
                if(Overlaps(this.m_Cluster,p.X+8,p.Y+6,infoRect,titleRect)){this.m_Cluster.style.display=DisplayStyle.None;}
            }else{this.m_Cluster.style.display=DisplayStyle.None;}
            // 入れ子の段階の目印（アンドロメダ銀河など）。
            Quaternion inverse=Quaternion.Inverse(state.CameraRotation);
            double tanHalf=state.TanHalfFov;
            for(int i=0;i<CosmicMapMarker.All.Length;i++){
                CosmicLabelPlacement p=CosmicLabelProjection.Project(state.CameraPosition,inverse,tanHalf,width,height,layout.Marker(i),1,out _,out _);
                Place(this.m_MapMarkers[i],this.m_MapNames[i],p,p.Visible&&state.MapWeight>0.6f,null,infoRect,titleRect);
            }
        }

        /// <summary>天体のラベル: 名前の横に直径（主役の説明と同じ単位）を淡い色で添えます。</summary>
        private static string LabelText(CosmicEntry entry)=>CosmicStrings.Name(entry)+"  <color=#A9BDCB>"+CosmicStrings.EntrySize(entry)+"</color>";

        /// <summary>
        /// ラベル（左上が left, top）が、避ける 2 つの領域のどちらかに重なるか。ラベルの大きさは文字から見積もります
        /// （非表示のラベルはレイアウトが 0 になり、前のフレームのレイアウトで判定すると、表示と非表示が交互に変わったため）。
        /// 全角は文字の高さ、半角は 0.55 倍の幅、タグ（&lt;color&gt;）は数えません。
        /// </summary>
        private static bool Overlaps(Label label,float left,float top,Rect first,Rect second){
            if(string.IsNullOrEmpty(label.text)){return false;}
            Rect rect=LabelRect(label,left,top);
            return rect.Overlaps(first)||rect.Overlaps(second);
        }

        /// <summary>ラベル（左上が left, top）の大きさの見積り。</summary>
        private static Rect LabelRect(Label label,float left,float top){
            float size=label.resolvedStyle.fontSize;
            if(!(size>0)){size=26;}
            float width=0;bool tag=false;
            foreach(char c in label.text??""){
                if(c=='<'){tag=true;continue;}
                if(c=='>'){tag=false;continue;}
                if(!tag){width+=c<0x80?size*0.55f:size;}
            }
            return new Rect(left,top,width,size*1.3f);
        }

        /// <summary>2つの領域を含む最小の領域。大きさが無い領域(まだレイアウトされていない)は無視します。</summary>
        private static Rect Union(Rect a,Rect b){
            if(!(a.width>0&&a.height>0)){return b;}
            if(!(b.width>0&&b.height>0)){return a;}
            return Rect.MinMaxRect(Math.Min(a.xMin,b.xMin),Math.Min(a.yMin,b.yMin),Math.Max(a.xMax,b.xMax),Math.Max(a.yMax,b.yMax));
        }

        private static void Place(VisualElement marker,Label name,CosmicLabelPlacement p,bool show,string overrideText,Rect infoRect,Rect titleRect){
            if(!show){marker.style.display=DisplayStyle.None;name.style.display=DisplayStyle.None;return;}
            bool small=p.RadiusPixels<MarkerHideRadiusPixels;
            marker.style.display=small?DisplayStyle.Flex:DisplayStyle.None;
            marker.style.left=p.X-5;marker.style.top=p.Y-5;
            name.style.display=DisplayStyle.Flex;
            if(overrideText!=null&&name.text!=overrideText){name.text=overrideText;}
            // 大きく写る天体のラベルは円板の上に置き、上端からはみ出すときは円板の右横に置きます（主役は主画面の上下いっぱいに写るため）。
            float above=p.Y-p.RadiusPixels-36;
            if(small){name.style.left=p.X+12;name.style.top=p.Y-16;}
            else if(above>=4f){name.style.left=p.X-30;name.style.top=above;}
            else{name.style.left=p.X+p.RadiusPixels*0.75f+16;name.style.top=Mathf.Max(p.Y-p.RadiusPixels*0.75f,4f);}
            // 大きな天体のラベルが上端の帯(題・シークバー・操作の説明)に重なるときは、帯の下へ下げます（小さな点のラベルは点から離れるので隠す）。
            if(!small&&!string.IsNullOrEmpty(name.text)){
                Rect labelRect=LabelRect(name,name.style.left.value.value,name.style.top.value.value);
                if(labelRect.Overlaps(titleRect)&&!labelRect.Overlaps(infoRect)){name.style.top=titleRect.yMax+4f;}
            }
            if(Overlaps(name,name.style.left.value.value,name.style.top.value.value,infoRect,titleRect)){name.style.display=DisplayStyle.None;}
            // 小さな点（マーカー）も、説明や題の文字の上には出しません。
            if(small&&(infoRect.Contains(new Vector2(p.X,p.Y))||titleRect.Contains(new Vector2(p.X,p.Y)))){marker.style.display=DisplayStyle.None;}
        }

        /// <summary>横の物差しの左右の端（画素）。</summary>
        private static void RulerSpan(float width,out float left,out float right){left=width*RulerLeft;right=width-RulerRightMargin;}

        private void UpdateRuler(CosmicShotState state,float width){
            // 下限は Logical の刻み（以前の 1 m の下限では、原子からサッカーボールまでの段で目印が 1e0 に張り付いていた）。
            double log=Math.Log10(Math.Max(state.Distance,CosmicMath.Resolution));
            this.m_RulerFraction=(float)Math.Clamp((log-RulerMinLog10)/(RulerMaxLog10-RulerMinLog10),0,1);
            RulerSpan(width,out float left,out float right);
            // 上の物差し（論理の距離、対数）: 主画面の下端の少し上の線。目盛りの文字は線の上、題は線の左端の上。
            float upper=this.m_MainHeight-RulerGap;
            foreach(Label tick in this.m_RulerTicks){
                float f=(float)(((int)tick.userData-RulerMinLog10)/(RulerMaxLog10-RulerMinLog10));
                tick.style.left=left+(right-left)*f-14f;tick.style.top=upper-34f;
            }
            this.m_RulerTitle.style.left=left;this.m_RulerTitle.style.top=upper-62f;
            this.UpdateUnityRuler(state,width);
            this.UpdateFarMark(state,width);
            this.m_RulerLayer.MarkDirtyRepaint();
        }

        /// <summary>
        /// 俯瞰の Unity 距離の定規: 主カメラ（模型）と注視点の画面位置（CosmicObserverView が俯瞰のカメラで投影）をパネルの座標へ直し、
        /// 目盛りの文字・両端の表示・合計の値を置きます。線は DrawRuler が描きます。
        /// </summary>
        private void UpdateUnityRuler(CosmicShotState state,float width){
            CosmicObserverView view=this.m_ObserverView;
            float height=this.m_Root.layout.height;
            this.m_UnityVisible=this.m_Split&&view!=null&&view.HasView&&view.ShowsRuler&&view.RulerTickCount>1&&Screen.width>0&&Screen.height>0;
            DisplayStyle display=this.m_UnityVisible?DisplayStyle.Flex:DisplayStyle.None;
            this.m_UnityTitle.style.display=display;this.m_UnityValue.style.display=display;this.m_UnityTarget.style.display=display;this.m_UnityCamera.style.display=display;
            if(!this.m_UnityVisible){foreach(Label tick in this.m_UnityTicks){tick.style.display=DisplayStyle.None;}return;}
            float sx=width/Screen.width,sy=height/Screen.height;
            float top=this.m_MainHeight+6f,bottom=height-6f;
            Vector2 Panel(Vector2 screen)=>new Vector2(screen.x*sx,Mathf.Clamp((Screen.height-screen.y)*sy,top,bottom));
            this.m_UnityX=width*UnityRulerX;
            this.m_UnityTargetPoint=Panel(view.TargetScreenPosition);
            this.m_UnityCameraPoint=Panel(view.ModelScreenPosition);
            this.m_UnityTickCount=view.RulerTickCount;
            float step=view.RulerStepMeters;
            for(int i=0;i<this.m_UnityTicks.Count;i++){
                Label tick=this.m_UnityTicks[i];
                if(i>=this.m_UnityTickCount){tick.style.display=DisplayStyle.None;continue;}
                float y=Panel(view.RulerTick(i)).y;
                this.m_UnityTickY[i]=y;
                // 文字は値が変わった目盛りだけ書き直します（間隔が同じまま目盛りの数だけ増えたとき、前の段の文字が残らないように）。
                float value=i*step;
                if(!(this.m_UnityTickValue[i]==value)){this.m_UnityTickValue[i]=value;tick.text=CosmicStrings.Format("wipe.meters",CosmicObserverView.RulerLabel(value,step));}
                tick.style.display=DisplayStyle.Flex;tick.style.left=this.m_UnityX+14f;tick.style.top=y-11f;
            }
            int meters=Mathf.RoundToInt(view.SubjectFloatDistance);
            if(meters!=this.m_UnityShown){this.m_UnityShown=meters;this.m_UnityValue.text=CosmicStrings.Format("wipe.meters",meters.ToString("N0",CultureInfo.InvariantCulture));}
            int focus=Math.Clamp(state.Focus,0,CosmicCatalog.Count-1);
            if(focus!=this.m_UnityFocusShown){this.m_UnityFocusShown=focus;this.m_UnityTarget.text=CosmicStrings.Format("ruler.unity.target",CosmicStrings.Name(CosmicCatalog.All[focus]));}
            // 両端の表示: 注視点は上端の上、主カメラは下端の下（注視点が下に来たときは入れ替える）。
            bool targetAbove=this.m_UnityTargetPoint.y<=this.m_UnityCameraPoint.y;
            this.m_UnityTarget.style.left=this.m_UnityX-16f;this.m_UnityTarget.style.top=targetAbove?this.m_UnityTargetPoint.y-30f:this.m_UnityTargetPoint.y+6f;
            this.m_UnityCamera.style.left=this.m_UnityX-16f;this.m_UnityCamera.style.top=targetAbove?this.m_UnityCameraPoint.y+6f:this.m_UnityCameraPoint.y-30f;
            float middle=(this.m_UnityTargetPoint.y+this.m_UnityCameraPoint.y)*0.5f;
            // 「Unity 距離」と値は定規の上の端の近くに置きます（中ほどに置くと、左下へ寄せた視点のボタンに重なった。2026-10-06 のユーザーの指示「上に移動」）。
            float upper=Mathf.Min(this.m_UnityTargetPoint.y,this.m_UnityCameraPoint.y);
            float lower=Mathf.Max(this.m_UnityTargetPoint.y,this.m_UnityCameraPoint.y);
            float labelTop=Mathf.Min(upper+24f,Mathf.Max(middle-36f,upper));
            if(lower-upper<90f){labelTop=middle-36f;}
            this.m_UnityTitle.style.left=this.m_UnityX+90f;this.m_UnityTitle.style.top=labelTop;
            this.m_UnityValue.style.left=this.m_UnityX+90f;this.m_UnityValue.style.top=labelTop+24f;
        }

        /// <summary>
        /// 俯瞰の far の面の印（2026-10-06 のユーザーの選択）: 主カメラの論理 far（観測可能な宇宙の奥側の縁まで、CosmicShot.LogicalFarAt）を、
        /// 俯瞰の映し方を変えずに示します。far の面が俯瞰の上端より先（ほとんどの段）は上端に上向きの三角、俯瞰の中に入ったらその位置に短い横線。
        /// 文字は論理の距離と描画空間（Unity）の距離。横の位置は見出しと画角のスライダーに重ならない範囲に収めます。
        /// </summary>
        private void UpdateFarMark(CosmicShotState state,float width){
            CosmicObserverView view=this.m_ObserverView;
            float height=this.m_Root.layout.height;
            this.m_FarVisible=this.m_Split&&view!=null&&view.HasView&&view.HasFar&&Screen.width>0&&Screen.height>0;
            this.m_FarLabel.style.display=this.m_FarVisible?DisplayStyle.Flex:DisplayStyle.None;
            if(!this.m_FarVisible){return;}
            float sx=width/Screen.width,sy=height/Screen.height;
            float top=this.m_MainHeight+4f;
            var point=new Vector2(view.FarScreenPosition.x*sx,(Screen.height-view.FarScreenPosition.y)*sy);
            this.m_FarAbove=point.y<top;
            point.x=Mathf.Clamp(point.x,width*0.32f,width*0.62f);
            point.y=Mathf.Clamp(point.y,top,height-30f);
            this.m_FarPoint=point;
            string text=CosmicStrings.Format("wipe.far",CosmicStrings.Size(state.LogicalFar),view.FarRenderDistance.ToString("0.0",CultureInfo.InvariantCulture));
            if(text!=this.m_FarText){this.m_FarText=text;this.m_FarLabel.text=text;}
            // 文字は印より右、俯瞰の画面の右寄り（上端の中央の天体を隠さない、2026-10-06 のユーザーの指示）。
            this.m_FarLabel.style.left=this.m_FarAbove?Mathf.Max(point.x+14f,width*0.66f):point.x+14f;this.m_FarLabel.style.top=this.m_FarAbove?point.y:point.y-26f;
        }

        private void DrawRuler(MeshGenerationContext context){
            float width=this.m_RulerLayer.layout.width,height=this.m_RulerLayer.layout.height;
            if(!(width>0&&height>0)||this.m_MainHeight<=0){return;}
            Painter2D painter=context.painter2D;
            RulerSpan(width,out float left,out float right);
            var lineColor=new Color(0.6f,0.7f,0.78f,0.55f);
            // 上の物差し（対数）。1 桁ごとに短い目盛り、3 桁ごとに長い目盛り（上向き）。印 ▼ は線の上。
            float upper=this.m_MainHeight-RulerGap;
            painter.strokeColor=lineColor;painter.lineWidth=1.5f;
            painter.BeginPath();painter.MoveTo(new Vector2(left,upper));painter.LineTo(new Vector2(right,upper));painter.Stroke();
            for(int e=(int)RulerMinLog10;e<=(int)RulerMaxLog10;e++){
                float x=left+(right-left)*(float)((e-RulerMinLog10)/(RulerMaxLog10-RulerMinLog10));
                float tick=e%3==0?8:4;
                painter.BeginPath();painter.MoveTo(new Vector2(x,upper-tick));painter.LineTo(new Vector2(x,upper));painter.Stroke();
            }
            float cx=left+(right-left)*this.m_RulerFraction;
            painter.fillColor=Accent;
            painter.BeginPath();painter.MoveTo(new Vector2(cx,upper-2));painter.LineTo(new Vector2(cx-7,upper-14));painter.LineTo(new Vector2(cx+7,upper-14));painter.ClosePath();painter.Fill();
            if(this.m_FarVisible){
                Vector2 far=this.m_FarPoint;
                if(this.m_FarAbove){
                    painter.fillColor=FarColor;
                    painter.BeginPath();painter.MoveTo(new Vector2(far.x,far.y));painter.LineTo(new Vector2(far.x-7,far.y+12));painter.LineTo(new Vector2(far.x+7,far.y+12));painter.ClosePath();painter.Fill();
                }else{
                    painter.strokeColor=FarColor;painter.lineWidth=2f;
                    painter.BeginPath();painter.MoveTo(new Vector2(far.x-10,far.y));painter.LineTo(new Vector2(far.x+10,far.y));painter.Stroke();
                }
            }
            if(!this.m_UnityVisible){return;}
            // 俯瞰の Unity 距離の定規: 注視点と模型から水平の引き出し線、縦の定規と両端の矢印、投影した高さの目盛り。
            var unity=new Color(1f,0.86f,0.35f,0.9f);
            float rx=this.m_UnityX;
            Vector2 target=this.m_UnityTargetPoint,camera=this.m_UnityCameraPoint;
            painter.strokeColor=new Color(1f,0.86f,0.35f,0.55f);painter.lineWidth=1.5f;
            painter.BeginPath();painter.MoveTo(target);painter.LineTo(new Vector2(rx,target.y));painter.Stroke();
            painter.BeginPath();painter.MoveTo(camera);painter.LineTo(new Vector2(rx,camera.y));painter.Stroke();
            painter.strokeColor=unity;painter.lineWidth=2f;
            painter.BeginPath();painter.MoveTo(new Vector2(rx,target.y));painter.LineTo(new Vector2(rx,camera.y));painter.Stroke();
            float direction=camera.y>=target.y?1f:-1f;
            painter.fillColor=unity;
            painter.BeginPath();painter.MoveTo(new Vector2(rx,target.y));painter.LineTo(new Vector2(rx-6,target.y+12*direction));painter.LineTo(new Vector2(rx+6,target.y+12*direction));painter.ClosePath();painter.Fill();
            painter.BeginPath();painter.MoveTo(new Vector2(rx,camera.y));painter.LineTo(new Vector2(rx-6,camera.y-12*direction));painter.LineTo(new Vector2(rx+6,camera.y-12*direction));painter.ClosePath();painter.Fill();
            painter.lineWidth=1.5f;
            for(int i=0;i<this.m_UnityTickCount;i++){
                float y=this.m_UnityTickY[i];
                painter.BeginPath();painter.MoveTo(new Vector2(rx-6,y));painter.LineTo(new Vector2(rx+10,y));painter.Stroke();
            }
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
                +CosmicStrings.Format("tech.brg",Omni.BatchRendering.RadialSceneBatchRendererService.BackendState.ToString())+"\n"
                +CosmicStrings.Format("tech.voice",CosmicScaleNarration.Credit)
                +"\nu="+state.U.ToString("0.000",CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 俯瞰の画角のスライダー: 文字（今の値）と、溝・塗り・つまみ。溝を押すかつまみをドラッグすると、その位置の画角（対数の目盛り。
        /// 1〜90°）を CosmicObserverView.FieldOfView に書きます。押している間はポインターを捕まえ、段の前後のドラッグにはしません
        /// （Director の PointerOverControl）。
        /// </summary>
        private void BuildFovControl(){
            this.m_FovControl=new VisualElement{pickingMode=PickingMode.Position};
            this.m_FovControl.style.position=Position.Absolute;this.m_FovControl.style.right=40;
            this.m_FovControl.style.backgroundColor=new Color(0.01f,0.02f,0.04f,0.45f);
            this.m_FovControl.style.paddingLeft=10;this.m_FovControl.style.paddingRight=10;this.m_FovControl.style.paddingTop=4;this.m_FovControl.style.paddingBottom=10;
            this.m_FovLabel=Text("",22);this.m_FovLabel.style.color=new Color(0.7f,0.78f,0.85f,0.92f);this.m_FovLabel.style.marginRight=10;this.m_FovLabel.style.minWidth=110;
            // 視点のプリセット（2026-10-06 のユーザーの指示: 自由に動かすのは難しいのでプリセット）。押した視点へ切り替えます。
            // 4 個 × 2 行で幅を縮めます（ユーザーの指示）: 1 行目 真上・左の袖・右の袖・内部、2 行目 左の果て・右の果て・順番・ランダム。
            this.m_PresetButtons.Clear();this.m_PresetShown=-1;
            var buttons=new Label[PresetButtonKeys.Length];
            for(int i=0;i<PresetButtonKeys.Length;i++){
                int index=i;
                Label button=Text(CosmicStrings.Get(PresetButtonKeys[i]),20);
                button.tooltip=CosmicStrings.Get(PresetTipKeys[i]);
                button.pickingMode=PickingMode.Position;
                button.style.marginRight=6;button.style.paddingLeft=5;button.style.paddingRight=5;button.style.unityTextAlign=TextAnchor.MiddleCenter;
                button.style.borderTopWidth=1.5f;button.style.borderBottomWidth=1.5f;button.style.borderLeftWidth=1.5f;button.style.borderRightWidth=1.5f;
                button.RegisterCallback<PointerDownEvent>(e=>{this.PressPresetButton(index);e.StopPropagation();});
                buttons[i]=button;this.m_PresetButtons.Add(button);
            }
            int[][] rows={new[]{0,1,3,5},new[]{2,4,6,7}};
            foreach(int[] order in rows){
                var row=new VisualElement{pickingMode=PickingMode.Ignore};
                row.style.flexDirection=FlexDirection.Row;row.style.marginTop=2;row.style.marginBottom=4;
                foreach(int i in order){buttons[i].style.flexGrow=1;row.Add(buttons[i]);}
                this.m_FovControl.Add(row);
            }
            // 画角のラベルはスライダーの左（同じ行）。
            var sliderRow=new VisualElement{pickingMode=PickingMode.Ignore};
            sliderRow.style.flexDirection=FlexDirection.Row;sliderRow.style.alignItems=Align.Center;sliderRow.style.marginTop=4;
            sliderRow.Add(this.m_FovLabel);
            this.m_FovControl.Add(sliderRow);
            // クリックの判定は、見た目の溝（高さ 8）の上下に広げた透明の帯（高さ FovHitHeight）で受けます
            // （溝の高さだけでは、つまみをつかめなかった。2026-10-06 のユーザーの指摘）。
            this.m_FovHit=new VisualElement{pickingMode=PickingMode.Position};
            this.m_FovHit.style.width=FovTrackWidth;this.m_FovHit.style.height=FovHitHeight;this.m_FovHit.style.marginTop=-4;
            this.m_FovHit.style.justifyContent=Justify.Center;
            this.m_FovTrack=new VisualElement{pickingMode=PickingMode.Ignore};
            this.m_FovTrack.style.width=FovTrackWidth;this.m_FovTrack.style.height=8;
            this.m_FovTrack.style.backgroundColor=new Color(0.35f,0.42f,0.5f,0.8f);
            this.m_FovFill=new VisualElement{pickingMode=PickingMode.Ignore};
            this.m_FovFill.style.position=Position.Absolute;this.m_FovFill.style.left=0;this.m_FovFill.style.top=0;this.m_FovFill.style.bottom=0;
            this.m_FovFill.style.backgroundColor=Accent;
            this.m_FovKnob=new VisualElement{pickingMode=PickingMode.Ignore};
            this.m_FovKnob.style.position=Position.Absolute;this.m_FovKnob.style.width=18;this.m_FovKnob.style.height=24;this.m_FovKnob.style.top=-8;
            this.m_FovKnob.style.backgroundColor=new Color(0.86f,0.94f,1f);
            this.m_FovTrack.Add(this.m_FovFill);this.m_FovTrack.Add(this.m_FovKnob);this.m_FovHit.Add(this.m_FovTrack);sliderRow.Add(this.m_FovHit);
            // 帯と溝は同じ幅・同じ左端なので、帯の x がそのまま溝の位置です。
            this.m_FovHit.RegisterCallback<PointerDownEvent>(e=>{this.m_FovHit.CapturePointer(e.pointerId);this.SetFovFromTrack(e.localPosition.x);e.StopPropagation();});
            this.m_FovHit.RegisterCallback<PointerMoveEvent>(e=>{if(this.m_FovHit.HasPointerCapture(e.pointerId)){this.SetFovFromTrack(e.localPosition.x);e.StopPropagation();}});
            this.m_FovHit.RegisterCallback<PointerUpEvent>(e=>{if(this.m_FovHit.HasPointerCapture(e.pointerId)){this.m_FovHit.ReleasePointer(e.pointerId);e.StopPropagation();}});
            this.m_Ui.Add(this.m_FovControl);
            this.m_FovShown=-1;
            this.m_Director.PointerOverControl=this.IsOverControl;
        }

        /// <summary>画角と溝の上の位置（0〜1）の対応。1〜90° を対数で並べます（狭い画角の差が見分けやすい）。</summary>
        public static float FovToTrack(float fov)=>Mathf.Clamp01(Mathf.Log(Mathf.Clamp(fov,CosmicObserverView.MinimumFieldOfView,CosmicObserverView.MaximumFieldOfView)/CosmicObserverView.MinimumFieldOfView)
            /Mathf.Log(CosmicObserverView.MaximumFieldOfView/CosmicObserverView.MinimumFieldOfView));
        public static float TrackToFov(float t)=>CosmicObserverView.MinimumFieldOfView*Mathf.Pow(CosmicObserverView.MaximumFieldOfView/CosmicObserverView.MinimumFieldOfView,Mathf.Clamp01(t));

        private void SetFovFromTrack(float x){
            if(this.m_ObserverView==null){return;}
            float fov=TrackToFov(x/FovTrackWidth);
            // 1° 刻み（10° 未満は 0.5° 刻み）に丸めて、表示の値と実際の値を揃えます。
            fov=fov<10f?Mathf.Round(fov*2f)/2f:Mathf.Round(fov);
            this.m_ObserverView.FieldOfView=fov;
            this.UpdateFovControl();
        }

        /// <summary>視点と自動の切り替えのボタンの文言のキー（前の <see cref="PresetCount"/> 個は CosmicObserverView.OverviewPreset の順）。</summary>
        private static readonly string[] PresetButtonKeys={"preset.above","preset.leftNear","preset.leftFar","preset.rightNear","preset.rightFar","preset.inside","cycle.sequential","cycle.random"};
        // 視点のボタンのマウスオーバー説明の文言 ID（PresetButtonKeys と同じ順）。
        private static readonly string[] PresetTipKeys={"tip.preset.above","tip.preset.leftNear","tip.preset.leftFar","tip.preset.rightNear","tip.preset.rightFar","tip.preset.inside","tip.cycle.sequential","tip.cycle.random"};
        private const int PresetCount=6;

        /// <summary>
        /// 視点のボタン: その視点へ移り、自動の切り替えを止めます。自動の切り替えのボタン: 入れる（同じものをもう一度押すと止める）。
        /// 視野はプリセットごとに覚えている。Edit Mode では、見え方を作り直します。
        /// </summary>
        private void PressPresetButton(int index){
            if(this.m_ObserverView==null){return;}
            if(index<PresetCount){
                this.m_ObserverView.Cycle=CosmicObserverView.OverviewCycle.Off;
                this.m_ObserverView.Preset=(CosmicObserverView.OverviewPreset)index;
            }else{
                var cycle=index==PresetCount?CosmicObserverView.OverviewCycle.Sequential:CosmicObserverView.OverviewCycle.Random;
                this.m_ObserverView.Cycle=this.m_ObserverView.Cycle==cycle?CosmicObserverView.OverviewCycle.Off:cycle;
            }
            this.m_FovShown=-1;
            this.UpdateFovControl();
            if(!Application.isPlaying&&this.m_Director!=null){this.m_Director.ChooseEditModeU(this.m_Director.U);}
        }

        private void UpdatePresetButtons(){
            int cycle=(int)this.m_ObserverView.Cycle;
            int current=(int)this.m_ObserverView.Preset+cycle*16;
            if(current==this.m_PresetShown){return;}
            this.m_PresetShown=current;
            for(int i=0;i<this.m_PresetButtons.Count;i++){
                bool selected=i<PresetCount?i==(int)this.m_ObserverView.Preset:cycle==i-PresetCount+1;
                Color color=selected?Accent:new Color(0.6f,0.68f,0.75f,0.9f);
                Label button=this.m_PresetButtons[i];
                button.style.color=color;
                button.style.borderTopColor=color;button.style.borderBottomColor=color;button.style.borderLeftColor=color;button.style.borderRightColor=color;
                button.style.backgroundColor=selected?new Color(0.1f,0.2f,0.3f,0.6f):new Color(0,0,0,0);
            }
        }

        private void UpdateFovControl(){
            if(this.m_ObserverView==null||this.m_FovLabel==null){return;}
            this.UpdatePresetButtons();
            // Edit Mode で視点を移る途中・自動の切り替えの間は、見え方を作り直し続けます。
            if(!Application.isPlaying&&this.m_ObserverView.IsMoving&&this.m_Director!=null){this.m_Director.ChooseEditModeU(this.m_Director.U);}
            float fov=this.m_ObserverView.FieldOfView;
            if(fov==this.m_FovShown){return;}
            this.m_FovShown=fov;
            this.m_FovLabel.text=CosmicStrings.Format("wipe.fov",fov.ToString(fov<10f?"0.#":"0",System.Globalization.CultureInfo.InvariantCulture));
            float t=FovToTrack(fov);
            this.m_FovFill.style.width=t*FovTrackWidth;
            this.m_FovKnob.style.left=t*FovTrackWidth-9f;
        }

        /// <summary>シークバーの線の上の割合 t の位置（パネルの座標）。自動化の確認用。</summary>
        public bool TryGetSeekPanelPoint(float t,out Vector2 point){
            point=default;
            if(this.m_Seek==null||this.m_Seek.panel==null||!(this.m_Seek.worldBound.width>0)){return false;}
            Rect bar=this.m_Seek.worldBound;
            point=new Vector2(bar.xMin+Mathf.Clamp01(t)*bar.width,bar.yMin+SeekTrackY);
            return true;
        }

        /// <summary>
        /// パネルの座標を画面の座標（左下が原点、Input System のマウスの座標）へ。自動化（Editor の更新）から呼ぶので、画面の大きさは
        /// LateUpdate で読んだ値を使います（Editor の更新の中の Screen.width は、最後に処理した別のウィンドウの大きさを返すことがあり、
        /// 2026-10-06 に Inspector を操作した後で座標が約 0.2 倍になった）。
        /// </summary>
        public Vector2 PanelToScreen(Vector2 panelPosition){
            float scaleX=this.m_GameScreen.x/Mathf.Max(this.m_Root.layout.width,1f),scaleY=this.m_GameScreen.y/Mathf.Max(this.m_Root.layout.height,1f);
            return new Vector2(panelPosition.x*scaleX,this.m_GameScreen.y-panelPosition.y*scaleY);
        }

        /// <summary>
        /// 俯瞰の画角のスライダーの溝の上の位置 t（0〜1）の、画面の位置（Input System の座標、左下が原点）。俯瞰を隠しているなど、
        /// 溝が画面に無いときは false（自動化の実入力の検証用）。
        /// </summary>
        public bool TryGetFovTrackScreen(float t,out Vector2 screen){
            screen=default;
            if(this.m_FovTrack==null||this.m_FovTrack.panel==null||this.m_Root==null||!(this.m_Root.layout.width>0)||this.m_FovControl.resolvedStyle.display==DisplayStyle.None){return false;}
            Rect track=this.m_FovTrack.worldBound;
            if(!(track.width>0)){return false;}
            screen=this.PanelToScreen(new Vector2(track.xMin+Mathf.Clamp01(t)*track.width,track.center.y));
            return true;
        }

        /// <summary>画面の位置（Input System の座標、左下が原点）がスライダーの枠の上か。</summary>
        private bool IsOverControl(Vector2 screen){
            if(this.m_FovControl==null||this.m_FovControl.panel==null||this.m_Director.UiHidden){return false;}
            Vector2 panelPosition=RuntimePanelUtils.ScreenToPanel(this.m_FovControl.panel,new Vector2(screen.x,Screen.height-screen.y));
            // シークバーの上で押し始めた操作も、段の前後のドラッグにしません。
            if(this.m_Seek!=null&&this.m_Seek.worldBound.Contains(panelPosition)){return true;}
            return this.m_FovControl.resolvedStyle.display!=DisplayStyle.None&&this.m_FovControl.worldBound.Contains(panelPosition);
        }

        /// <summary>シークバーの上の位置（パネルの x）から再生位置 u。</summary>
        private static double SeekU(float x,Rect bar)=>Math.Clamp((x-bar.xMin)/Math.Max(bar.width,1f),0f,1f)*CosmicShot.MaxU;

        /// <summary>
        /// シークバー: 今の位置を割合にし、Play 中はマウスがバーの上で押されたらドラッグを始め、押している間はその位置へ跳びます（離したら元の再生の状態へ）。
        /// 天体の名前は、目盛りの位置に中央を合わせ、前の名前に重なるものと右端からはみ出すものは出しません（幅が変わったときだけ並べ直す）。
        /// </summary>
        private void UpdateSeekBar(){
            CosmicScaleDirector d=this.m_Director;
            this.m_SeekFraction=(float)(d.U/Math.Max(CosmicShot.MaxU,1e-9));
            Rect bar=this.m_Seek.worldBound;
            Mouse mouse=Mouse.current;
            if(Application.isPlaying&&!d.UiHidden&&!d.InputSuppressed&&mouse!=null&&this.m_Seek.panel!=null&&bar.width>0){
                Vector2 screen=mouse.position.ReadValue();
                Vector2 point=RuntimePanelUtils.ScreenToPanel(this.m_Seek.panel,new Vector2(screen.x,Screen.height-screen.y));
                if(bar.Contains(point)&&mouse.leftButton.wasPressedThisFrame){this.m_SeekDragging=true;this.m_SeekWasPlaying=d.Playing;d.Playing=false;}
                if(this.m_SeekDragging){
                    if(mouse.leftButton.isPressed){d.Seek(SeekU(point.x,bar));}else{this.EndSeekDrag();}
                }
            }else if(this.m_SeekDragging&&Application.isPlaying){this.EndSeekDrag();}
            float width=this.m_Seek.layout.width,right=float.MinValue;
            if(width>0&&!Mathf.Approximately(width,this.m_SeekLaidOutWidth)){
                this.m_SeekLaidOutWidth=width;
                for(int i=0;i<this.m_SeekLabels.Count;i++){
                    Label label=this.m_SeekLabels[i];
                    Vector2 size=label.MeasureTextSize(label.text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined);
                    float w=float.IsNaN(size.x)?60:size.x;
                    float left=Mathf.Max(0,(float)(i/CosmicShot.MaxU*width)-w*0.5f);
                    bool show=left>right+10&&left+w<=width;
                    label.style.display=show?DisplayStyle.Flex:DisplayStyle.None;
                    if(show){label.style.left=left;right=left+w;}
                }
                this.m_SeekDrawnFraction=-1;
            }
            // 描き直しは、つまみが半画素以上動いたか、ドラッグの状態が変わったときだけ。
            bool dragging=this.m_SeekDragging||this.m_EditDrag==1;
            if(Mathf.Abs(this.m_SeekFraction-this.m_SeekDrawnFraction)*Mathf.Max(width,1)>=0.5f||this.m_SeekDrawnDragging!=dragging){
                this.m_SeekDrawnFraction=this.m_SeekFraction;this.m_SeekDrawnDragging=dragging;
                this.m_SeekTrack.MarkDirtyRepaint();
            }
        }

        private void EndSeekDrag(){this.m_SeekDragging=false;this.m_Director.Playing=this.m_SeekWasPlaying;}

        private void DrawSeekBar(MeshGenerationContext context){
            float width=this.m_SeekTrack.layout.width;
            if(!(width>0)){return;}
            Painter2D painter=context.painter2D;
            float y=SeekTrackY,thumb=this.m_SeekFraction*width;
            var dim=new Color(0.6f,0.68f,0.75f,0.5f);
            painter.lineWidth=3f;painter.lineCap=LineCap.Round;
            painter.strokeColor=dim;painter.BeginPath();painter.MoveTo(new Vector2(0,y));painter.LineTo(new Vector2(width,y));painter.Stroke();
            painter.strokeColor=Accent;painter.BeginPath();painter.MoveTo(new Vector2(0,y));painter.LineTo(new Vector2(thumb,y));painter.Stroke();
            painter.lineWidth=2f;painter.strokeColor=dim;
            for(int k=0;k<CosmicCatalog.Count;k++){
                // 目盛りは線の下へ伸ばします（上へ伸ばすと天体の名前の下端に重なる）。
                float x=(float)(k/CosmicShot.MaxU*width);
                painter.BeginPath();painter.MoveTo(new Vector2(x,y-2));painter.LineTo(new Vector2(x,y+6));painter.Stroke();
            }
            bool dragging=this.m_SeekDragging||this.m_EditDrag==1;
            painter.fillColor=Accent;painter.BeginPath();painter.Arc(new Vector2(thumb,y),dragging?9f:7f,Angle.Degrees(0f),Angle.Degrees(360f));painter.ClosePath();painter.Fill();
        }

        /// <summary>
        /// Edit Mode（Play していないとき）の操作: Game View の OnGUI のイベントで、シークバーと俯瞰の画角のスライダーのクリックとドラッグを
        /// 受けます（2026-10-06 のユーザーの指示「Edit Mode でもできる限りの操作」）。選んだ段は Inspector のスライダーと同じ扱い
        /// （Scene には保存しない。<see cref="CosmicScaleDirector.ChooseEditModeU"/>）。
        /// キーは届きません。Game View は Play していないとき（と一時停止中）、キーのイベントをゲームへ渡さないためです（Unity の GameView.OnGUI。
        /// 2026-10-06 に実際のキー入力でも確かめた）。段の前後・UI の表示・言語は Inspector のボタンで変えます（CosmicScaleDirectorEditor）。
        /// </summary>
        private void OnGUI(){
            if(Application.isPlaying||this.m_Director==null||!this.m_Built||this.m_Seek==null||this.m_Seek.panel==null){return;}
            Event e=Event.current;
            if(e==null){return;}
            Vector2 point=RuntimePanelUtils.ScreenToPanel(this.m_Seek.panel,e.mousePosition);
            bool uiShown=!this.m_Director.UiHidden;
            switch(e.type){
                case EventType.MouseDown:
                    if(e.button!=0||!uiShown){break;}
                    if(this.m_FovControl.resolvedStyle.display!=DisplayStyle.None){
                        int pressed=-1;
                        for(int i=0;i<this.m_PresetButtons.Count;i++){if(this.m_PresetButtons[i].worldBound.Contains(point)){pressed=i;break;}}
                        if(pressed>=0){this.PressPresetButton(pressed);e.Use();break;}
                    }
                    if(this.m_Seek.worldBound.Contains(point)){this.m_EditDrag=1;this.m_Director.ChooseEditModeU(SeekU(point.x,this.m_Seek.worldBound));e.Use();}
                    else if(this.m_FovHit!=null&&this.m_FovControl.resolvedStyle.display!=DisplayStyle.None&&this.m_FovHit.worldBound.Contains(point)){
                        this.m_EditDrag=2;this.SetFovFromTrack(point.x-this.m_FovHit.worldBound.xMin);this.m_Director.ChooseEditModeU(this.m_Director.U);e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if(this.m_EditDrag==1){this.m_Director.ChooseEditModeU(SeekU(point.x,this.m_Seek.worldBound));e.Use();}
                    else if(this.m_EditDrag==2){this.SetFovFromTrack(point.x-this.m_FovHit.worldBound.xMin);this.m_Director.ChooseEditModeU(this.m_Director.U);e.Use();}
                    break;
                case EventType.MouseUp:
                    if(this.m_EditDrag!=0){this.m_EditDrag=0;this.m_SeekDrawnFraction=-1;this.m_Director.ChooseEditModeU(this.m_Director.U);e.Use();}
                    break;
            }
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
            // 黒い縁と影（宇宙デモ 3 つで共通。明るい天体の上でも読めるように）。
            CosmicHudText.Outline(label);
            return label;
        }
    }
}
