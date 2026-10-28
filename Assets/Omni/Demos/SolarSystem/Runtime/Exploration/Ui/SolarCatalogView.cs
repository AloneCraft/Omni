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
        public bool ContextCollapsed{get;private set;}
        public bool IsCollapsed(ExplorationTargetId id)=>this.collapsed.Contains(id);
        public void Toggle(ExplorationTargetId id){if(!this.collapsed.Remove(id))this.collapsed.Add(id);}
        public void ToggleContext(){this.ContextCollapsed=!this.ContextCollapsed;}
        public void SetPercent(int percent){if(percent!=100&&percent!=125&&percent!=150){throw new ArgumentOutOfRangeException(nameof(percent));}this.UiPercent=percent;}
    }

    /// <summary>文字を縮小しない共通テーマ。寸法は20/18/28、操作高さ44を倍率へ反映する。</summary>
    public static class SolarCatalogTheme{
        public static readonly Color Accent=new Color(.4f,.88f,.86f),Selected=new Color(.12f,.38f,.42f),Background=new Color(.015f,.025f,.04f,.96f);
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
        private readonly VisualElement rows;
        private readonly ScrollView results;
        private readonly Label pageLabel,name,details,movement;
        private readonly Dictionary<ExplorationTargetId,Button> targetButtons=new Dictionary<ExplorationTargetId,Button>();
        private readonly List<ExplorationTargetId> rowIds=new List<ExplorationTargetId>();
        private bool spaceHeld,landingFailed;
        private string treeSignature="";
        private SolarLanguage renderedLanguage;
        private IVisualElementScheduledItem languagePoll;
        private readonly Button previous,next;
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
            this.results=new ScrollView(ScrollViewMode.Vertical);this.results.AddToClassList("catalog-results");this.Root.Add(this.results);
            this.rows=new VisualElement();this.results.Add(this.rows);
            var pages=Row();this.Root.Add(pages);
            this.previous=new Button(()=>session.SetPage(Math.Max(0,session.Page.Offset-session.Page.PageSize))){text=Text("前の一覧","Previous"),name="catalog-page-back"};pages.Add(this.previous);
            this.next=new Button(()=>session.SetPage(session.Page.Offset+session.Page.PageSize)){text=Text("次の一覧","Next"),name="catalog-page-next"};pages.Add(this.next);
            this.pageLabel=new Label();this.pageLabel.AddToClassList("catalog-small");this.Root.Add(this.pageLabel);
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
        private void BindTargetInput(Button button,ExplorationTargetId id){
            // 通常の Button の Enter/Submit は使わず、Space の押下一回だけを確定操作にする。
            button.RegisterCallback<NavigationSubmitEvent>(evt=>evt.StopImmediatePropagation(),TrickleDown.TrickleDown);
            button.RegisterCallback<KeyDownEvent>(evt=>{
                if(evt.keyCode!=KeyCode.Space&&evt.keyCode!=KeyCode.Return&&evt.keyCode!=KeyCode.KeypadEnter){return;}
                evt.StopImmediatePropagation();
                if(evt.keyCode==KeyCode.Space&&!this.spaceHeld){this.spaceHeld=true;this.session.ActivateTarget(id);}
            },TrickleDown.TrickleDown);
            button.RegisterCallback<KeyUpEvent>(evt=>{if(evt.keyCode==KeyCode.Space){this.spaceHeld=false;evt.StopImmediatePropagation();}},TrickleDown.TrickleDown);
            button.RegisterCallback<FocusOutEvent>(evt=>{button.style.borderTopColor=Color.clear;button.style.borderBottomColor=Color.clear;});
            button.RegisterCallback<FocusInEvent>(evt=>{button.style.borderTopColor=SolarCatalogTheme.Accent;button.style.borderBottomColor=SolarCatalogTheme.Accent;});
            button.RegisterCallback<NavigationMoveEvent>(evt=>{
                int step=evt.direction==NavigationMoveEvent.Direction.Up||evt.direction==NavigationMoveEvent.Direction.Left?-1:
                    evt.direction==NavigationMoveEvent.Direction.Down||evt.direction==NavigationMoveEvent.Direction.Right?1:0;
                if(step==0){return;}evt.StopImmediatePropagation();
                int index=this.rowIds.IndexOf(id),next=Math.Clamp(index+step,0,this.rowIds.Count-1);
                if(index>=0&&next!=index){Button target=this.targetButtons[this.rowIds[next]];target.Focus();this.results.ScrollTo(target);}
            },TrickleDown.TrickleDown);
        }
        private static string DisplayName(ExplorationTarget target)=>target.LegacyBody>=0&&target.LegacyBody<SolarBodies.Count?SolarSystemStrings.BodyName((SolarBody)target.LegacyBody):target.Name;
        private static string Kind(ExplorationTarget target){
            switch(target.Kind){case ExplorationTargetKind.Star:return Text("恒星","Star");case ExplorationTargetKind.RockyPlanet:return Text("岩石惑星","Rocky planet");case ExplorationTargetKind.GiantPlanet:return Text("巨大惑星","Giant planet");case ExplorationTargetKind.Satellite:return Text("衛星","Moon");case ExplorationTargetKind.DwarfPlanet:return Text("準惑星","Dwarf planet");default:return Text("小天体","Small body");}
        }
        private void Render(){
            if(this.disposed){return;}
            this.renderedLanguage=SolarSystemStrings.Language;
            this.query.SetValueWithoutNotify(this.session.Query);this.profile.SetValueWithoutNotify(this.profile.choices[(int)this.session.Profile]);
            bool searching=this.session.Query.Length>0;
            var flat=new List<(SolarCatalogHierarchy.Node node,int depth)>();
            void Append(SolarCatalogHierarchy.Node node,int depth){flat.Add((node,depth));if(searching||!this.state.IsCollapsed(node.Target.Id)){foreach(var child in node.Children)Append(child,depth+1);}}
            if(this.session.Page.Items.Count>0&&(searching||!this.state.ContextCollapsed))Append(SolarCatalogHierarchy.Build(this.session,SolarExplorationCatalog.IdOf(SolarBody.Sun)),0);
            var signature=new System.Text.StringBuilder().Append(searching).Append('|').Append(this.state.ContextCollapsed).Append('|').Append(SolarSystemStrings.Language).Append('|').Append(this.state.UiPercent);
            foreach(var item in flat)signature.Append('|').Append(item.node.Target.Id.Value).Append(':').Append(item.depth).Append(':').Append(item.node.Children.Count).Append(':').Append(this.state.IsCollapsed(item.node.Target.Id));
            string key=signature.ToString();
            if(this.treeSignature!=key){
                string focusedName=(this.Root.panel?.focusController.focusedElement as VisualElement)?.name;
                this.treeSignature=key;this.rows.Clear();this.rowIds.Clear();this.targetButtons.Clear();
                var header=new Button(()=>{if(!searching){this.state.ToggleContext();this.Render();}}){name="catalog-galactic-context",focusable=false,text=(searching||!this.state.ContextCollapsed?"▾ ":"▸ ")+Text("銀河系中心のブラックホール","Galactic Centre Black Hole")};
                header.style.unityTextAlign=TextAnchor.MiddleLeft;header.style.whiteSpace=WhiteSpace.Normal;this.rows.Add(header);
                foreach(var item in flat){
                    var target=item.node.Target;var row=Row();row.style.marginLeft=Math.Min(item.depth+1,12)*16;row.style.flexWrap=Wrap.NoWrap;
                    if(item.node.Children.Count>0){
                        var toggle=new Button(()=>{if(!searching){this.state.Toggle(target.Id);this.Render();}}){name="catalog-expand-"+target.Id.Value,focusable=false,text=searching||!this.state.IsCollapsed(target.Id)?"▾":"▸"};toggle.style.width=44*this.state.UiPercent/100f;toggle.style.maxWidth=44*this.state.UiPercent/100f;toggle.style.flexShrink=0;row.Add(toggle);
                    }else{var slot=new VisualElement{name="catalog-expand-placeholder",pickingMode=PickingMode.Ignore,focusable=false};slot.style.width=44*this.state.UiPercent/100f;slot.style.minWidth=44*this.state.UiPercent/100f;slot.style.maxWidth=44*this.state.UiPercent/100f;slot.style.flexShrink=0;row.Add(slot);}
                    var button=new Button(()=>this.session.ActivateTarget(target.Id)){text=DisplayName(target),name="catalog-target-"+target.Id.Value};
                    button.style.unityTextAlign=TextAnchor.MiddleLeft;button.style.whiteSpace=WhiteSpace.Normal;button.style.flexShrink=1;button.style.flexGrow=1;
                    this.BindTargetInput(button,target.Id);this.rowIds.Add(target.Id);this.targetButtons.Add(target.Id,button);row.Add(button);this.rows.Add(row);
                }
                if(!string.IsNullOrEmpty(focusedName)&&focusedName.StartsWith("catalog-target-",StringComparison.Ordinal)){
                    var restore=this.rows.Q<Button>(focusedName);if(restore!=null){restore.Focus();this.results.ScrollTo(restore);}
                }
            }
            foreach(var entry in this.targetButtons){entry.Value.style.backgroundColor=this.session.Current?.Id==entry.Key?SolarCatalogTheme.Selected:new Color(.06f,.12f,.16f);}
            ExplorationPage page=this.session.Page;
            this.pageLabel.text=page.TotalMatches==0?Text("見つかりませんでした","No matching targets"):string.Format(CultureInfo.InvariantCulture,Text("{0}〜{1} / {2} 件","{0}–{1} / {2} targets"),page.Offset+1,page.Offset+page.Items.Count,page.TotalMatches);
            this.previous.SetEnabled(page.Offset>0);this.next.SetEnabled(page.Offset+page.Items.Count<page.TotalMatches);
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
