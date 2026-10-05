using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicHierarchy.unity の HUD（"CosmicHierarchy HUD" の UIDocument、UI Toolkit を C# で組みます）。
    /// 左に入れ子の階層（観測可能な宇宙 → … → 月を字下げで並べ、今説明している子と親を強調）、左下に場面の説明・時間の倍率・注記、
    /// 右端にカメラ距離の対数の物差し、天体のラベルとマーカー、F3 の技術情報を出します。
    /// ラベルは今の場面の親と子、その構成員だけに出し（過密を避ける）、手前の不透明な天体の円板に隠れるものは出しません。
    /// </summary>
    public sealed class CosmicHierarchyHud:MonoBehaviour{
        [SerializeField]private CosmicHierarchyDirector m_Director;
        private VisualElement m_Root,m_LabelLayer,m_Ui,m_RulerLayer,m_Tech,m_Wipe;
        private Label m_Brand,m_Title,m_Subtitle,m_State,m_Heading,m_Body,m_Time,m_Note,m_Hint,m_TechText,m_TreeTitle;
        private readonly List<Label> m_Tree=new List<Label>();
        private VisualElement m_TreeRoot;
        /// <summary>通過天体のラベル（明るい・大きい順に最大 <see cref="FlybyLabelCount"/> 個）。</summary>
        public const int FlybyLabelCount=3;
        /// <summary>右の端の距離の目盛りの幅（画素、基準 1080p）と、幅が分からないときの通過天体のラベルの幅。</summary>
        public const float RightReservedWidth=170,FlybyLabelFallbackWidth=640;
        /// <summary>下の説明（見出し・本文・時間・注記・操作）の領域の高さ（画素、基準 1080p）。通過天体のラベルはここに出しません。</summary>
        public const float BottomReservedHeight=360;
        private readonly List<VisualElement> m_FlybyMarkers=new List<VisualElement>();
        private readonly List<Label> m_FlybyNames=new List<Label>();
        private readonly List<VisualElement> m_Markers=new List<VisualElement>();
        private readonly List<Label> m_Names=new List<Label>();
        private string[] m_LabelTexts=Array.Empty<string>();
        private bool m_Built,m_LanguageResolved;
        private float m_RulerFraction;
        private int m_TreeKey=-1;
        private CosmicLabelPlacement[] m_Placements=Array.Empty<CosmicLabelPlacement>();
        private CosmicVector[] m_Directions=Array.Empty<CosmicVector>();
        private double[] m_Angular=Array.Empty<double>();
        private static readonly Color Accent=new Color(0.55f,0.86f,0.96f);
        private static readonly Color Soft=new Color(0.86f,0.9f,0.95f,0.92f);
        private static readonly Color Dim=new Color(0.55f,0.62f,0.7f,0.85f);
        private static readonly Color Warm=new Color(1f,0.85f,0.55f,0.95f);
        public const float MarkerHideRadiusPixels=18;
        /// <summary>
        /// 文字の大きさ（基準 1920x1080 の画素）。YouTube の標準の再生枠（約 0.6 倍）で見ても読める大きさにしています
        /// （2026-10-03 のユーザー指摘: 動画では文字が小さすぎた）。説明は 0.6 倍でも 19 画素以上になります。
        /// </summary>
        public const int TitleSize=64,HeadingSize=56,BodySize=32,DetailSize=28,NoteSize=26,LabelSize=26,MemberLabelSize=24,TreeSize=24,SmallSize=22,BrandSize=20,RulerSize=20;
        /// <summary>階層ツリーの1段の字下げ（画素、基準 1080p）。枝の記号「└ 」の幅とほぼ同じ。</summary>
        public const int TreeIndent=30;
        public const double RulerMinLog10=6,RulerMaxLog10=28;
        public const float RulerTop=0.08f,RulerBottom=0.66f;

        public void Configure(CosmicHierarchyDirector director){this.m_Director=director;}
        public VisualElement Root=>this.m_Root;

        private void OnEnable(){this.m_Built=false;}
        private void OnDisable(){this.m_Root=null;this.m_Built=false;if(this.m_Director!=null){this.m_Director.LanguageToggleRequested-=this.ToggleLanguage;}}
        private void Start(){if(this.m_Director!=null){this.m_Director.LanguageToggleRequested+=this.ToggleLanguage;}}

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
            CosmicStrings.Language=CosmicStrings.Resolve(argument,Application.systemLanguage==SystemLanguage.Japanese,!CosmicFonts.IsWeb&&CosmicFonts.JapaneseAvailable);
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
            this.m_Markers.Clear();this.m_Names.Clear();
            int count=CosmicHierarchyCatalog.Count;
            this.m_LabelTexts=new string[count];
            for(int i=0;i<count;i++){
                CosmicNode node=CosmicHierarchyCatalog.All[i];
                this.m_LabelTexts[i]=CosmicHierarchyStrings.Name(node)+"  <color=#A9BDCB>"+CosmicStrings.Size(node.Diameter)+"</color>";
                VisualElement marker=Marker(node.Level>=0?Accent:Warm);Label name=Text(this.m_LabelTexts[i],node.Level>=0?LabelSize:MemberLabelSize);
                name.enableRichText=true;name.style.position=Position.Absolute;name.style.color=node.Level>=0?Accent:Warm;
                this.m_LabelLayer.Add(marker);this.m_LabelLayer.Add(name);this.m_Markers.Add(marker);this.m_Names.Add(name);
            }
            this.m_FlybyMarkers.Clear();this.m_FlybyNames.Clear();
            for(int i=0;i<FlybyLabelCount;i++){
                VisualElement marker=Marker(Warm);Label name=Text("",MemberLabelSize);
                name.style.position=Position.Absolute;name.style.color=Warm;
                this.m_LabelLayer.Add(marker);this.m_LabelLayer.Add(name);this.m_FlybyMarkers.Add(marker);this.m_FlybyNames.Add(name);
            }
            this.m_Ui=Layer();this.m_Root.Add(this.m_Ui);
            var top=new VisualElement{pickingMode=PickingMode.Ignore};top.style.position=Position.Absolute;top.style.left=40;top.style.top=28;top.style.maxWidth=1300;this.m_Ui.Add(top);
            this.m_Brand=Text(CosmicHierarchyStrings.Get("hier.brand"),BrandSize);this.m_Brand.style.color=Accent;top.Add(this.m_Brand);
            this.m_Title=Text(CosmicHierarchyStrings.Get("hier.title"),TitleSize);top.Add(this.m_Title);
            this.m_Subtitle=Text(CosmicHierarchyStrings.Get("hier.subtitle"),NoteSize);this.m_Subtitle.style.whiteSpace=WhiteSpace.Normal;top.Add(this.m_Subtitle);
            this.m_State=Text("",NoteSize);this.m_State.style.marginTop=8;this.m_State.style.color=new Color(1f,0.85f,0.5f);top.Add(this.m_State);
            // 入れ子の階層（上が外側）。題・副題・状態の下に続けて並べます（副題が折り返して状態の行が下がっても重ならない）。
            // 9 段が下の説明に重ならないよう、行間は詰めます（基準 1080p で 1 段 約 32 px）。
            var tree=new VisualElement{pickingMode=PickingMode.Ignore};tree.style.marginTop=14;top.Add(tree);this.m_TreeRoot=tree;
            this.m_TreeTitle=Text(CosmicHierarchyStrings.Get("hier.tree"),SmallSize);this.m_TreeTitle.style.color=Dim;this.m_TreeTitle.style.marginBottom=4;tree.Add(this.m_TreeTitle);
            this.m_Tree.Clear();
            for(int level=CosmicHierarchyCatalog.LevelCount-1;level>=0;level--){
                int index=CosmicHierarchyCatalog.LevelNode(level);
                int depth=CosmicHierarchyCatalog.LevelCount-1-level;
                // 字下げは左の余白で付けます（Label は行頭の空白を詰めるので、空白では全段が同じ位置になる）。1段ごとに枝の記号の幅だけ右へずらし、
                // 子の枝が親の名前の書き出しの下に来るようにします。
                string prefix=depth==0?"":CosmicStrings.Language==CosmicLanguage.Japanese?"└ ":"- ";
                Label line=Text(prefix+CosmicHierarchyStrings.Name(CosmicHierarchyCatalog.All[index]),TreeSize);line.style.marginTop=0;line.style.color=Dim;
                line.style.marginLeft=depth==0?0:(depth-1)*TreeIndent;
                tree.Add(line);this.m_Tree.Add(line);
            }
            this.m_TreeKey=-1;
            var bottom=new VisualElement{pickingMode=PickingMode.Ignore};bottom.style.position=Position.Absolute;bottom.style.left=40;bottom.style.bottom=62;bottom.style.maxWidth=1250;this.m_Ui.Add(bottom);
            this.m_Heading=Text("",HeadingSize);bottom.Add(this.m_Heading);
            this.m_Body=Text("",BodySize);this.m_Body.style.whiteSpace=WhiteSpace.Normal;this.m_Body.style.marginTop=4;bottom.Add(this.m_Body);
            this.m_Time=Text("",DetailSize);this.m_Time.style.color=Accent;this.m_Time.style.marginTop=6;bottom.Add(this.m_Time);
            this.m_Note=Text("",NoteSize);this.m_Note.style.whiteSpace=WhiteSpace.Normal;this.m_Note.style.color=new Color(1f,0.8f,0.55f);this.m_Note.style.marginTop=2;bottom.Add(this.m_Note);
            this.m_Hint=Text(CosmicHierarchyStrings.Get(CosmicFonts.IsWeb?"hier.hint.web":"hier.hint"),SmallSize);
            this.m_Hint.style.position=Position.Absolute;this.m_Hint.style.left=40;this.m_Hint.style.bottom=20;this.m_Hint.style.color=new Color(0.6f,0.68f,0.75f);this.m_Ui.Add(this.m_Hint);
            this.m_RulerLayer=Layer();this.m_Ui.Add(this.m_RulerLayer);this.m_RulerLayer.generateVisualContent+=this.DrawRuler;
            for(int e=(int)RulerMinLog10;e<=(int)RulerMaxLog10;e+=3){
                Label tick=Text("1e"+e.ToString(CultureInfo.InvariantCulture)+" m",RulerSize);
                tick.style.position=Position.Absolute;tick.style.right=40;tick.style.color=new Color(0.6f,0.68f,0.75f,0.8f);
                tick.name="ruler-"+e.ToString(CultureInfo.InvariantCulture);this.m_RulerLayer.Add(tick);
            }
            Label rulerTitle=Text(CosmicStrings.Get("ruler.title"),RulerSize);rulerTitle.name="ruler-title";rulerTitle.style.position=Position.Absolute;rulerTitle.style.right=22;rulerTitle.style.color=new Color(0.6f,0.68f,0.75f,0.8f);
            this.m_RulerLayer.Add(rulerTitle);
            this.m_Tech=new VisualElement{pickingMode=PickingMode.Ignore};this.m_Tech.style.position=Position.Absolute;this.m_Tech.style.right=150;this.m_Tech.style.top=28;
            this.m_Tech.style.backgroundColor=new Color(0.01f,0.02f,0.04f,0.82f);this.m_Tech.style.paddingLeft=12;this.m_Tech.style.paddingRight=12;this.m_Tech.style.paddingTop=8;this.m_Tech.style.paddingBottom=8;
            this.m_Tech.Add(Text(CosmicStrings.Get("tech.title"),NoteSize));this.m_TechText=Text("",SmallSize);this.m_Tech.Add(this.m_TechText);this.m_Ui.Add(this.m_Tech);
            float wipe=CosmicScaleHud.WipeArea*100f;
            this.m_Wipe=new VisualElement{pickingMode=PickingMode.Ignore};this.m_Wipe.style.position=Position.Absolute;
            this.m_Wipe.style.right=0;this.m_Wipe.style.bottom=0;this.m_Wipe.style.width=Length.Percent(wipe);this.m_Wipe.style.height=Length.Percent(wipe);
            var wipeColor=new Color(0.6f,0.7f,0.78f,0.55f);
            this.m_Wipe.style.borderLeftWidth=1;this.m_Wipe.style.borderTopWidth=1;this.m_Wipe.style.borderLeftColor=wipeColor;this.m_Wipe.style.borderTopColor=wipeColor;
            Label caption=Text(CosmicStrings.Get("wipe.caption"),SmallSize);caption.style.color=new Color(0.7f,0.78f,0.85f,0.85f);caption.style.marginLeft=8;caption.style.marginTop=5;
            this.m_Wipe.Add(caption);this.m_Ui.Add(this.m_Wipe);
            this.m_Built=true;
        }

        private void LateUpdate(){
            if(this.m_Director==null||!this.m_Director.Started){return;}
            if(!this.m_Built){this.Build();if(!this.m_Built){return;}}
            bool hidden=this.m_Director.UiHidden;
            this.m_Ui.style.display=hidden?DisplayStyle.None:DisplayStyle.Flex;
            this.m_LabelLayer.style.display=hidden?DisplayStyle.None:DisplayStyle.Flex;
            this.m_Wipe.style.display=this.m_Director.Observer!=null&&this.m_Director.Observer.activeInHierarchy?DisplayStyle.Flex:DisplayStyle.None;
            this.m_Tech.style.display=this.m_Director.TechVisible?DisplayStyle.Flex:DisplayStyle.None;
            float width=this.m_Root.layout.width,height=this.m_Root.layout.height;
            if(!(width>0&&height>0)){return;}
            CosmicHierarchyState state=this.m_Director.State;
            this.UpdateCaption(state);
            this.UpdateLabels(state,width,height);
            this.UpdateRuler(state,height);
            if(this.m_Director.TechVisible){this.UpdateTech(state);}
            this.m_State.text=this.m_Director.Playing?"":CosmicStrings.Get("state.paused");
        }

        private void UpdateCaption(CosmicHierarchyState state){
            int key=Math.Clamp(state.Key,0,CosmicHierarchyShot.Keys.Length-1);
            CosmicHierarchyKey k=CosmicHierarchyShot.Keys[key];
            if(this.m_Director.Plunging){this.UpdatePlungeCaption();return;}
            this.m_TreeRoot.style.opacity=1;
            this.m_Heading.text=CosmicHierarchyStrings.Get(k.CaptionId+".title");
            this.m_Body.text=CosmicHierarchyStrings.Get(k.CaptionId+".body");
            // 光速に近い旅（偶数周）は時間の倍率を使わないので、代わりに速さと外の時間を出します。
            this.m_Time.text=this.m_Director.RelativisticLap?this.RelativityText():CosmicHierarchyStrings.Rate(state.TimeRate);
            var notes=new List<string>();
            if(this.m_Director.RelativisticLap){notes.Add(CosmicHierarchyStrings.Get("hier.rel.note"));}
            if(state.LensActive){notes.Add(CosmicHierarchyStrings.Get("hier.note.lens"));}
            if(k.ParentLevel>=4){notes.Add(CosmicHierarchyStrings.Get("hier.note.static"));}
            if(k.ParentLevel>=4){notes.Add(CosmicHierarchyStrings.Get("hier.note.approximate"));}
            if(k.ParentLevel>=CosmicHierarchyCatalog.ClusterParentLevel){notes.Add(CosmicHierarchyStrings.Get("hier.note.clusters"));}
            if(CosmicHierarchyCatalog.All[CosmicHierarchyCatalog.LevelNode(k.ParentLevel)].Estimated){notes.Add(CosmicHierarchyStrings.Get("hier.note.estimated"));}
            // 点群（実際のカタログ）が主役の場面では、カタログの名前を出します。
            if(!state.LensActive&&!this.m_Director.RelativisticLap){notes.Add(CosmicHierarchyStrings.Get("hier.note.catalog"));}
            if(this.m_Director.VisibleFlybys.Count>0){notes.Add(CosmicHierarchyStrings.Get("hier.note.flyby"));}
            this.m_Note.text=string.Join("  ",notes);
            float title=(float)(1-CosmicMath.SmoothStep(0.6,1.4,state.U));
            this.m_Title.style.opacity=title;this.m_Subtitle.style.opacity=title;
            if(this.m_TreeKey!=key){
                this.m_TreeKey=key;
                for(int line=0;line<this.m_Tree.Count;line++){
                    int level=CosmicHierarchyCatalog.LevelCount-1-line;
                    bool child=level==k.ChildLevel,parent=level==k.ParentLevel;
                    this.m_Tree[line].style.color=child?Accent:parent?Warm:Dim;
                    this.m_Tree[line].style.unityFontStyleAndWeight=child||parent?FontStyle.Bold:FontStyle.Normal;
                }
            }
        }

        /// <summary>
        /// 光速に近い旅の説明: 周回、見た目の β と物理の γ、この周で外の宇宙で過ぎた時間と旅行者の時間。周回は左上の状態の行に置くと、
        /// 階層のツリーが押し下げられて見出しに重なった（2026-10-05 の撮影）ので、ここに置きます。
        /// </summary>
        private string RelativityText(){
            CosmicHierarchyDirector d=this.m_Director;
            string speed=CosmicHierarchyStrings.Format("hier.rel.speed",d.AppliedBeta.Length.ToString("0.00",CultureInfo.InvariantCulture),
                CosmicHierarchyStrings.Scientific(CosmicRelativity.PhysicalGamma(d.ProperSpeed)));
            return CosmicHierarchyStrings.Format("hier.lap.relativistic",d.Lap.ToString(CultureInfo.InvariantCulture))+"  "+speed
                +"\n"+CosmicHierarchyStrings.Format("hier.rel.time",CosmicHierarchyStrings.Duration(d.LapOutsideSeconds),CosmicHierarchyStrings.Duration(d.LapProperSeconds));
        }

        /// <summary>
        /// ラベルの配置。光速に近い旅の描き替えが有効なら、天体の向きを静止系から動くカメラの系へ光行差で移し（画面の描き替えと同じ変換）、
        /// 角半径を 1/D 倍にします（立体角は 1/D² 倍）。
        /// </summary>
        private CosmicLabelPlacement ProjectSeen(CosmicHierarchyState state,Quaternion inverse,double tanHalf,float width,float height,L.Vector3 target,double radius,
            out CosmicVector direction,out double angularRadius){
            if(!CosmicHierarchyDirector.RelativityActive){return CosmicLabelProjection.Project(state.CameraPosition,inverse,tanHalf,width,height,target,radius,out direction,out angularRadius);}
            CosmicVector world=CosmicMath.Difference(target,state.CameraPosition);
            double distance=world.Length;
            CosmicVector beta=this.m_Director.AppliedBeta;
            CosmicVector view=CosmicVector.Rotate(inverse,world.Normalized);
            CosmicVector seen=-CosmicRelativity.RestToObserver(-view,beta);
            double doppler=CosmicRelativity.Doppler(seen,beta);
            CosmicVector moved=CosmicVector.Rotate(state.CameraRotation.ToUnity(),seen)*distance;
            return CosmicLabelProjection.Project(state.CameraPosition,inverse,tanHalf,width,height,CosmicMath.Offset(state.CameraPosition,moved),radius/Math.Max(doppler,1e-6),
                out direction,out angularRadius);
        }

        /// <summary>突入中の説明: 中心からの距離、落下の速さ（地平面の外だけ）、地平面または終わりまでの固有時。</summary>
        private void UpdatePlungeCaption(){
            CosmicPlungeSample sample=this.m_Director.PlungeSample;
            this.m_Heading.text=CosmicHierarchyStrings.Get("hier.plunge.title");
            this.m_Body.text=CosmicHierarchyStrings.Get("hier.plunge.body");
            double rs=CosmicHierarchyCatalog.Find("SgrA").Radius;
            double km=sample.Radius*rs/1000;
            double unit=CosmicStrings.Language==CosmicLanguage.Japanese?km/1e4:km/1e6;
            string radius=CosmicHierarchyStrings.Format("hier.plunge.radius",sample.Radius.ToString(sample.Radius<10?"0.00":"0",CultureInfo.InvariantCulture),
                unit.ToString(unit>=100?"#,0":unit>=10?"0.0":"0.00",CultureInfo.InvariantCulture));
            string second;
            if(sample.Radius>1){
                second=CosmicHierarchyStrings.Format("hier.plunge.speed",(sample.RaindropSpeed*100).ToString("0.0",CultureInfo.InvariantCulture))
                    +"\n"+CosmicHierarchyStrings.Format("hier.plunge.horizon",Math.Max(0,this.m_Director.PlungeHorizonSeconds).ToString("0",CultureInfo.InvariantCulture));
            }else{
                second=CosmicHierarchyStrings.Format("hier.plunge.inside",Math.Max(0,this.m_Director.PlungeRemainingSeconds).ToString("0.0",CultureInfo.InvariantCulture));
            }
            this.m_Time.text=radius+"\n"+second;
            this.m_Note.text=CosmicHierarchyStrings.Get("hier.plunge.note");
            this.m_Title.style.opacity=0;this.m_Subtitle.style.opacity=0;
            // 階層のツリーは突入には関係しないので隠します（円盤の像に重なる）。
            this.m_TreeRoot.style.opacity=0;
        }

        /// <summary>
        /// ラベルの優先度（大きいほど先に置く。0 は出さない）: 今の場面の親の段 3、子の段 2、その直接の構成員 1。
        /// 構成員の構成員（アンドロメダの伴銀河など）は出しません（過密を避ける）。
        /// </summary>
        private static int LabelPriority(int index,CosmicHierarchyKey key){
            CosmicNode node=CosmicHierarchyCatalog.All[index];
            if(node.Level>=0){return node.Level==key.ParentLevel?3:node.Level==key.ChildLevel?2:0;}
            if(CosmicHierarchyCatalog.IsCluster(node.Id)){return key.ParentLevel>=CosmicHierarchyCatalog.ClusterParentLevel?1:0;}
            int parent=CosmicHierarchyCatalog.ParentIndex(index);
            if(parent<0){return 0;}
            int level=CosmicHierarchyCatalog.All[parent].Level;
            return level>=0&&(level==key.ParentLevel||level==key.ChildLevel)?1:0;
        }
        /// <summary>置いたラベルどうしが重ならないための最小の間隔（画素）。</summary>
        public const float LabelSpacingX=300,LabelSpacingY=32;
        private readonly List<int> m_Order=new List<int>();
        private readonly List<Vector2> m_Placed=new List<Vector2>();

        private void UpdateLabels(CosmicHierarchyState state,float width,float height){
            int count=CosmicHierarchyCatalog.Count;
            CosmicHierarchyKey key=CosmicHierarchyShot.Keys[Math.Clamp(state.Key,0,CosmicHierarchyShot.Keys.Length-1)];
            Quaternion inverse=Quaternion.Inverse(state.CameraRotation.ToUnity());
            double tanHalf=Math.Tan(CosmicHierarchyShot.VerticalFovDegrees*Math.PI/360.0);
            if(this.m_Placements.Length!=count){this.m_Placements=new CosmicLabelPlacement[count];this.m_Directions=new CosmicVector[count];this.m_Angular=new double[count];}
            CosmicLabelPlacement[] placements=this.m_Placements;CosmicVector[] directions=this.m_Directions;double[] angular=this.m_Angular;
            for(int i=0;i<count;i++){
                placements[i]=this.ProjectSeen(state,inverse,tanHalf,width,height,state.World[i],CosmicHierarchyCatalog.All[i].Radius,out directions[i],out angular[i]);
            }
            int sun=CosmicHierarchyCatalog.IndexOf("Sun");
            // 優先度の高い順（同じ優先度は画面上で大きい順）に置き、先に置いたラベルに近すぎるものは省きます。
            this.m_Order.Clear();this.m_Placed.Clear();
            for(int i=0;i<count;i++){this.m_Order.Add(i);}
            this.m_Order.Sort((a,b)=>{
                int pa=state.LensActive&&a==sun?4:LabelPriority(a,key),pb=state.LensActive&&b==sun?4:LabelPriority(b,key);
                return pa!=pb?pb.CompareTo(pa):placements[b].RadiusPixels.CompareTo(placements[a].RadiusPixels);
            });
            Rect treeText=this.TreeTextRect();
            // 下の説明の上端（見出しの上）。説明が長いと BottomReservedHeight より上まで来る。
            float captionTop=height-BottomReservedHeight;
            Rect heading=this.m_LabelLayer.WorldToLocal(this.m_Heading.worldBound);
            if(!float.IsNaN(heading.yMin)&&heading.height>0){captionTop=Math.Min(captionTop,heading.yMin-8);}
            foreach(int i in this.m_Order){
                CosmicLabelPlacement p=placements[i];
                if(this.m_Director.Plunging){Place(this.m_Markers[i],this.m_Names[i],p,false,null);continue;}
                // 重力レンズの場面では、太陽のラベルを「実際の方向」として出します（像はレンズで曲がって別の場所に見えます）。
                bool lensSun=state.LensActive&&i==sun;
                int priority=lensSun?4:state.LensActive?(i==CosmicHierarchyCatalog.IndexOf("SgrA")?3:0):LabelPriority(i,key);
                // カメラがその天体（銀河・構造）の中にいるときは出しません（円板が画面より大きく、位置に意味が無い）。
                bool inside=p.Distance<CosmicHierarchyCatalog.All[i].Radius;
                bool show=p.Visible&&priority>0&&!inside;
                for(int j=0;show&&j<count;j++){
                    if(j==i||!CosmicHierarchyCatalog.All[j].IsOpaque||placements[j].Distance>=p.Distance){continue;}
                    double separation=Math.Acos(Math.Clamp(CosmicVector.Dot(directions[i],directions[j]),-1,1));
                    if(separation<angular[j]){show=false;}
                }
                var anchor=new Vector2(p.X,p.RadiusPixels<MarkerHideRadiusPixels?p.Y:p.Y-p.RadiusPixels);
                foreach(Vector2 placed in this.m_Placed){
                    if(show&&Math.Abs(placed.x-anchor.x)<LabelSpacingX&&Math.Abs(placed.y-anchor.y)<LabelSpacingY){show=false;}
                }
                // 構成員と銀河団（優先度 1）のラベルは、階層の文字と下の説明に重なるなら出しません（銀河団を足したら、説明の上に名前が重なった）。
                if(show&&priority<=1&&OverlapsText(this.m_Names[i],this.m_LabelTexts[i],p,width,captionTop,treeText)){show=false;}
                if(show){this.m_Placed.Add(anchor);}
                Place(this.m_Markers[i],this.m_Names[i],p,show,lensSun?CosmicHierarchyStrings.Get("hier.label.sun.direction"):this.m_LabelTexts[i]);
            }
            // 通過天体（確率で置いた天体）: 目に留まるものを明るい・大きい順に、ほかのラベルと重ならない範囲で。
            IReadOnlyList<CosmicFlybyView> flybys=this.m_Director.VisibleFlybys;
            Rect tree=flybys.Count>0?this.TreeTextRect():Rect.zero;
            int next=0;
            for(int k=0;k<this.m_FlybyNames.Count;k++){
                bool placed=false;
                while(!placed&&next<flybys.Count&&!this.m_Director.Plunging){
                    CosmicFlybyView view=flybys[next++];
                    CosmicFlybyEvent e=this.m_Director.Flybys[view.Event];
                    double radius=Math.Max(view.Radius,1);
                    CosmicLabelPlacement p=this.ProjectSeen(state,inverse,tanHalf,width,height,view.Position,radius,out _,out _);
                    // 印が画面の内側にあるものだけにします（Visible は画面の外 40 画素まで含むので、印が画面の外でラベルの頭が左の端で切れ、
                    // 階層の文字に重なった。2026-10-05 の撮影）。
                    if(!p.Visible||p.X<FlybyEdgeMargin||p.X>width-FlybyEdgeMargin||p.Y<FlybyEdgeMargin){continue;}
                    var anchor=new Vector2(p.X,p.RadiusPixels<MarkerHideRadiusPixels?p.Y:p.Y-p.RadiusPixels);
                    // 下の説明の領域には出しません（通過天体は画面の端を通ることが多く、説明の文字に重なった）。
                    if(anchor.y>height-BottomReservedHeight){continue;}
                    bool free=true;
                    foreach(Vector2 q in this.m_Placed){if(Math.Abs(q.x-anchor.x)<LabelSpacingX&&Math.Abs(q.y-anchor.y)<LabelSpacingY){free=false;break;}}
                    if(!free){continue;}
                    string text=CosmicHierarchyStrings.Format(e.Info.Kind==CosmicFlybyKind.Star?"hier.flyby.label.star":"hier.flyby.label",
                        CosmicHierarchyStrings.Get("hier.flyby."+e.Info.Id),CosmicStrings.Size(e.Closest));
                    // 印の右に出し、右の端（距離の目盛り）か階層の文字にかかるときは左に出します。左でもかかるなら、このラベルは出しません。
                    Label name=this.m_FlybyNames[k];
                    Vector2 size=name.MeasureTextSize(text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined);
                    float labelWidth=float.IsNaN(size.x)||size.x<=0?FlybyLabelFallbackWidth:size.x,labelHeight=float.IsNaN(size.y)||size.y<=0?30:size.y;
                    bool small=p.RadiusPixels<MarkerHideRadiusPixels;
                    float top=small?p.Y-15:Math.Max(4,p.Y-p.RadiusPixels-36);
                    float right=p.X+(small?14:-30),left=p.X-14-labelWidth;
                    bool rightFits=FlybyLabelFits(right,top,labelWidth,labelHeight,width,tree);
                    if(!rightFits&&!FlybyLabelFits(left,top,labelWidth,labelHeight,width,tree)){continue;}
                    this.m_Placed.Add(anchor);
                    Place(this.m_FlybyMarkers[k],name,p,true,text);
                    if(!rightFits){name.style.left=left;}
                    placed=true;
                }
                if(!placed){Place(this.m_FlybyMarkers[k],this.m_FlybyNames[k],default,false,null);}
            }
        }

        /// <summary>通過天体の印が画面の端からこの画素以上内側にあるときだけラベルを出します。</summary>
        public const float FlybyEdgeMargin=8;

        /// <summary>ラベルを Place と同じ位置に置いたとき、階層の文字か下の説明の領域に重なるか。</summary>
        private static bool OverlapsText(Label name,string text,CosmicLabelPlacement p,float width,float captionTop,Rect tree){
            Vector2 size=name.MeasureTextSize(text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined);
            float w=float.IsNaN(size.x)||size.x<=0?FlybyLabelFallbackWidth:size.x,h=float.IsNaN(size.y)||size.y<=0?30:size.y;
            bool small=p.RadiusPixels<MarkerHideRadiusPixels;
            float left=p.X+(small?14:-30),top=small?p.Y-15:Math.Max(4,p.Y-p.RadiusPixels-36);
            var rect=new Rect(left,top,w,h);
            if(tree.width>0&&rect.Overlaps(tree)){return true;}
            return rect.yMax>captionTop&&rect.xMin<width-RightReservedWidth;
        }

        private static bool FlybyLabelFits(float left,float top,float labelWidth,float labelHeight,float width,Rect tree)=>
            left>=4&&left+labelWidth<=width-RightReservedWidth&&!(tree.width>0&&new Rect(left,top,labelWidth,labelHeight).Overlaps(tree));

        /// <summary>
        /// 入れ子の階層の文字が占める範囲（ラベル層の座標）。行の要素は横に伸びて画面の左半分を覆うので、行ごとの字下げの位置と文字の幅から求めます。
        /// 隠しているとき（突入）は空。
        /// </summary>
        private Rect TreeTextRect(){
            if(this.m_TreeRoot.resolvedStyle.opacity<=0||this.m_Ui.resolvedStyle.display==DisplayStyle.None){return Rect.zero;}
            float xMin=float.MaxValue,yMin=float.MaxValue,xMax=float.MinValue,yMax=float.MinValue;
            foreach(VisualElement child in this.m_TreeRoot.Children()){
                if(!(child is Label line)){continue;}
                Rect bound=line.worldBound;
                Vector2 size=line.MeasureTextSize(line.text,0,VisualElement.MeasureMode.Undefined,0,VisualElement.MeasureMode.Undefined);
                if(float.IsNaN(bound.x)||float.IsNaN(size.x)){continue;}
                xMin=Math.Min(xMin,bound.x);yMin=Math.Min(yMin,bound.y);
                xMax=Math.Max(xMax,bound.x+size.x);yMax=Math.Max(yMax,bound.yMax);
            }
            if(xMax<xMin){return Rect.zero;}
            return this.m_LabelLayer.WorldToLocal(Rect.MinMaxRect(xMin,yMin,xMax,yMax));
        }

        private static void Place(VisualElement marker,Label name,CosmicLabelPlacement p,bool show,string text){
            if(!show){marker.style.display=DisplayStyle.None;name.style.display=DisplayStyle.None;return;}
            bool small=p.RadiusPixels<MarkerHideRadiusPixels;
            marker.style.display=small?DisplayStyle.Flex:DisplayStyle.None;
            marker.style.left=p.X-7;marker.style.top=p.Y-7;
            name.style.display=DisplayStyle.Flex;
            if(name.text!=text){name.text=text;}
            name.style.left=p.X+(small?14:-30);
            name.style.top=small?p.Y-15:Math.Max(4,p.Y-p.RadiusPixels-36);
        }

        private void UpdateRuler(CosmicHierarchyState state,float height){
            double log=Math.Log10(Math.Max(state.Distance,1));
            this.m_RulerFraction=(float)Math.Clamp((log-RulerMinLog10)/(RulerMaxLog10-RulerMinLog10),0,1);
            float top=height*RulerTop,bottom=height*RulerBottom;
            foreach(VisualElement child in this.m_RulerLayer.Children()){
                if(child.name=="ruler-title"){child.style.top=top-40;continue;}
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
            float x=width-30,top=height*RulerTop,bottom=height*RulerBottom;
            painter.strokeColor=new Color(0.6f,0.7f,0.78f,0.6f);painter.lineWidth=2f;
            painter.BeginPath();painter.MoveTo(new Vector2(x,top));painter.LineTo(new Vector2(x,bottom));painter.Stroke();
            for(int e=(int)RulerMinLog10;e<=(int)RulerMaxLog10;e++){
                float y=bottom-(bottom-top)*(float)((e-RulerMinLog10)/(RulerMaxLog10-RulerMinLog10));
                float tick=e%3==0?12:6;
                painter.BeginPath();painter.MoveTo(new Vector2(x-tick,y));painter.LineTo(new Vector2(x,y));painter.Stroke();
            }
            float cy=bottom-(bottom-top)*this.m_RulerFraction;
            painter.fillColor=Accent;
            painter.BeginPath();painter.MoveTo(new Vector2(x+2,cy));painter.LineTo(new Vector2(x+18,cy-9));painter.LineTo(new Vector2(x+18,cy+9));painter.ClosePath();painter.Fill();
        }

        private void UpdateTech(CosmicHierarchyState state){
            double fromOrigin=CosmicMath.Read(state.CameraPosition).Length;
            double ulp=fromOrigin>0?Math.Pow(2,Math.Floor(Math.Log(fromOrigin,2))-23)*0.5:0;
            DateTime date;
            try{date=CosmicOrbit.J2000.AddSeconds(state.Time);}catch(ArgumentOutOfRangeException){date=DateTime.MaxValue;}
            string when=Math.Abs(state.Time)<2.5e11?date.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture)+" UTC":(state.Time/CosmicOrbit.JulianYearSeconds).ToString("0.###e0",CultureInfo.InvariantCulture)+" yr";
            this.m_TechText.text=CosmicStrings.Format("tech.distance",state.Distance.ToString("0.###e0",CultureInfo.InvariantCulture))+"\n"
                +CosmicStrings.Format("tech.origin",fromOrigin.ToString("0.###e0",CultureInfo.InvariantCulture))+"\n"
                +CosmicStrings.Format("tech.float",ulp.ToString("0.##e0",CultureInfo.InvariantCulture))+"\n"
                +CosmicStrings.Get("tech.logical")+"\n"+CosmicStrings.Get("tech.radial")+"\n"
                +CosmicStrings.Format("tech.brg",Omni.BatchRendering.RadialSceneBatchRendererService.BackendState.ToString())
                +"\nu="+state.U.ToString("0.000",CultureInfo.InvariantCulture)+"  T="+when
                +"\nlap="+this.m_Director.Lap.ToString(CultureInfo.InvariantCulture)
                +(this.m_Director.RelativisticLap?"  beta="+this.m_Director.AppliedBeta.Length.ToString("0.000",CultureInfo.InvariantCulture)
                    +" (shown "+this.m_Director.DisplayBeta.ToString("0.000",CultureInfo.InvariantCulture)+")"
                    +"  D="+this.m_Director.CenterDoppler.ToString("0.00",CultureInfo.InvariantCulture)
                    +"  w/c="+(this.m_Director.ProperSpeed/CosmicRelativity.SpeedOfLight).ToString("0.###e0",CultureInfo.InvariantCulture)
                    +"  restFov="+(2*Math.Atan(this.m_Director.RestTanHalf)*180/Math.PI).ToString("0.0",CultureInfo.InvariantCulture):"");
        }

        private static VisualElement Layer(){
            var layer=new VisualElement{pickingMode=PickingMode.Ignore};
            layer.style.position=Position.Absolute;layer.style.left=0;layer.style.top=0;layer.style.right=0;layer.style.bottom=0;
            return layer;
        }
        private static VisualElement Marker(Color color){
            var marker=new VisualElement{pickingMode=PickingMode.Ignore};
            marker.style.position=Position.Absolute;marker.style.width=14;marker.style.height=14;
            marker.style.borderLeftWidth=2f;marker.style.borderRightWidth=2f;marker.style.borderTopWidth=2f;marker.style.borderBottomWidth=2f;
            marker.style.borderLeftColor=color;marker.style.borderRightColor=color;marker.style.borderTopColor=color;marker.style.borderBottomColor=color;
            marker.style.borderTopLeftRadius=7;marker.style.borderTopRightRadius=7;marker.style.borderBottomLeftRadius=7;marker.style.borderBottomRightRadius=7;
            return marker;
        }
        private static Label Text(string text,int size){
            var label=new Label(text){pickingMode=PickingMode.Ignore};
            label.style.fontSize=size;label.style.marginLeft=0;label.style.marginRight=0;label.style.paddingLeft=0;label.style.paddingRight=0;
            return label;
        }
    }
}
