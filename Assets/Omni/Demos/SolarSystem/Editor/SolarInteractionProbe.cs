using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Omni.Exploration;
using Omni.SolarSystem.Ephemeris;
using Omni.SolarSystem.Exploration;
using Omni.SolarSystem.Exploration.Ui;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.SolarSystem.Editor{
    /// <summary>既存SolarSystem PlayのUIイベント・自然フレーム進行を確認する。OS入力やPlayerの代用にはしない。</summary>
    public static class SolarInteractionProbe{
        [Serializable] private sealed class Evidence{
            public string status="Running",error="",scope="Runtime UI Toolkit events and injected camera input; real OS input Unavailable";
            public int phase;public List<string> passed=new List<string>();public string cleanup="Unrun";
        }
        private static Evidence report;private static SolarSystemDirector director;private static SolarCatalogRuntimeHost host;private static SolarSystemHud hud;
        private static IExplorationSession session;private static VisualElement root;private static string output;
        private static double deadline,phaseStart;private static int phase;private static bool oldSuppressed;
        private static Omni.Logical.Vector3 before;private static double distance;private static ExplorationTargetId earth;
        private static void Need(bool value,string name){if(!value){throw new InvalidOperationException(name);}report.passed.Add(name);}
        private static void Save(){report.phase=phase;File.WriteAllText(output,JsonUtility.ToJson(report,true));}
        private static Button ButtonFor(ExplorationTargetId id)=>root.Q<Button>("catalog-target-"+id.Value);
        private static void Key(Button button,KeyCode code,bool down){
            Event keyboard=Event.KeyboardEvent(code==KeyCode.Space?"space":"return");keyboard.keyCode=code;
            if(down){using(var evt=KeyDownEvent.GetPooled(keyboard)){evt.target=button;button.SendEvent(evt);}}
            else{using(var evt=KeyUpEvent.GetPooled(keyboard)){evt.target=button;button.SendEvent(evt);}}
        }
        /// <summary>所有Play中のみ開始し、60秒以内に終了する。Scene/カメラの永続資産は保存しない。</summary>
        public static string Start(){
            if(report!=null&&report.status=="Running"){throw new InvalidOperationException("Probe already running");}
            if(!EditorApplication.isPlaying||EditorApplication.isCompiling){throw new InvalidOperationException("Ready Play required");}
            director=UnityEngine.Object.FindAnyObjectByType<SolarSystemDirector>();host=UnityEngine.Object.FindAnyObjectByType<SolarCatalogRuntimeHost>();hud=UnityEngine.Object.FindAnyObjectByType<SolarSystemHud>();
            if(director==null||!director.Started||host?.Session==null||host.Root?.panel==null||hud==null){throw new InvalidOperationException("Runtime owners unavailable");}
            string folder="TestResults/SolarInteraction/runtime-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");Directory.CreateDirectory(folder);output=Path.GetFullPath(Path.Combine(folder,"result.json"));
            report=new Evidence();session=host.Session;root=host.Root;phase=0;deadline=EditorApplication.timeSinceStartup+60;
            oldSuppressed=director.InputSuppressed;director.InputSuppressed=true;director.CancelCatalogNavigation();director.Clock.SetScale(0);
            session.SetProfile(ExplorationProfile.Representative);session.SetQuery("");session.Select(default);earth=SolarExplorationCatalog.IdOf(SolarBody.Earth);
            EditorApplication.update+=Update;Save();return output;
        }
        private static void Update(){
            try{
                if(EditorApplication.timeSinceStartup>deadline){throw new TimeoutException("Finite runtime UI probe deadline");}
                if(!EditorApplication.isPlaying||director==null||host==null||host.Session!=session||host.Root!=root){throw new InvalidOperationException("Runtime owner changed");}
                if(phase==0){
                    Button button=ButtonFor(earth);Need(button!=null,"Earth target button exists");button.Focus();
                    using(var move=NavigationMoveEvent.GetPooled(new Vector2(0,-1))){move.target=button;button.SendEvent(move);}
                    Need(session.Current==null,"Arrow focus does not select or move");Need(root.panel.focusController.focusedElement!=button,"Arrow changes row focus");
                    button.Focus();Key(button,KeyCode.Return,true);Key(button,KeyCode.Return,false);Need(session.Current==null,"Enter does not activate target");
                    before=director.CameraController.Position;float fov=director.RenderCamera.fieldOfView;
                    Key(button,KeyCode.Space,true);Key(button,KeyCode.Space,true);
                    using(var move=NavigationMoveEvent.GetPooled(new Vector2(0,-1))){move.target=button;button.SendEvent(move);}
                    var nextButton=root.panel.focusController.focusedElement as Button;
                    Need(nextButton!=null&&nextButton!=button,"Held Space allows arrow focus movement");
                    Key(nextButton,KeyCode.Space,true);
                    Need(session.Current?.Id==earth&&session.LastActivationAction==ExplorationAction.Frame,"Held Space across row focus cannot activate another target");
                    Key(nextButton,KeyCode.Space,false);button.Focus();
                    Need(session.Current?.Id==earth&&session.LastActivationAction==ExplorationAction.Frame,"Space once and held repeat produce one Frame");
                    Need(director.CameraController.Position.Equals(before)&&director.RenderCamera.fieldOfView==fov,"Frame starts at exact current position and FOV");
                    Need(ReferenceEquals(ButtonFor(earth),button),"Selection update retains row instance and focus");
                    Need(new[]{"frame","approach","land","back","forward","cancel"}.All(x=>root.Q<Button>("catalog-command-"+x)==null),"Legacy controls absent");
                    Need(hud.Root.Q<Toggle>("solar-toggle.labels")!=null&&hud.Root.Q<Toggle>("solar-toggle.orbits")!=null&&hud.Root.Q<Toggle>("solar-toggle.music")!=null,"Label orbit music use checkboxes");
                    Need(hud.Root.Q<DropdownField>("solar-language")!=null&&hud.Root.Q<DropdownField>("solar-texture-quality")!=null,"Language and quality use dropdowns");
                    Need(hud.Root.Q<Button>("solar-button.explorationTour")!=null,"Tour uses a button");
                    phase=1;phaseStart=EditorApplication.timeSinceStartup;Save();return;
                }
                if(phase==1){
                    if(director.CatalogNavigationMoving){return;}
                    Need(!director.CameraController.Position.Equals(before),"Natural frames move to Earth overview");
                    before=director.CameraController.Position;Key(ButtonFor(earth),KeyCode.Space,true);Key(ButtonFor(earth),KeyCode.Space,false);
                    Need(session.LastActivationAction==ExplorationAction.Land,"Second activation starts surface descent");
                    Need(director.CameraController.Position.Equals(before),"Landing starts at exact current position");
                    director.Clock.SetScale(0);distance=SolarSystemMath.Difference(before,director.Position(SolarBody.Earth)).Length;
                    director.InjectInput(new SolarSystemInputSnapshot{OrbitDelta=new Vector2(24,8)});phase=2;phaseStart=EditorApplication.timeSinceStartup;Save();return;
                }
                if(phase==2){
                    if(EditorApplication.timeSinceStartup-phaseStart<.15){return;}
                    Need(!director.LandingBody.HasValue&&!director.ExplorationRunning&&director.CameraController.Target==SolarBody.Earth,"Orbit takes over automatic descent around selected Earth");
                    Need(Math.Abs(SolarSystemMath.Difference(director.CameraController.Position,director.Position(SolarBody.Earth)).Length-distance)<.01,"Orbit preserves selected-center distance");
                    Need(!director.CameraController.Position.Equals(before),"Orbit changes viewpoint");
                    before=director.CameraController.Position;session.SetQuery("Moon");var moon=SolarExplorationCatalog.IdOf(SolarBody.Moon);
                    Need(session.ActivateTarget(moon)&&session.LastActivationAction==ExplorationAction.Frame,"Different target restarts at overview");
                    Need(director.CameraController.Position.Equals(before),"Retarget preserves exact current position");
                    director.CancelCatalogNavigation();session.SetQuery("");phase=3;phaseStart=EditorApplication.timeSinceStartup;Save();return;
                }
                if(phase==3){
                    hud.SetLanguage(SolarLanguage.English);root=host.Root;
                    Need(SolarSystemStrings.Language==SolarLanguage.English&&session.Current?.Id==SolarExplorationCatalog.IdOf(SolarBody.Moon),"English rebuild keeps selection");
                    var font=SolarSystemFonts.DefinitionFor(SolarLanguage.English).fontAsset;
                    Need(font!=null&&font.material!=null&&EditorUtility.IsPersistent(font.material),"English uses persistent font Material");
                    hud.SetLanguage(SolarLanguage.Japanese);root=host.Root;
                    Need(SolarSystemStrings.Language==SolarLanguage.Japanese&&SolarSystemFonts.DefinitionFor(SolarLanguage.Japanese).fontAsset==font,"Japanese uses same bundled dynamic font");
                    phase=4;phaseStart=EditorApplication.timeSinceStartup;Save();return;
                }
                if(phase==4){
                    if(EditorApplication.timeSinceStartup-phaseStart<.5){return;}
                    var tour=hud.Root.Q<Button>("solar-button.explorationTour");director.RenderCamera.fieldOfView=37;before=director.CameraController.Position;tour.Focus();
                    using(var submit=NavigationSubmitEvent.GetPooled(EventModifiers.None))tour.SendEvent(submit);
                    Need(director.ExplorationTourRunning,"Tour button starts tour");
                    Need(hud.CatalogMountRoot.style.display.value==DisplayStyle.None,"Tour start hides controls");
                    Need(director.RenderCamera.fieldOfView==37&&director.CameraController.Position.Equals(before),"Tour starts at current position and custom FOV");
                    director.StopExploration();Need(!director.ExplorationRunning,"Tour stops");
                    director.Clock.SetScale(0);session.SetProfile(ExplorationProfile.Full);session.SetQuery("Eris");
                    var minor=session.Page.Items.First(x=>x.MinorRow>=0&&x.Name=="Eris");
                    Need(session.ActivateTarget(minor.Id),"Eris activation is available");
                    Need(director.TryCatalogMinorExposure(out float selectedEv),"Selected minor has physical display exposure");
                    director.CancelCatalogNavigation();
                    Need(!director.CatalogMinorNavigationActive&&director.TryCatalogMinorExposure(out float stoppedEv)&&Math.Abs(selectedEv-stoppedEv)<.000001f,"Minor exposure survives navigation cancellation");
                    director.MinorBodies.Selected=-1;
                    Need(!director.TryCatalogMinorExposure(out _),"Cleared rendered selection releases minor exposure");
                    session.SetProfile(ExplorationProfile.Standard);session.SetQuery("");
                    var tree=root.Q<TreeView>("catalog-results");var mars=SolarExplorationCatalog.IdOf(SolarBody.Mars);
                    int index=Enumerable.Range(0,tree.itemsSource.Count).First(i=>tree.GetItemDataForIndex<(SolarCatalogHierarchy.Node node,int depth)>(i).node.Target.Id==mars);
                    tree.ScrollToItem(index);phase=5;phaseStart=EditorApplication.timeSinceStartup;Save();return;
                }
                if(phase==5){
                    if(EditorApplication.timeSinceStartup-phaseStart<.5)return;
                    var tree=root.Q<TreeView>("catalog-results");var mars=SolarExplorationCatalog.IdOf(SolarBody.Mars);
                    int index=Enumerable.Range(0,tree.itemsSource.Count).First(i=>tree.GetItemDataForIndex<(SolarCatalogHierarchy.Node node,int depth)>(i).node.Target.Id==mars);
                    var button=ButtonFor(mars);Need(button!=null,"Mars row is materialized");button.Focus();
                    int id=tree.GetIdForIndex(index);var selected=session.Current?.Id;before=director.CameraController.Position;
                    using(var evt=NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Left,EventModifiers.None))button.SendEvent(evt);
                    Need(!tree.IsExpanded(id),"Left collapses Mars through attached UI event");
                    Need(session.Current?.Id==selected&&director.CameraController.Position.Equals(before),"Collapse preserves target and camera");
                    phase=6;phaseStart=EditorApplication.timeSinceStartup;Save();return;
                }
                if(phase==6){
                    if(EditorApplication.timeSinceStartup-phaseStart<.2)return;
                    var tree=root.Q<TreeView>("catalog-results");var mars=SolarExplorationCatalog.IdOf(SolarBody.Mars);
                    int index=Enumerable.Range(0,tree.itemsSource.Count).First(i=>tree.GetItemDataForIndex<(SolarCatalogHierarchy.Node node,int depth)>(i).node.Target.Id==mars);
                    var button=ButtonFor(mars);Need(button!=null,"Collapsed Mars row is materialized");
                    int id=tree.GetIdForIndex(index);var selected=session.Current?.Id;before=director.CameraController.Position;
                    using(var evt=NavigationMoveEvent.GetPooled(NavigationMoveEvent.Direction.Right,EventModifiers.None))button.SendEvent(evt);
                    Need(tree.IsExpanded(id),"Right expands Mars through attached UI event");
                    Need(session.Current?.Id==selected&&director.CameraController.Position.Equals(before),"Tree arrows preserve target and camera");
                    report.status="Passed";Finish();
                }
            }catch(Exception e){report.status="Failed";report.error=e.ToString();Finish();}
        }
        private static void Finish(){
            EditorApplication.update-=Update;
            try{if(director!=null&&EditorApplication.isPlaying){director.CancelCatalogNavigation();director.InputSuppressed=oldSuppressed;}report.cleanup="Passed";}
            catch(Exception e){report.cleanup="Failed";report.status="Failed";report.error+="; cleanup: "+e;}
            Save();
        }
    }
}
