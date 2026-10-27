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
        private readonly Label pageLabel,name,details,movement;
        private readonly Dictionary<ExplorationTargetId,Button> targetButtons=new Dictionary<ExplorationTargetId,Button>();
        private readonly List<ExplorationTargetId> rowIds=new List<ExplorationTargetId>();
        private bool spaceHeld;
        private readonly Button previous,next;
        private bool disposed;
        public event Action<bool> TextInputFocusChanged;
        public VisualElement Root{get;}
        private static bool Japanese=>SolarSystemStrings.Language==SolarLanguage.Japanese;
        private static string Text(string ja,string en)=>Japanese?ja:en;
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
            var list=new ScrollView(ScrollViewMode.Vertical);list.AddToClassList("catalog-results");this.Root.Add(list);
            this.rows=new VisualElement();list.Add(this.rows);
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
            this.scale.RegisterValueChangedCallback(evt=>{this.state.SetPercent(this.scale.index==0?100:this.scale.index==1?125:150);SolarCatalogTheme.Apply(this.Root,this.state.UiPercent);});
            this.Root.RegisterCallback<KeyUpEvent>(evt=>{if(evt.keyCode==KeyCode.Space){this.spaceHeld=false;}},TrickleDown.TrickleDown);
            this.Root.RegisterCallback<FocusOutEvent>(evt=>{if(evt.relatedTarget is not VisualElement next||!this.Root.Contains(next)){this.spaceHeld=false;}});
            this.Root.RegisterCallback<PointerDownEvent>(evt=>evt.StopPropagation());this.Root.RegisterCallback<PointerUpEvent>(evt=>evt.StopPropagation());this.Root.RegisterCallback<WheelEvent>(evt=>evt.StopPropagation());
            this.session.Changed+=this.Render;this.Render();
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
                if(index>=0&&next!=index){this.targetButtons[this.rowIds[next]].Focus();}
            },TrickleDown.TrickleDown);
        }
        private static string DisplayName(ExplorationTarget target)=>target.LegacyBody>=0&&target.LegacyBody<SolarBodies.Count?SolarSystemStrings.BodyName((SolarBody)target.LegacyBody):target.Name;
        private static string Kind(ExplorationTarget target){
            switch(target.Kind){case ExplorationTargetKind.Star:return Text("恒星","Star");case ExplorationTargetKind.RockyPlanet:return Text("岩石惑星","Rocky planet");case ExplorationTargetKind.GiantPlanet:return Text("巨大惑星","Giant planet");case ExplorationTargetKind.Satellite:return Text("衛星","Moon");case ExplorationTargetKind.DwarfPlanet:return Text("準惑星","Dwarf planet");default:return Text("小天体","Small body");}
        }
        private void Render(){
            if(this.disposed){return;}
            this.query.SetValueWithoutNotify(this.session.Query);this.profile.SetValueWithoutNotify(this.profile.choices[(int)this.session.Profile]);
            bool sameRows=this.rowIds.Count==this.session.Page.Items.Count;
            for(int i=0;sameRows&&i<this.rowIds.Count;i++){sameRows=this.rowIds[i]==this.session.Page.Items[i].Id;}
            if(!sameRows){
                this.rows.Clear();this.rowIds.Clear();this.targetButtons.Clear();this.spaceHeld=false;
                foreach(ExplorationTarget target in this.session.Page.Items){
                    ExplorationTarget captured=target;
                    var button=new Button(()=>this.session.ActivateTarget(captured.Id)){text=DisplayName(target),name="catalog-target-"+target.Id.Value};
                    button.style.unityTextAlign=TextAnchor.MiddleLeft;button.style.whiteSpace=WhiteSpace.Normal;button.style.flexShrink=0;
                    this.BindTargetInput(button,target.Id);this.rowIds.Add(target.Id);this.targetButtons.Add(target.Id,button);this.rows.Add(button);
                }
            }
            foreach(var entry in this.targetButtons){entry.Value.style.backgroundColor=this.session.Current?.Id==entry.Key?SolarCatalogTheme.Selected:new Color(.06f,.12f,.16f);}
            ExplorationPage page=this.session.Page;
            this.pageLabel.text=page.TotalMatches==0?Text("見つかりませんでした","No matching targets"):string.Format(CultureInfo.InvariantCulture,Text("{0}〜{1} / {2} 件","{0}–{1} / {2} targets"),page.Offset+1,page.Offset+page.Items.Count,page.TotalMatches);
            this.previous.SetEnabled(page.Offset>0);this.next.SetEnabled(page.Offset+page.Items.Count<page.TotalMatches);
            ExplorationTarget current=this.session.Current;
            this.name.text=current==null?Text("対象を選んでください","Select a target"):DisplayName(current);
            this.details.text=current==null?string.Empty:Kind(current)+"\n"+(current.EstimatedRadius?Text("推定半径 ","Estimated radius "):Text("半径 ","Radius "))+current.RadiusMeters.ToString("G6",CultureInfo.InvariantCulture)+" m";
            if(current!=null&&current.MinorRow>=0){if(current.SurfaceEvidence==SurfaceEvidence.Procedural)this.details.text+="\n"+Text("形状: 手続きによる推定","Shape: procedural estimate");this.details.text+="\n"+Text("地表への降下・着陸は未対応です。","Surface descent and landing are unavailable.");}
            this.movement.text=this.session.Moving?Text("移動中","Moving"):string.Empty;
            if(this.session.NavigationNotice!=null){this.movement.text=Text("移動できません（データや操作環境を確認してください）","Navigation unavailable: check data and host");}
            else if(this.session.LastActivationAction==ExplorationAction.Approach){this.movement.text+=Text(" 安全な近景（着陸ではありません）"," Safe close view (no landing)");}
            SolarCatalogTheme.Apply(this.Root,this.state.UiPercent);
        }
        public void Dispose(){if(this.disposed){return;}this.disposed=true;this.session.Changed-=this.Render;this.TextInputFocusChanged=null;this.Root.RemoveFromHierarchy();}
    }
}
