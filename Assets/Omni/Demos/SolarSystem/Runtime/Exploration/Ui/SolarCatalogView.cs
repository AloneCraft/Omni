using System;
using System.Collections.Generic;
using System.Globalization;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Exploration.Ui{
    /// <summary>各hostが個別に持つカタログの展開状態。表示倍率は100%に固定する。</summary>
    public sealed class SolarCatalogViewState{
        public int UiPercent{get;private set;}=100;
        private readonly HashSet<ExplorationTargetId> collapsed=new HashSet<ExplorationTargetId>();
        public int Revision{get;private set;}
        public ExplorationTargetId ExpandedDetail{get;private set;}
        public void ToggleDetail(ExplorationTargetId id){this.ExpandedDetail=this.ExpandedDetail==id?default:id;}
        public void CloseDetail(){this.ExpandedDetail=default;}
        public bool ContextCollapsed{get;private set;}
        public bool IsCollapsed(ExplorationTargetId id)=>this.collapsed.Contains(id);
        public void Toggle(ExplorationTargetId id){if(!this.collapsed.Remove(id))this.collapsed.Add(id);this.Revision++;}
        public void ToggleContext(){this.ContextCollapsed=!this.ContextCollapsed;this.Revision++;}
    }

    /// <summary>文字を縮小しない共通テーマ。寸法は20/18/28、操作高さ44を倍率へ反映する。</summary>
    public static class SolarCatalogTheme{
        public static readonly Color Accent=new Color(.4f,.88f,.86f),Selected=new Color(.12f,.38f,.42f),Background=new Color(.015f,.025f,.04f,.96f);
        public static void ApplyRow(VisualElement row,int percent){float scale=percent/100f;row.style.fontSize=20*scale;row.Query<Button>().ForEach(button=>{button.style.minHeight=44*scale;button.style.minWidth=44*scale;button.style.paddingLeft=10*scale;button.style.paddingRight=10*scale;});}
        public static void Apply(VisualElement root,int percent){
            float scale=percent/100f;
            root.style.color=new Color(.91f,.95f,.98f);root.style.backgroundColor=Background;
            root.style.paddingLeft=12*scale;root.style.paddingRight=12*scale;root.style.paddingTop=12*scale;root.style.paddingBottom=12*scale;
            root.style.width=380*scale;root.style.minWidth=0;
            root.style.unityFontDefinition=SolarSystemFonts.DefinitionFor(SolarSystemStrings.Language);
            root.Query<TextField>().ForEach(field=>{
                VisualElement input=field.Q(className:"unity-base-text-field__input");
                if(input!=null){input.style.backgroundColor=new Color(.06f,.12f,.16f);input.style.color=new Color(.91f,.95f,.98f);}
            });
            root.Query<VisualElement>().ForEach(element=>{
                element.style.fontSize=(element.name=="detail-icon"?14:element.ClassListContains("catalog-heading")?28:element.ClassListContains("catalog-small")?18:20)*scale;
                if(element is Button||element is TextField||element is DropdownField){element.style.minHeight=44*scale;element.style.flexShrink=0;}
                if(element is Button){element.style.minWidth=44*scale;element.style.paddingLeft=10*scale;element.style.paddingRight=10*scale;}
                if(element.ClassListContains("catalog-results")){element.style.minHeight=88*scale;element.style.flexShrink=0;}
            });
        }
    }

    /// <summary>Runtime/編集Game/SceneView共通のUI Toolkit View。Sceneやカメラを持たず、明示commandだけをsessionへ渡す。</summary>
    public sealed class SolarCatalogView:IDisposable{
        private readonly IExplorationSession session;
        private Func<ExplorationTarget,bool> canLandTarget;
        internal Func<ExplorationTarget,bool> CanLandTarget{get=>this.canLandTarget;set{this.canLandTarget=value;this.Render();}}
        private readonly SolarCatalogViewState state;
        private readonly TextField query;
        private readonly DropdownField profile;
        private readonly TreeView results;
        private readonly Dictionary<ExplorationTargetId,int> treeIds=new Dictionary<ExplorationTargetId,int>();
        private bool syncingTree;
        private readonly Button context;
        private readonly Label countLabel,movement;
        private IVisualElementScheduledItem layoutPoll;
        private readonly List<(SolarCatalogHierarchy.Node node,int depth)> visibleRows=new List<(SolarCatalogHierarchy.Node,int)>();
        private IReadOnlyList<ExplorationTarget> renderedMatches;
        private int renderedRevision=-1,renderedPercent;
        private bool spaceHeld,landingFailed;
        private SolarLanguage renderedLanguage;
        private IVisualElementScheduledItem languagePoll;
        private bool disposed;
        public event Action<bool> TextInputFocusChanged;
        public VisualElement Root{get;}
        private static bool Japanese=>SolarSystemStrings.Language==SolarLanguage.Japanese;
        private ExplorationTargetId focusedTarget;
        /// <summary>TreeView の複合ルート内で最後にフォーカスした天体行。</summary>
        internal Button FocusedTargetButton=>this.focusedTarget.IsEmpty?null:this.results.Q<Button>("catalog-target-"+this.focusedTarget.Value);
        private static string Text(string ja,string en)=>Japanese?ja:en;
        /// <summary>状態表示に確保する行数と、文字18の1行の高さ（倍率100%）。最も長い文（着陸失敗）が2行に収まる。</summary>
        internal const int StatusLines=2;internal const float StatusLineHeight=26;
        /// <summary>所有hostが検出した着陸失敗を、選択や入力を変えずに表示する。</summary>
        public void SetLandingFailure(bool failed){if(this.disposed||this.landingFailed==failed)return;this.landingFailed=failed;this.Render();}
        public bool TextInputFocused{
            get{VisualElement focused=this.Root.panel?.focusController.focusedElement as VisualElement;return focused!=null&&(focused==this.query||this.query.Contains(focused));}
        }
        public SolarCatalogView(IExplorationSession session,SolarCatalogViewState state=null){
            this.session=session??throw new ArgumentNullException(nameof(session));this.state=state??new SolarCatalogViewState();
            this.Root=new ScrollView(ScrollViewMode.Vertical){name="solar-catalog-view",horizontalScrollerVisibility=ScrollerVisibility.Hidden,verticalScrollerVisibility=ScrollerVisibility.Hidden};this.Root.style.flexDirection=FlexDirection.Column;
            this.Root.style.maxWidth=new Length(100,LengthUnit.Percent);
            var settings=Row();this.Root.Add(settings);
            this.profile=new DropdownField(ProfileChoices(),(int)session.Profile){name="catalog-profile"};this.profile.style.flexGrow=1;settings.Add(this.profile);
            this.query=new TextField{name="catalog-query",label=QueryLabel()};this.Root.Add(this.query);
            this.query.labelElement.style.minWidth=78;this.query.labelElement.style.width=78;
            this.context=new Button(()=>{if(this.session.Query.Length==0){this.state.ToggleContext();this.Render();}}){name="catalog-galactic-context",focusable=false};this.context.style.unityTextAlign=TextAnchor.MiddleLeft;this.context.style.whiteSpace=WhiteSpace.Normal;this.Root.Add(this.context);
            this.context.style.backgroundColor=new Color(.06f,.12f,.16f);this.context.style.color=SolarCatalogTheme.Accent;
            this.results=new TreeView{virtualizationMethod=CollectionVirtualizationMethod.DynamicHeight,selectionType=SelectionType.None,name="catalog-results"};
            this.results.style.minWidth=0;
            var resultsScroll=this.results.Q<ScrollView>();
            resultsScroll.verticalScrollerVisibility=ScrollerVisibility.Hidden;resultsScroll.horizontalScrollerVisibility=ScrollerVisibility.Hidden;
            this.results.AddToClassList("catalog-results");this.results.makeItem=this.MakeRow;this.results.bindItem=this.BindRow;this.results.unbindItem=(element,index)=>{var row=(VirtualRow)element.userData;row.Index=-1;};this.Root.Add(this.results);
            this.countLabel=new Label{name="catalog-count"};this.countLabel.AddToClassList("catalog-small");this.Root.Add(this.countLabel);
            // 状態表示の文字が出る・変わるたびにリストの高さが変わると、クリックした行が押した位置からずれる。
            // そのため状態表示は空でも消さず、2行分の固定の高さを常に確保する。
            this.movement=new Label{name="catalog-status"};this.movement.AddToClassList("catalog-small");this.Root.Add(this.movement);
            this.movement.style.whiteSpace=WhiteSpace.Normal;this.movement.style.overflow=Overflow.Hidden;this.movement.style.flexShrink=0;
            this.query.RegisterValueChangedCallback(evt=>session.SetQuery(evt.newValue));
            this.query.RegisterCallback<FocusInEvent>(evt=>this.TextInputFocusChanged?.Invoke(true));
            this.query.RegisterCallback<FocusOutEvent>(evt=>this.TextInputFocusChanged?.Invoke(false));
            this.profile.RegisterValueChangedCallback(evt=>session.SetProfile((ExplorationProfile)this.profile.index));
            this.Root.RegisterCallback<KeyUpEvent>(evt=>{if(evt.keyCode==KeyCode.Space){this.spaceHeld=false;}},TrickleDown.TrickleDown);
            this.Root.RegisterCallback<FocusOutEvent>(evt=>{if(evt.relatedTarget is not VisualElement next||!this.Root.Contains(next)){this.spaceHeld=false;}});
            this.Root.RegisterCallback<PointerDownEvent>(evt=>evt.StopPropagation());this.Root.RegisterCallback<PointerUpEvent>(evt=>evt.StopPropagation());this.Root.RegisterCallback<WheelEvent>(evt=>evt.StopPropagation());
            this.results.itemExpandedChanged+=change=>{
                if(this.syncingTree)return;
                var item=this.results.GetItemDataForId<(SolarCatalogHierarchy.Node node,int depth)>(change.id);
                if(this.session.Query.Length>0){this.syncingTree=true;this.results.ExpandItem(change.id);this.syncingTree=false;return;}
                if(this.state.IsCollapsed(item.node.Target.Id)==change.isExpanded)this.state.Toggle(item.node.Target.Id);
                this.RefreshVisibleRows();this.renderedRevision=this.state.Revision;
                if(!this.state.ExpandedDetail.IsEmpty&&!this.visibleRows.Exists(row=>row.node.Target.Id==this.state.ExpandedDetail))this.state.CloseDetail();
            };
            this.session.Changed+=this.Render;this.Render();
            var viewport=((ScrollView)this.Root).contentViewport;
            viewport.RegisterCallback<GeometryChangedEvent>(evt=>this.FitResults());
            this.results.RegisterCallback<GeometryChangedEvent>(evt=>this.FitResults());
            this.countLabel.RegisterCallback<GeometryChangedEvent>(evt=>this.FitResults());this.movement.RegisterCallback<GeometryChangedEvent>(evt=>this.FitResults());
            this.layoutPoll=this.Root.schedule.Execute(this.FitResults).Every(100);
            this.languagePoll=this.Root.schedule.Execute(()=>{if(!this.disposed&&this.renderedLanguage!=SolarSystemStrings.Language)this.Render();}).Every(100);
        }
        /// <summary>表示の詳しさの選択肢（ExplorationProfile の順）と検索欄の見出し。Scene View の Host は言語が変わっても View を作り直さないので、Render が言語の変化で設定し直す。</summary>
        private static List<string> ProfileChoices()=>new List<string>{Text("代表","Highlights"),Text("詳細","Detailed"),Text("全件","All")};
        private static string QueryLabel()=>Text("検索","Search");
        private static VisualElement Row(){var row=new VisualElement();row.style.flexDirection=FlexDirection.Row;row.style.flexWrap=Wrap.Wrap;row.style.flexShrink=0;return row;}
        private void FitResults(){
            if(this.disposed||this.Root is not ScrollView view)return;
            float height=view.contentViewport.layout.height,y=this.results.layout.y;
            if(!float.IsFinite(height)||!float.IsFinite(y)||height<=0)return;
            float reserved=VisibleHeight(this.countLabel)+VisibleHeight(this.movement);
            float available=Math.Max(88,height-y-reserved-16);
            if(!float.IsFinite(this.results.layout.height)||Math.Abs(this.results.layout.height-available)>.5f)this.results.style.height=available;
        }
        private static float VisibleHeight(Label label){
            if(label.style.display.value==DisplayStyle.None)return 0;
            float height=label.layout.height;return float.IsFinite(height)&&height>0?height:24;
        }
        private sealed class VirtualRow{
            public VisualElement Root;public Button Target,Detail;public Label Description;public int Index=-1;public ExplorationTargetId Id;
        }
        private VisualElement MakeRow(){
            var row=new VirtualRow{Root=new VisualElement(),Target=new Button(),Detail=new Button(),Description=new Label()};
            row.Detail.style.width=44;row.Detail.style.minWidth=44;row.Detail.style.maxWidth=44;row.Detail.style.height=44;row.Detail.style.paddingLeft=0;row.Detail.style.paddingRight=0;row.Detail.style.alignItems=Align.Center;row.Detail.style.justifyContent=Justify.Center;
            var icon=new Label("i"){pickingMode=PickingMode.Ignore,name="detail-icon"};icon.style.width=18;icon.style.height=18;icon.style.borderTopWidth=1;icon.style.borderBottomWidth=1;icon.style.borderLeftWidth=1;icon.style.borderRightWidth=1;icon.style.borderTopLeftRadius=9;icon.style.borderTopRightRadius=9;icon.style.borderBottomLeftRadius=9;icon.style.borderBottomRightRadius=9;icon.style.unityTextAlign=TextAnchor.MiddleCenter;icon.style.fontSize=14;row.Detail.Add(icon);
            void DetailBorder(bool active){var color=active?SolarCatalogTheme.Accent:new Color(.06f,.12f,.16f);row.Detail.style.borderTopColor=color;row.Detail.style.borderBottomColor=color;row.Detail.style.borderLeftColor=color;row.Detail.style.borderRightColor=color;}
            row.Detail.RegisterCallback<MouseEnterEvent>(evt=>DetailBorder(true));row.Detail.RegisterCallback<MouseLeaveEvent>(evt=>DetailBorder(row.Detail.panel?.focusController.focusedElement==row.Detail));
            row.Detail.RegisterCallback<FocusInEvent>(evt=>DetailBorder(true));row.Detail.RegisterCallback<FocusOutEvent>(evt=>DetailBorder(false));
            row.Root.userData=row;
            var header=Row();header.style.flexWrap=Wrap.NoWrap;header.Add(row.Target);header.Add(row.Detail);
            row.Root.Add(header);row.Root.Add(row.Description);
            row.Description.style.whiteSpace=WhiteSpace.Normal;row.Description.style.paddingLeft=12;row.Description.style.paddingRight=12;
            void ToggleDetail(){if(row.Index<0)return;var id=row.Id;this.state.ToggleDetail(id);this.results.RefreshItems();this.results.schedule.Execute(()=>{if(!this.disposed)this.results.Q<Button>("catalog-detail-"+id.Value)?.Focus();});}
            row.Detail.clicked+=ToggleDetail;
            // Space は押下ごとに一回だけ実行し、標準 Submit による二重実行を防ぐ。
            row.Detail.RegisterCallback<NavigationSubmitEvent>(evt=>evt.StopImmediatePropagation(),TrickleDown.TrickleDown);
            row.Detail.RegisterCallback<KeyDownEvent>(evt=>{
                if(evt.keyCode!=KeyCode.Space&&evt.keyCode!=KeyCode.Return&&evt.keyCode!=KeyCode.KeypadEnter)return;
                evt.StopImmediatePropagation();
                if(evt.keyCode==KeyCode.Space&&!this.spaceHeld&&row.Index>=0){this.spaceHeld=true;ToggleDetail();}
            },TrickleDown.TrickleDown);
            row.Detail.RegisterCallback<KeyUpEvent>(evt=>{if(evt.keyCode==KeyCode.Space){this.spaceHeld=false;evt.StopImmediatePropagation();}},TrickleDown.TrickleDown);
            row.Target.clicked+=()=>{if(row.Index>=0)this.session.ActivateTarget(row.Id);};
            row.Target.style.unityTextAlign=TextAnchor.MiddleLeft;row.Target.style.whiteSpace=WhiteSpace.Normal;row.Target.style.flexShrink=1;row.Target.style.flexGrow=1;
            this.BindTargetInput(row);return row.Root;
        }
        private void BindRow(VisualElement element,int index){
            var row=(VirtualRow)element.userData;var item=this.results.GetItemDataForIndex<(SolarCatalogHierarchy.Node node,int depth)>(index);var target=item.node.Target;row.Index=index;row.Id=target.Id;
            row.Root.style.marginLeft=0;
            row.Detail.name="catalog-detail-"+target.Id.Value;
            bool expanded=this.state.ExpandedDetail==target.Id;
            row.Detail.tooltip=expanded?Text("詳細を閉じる","Hide details"):Text("詳細を表示","Show details");
            row.Detail.style.backgroundColor=expanded?new Color(.08f,.24f,.27f):new Color(.06f,.12f,.16f);
            var icon=row.Detail.Q<Label>("detail-icon");var iconColor=expanded?SolarCatalogTheme.Accent:new Color(.8f,.88f,.91f);icon.style.color=iconColor;icon.style.borderTopColor=iconColor;icon.style.borderBottomColor=iconColor;icon.style.borderLeftColor=iconColor;icon.style.borderRightColor=iconColor;
            row.Description.name="catalog-description-"+target.Id.Value;
            row.Description.style.display=expanded?DisplayStyle.Flex:DisplayStyle.None;
            row.Description.text=expanded?this.Describe(target):string.Empty;
            row.Target.name="catalog-target-"+target.Id.Value;row.Target.text=DisplayName(target);
            row.Target.style.backgroundColor=this.session.Current?.Id==target.Id?SolarCatalogTheme.Selected:new Color(.06f,.12f,.16f);
            row.Target.style.borderTopColor=Color.clear;row.Target.style.borderBottomColor=Color.clear;
            SolarCatalogTheme.ApplyRow(row.Root,this.state.UiPercent);
        }
        private void BindTargetInput(VirtualRow row){
            Button button=row.Target;
            // 通常の Button の Enter/Submit は使わず、Space の押下一回だけを確定操作にする。
            button.RegisterCallback<NavigationSubmitEvent>(evt=>evt.StopImmediatePropagation(),TrickleDown.TrickleDown);
            button.RegisterCallback<KeyDownEvent>(evt=>{
                if(evt.keyCode!=KeyCode.Space&&evt.keyCode!=KeyCode.Return&&evt.keyCode!=KeyCode.KeypadEnter){return;}
                evt.StopImmediatePropagation();
                if(evt.keyCode==KeyCode.Space&&!this.spaceHeld&&row.Index>=0){this.spaceHeld=true;this.session.ActivateTarget(row.Id);}
            },TrickleDown.TrickleDown);
            button.RegisterCallback<KeyUpEvent>(evt=>{if(evt.keyCode==KeyCode.Space){this.spaceHeld=false;evt.StopImmediatePropagation();}},TrickleDown.TrickleDown);
            button.RegisterCallback<FocusOutEvent>(evt=>{button.style.borderTopColor=Color.clear;button.style.borderBottomColor=Color.clear;});
            button.RegisterCallback<FocusInEvent>(evt=>{if(row.Index>=0)this.focusedTarget=row.Id;button.style.borderTopColor=SolarCatalogTheme.Accent;button.style.borderBottomColor=SolarCatalogTheme.Accent;});
            button.RegisterCallback<NavigationMoveEvent>(evt=>{
                int index=row.Index;if(index<0)return;
                var direction=evt.direction;int next=index;
                if(direction==NavigationMoveEvent.Direction.Left||direction==NavigationMoveEvent.Direction.Right){
                    evt.StopImmediatePropagation();int id=this.results.GetIdForIndex(index);
                    var item=this.results.GetItemDataForIndex<(SolarCatalogHierarchy.Node node,int depth)>(index);
                    bool expanded=this.results.IsExpanded(id);
                    if(direction==NavigationMoveEvent.Direction.Left){
                        if(expanded&&item.node.Children.Count>0&&this.session.Query.Length==0)this.results.CollapseItem(id);
                        else for(int i=index-1;i>=0;i--)if(this.visibleRows[i].depth<item.depth){next=i;break;}
                    }else if(item.node.Children.Count>0){if(!expanded)this.results.ExpandItem(id);else next=Math.Min(index+1,this.visibleRows.Count-1);}
                }else{
                    int step=direction==NavigationMoveEvent.Direction.Up?-1:direction==NavigationMoveEvent.Direction.Down?1:0;
                    if(step==0)return;evt.StopImmediatePropagation();next=Math.Clamp(index+step,0,this.visibleRows.Count-1);
                }
                var targetId=this.visibleRows[next].node.Target.Id;this.results.ScrollToItem(next);
                this.results.schedule.Execute(()=>{if(!this.disposed)this.results.Q<Button>("catalog-target-"+targetId.Value)?.Focus();});
            },TrickleDown.TrickleDown);
        }
        /// <summary>TreeView が管理する表示順を、行フォーカスの移動に使用する。</summary>
        private void RefreshVisibleRows(){
            this.visibleRows.Clear();
            for(int i=0;i<this.results.itemsSource.Count;i++)this.visibleRows.Add(this.results.GetItemDataForIndex<(SolarCatalogHierarchy.Node node,int depth)>(i));
        }
        private static string DisplayName(ExplorationTarget target)=>target.LegacyBody>=0&&target.LegacyBody<SolarBodies.Count?SolarSystemStrings.BodyName((SolarBody)target.LegacyBody):target.Name;
        private static string Kind(ExplorationTarget target){
            switch(target.Kind){case ExplorationTargetKind.Star:return Text("恒星","Star");case ExplorationTargetKind.RockyPlanet:return Text("岩石惑星","Rocky planet");case ExplorationTargetKind.GiantPlanet:return Text("巨大惑星","Giant planet");case ExplorationTargetKind.Satellite:return Text("衛星","Moon");case ExplorationTargetKind.DwarfPlanet:return Text("準惑星","Dwarf planet");default:return Text("小天体","Small body");}
        }
        private void Render(){
            if(this.disposed){return;}
            bool languageChanged=this.renderedLanguage!=SolarSystemStrings.Language;this.renderedLanguage=SolarSystemStrings.Language;
            // 選んでいる番号は session.Profile が正本なので、選択肢を替えても直後の SetValueWithoutNotify で同じ番号へ戻る。
            if(languageChanged){this.profile.choices=ProfileChoices();this.query.label=QueryLabel();}
            this.query.SetValueWithoutNotify(this.session.Query);this.profile.SetValueWithoutNotify(this.profile.choices[(int)this.session.Profile]);
            bool searching=this.session.Query.Length>0;
            bool matchesChanged=!ReferenceEquals(this.renderedMatches,this.session.Matches);
            bool rowsChanged=matchesChanged||this.renderedRevision!=this.state.Revision;
            if(rowsChanged){
                this.renderedMatches=this.session.Matches;this.renderedRevision=this.state.Revision;this.visibleRows.Clear();
                this.syncingTree=true;
                try{
                    var roots=new List<TreeViewItemData<(SolarCatalogHierarchy.Node node,int depth)>>();
                    TreeViewItemData<(SolarCatalogHierarchy.Node node,int depth)> Build(SolarCatalogHierarchy.Node node,int depth){
                        if(!this.treeIds.TryGetValue(node.Target.Id,out int id)){id=this.treeIds.Count+1;this.treeIds.Add(node.Target.Id,id);}
                        var children=new List<TreeViewItemData<(SolarCatalogHierarchy.Node node,int depth)>>();
                        foreach(var child in node.Children)children.Add(Build(child,depth+1));
                        return new TreeViewItemData<(SolarCatalogHierarchy.Node node,int depth)>(id,(node,depth),children);
                    }
                    if(this.session.Matches.Count>0&&(searching||!this.state.ContextCollapsed))roots.Add(Build(SolarCatalogHierarchy.Build(this.session,SolarExplorationCatalog.IdOf(SolarBody.Sun),this.session.Matches),0));
                    this.results.SetRootItems(roots);this.results.ExpandAll();
                    void Restore(TreeViewItemData<(SolarCatalogHierarchy.Node node,int depth)> item){
                        foreach(var child in item.children)Restore(child);
                        if(!searching&&this.state.IsCollapsed(item.data.node.Target.Id))this.results.CollapseItem(item.id,false,false);
                    }
                    foreach(var root in roots)Restore(root);
                    this.results.RefreshItems();this.RefreshVisibleRows();
                }finally{this.syncingTree=false;}
                if(!this.state.ExpandedDetail.IsEmpty&&!this.visibleRows.Exists(row=>row.node.Target.Id==this.state.ExpandedDetail))this.state.CloseDetail();
            }
            this.context.text=(searching||!this.state.ContextCollapsed?"▼ ":"▶ ")+Text("銀河系中心のブラックホール","Galactic Centre Black Hole");
            this.countLabel.text=this.session.Matches.Count==0?Text("見つかりませんでした","No matching targets"):string.Format(CultureInfo.InvariantCulture,Text("{0} 件","{0} targets"),this.session.Matches.Count);
            this.countLabel.style.display=searching||this.session.Matches.Count==0?DisplayStyle.Flex:DisplayStyle.None;
            if(rowsChanged||languageChanged||this.renderedPercent!=this.state.UiPercent){this.renderedPercent=this.state.UiPercent;this.results.RefreshItems();if(matchesChanged&&this.visibleRows.Count>0)this.results.ScrollToItem(0);}
            else this.results.Query<Button>().ForEach(button=>{if(button.name!=null&&button.name.StartsWith("catalog-target-",StringComparison.Ordinal)){var row=button.parent?.parent?.userData as VirtualRow;if(row!=null)button.style.backgroundColor=this.session.Current?.Id==row.Id?SolarCatalogTheme.Selected:new Color(.06f,.12f,.16f);}});
            this.results.Query<VisualElement>().ForEach(element=>{if(element.userData is VirtualRow row&&row.Index>=0&&row.Id==this.state.ExpandedDetail&&this.session.TryGetTarget(row.Id,out var target))row.Description.text=this.Describe(target);});
            this.movement.text=this.session.Moving?Text("移動中","Moving"):string.Empty;
            if(this.landingFailed){this.movement.text=Text("着陸できませんでした（地表の接触を確認できません）","Landing failed: surface contact unavailable");}
            else if(this.session.NavigationNotice!=null){this.movement.text=Text("移動できません（データや操作環境を確認してください）","Navigation unavailable: check data and host");}
            else if(this.session.LastActivationAction==ExplorationAction.Approach){this.movement.text+=Text(" 安全な近景（着陸ではありません）"," Safe close view (no landing)");}
            SolarCatalogTheme.Apply(this.Root,this.state.UiPercent);
            float statusHeight=StatusLines*StatusLineHeight*this.state.UiPercent/100f;
            this.movement.style.height=statusHeight;this.movement.style.minHeight=statusHeight;this.movement.style.maxHeight=statusHeight;
        }
        private string Describe(ExplorationTarget current){
            string description=DisplayName(current)+"\n"+Kind(current)+"\n"+(current.EstimatedRadius?Text("推定半径 ","Estimated radius "):Text("半径 ","Radius "))+current.RadiusMeters.ToString("G6",CultureInfo.InvariantCulture)+" m";
            if(current.LegacyBody>=0&&current.SurfaceEvidence==SurfaceEvidence.ImageEstimated)description+="\n"+Text("地形: 画像からの推定（実測・校正済みではありません）","Terrain: image estimate (not measured or calibrated)");
            if(current.LegacyBody>=0&&current.SurfaceEvidence==SurfaceEvidence.Procedural)description+="\n"+Text("地形: 手続きによる推定（実測ではありません）","Terrain: procedural estimate (not measured)");
            if(current.SurfaceEvidence==SurfaceEvidence.MeasuredHeight)description+="\n"+Text("地形: 観測に基づく標高データ","Terrain: measured elevation data");
            if(current.SurfaceEvidence==SurfaceEvidence.MeasuredShape)description+="\n"+Text("形状: 観測に基づく形状データ","Shape: measured shape data");
            if(current.SurfaceEvidence==SurfaceEvidence.None)description+="\n"+Text("地形データ: なし","Terrain data: none");
            if(current.MinorRow>=0){if(current.SurfaceEvidence==SurfaceEvidence.Procedural)description+="\n"+Text("形状: 手続きによる推定","Shape: procedural estimate");description+="\n"+Text("地表への降下・着陸は未対応です。","Surface descent and landing are unavailable.");}
            else if(this.CanLandTarget!=null)description+="\n"+(this.CanLandTarget(current)?Text("地表への降下・着陸: 利用可能","Surface descent and landing: available"):Text("地表への降下・着陸: 利用不可","Surface descent and landing: unavailable"));
            else description+="\n"+Text("地表への降下・着陸: 判定できません","Surface descent and landing: availability unknown");
            return description;
        }
        public void Dispose(){if(this.disposed){return;}this.disposed=true;this.languagePoll?.Pause();this.languagePoll=null;this.session.Changed-=this.Render;this.TextInputFocusChanged=null;this.layoutPoll?.Pause();this.Root.RemoveFromHierarchy();}
    }
}
