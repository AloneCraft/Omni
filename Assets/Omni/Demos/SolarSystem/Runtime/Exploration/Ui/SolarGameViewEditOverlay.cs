#if UNITY_EDITOR
using System;
using Omni.Exploration;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Exploration.Ui{
    /// <summary>Game ViewのEditor入力を、表示済みのSolarSystem runtime panelへ転送する。</summary>
    [InitializeOnLoad]
    internal static class SolarGameViewEditOverlay{
        private static EditorWindow window;
        private static SolarCatalogRuntimeHost host;
        private static IExplorationSession session;
        private static SolarGameViewEditNavigator navigator;
        private static VisualElement overlay,runtimeRoot,pressed;
        private static SolarSystemHud languageInitializedHud;
        private static Rect imageRect;
        private static double nextScan;
        private static double caretActivity;
        private static bool caretFocused;
        static SolarGameViewEditOverlay(){
            EditorApplication.update+=Update;
            EditorApplication.playModeStateChanged+=_=>Release();
            AssemblyReloadEvents.beforeAssemblyReload+=Release;
        }
        private static void Update(){
            if(EditorApplication.isPlayingOrWillChangePlaymode){Release();return;}
            if(EditorApplication.timeSinceStartup<nextScan)return;
            nextScan=EditorApplication.timeSinceStartup+.5;
            var scene=SceneManager.GetActiveScene();
            if(!scene.IsValid()||!scene.isLoaded||scene.path!="Assets/Omni/Demos/SolarSystem/SolarSystem.unity"){Release();return;}
            SolarCatalogRuntimeHost found=null;
            foreach(var root in scene.GetRootGameObjects()){
                found=root.GetComponentInChildren<SolarCatalogRuntimeHost>(true);if(found!=null)break;
            }
            if(found==null||!found.isActiveAndEnabled||found.Session==null||found.EditNavigator==null){Release();return;}
            var hud=found.GetComponent<SolarSystemHud>();var rootElement=hud==null?null:hud.Root;
            if(rootElement==null||rootElement.panel==null||found.Root==null){Release();return;}
            if(languageInitializedHud!=hud){
                languageInitializedHud=hud;
                var language=SolarSystemStrings.Resolve(null,Omni.Localization.OmniL10n.IsJapaneseEnvironment(),SolarSystemFonts.JapaneseAvailable);
                if(SolarSystemStrings.Language!=language)hud.SetLanguage(language);
                rootElement=hud.Root;
                if(rootElement==null||rootElement.panel==null||found.Root==null){Release();return;}
            }
            var gameType=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            var windows=gameType==null?Array.Empty<UnityEngine.Object>():Resources.FindObjectsOfTypeAll(gameType);
            var game=windows.Length==0?null:windows[0] as EditorWindow;
            if(game==null){Release();return;}
            if(window!=game||host!=found||session!=found.Session||navigator!=found.EditNavigator||runtimeRoot!=rootElement||overlay==null||overlay.parent!=game.rootVisualElement){
                Release();window=game;host=found;session=found.Session;navigator=found.EditNavigator;runtimeRoot=rootElement;
                overlay=new VisualElement{name="solar-game-edit-input",pickingMode=PickingMode.Ignore};
                overlay.style.position=Position.Absolute;overlay.style.left=0;overlay.style.right=0;overlay.style.top=0;overlay.style.bottom=0;
                game.rootVisualElement.Add(overlay);navigator.Attach(overlay,session);
                overlay.RegisterCallback<PointerDownEvent>(OnDown,TrickleDown.TrickleDown);
                overlay.RegisterCallback<PointerMoveEvent>(OnMove,TrickleDown.TrickleDown);
                overlay.RegisterCallback<PointerUpEvent>(OnUp,TrickleDown.TrickleDown);
                overlay.RegisterCallback<WheelEvent>(OnWheel,TrickleDown.TrickleDown);
                overlay.RegisterCallback<KeyDownEvent>(OnKeyDown,TrickleDown.TrickleDown);
                overlay.RegisterCallback<KeyUpEvent>(OnKeyUp,TrickleDown.TrickleDown);
            }
            if(TryImageRect(game,out imageRect))navigator.SetInputRect(imageRect);
            else{imageRect=Rect.zero;navigator.SetInputRect(Rect.zero);}
            UpdateCaret(found.Root,game);
        }
        // 編集時は runtime panel のキャレットが自動で再描画されないため、フォーカス中だけ点滅させる。
        private static void UpdateCaret(VisualElement catalog,EditorWindow game){
            var field=catalog?.Q<TextField>("catalog-query");
            if(field==null)return;
            var focus=field.panel?.focusController?.focusedElement as VisualElement;
            bool active=EditorWindow.focusedWindow==game&&focus!=null&&(focus==field||field.Contains(focus));
            double now=EditorApplication.timeSinceStartup;
            if(active&&!caretFocused)caretActivity=now;
            caretFocused=active;
            bool hidden=active&&now-caretActivity>=.6&&((int)((now-caretActivity-.6)/.5)%2==0);
            if(field.ClassListContains("solar-caret-hidden")!=hidden){
                field.EnableInClassList("solar-caret-hidden",hidden);field.MarkDirtyRepaint();
                EditorApplication.QueuePlayerLoopUpdate();game.Repaint();
            }
        }
        // GameViewの表示領域・拡大率・スクロール位置は、そのwindowのZoomAreaが正本。
        private static bool TryImageRect(EditorWindow game,out Rect rect){
            rect=Rect.zero;var s=new SerializedObject(game);
            var target=s.FindProperty("m_TargetSize");var draw=s.FindProperty("m_ZoomArea.m_DrawArea");var shown=s.FindProperty("m_ZoomArea.m_LastShownAreaInsideMargins");
            if(target==null||draw==null||shown==null)return false;
            var size=target.vector2Value;var area=draw.rectValue;var visible=shown.rectValue;
            if(size.x<=0||size.y<=0||area.width<=0||area.height<=0||visible.width<=0||visible.height<=0)return false;
            // draw area と overlay のローカル座標はいずれも Game View 内の座標。
            // Editor panel 内での root の位置をさらに引くと、クリック位置がタブの高さ分ずれる。
            rect=new Rect(area.x+(-size.x*.5f-visible.x)*area.width/visible.width,
                area.y+(-size.y*.5f-visible.y)*area.height/visible.height,
                size.x*area.width/visible.width,size.y*area.height/visible.height);
            return float.IsFinite(rect.x)&&float.IsFinite(rect.y)&&float.IsFinite(rect.width)&&float.IsFinite(rect.height)&&rect.width>0&&rect.height>0;
        }
        private static bool Map(Vector2 panelPosition,out Vector2 p){
            p=default;if(overlay==null||runtimeRoot?.panel==null||imageRect.width<=0||imageRect.height<=0)return false;
            Vector2 local=overlay.WorldToLocal(panelPosition);var bounds=runtimeRoot.worldBound;
            if(!float.IsFinite(bounds.width)||!float.IsFinite(bounds.height)||bounds.width<=0||bounds.height<=0)return false;
            p=new Vector2(bounds.x+(local.x-imageRect.x)*bounds.width/imageRect.width,bounds.y+(local.y-imageRect.y)*bounds.height/imageRect.height);
            return float.IsFinite(p.x)&&float.IsFinite(p.y);
        }
        private static VisualElement Pick(Vector2 position){
            if(!Map(position,out var p)||!runtimeRoot.worldBound.Contains(p))return null;
            var item=runtimeRoot.panel.Pick(p);
            return IsRuntimeInput(item)?item:null;
        }
        // Dropdown の候補とその背景は HUD ではなく同じパネルのルート直下に作られる。
        private static bool IsRuntimeInput(VisualElement item){
            if(item==null||runtimeRoot?.panel==null)return false;
            if(runtimeRoot.Contains(item))return true;
            var panelRoot=runtimeRoot.panel.visualTree;
            for(var ancestor=item;ancestor!=null&&ancestor!=panelRoot;ancestor=ancestor.parent){
                if(ancestor.parent==panelRoot&&ancestor.ClassListContains("unity-base-dropdown"))return true;
            }
            return false;
        }
        private static Event Raw(Event source,EventType type,Vector2 position,int button=0){
            var raw=source==null?new Event():new Event(source);raw.type=type;raw.mousePosition=position;raw.button=button;return raw;
        }
        private static void OnDown(PointerDownEvent e){
            var target=Pick(e.position);if(target==null||!Map(e.position,out var p))return;
            // runtime の Button 自身がポインターを捕捉する。Editor 側で同じポインターを
            // 別途捕捉すると競合し、押下後の解放が失われる。
            pressed=target;overlay.Q<VisualElement>("solar-edit-camera-input")?.Focus();
            using(var forwarded=PointerDownEvent.GetPooled(Raw(e.imguiEvent,EventType.MouseDown,p,e.button))){forwarded.target=target;target.SendEvent(forwarded);}
            e.StopImmediatePropagation();
        }
        private static void OnMove(PointerMoveEvent e){
            if(pressed==null||pressed.panel==null||!Map(e.position,out var p))return;
            using(var forwarded=PointerMoveEvent.GetPooled(Raw(e.imguiEvent,EventType.MouseMove,p,e.button))){forwarded.target=pressed;pressed.SendEvent(forwarded);}
            e.StopImmediatePropagation();
        }
        private static void OnUp(PointerUpEvent e){
            var target=pressed;pressed=null;if(target==null)return;
            if(target.panel!=null&&Map(e.position,out var p)){
                using(var forwarded=PointerUpEvent.GetPooled(Raw(e.imguiEvent,EventType.MouseUp,p,e.button))){forwarded.target=target;target.SendEvent(forwarded);}
            }
            e.StopImmediatePropagation();
        }
        private static void OnWheel(WheelEvent e){
            var target=Pick(e.mousePosition);if(target==null||!Map(e.mousePosition,out var p))return;
            var raw=Raw(e.imguiEvent,EventType.ScrollWheel,p);raw.delta=e.delta;
            using(var forwarded=WheelEvent.GetPooled(raw)){forwarded.target=target;target.SendEvent(forwarded);}
            e.StopImmediatePropagation();
        }
        private static void OnKeyDown(KeyDownEvent e){
            if(runtimeRoot?.panel?.focusController?.focusedElement is not VisualElement target||!IsRuntimeInput(target)||e.imguiEvent==null)return;
            if(target is TextField){caretActivity=EditorApplication.timeSinceStartup;target.RemoveFromClassList("solar-caret-hidden");EditorApplication.QueuePlayerLoopUpdate();}
            // TreeView 本体にフォーカスが戻った場合も、現在選択中の行を起点にする。
            if(target.name=="catalog-results"&&session?.Current!=null){
                var row=host?.EditFocusedTargetButton??host?.Root?.Q<Button>("catalog-target-"+session.Current.Id.Value);
                if(row!=null){target=row;row.Focus();}
            }
            // 編集用パネルでは runtime の NavigationMove が自動生成されない。
            // 検索欄の矢印は文字編集に残し、天体行だけにナビゲーションを送る。
            if(target is Button&&target.name.StartsWith("catalog-target-",StringComparison.Ordinal)){
                var direction=e.keyCode switch{
                    KeyCode.LeftArrow=>NavigationMoveEvent.Direction.Left,
                    KeyCode.RightArrow=>NavigationMoveEvent.Direction.Right,
                    KeyCode.UpArrow=>NavigationMoveEvent.Direction.Up,
                    KeyCode.DownArrow=>NavigationMoveEvent.Direction.Down,
                    _=>NavigationMoveEvent.Direction.None,
                };
                if(direction!=NavigationMoveEvent.Direction.None){
                    using(var move=NavigationMoveEvent.GetPooled(direction,e.modifiers)){move.target=target;target.SendEvent(move);}
                    e.StopImmediatePropagation();return;
                }
            }
            using(var forwarded=KeyDownEvent.GetPooled(e.imguiEvent)){
                // TextField は複合ルートであり、実際の文字編集要素へフォーカスが委譲される。
                if(target is TextField)runtimeRoot.panel.visualTree.SendEvent(forwarded);
                else{forwarded.target=target;target.SendEvent(forwarded);}
            }e.StopImmediatePropagation();
        }
        private static void OnKeyUp(KeyUpEvent e){
            if(runtimeRoot?.panel?.focusController?.focusedElement is not VisualElement target||!IsRuntimeInput(target)||e.imguiEvent==null)return;
            using(var forwarded=KeyUpEvent.GetPooled(e.imguiEvent)){
                if(target is TextField)runtimeRoot.panel.visualTree.SendEvent(forwarded);
                else{forwarded.target=target;target.SendEvent(forwarded);}
            }e.StopImmediatePropagation();
        }
        private static void Release(){
            host?.Root?.Q<TextField>("catalog-query")?.RemoveFromClassList("solar-caret-hidden");caretFocused=false;
            overlay?.RemoveFromHierarchy();overlay=null;window=null;host=null;session=null;navigator=null;runtimeRoot=null;pressed=null;imageRect=Rect.zero;
        }
    }
}
#endif
