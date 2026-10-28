using System;
using System.Collections.Generic;
using System.Globalization;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Exploration.Ui{
    /// <summary>各hostが個別に持つ表示倍率。共有PanelSettingsやSceneへ保存しない。</summary>
    public sealed class SolarCatalogViewState{
        public int UiPercent{get;private set;}=100;
        private readonly HashSet<ExplorationTargetId> collapsed=new HashSet<ExplorationTargetId>();
        public int Revision{get;private set;}
        public bool ContextCollapsed{get;private set;}
        public bool IsCollapsed(ExplorationTargetId id)=>this.collapsed.Contains(id);
        public void Toggle(ExplorationTargetId id){if(!this.collapsed.Remove(id))this.collapsed.Add(id);this.Revision++;}
        public void ToggleContext(){this.ContextCollapsed=!this.ContextCollapsed;this.Revision++;}
        public void SetPercent(int percent){if(percent!=100&&percent!=125&&percent!=150){throw new ArgumentOutOfRangeException(nameof(percent));}this.UiPercent=percent;}
    }

    /// <summary>文字を縮小しない共通テーマ。寸法は20/18/28、操作高さ44を倍率へ反映する。</summary>
    public static class SolarCatalogTheme{
        public static readonly Color Accent=new Color(.4f,.88f,.86f),Selected=new Color(.12f,.38f,.42f),Background=new Color(.015f,.025f,.04f,.96f);
        public static void ApplyRow(VisualElement row,int percent){float scale=percent/100f;row.style.fontSize=20*scale;row.Query<Button>().ForEach(button=>{button.style.minHeight=44*scale;button.style.minWidth=44*scale;button.style.paddingLeft=10*scale;button.style.paddingRight=10*scale;});}
        public static void Apply(VisualElement root,int percent){
            float scale=percent/100f;
            root.style.color=new Color(.91f,.95f,.98f);root.style.backgroundColor=Background;
            root.style.paddingLeft=12*scale;root.style.paddingRight=12*scale;root.style.paddingTop=12*scale;root.style.paddingBottom=12*scale;
            root.style.width=380*scale;root.style.maxWidth=new Length(100,LengthUnit.Percent);root.style.minWidth=0;
            root.style.unityFontDefinition=SolarSystemFonts.DefinitionFor(SolarSystemStrings.Language);
            root.Query<TextField>().ForEach(field=>{
                VisualElement input=field.Q(className:"unity-base-text-field__input");
                if(input!=null){input.style.backgroundColor=new Color(.06f,.12f,.16f);input.style.color=new Color(.91f,.95f,.98f);}
            });
            root.Query<VisualElement>().ForEach(element=>{
                element.style.fontSize=(element.ClassListContains("catalog-heading")?28:element.ClassListContains("catalog-small")?18:20)*scale;
                if(element is Button||element is TextField||element is DropdownField){element.style.minHeight=44*scale;element.style.flexShrink=0;}
                if(element is Button){element.style.minWidth=44*scale;element.style.paddingLeft=10*scale;element.style.paddingRight=10*scale;}
                if(element.ClassListContains("catalog-results")){element.style.height=220*scale;element.style.minHeight=88*scale;element.style.flexGrow=0;element.style.flexShrink=0;}
            });
        }
    }

    /// <summary>Runtime/編集Game/SceneView共通のUI Toolkit View。Sceneやカメラを持たず、明示commandだけをsessionへ渡す。</summary>
    public sealed class SolarCatalogView:IDisposable{
        private readonly IExplorationSession session;
        private readonly SolarCatalogViewState state;
        private readonly TextField query;
        private readonly DropdownField profile,scale;
        private readonly ListView results;
        private readonly Button context;
        private readonly Label countLabel,name,details,movement;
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
        private static string Text(string ja,string en)=>Japanese?ja:en;
        /// <summary>所有hostが検出した着陸失敗を、選択や入力を変えずに表示する。</summary>
        public void SetLandingFailure(bool failed){if(this.disposed||this.landingFailed==failed)return;this.landingFailed=failed;this.Render();}
        public bool TextInputFocused{
            get{VisualElement focused=this.Root.panel?.focusController.focusedElement as VisualElement;return focused!=null&&(focused==this.query||this.query.Contains(focused));}
        }
        public SolarCatalogView(IExplorationSession session,SolarCatalogViewState state=null){
            this.session=session??throw new ArgumentNullException(nameof(session));this.state=state??new SolarCatalogViewState();
            this.Root=new ScrollView(ScrollViewMode.Vertical){name="solar-catalog-view"};this.Root.style.flexDirection=FlexDirection.Column;
            var heading=new Label(Text("太陽系を探す","Explore the Solar System"));heading.AddToClassList("catalog-heading");this.Root.Add(heading);
            var settings=Row();this.Root.Add(settings);
            this.profile=new DropdownField(new List<string>{Text("代表","Highlights"),Text("詳細","Detailed"),Text("全件","All")},(int)session.Profile){name="catalog-profile"};this.profile.style.flexGrow=1;settings.Add(this.profile);
            this.scale=new DropdownField(new List<string>{"100%","125%","150%"},this.state.UiPercent==100?0:this.state.UiPercent==125?1:2){name="catalog-scale"};settings.Add(this.scale);
            this.query=new TextField{name="catalog-query",label=Text("検索","Search")};this.Root.Add(this.query);
            this.context=new Button(()=>{if(this.session.Query.Length==0){this.state.ToggleContext();this.Render();}}){name="catalog-galactic-context",focusable=false};this.context.style.unityTextAlign=TextAnchor.MiddleLeft;this.context.style.whiteSpace=WhiteSpace.Normal;this.Root.Add(this.context);
            this.results=new ListView{itemsSource=this.visibleRows,virtualizationMethod=CollectionVirtualizationMethod.DynamicHeight,selectionType=SelectionType.None,name="catalog-results"};
            this.results.AddToClassList("catalog-results");this.results.makeItem=this.MakeRow;this.results.bindItem=this.BindRow;this.results.unbindItem=(element,index)=>{var row=(VirtualRow)element.userData;row.Index=-1;};this.Root.Add(this.results);
            this.countLabel=new Label();this.countLabel.AddToClassList("catalog-small");this.Root.Add(this.countLabel);
            var info=new ScrollView(ScrollViewMode.Vertical);info.style.maxHeight=190;info.style.flexShrink=1;this.Root.Add(info);
            this.name=new Label(Text("対象を選んでください","Select a target"));this.name.AddToClassList("catalog-heading");info.Add(this.name);
            this.details=new Label();this.details.AddToClassList("catalog-small");this.details.style.whiteSpace=WhiteSpace.Normal;info.Add(this.details);
            this.movement=new Label();this.movement.AddToClassList("catalog-small");this.Root.Add(this.movement);
            this.query.RegisterValueChangedCallback(evt=>session.SetQuery(evt.newValue));
            this.query.RegisterCallback<FocusInEvent>(evt=>this.TextInputFocusChanged?.Invoke(true));
            this.query.RegisterCallback<FocusOutEvent>(evt=>this.TextInputFocusChanged?.Invoke(false));
            this.profile.RegisterValueChangedCallback(evt=>session.SetProfile((ExplorationProfile)this.profile.index));
            this.scale.RegisterValueChangedCallback(evt=>{this.state.SetPercent(this.scale.index==0?100:this.scale.index==1?125:150);this.Render();});
            this.Root.RegisterCallback<KeyUpEvent>(evt=>{if(evt.keyCode==KeyCode.Space){this.spaceHeld=false;}},TrickleDown.TrickleDown);
            this.Root.RegisterCallback<FocusOutEvent>(evt=>{if(evt.relatedTarget is not VisualElement next||!this.Root.Contains(next)){this.spaceHeld=false;}});
            this.Root.RegisterCallback<PointerDownEvent>(evt=>evt.StopPropagation());this.Root.RegisterCallback<PointerUpEvent>(evt=>evt.StopPropagation());this.Root.RegisterCallback<WheelEvent>(evt=>evt.StopPropagation());
            this.session.Changed+=this.Render;this.Render();
            this.languagePoll=this.Root.schedule.Execute(()=>{if(!this.disposed&&this.renderedLanguage!=SolarSystemStrings.Language)this.Render();}).Every(100);
        }
        private static VisualElement Row(){var row=new VisualElement();row.style.flexDirection=FlexDirection.Row;row.style.flexWrap=Wrap.Wrap;row.style.flexShrink=0;return row;}
        private sealed class VirtualRow{
            public VisualElement Root;public Button Toggle,Target;public int Index=-1;public ExplorationTargetId Id;
        }
        private VisualElement MakeRow(){
            var row=new VirtualRow{Root=Row(),Toggle=new Button(),Target=new Button()};
            row.Root.userData=row;row.Root.style.flexWrap=Wrap.NoWrap;row.Root.Add(row.Toggle);row.Root.Add(row.Target);
            row.Toggle.focusable=false;row.Toggle.clicked+=()=>{if(row.Index>=0&&this.session.Query.Length==0){this.state.Toggle(row.Id);this.Render();}};
            row.Target.clicked+=()=>{if(row.Index>=0)this.session.ActivateTarget(row.Id);};
            row.Target.style.unityTextAlign=TextAnchor.MiddleLeft;row.Target.style.whiteSpace=WhiteSpace.Normal;row.Target.style.flexShrink=1;row.Target.style.flexGrow=1;
            this.BindTargetInput(row);return row.Root;
        }
        private void BindRow(VisualElement element,int index){
            var row=(VirtualRow)element.userData;var item=this.visibleRows[index];var target=item.node.Target;row.Index=index;row.Id=target.Id;
            float scale=this.state.UiPercent/100f;row.Root.style.marginLeft=Math.Min(item.depth+1,12)*16*scale;
            row.Toggle.name="catalog-expand-"+target.Id.Value;row.Toggle.style.width=44*scale;row.Toggle.style.minWidth=44*scale;row.Toggle.style.maxWidth=44*scale;row.Toggle.style.flexShrink=0;
            row.Toggle.style.visibility=item.node.Children.Count>0?Visibility.Visible:Visibility.Hidden;
            row.Toggle.text=this.session.Query.Length>0||!this.state.IsCollapsed(target.Id)?"▼":"▶";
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
            button.RegisterCallback<FocusInEvent>(evt=>{button.style.borderTopColor=SolarCatalogTheme.Accent;button.style.borderBottomColor=SolarCatalogTheme.Accent;});
            button.RegisterCallback<NavigationMoveEvent>(evt=>{
                int step=evt.direction==NavigationMoveEvent.Direction.Up||evt.direction==NavigationMoveEvent.Direction.Left?-1:
                    evt.direction==NavigationMoveEvent.Direction.Down||evt.direction==NavigationMoveEvent.Direction.Right?1:0;
                if(step==0){return;}evt.StopImmediatePropagation();
                if(this.visibleRows.Count==0)return;int index=row.Index,next=Math.Clamp(index+step,0,this.visibleRows.Count-1);
                if(index>=0&&next!=index){var id=this.visibleRows[next].node.Target.Id;this.results.ScrollToItem(next);this.results.schedule.Execute(()=>{if(this.disposed)return;var target=this.results.Q<Button>("catalog-target-"+id.Value);target?.Focus();});}
            },TrickleDown.TrickleDown);
        }
        private static string DisplayName(ExplorationTarget target)=>target.LegacyBody>=0&&target.LegacyBody<SolarBodies.Count?SolarSystemStrings.BodyName((SolarBody)target.LegacyBody):target.Name;
        private static string Kind(ExplorationTarget target){
            switch(target.Kind){case ExplorationTargetKind.Star:return Text("恒星","Star");case ExplorationTargetKind.RockyPlanet:return Text("岩石惑星","Rocky planet");case ExplorationTargetKind.GiantPlanet:return Text("巨大惑星","Giant planet");case ExplorationTargetKind.Satellite:return Text("衛星","Moon");case ExplorationTargetKind.DwarfPlanet:return Text("準惑星","Dwarf planet");default:return Text("小天体","Small body");}
        }
        private void Render(){
            if(this.disposed){return;}
            bool languageChanged=this.renderedLanguage!=SolarSystemStrings.Language;this.renderedLanguage=SolarSystemStrings.Language;
            this.query.SetValueWithoutNotify(this.session.Query);this.profile.SetValueWithoutNotify(this.profile.choices[(int)this.session.Profile]);
            bool searching=this.session.Query.Length>0;
            bool matchesChanged=!ReferenceEquals(this.renderedMatches,this.session.Matches);
            bool rowsChanged=matchesChanged||this.renderedRevision!=this.state.Revision;
            if(rowsChanged){
                this.renderedMatches=this.session.Matches;this.renderedRevision=this.state.Revision;this.visibleRows.Clear();
                void Append(SolarCatalogHierarchy.Node node,int depth){this.visibleRows.Add((node,depth));if(searching||!this.state.IsCollapsed(node.Target.Id)){foreach(var child in node.Children)Append(child,depth+1);}}
                if(this.session.Matches.Count>0&&(searching||!this.state.ContextCollapsed))Append(SolarCatalogHierarchy.Build(this.session,SolarExplorationCatalog.IdOf(SolarBody.Sun),this.session.Matches),0);
            }
            this.context.text=(searching||!this.state.ContextCollapsed?"▼ ":"▶ ")+Text("銀河系中心のブラックホール","Galactic Centre Black Hole");
            this.countLabel.text=this.session.Matches.Count==0?Text("見つかりませんでした","No matching targets"):string.Format(CultureInfo.InvariantCulture,Text("{0} 件","{0} targets"),this.session.Matches.Count);
            if(rowsChanged||languageChanged||this.renderedPercent!=this.state.UiPercent){this.renderedPercent=this.state.UiPercent;this.results.RefreshItems();if(matchesChanged&&this.visibleRows.Count>0)this.results.ScrollToItem(0);}
            else this.results.Query<Button>().ForEach(button=>{if(button.name!=null&&button.name.StartsWith("catalog-target-",StringComparison.Ordinal)){var row=button.parent?.userData as VirtualRow;if(row!=null)button.style.backgroundColor=this.session.Current?.Id==row.Id?SolarCatalogTheme.Selected:new Color(.06f,.12f,.16f);}});
            ExplorationTarget current=this.session.Current;
            this.name.text=current==null?Text("対象を選んでください","Select a target"):DisplayName(current);
            this.details.text=current==null?string.Empty:Kind(current)+"\n"+(current.EstimatedRadius?Text("推定半径 ","Estimated radius "):Text("半径 ","Radius "))+current.RadiusMeters.ToString("G6",CultureInfo.InvariantCulture)+" m";
            if(current!=null&&current.LegacyBody>=0&&current.SurfaceEvidence==SurfaceEvidence.ImageEstimated)this.details.text+="\n"+Text("地形: 画像からの推定（実測・校正済みではありません）","Terrain: image estimate (not measured or calibrated)");
            if(current!=null&&current.LegacyBody>=0&&current.SurfaceEvidence==SurfaceEvidence.Procedural)this.details.text+="\n"+Text("地形: 手続きによる推定（実測ではありません）","Terrain: procedural estimate (not measured)");
            if(current!=null&&current.MinorRow>=0){if(current.SurfaceEvidence==SurfaceEvidence.Procedural)this.details.text+="\n"+Text("形状: 手続きによる推定","Shape: procedural estimate");this.details.text+="\n"+Text("地表への降下・着陸は未対応です。","Surface descent and landing are unavailable.");}
            this.movement.text=this.session.Moving?Text("移動中","Moving"):string.Empty;
            if(this.landingFailed){this.movement.text=Text("着陸できませんでした（地表の接触を確認できません）","Landing failed: surface contact unavailable");}
            else if(this.session.NavigationNotice!=null){this.movement.text=Text("移動できません（データや操作環境を確認してください）","Navigation unavailable: check data and host");}
            else if(this.session.LastActivationAction==ExplorationAction.Approach){this.movement.text+=Text(" 安全な近景（着陸ではありません）"," Safe close view (no landing)");}
            SolarCatalogTheme.Apply(this.Root,this.state.UiPercent);
        }
        public void Dispose(){if(this.disposed){return;}this.disposed=true;this.languagePoll?.Pause();this.languagePoll=null;this.session.Changed-=this.Render;this.TextInputFocusChanged=null;this.Root.RemoveFromHierarchy();}
    }
}
