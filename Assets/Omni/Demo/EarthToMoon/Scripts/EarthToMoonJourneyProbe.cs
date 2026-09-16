using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;
using MouseButton=UnityEngine.InputSystem.LowLevel.MouseButton;

namespace Omni.EarthToMoon{
    /// <summary>実行版で全章の画面とポインタ・キーボードの競合を検証します。測定走行とは別です。</summary>
    public sealed class EarthToMoonJourneyProbe:MonoBehaviour{
        private IEnumerator Start(){
            string[] args=Environment.GetCommandLineArgs();if(Array.IndexOf(args,"-earthToMoonProbe")<0){yield break;}
            Application.runInBackground=true;var director=this.GetComponent<EarthToMoonDirector>();string output="Logs/EarthToMoon/Probe";
            int arg=Array.IndexOf(args,"-earthToMoonOutput");if(arg>=0&&arg+1<args.Length){output=Path.GetFullPath(args[arg+1]);}Directory.CreateDirectory(output);
            yield return new WaitForSecondsRealtime(2);var report=new StringBuilder();director.SelectSequence(false);
            foreach(double t in new[]{0d,7,13,16,19,22,25,40,70,100,110,125,140,180,225,250,280,310,335,350,359}){
                director.Seek(t);yield return new WaitForSecondsRealtime(0.4f);yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(output,"journey-"+t.ToString("000")+".png"));
                report.AppendLine("PoseBake "+t+" applied="+director.GetComponent<Omni.Logical.BakePlaybackController>().AllChannelsApplied);
            }
            var doc=FindAnyObjectByType<EarthToMoonHud>().GetComponent<UIDocument>();var seek=doc.rootVisualElement.Q<EarthToMoonPointerSeek>("JourneySeek");
            if(Mouse.current==null||Keyboard.current==null||seek==null){report.AppendLine("FAIL input devices or seek missing");}
            else{
                for(int round=0;round<2;round++){
                    int before=director.PointerSeekRequests;Vector2 center=seek.worldBound.center;center.y=Screen.height-center.y;
                    InputSystem.QueueStateEvent(Mouse.current,new MouseState{position=center});yield return null;
                    InputSystem.QueueStateEvent(Mouse.current,new MouseState{position=center}.WithButton(MouseButton.Left));yield return null;yield return null;
                    center.x+=75;InputSystem.QueueStateEvent(Mouse.current,new MouseState{position=center}.WithButton(MouseButton.Left));yield return null;
                    InputSystem.QueueStateEvent(Mouse.current,new MouseState{position=center});yield return null;yield return null;
                    report.AppendLine("Pointer click/drag round="+round+" changed="+(director.PointerSeekRequests>before)+" captured="+director.PointerSeeking);
                    director.EnterFree();seek.Focus();int requests=director.PointerSeekRequests;var position=director.CameraPose.LocalPosition;
                    foreach(var key in new[]{Key.W,Key.A,Key.S,Key.D,Key.UpArrow,Key.DownArrow,Key.LeftArrow,Key.RightArrow,Key.Space,Key.LeftShift}){
                        InputSystem.QueueStateEvent(Keyboard.current,new KeyboardState(key));yield return null;yield return null;
                        InputSystem.QueueStateEvent(Keyboard.current,new KeyboardState());yield return null;
                    }
                    report.AppendLine("Keys never seek="+(requests==director.PointerSeekRequests)+" WASD moved="+(position!=director.CameraPose.LocalPosition));
                    var freePosition=director.CameraPose.LocalPosition;director.Timeline.Evaluate();report.AppendLine("Free override preserves pose on Timeline evaluation="+(freePosition==director.CameraPose.LocalPosition));
                }
            }
            director.Seek(100);director.TogglePause();int spaceRequests=director.PointerSeekRequests;
            InputSystem.QueueStateEvent(Keyboard.current,new KeyboardState(Key.Space));yield return null;yield return null;
            bool paused=!director.Playing;InputSystem.QueueStateEvent(Keyboard.current,new KeyboardState());yield return null;
            report.AppendLine("Space pauses playback without seek="+(paused&&spaceRequests==director.PointerSeekRequests));
            var playButton=doc.rootVisualElement.Query<Button>().ToList().Find(b=>b.text=="再生 / 一時停止");
            if(playButton!=null){Vector2 click=playButton.worldBound.center;click.y=Screen.height-click.y;
                InputSystem.QueueStateEvent(Mouse.current,new MouseState{position=click}.WithButton(MouseButton.Left));yield return null;yield return null;
                InputSystem.QueueStateEvent(Mouse.current,new MouseState{position=click});yield return null;yield return null;
                report.AppendLine("Playback button resumes="+director.Playing);
            }
            director.Seek(350);director.EnterFree();var saved=director.CameraPose.LocalPosition;
            InputSystem.QueueStateEvent(Keyboard.current,new KeyboardState(Key.W));yield return new WaitForSecondsRealtime(1);
            InputSystem.QueueStateEvent(Keyboard.current,new KeyboardState());yield return null;director.ResumeCinematic();
            double deadline=Time.realtimeSinceStartupAsDouble+15;while(director.Returning&&Time.realtimeSinceStartupAsDouble<deadline){yield return null;}
            director.TogglePause();double error=EarthToMoonMath.Length(EarthToMoonMath.Subtract(saved,director.CameraPose.LocalPosition));
            report.AppendLine("Return completed="+!director.Returning+" return position error(m)="+error);
            File.WriteAllText(Path.Combine(output,"probe.txt"),report.ToString());yield return new WaitForSecondsRealtime(1);Application.Quit();
        }
    }
}
