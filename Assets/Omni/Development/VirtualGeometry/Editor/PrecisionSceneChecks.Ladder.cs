using System;
using System.Collections;
using System.Globalization;
using Unity.Mathematics;
using UnityEngine;

namespace VirtualGeometry.Omni.Editor{
    /// <summary>
    /// VirtualObjectLadder（<c>precision-check:vo</c>）の手順。
    /// 画素基準で距離を掃引し（遠→近→遠）、各ステーションで (a) 段が単調に変わる（上りは非減少、下りは非増加）、(b) 描かれている表現がいつも 1 つ（段 ≥ 1）または 0（段 0）、
    /// (c) 段の色の画素が実際に画像に出ている（画面中央の切り出しで、描かれていることを先に確かめてから比べる）、を見る。そのあと、準備待ち（今の段を描き続ける）、
    /// Fail Closed（失敗中は今の段、直れば上がる）、ヒステリシス（画素を帯の中で揺らしても遷移 0）、画角が変わっても同じ画素で切り替わること、VG の床の描画を見る。
    /// </summary>
    public static partial class PrecisionSceneChecks{
        private const int LadderSamples=14;
        private static int ladderBadFrames;
        private static int ladderFrames;
        private static int maxColourAttempts;

        private static IEnumerator LadderRoutine(){
            Line("SCENE",UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            var demo=UnityEngine.Object.FindAnyObjectByType<VirtualObjectLadderDemo>();
            if(demo==null){throw new InvalidOperationException("VirtualObjectLadderDemo がありません。");}
            Camera camera=demo.ViewCamera!=null?demo.ViewCamera:demo.GetComponent<Camera>();
            int waited=0;
            while(!demo.IsInitialized){
                if(waited++>3000){throw new TimeoutException("VirtualObjectLadderDemo が初期化されません: "+(demo.Failure??"(理由なし)"));}
                yield return null;
            }
            Line("PLAYING",Application.isPlaying.ToString());
            Line("PIXEL_HEIGHT",camera.pixelHeight.ToString(CultureInfo.InvariantCulture));
            Check("demo failure empty",string.IsNullOrEmpty(demo.Failure),demo.Failure??"");
            Check("seven stations",demo.Stations.Count==VirtualObjectLadderLayout.StationCount,"count="+demo.Stations.Count);
            for(int i=0;i<demo.Stations.Count;i++){
                Line("STATION "+i+" "+demo.Stations[i].Name,demo.Stations[i].Enabled?"enabled":"disabled: "+demo.Stations[i].DisabledReason);
            }
            demo.SetFov(50);
            ladderBadFrames=0;ladderFrames=0;maxColourAttempts=0;
            yield return Wait(2);
            // Play の開始直後に Scene が開き直されることがあるので、待ったあとの demo を取り直す（古い component は破棄され、一覧が空になる）
            var current=UnityEngine.Object.FindAnyObjectByType<VirtualObjectLadderDemo>();
            Line("DEMO_REFOUND","same="+(current==demo)+" stations="+(current!=null?current.Stations.Count:-1)+" old="+(demo!=null?demo.Stations.Count:-1));
            if(current==null){throw new InvalidOperationException("待ったあとに VirtualObjectLadderDemo が消えました。");}
            demo=current;camera=demo.ViewCamera!=null?demo.ViewCamera:demo.GetComponent<Camera>();
            while(!demo.IsInitialized){yield return null;}

            // ---- 0. 同期の読み戻しと非同期の読み戻し（WebGPU 用）が同じ画像（同じ向き）になること ----
            {
                demo.SetView(4,12);
                yield return Wait(3);
                Texture2D syncImage=PrecisionCapture.Capture(camera,320,180);
                Texture2D asyncImage=null;
                yield return PrecisionCapture.CaptureAsync(camera,320,180,t=>asyncImage=t);
                int different=-1;
                if(asyncImage!=null){
                    Color32[] x=syncImage.GetPixels32(),y=asyncImage.GetPixels32();
                    different=0;
                    for(int i=0;i<x.Length;i++){if(Mathf.Abs(x[i].r-y[i].r)+Mathf.Abs(x[i].g-y[i].g)+Mathf.Abs(x[i].b-y[i].b)>12){different++;}}
                }
                UnityEngine.Object.DestroyImmediate(syncImage);if(asyncImage!=null){UnityEngine.Object.DestroyImmediate(asyncImage);}
                Line("READBACK","differentPixels="+different+" of "+(320*180));
                Check("readback: the asynchronous image has the same orientation as the synchronous one",different>=0&&different<320*180*0.01,"different="+different);
            }

            // ---- 1. 距離の掃引（対数描画）----
            double near=VirtualObjectLadderLayout.NearestDistance,far=VirtualObjectLadderLayout.FarthestDistance;
            Check("radial: starts with the Radial camera enabled",demo.RadialActive,"");
            yield return LadderSweep(demo,camera,"radial");

            // ---- 2. 準備待ち（GameObject を 90 フレーム遅らせる）: 今の段を描き続け、準備が済んだら上がる ----
            {
                demo.SetView(0,far);
                yield return Settle(demo,0,900);
                double d1=VirtualObjectLadderLayout.DistanceForPixels(100,50,camera.pixelHeight);
                demo.SetView(0,d1);
                yield return Settle(demo,0,900);
                Check("waiting: at 100 px the GameObject station is at level 1",demo.ReadRow(0).Level==1,"level="+demo.ReadRow(0).Level);
                demo.ToggleSlowPrepare();
                double d2=VirtualObjectLadderLayout.DistanceForPixels(250,50,camera.pixelHeight);
                demo.SetView(0,d2);
                int heldFrames=0,framesToReach=0;bool alwaysDrawn=true;
                for(int f=0;f<600;f++){
                    yield return null;
                    demo.Apply();
                    VirtualObjectLadderDemo.Row row=demo.ReadRow(0);
                    TrackShown(demo,0);
                    framesToReach++;
                    if(row.Level==2){break;}
                    if(row.Desired==2&&row.Level==1&&!row.DesiredReady){heldFrames++;}
                    if(demo.ShownCount(0)!=1){alwaysDrawn=false;}
                }
                Line("WAITING","heldFrames="+heldFrames+" framesToReach="+framesToReach);
                Check("waiting: level 1 kept drawn while level 2 is being prepared",heldFrames>=40&&alwaysDrawn,"heldFrames="+heldFrames+" alwaysDrawn="+alwaysDrawn);
                Check("waiting: rises to level 2 once ready",demo.ReadRow(0).Level==2,"level="+demo.ReadRow(0).Level);
                demo.ToggleSlowPrepare();
            }

            // ---- 3. Fail Closed ----
            {
                demo.SetView(5,far);
                yield return Settle(demo,5,900);
                demo.SetView(5,VirtualObjectLadderLayout.DistanceForPixels(100,50,camera.pixelHeight));
                yield return Settle(demo,5,900);
                Check("fail closed: level 1 first",demo.ReadRow(5).Level==1,"level="+demo.ReadRow(5).Level);
                demo.ToggleFailure();
                Check("fail closed: failure switch is on",demo.FailureActive,"");
                demo.SetView(5,VirtualObjectLadderLayout.DistanceForPixels(250,50,camera.pixelHeight));
                bool kept=true;string message=null;
                for(int f=0;f<90;f++){
                    yield return null;
                    demo.Apply();
                    TrackShown(demo,5);
                    VirtualObjectLadderDemo.Row row=demo.ReadRow(5);
                    if(row.Level!=1){kept=false;}
                    message=row.Failure??message;
                }
                Line("FAIL_CLOSED","level kept="+kept+" lastFailure="+(message??"(none)"));
                Check("fail closed: the current level is kept while Show fails",kept,"");
                Check("fail closed: the failure is recorded (LastFailure)",!string.IsNullOrEmpty(message),message??"");
                Texture2D held=Shoot(camera,1280,720,"failclosed_held.png");
                int[] heldCounts=CropCounts(held,demo.ReadRow(5).Pixels*720.0/camera.pixelHeight);
                UnityEngine.Object.DestroyImmediate(held);
                Check("fail closed: the level-1 colour is still on the image",VirtualObjectLadderLayout.DominantLevel(heldCounts,15)==1,"crop="+heldCounts[1]+"/"+heldCounts[2]+"/"+heldCounts[3]);
                demo.ToggleFailure();
                yield return Settle(demo,5,300);
                Check("fail closed: rises to level 2 once the failure is cleared",demo.ReadRow(5).Level==2&&demo.ReadRow(5).Failure==null,"level="+demo.ReadRow(5).Level+" failure="+(demo.ReadRow(5).Failure??"null"));
            }

            // ---- 4. ヒステリシス ----
            {
                demo.SetView(6,40);
                yield return Settle(demo,6,300);
                int before=demo.Stations[6].IdealFlips;
                int transitionsBefore=demo.ReadRow(6).Transitions;
                double seconds=EditorTime();
                while(EditorTime()-seconds<12){yield return null;demo.Apply();TrackShown(demo,6);}
                VirtualObjectLadderDemo.Row row=demo.ReadRow(6);
                int flips=demo.Stations[6].IdealFlips-before;
                Line("HYSTERESIS","transitions="+(row.Transitions-transitionsBefore)+" idealFlips="+flips+" level="+row.Level+" px="+F(row.Pixels,"0.0"));
                Check("hysteresis: the level never moves while the pixels stay in the band",row.Transitions==transitionsBefore,"transitions="+(row.Transitions-transitionsBefore));
                Check("hysteresis: without it the ideal level would flip many times (control)",flips>=8,"flips="+flips);
            }

            // ---- 5. 画角が変わっても同じ画素で切り替わる ----
            foreach(double fov in new[]{50.0,30.0,50.0}){
                demo.SetFov(fov);
                yield return null;
                double height=camera.pixelHeight;
                demo.SetView(0,far);
                yield return Settle(demo,0,900);
                demo.SetView(0,VirtualObjectLadderLayout.DistanceForPixels(100,fov,height));
                yield return Settle(demo,0,900);
                int low=demo.ReadRow(0).Level;
                double enter=VirtualObjectLadderLayout.EnterDistance(2,fov,height);
                demo.SetView(0,enter*1.08);
                yield return Settle(demo,0,300);
                int outside=demo.ReadRow(0).Level;
                demo.SetView(0,enter*0.92);
                yield return Settle(demo,0,600);
                int inside=demo.ReadRow(0).Level;
                Line("FOV "+fov.ToString("0",CultureInfo.InvariantCulture),"height="+height+" enterDistance="+F(enter,"0.00")+" level at 100px="+low+" just outside="+outside+" just inside="+inside);
                Check("fov "+fov+": level 1 at 100 px, still 1 just outside the enter pixels, 2 just inside",low==1&&outside==1&&inside==2,"levels "+low+"/"+outside+"/"+inside);
            }
            demo.SetFov(50);

            // ---- 6. VG の床（対数描画）----
            yield return LadderFloor(demo,camera,"radial");

            // ---- 6b. 標準描画（RadialCamera 無効。VO・VG とも描画方式に依らないことの確認）----
            demo.SetRadial(false);
            yield return Wait(3);
            Check("standard: the Radial camera is disabled",!demo.RadialActive,"");
            yield return LadderSweep(demo,camera,"standard");
            yield return LadderFloor(demo,camera,"standard");
            demo.SetRadial(true);
            yield return Wait(3);
            Check("radial again: the Radial camera is enabled",demo.RadialActive,"");

            // ---- 7. Script の開始と終了の回数 ----
            {
                int starts=0,stops=0;
                foreach(LadderScriptToggle toggle in demo.Stations[3].Toggles){if(toggle!=null){starts+=toggle.Starts;stops+=toggle.Stops;}}
                demo.SetView(3,far);
                yield return Settle(demo,3,300);
                int shown=demo.ShownCount(3);
                int startsAfter=0,stopsAfter=0;
                foreach(LadderScriptToggle toggle in demo.Stations[3].Toggles){if(toggle!=null){startsAfter+=toggle.Starts;stopsAfter+=toggle.Stops;}}
                Line("SCRIPT","starts="+starts+" stops="+stops+" afterFar starts="+startsAfter+" stops="+stopsAfter+" shown="+shown);
                Check("script: every start has a matching stop once the level is 0",startsAfter==stopsAfter&&startsAfter>=3&&shown==0,"starts="+startsAfter+" stops="+stopsAfter+" shown="+shown);
            }
            // ---- 8. VO 置換の枠（デバッグ。開発ビルドと Editor だけ）----
            {
                demo.SetView(3,VirtualObjectLadderLayout.DistanceForPixels(100,50,camera.pixelHeight));
                yield return Settle(demo,3,300);
                Check("overlay: off at first",!demo.OverlayShown,"");
                demo.ToggleOverlay();
                for(int f=0;f<20;f++){yield return null;demo.Apply();}
                int drawn=demo.Overlay!=null?demo.Overlay.DrawnCount:-1;
                Line("OVERLAY","shown="+demo.OverlayShown+" drawn="+drawn+" onGuiCalls="+demo.Overlay.OnGuiCalls+" repaints="+demo.Overlay.Repaints+" objects="+demo.Overlay.ObjectCount);
                Check("overlay: toggled on and frames are drawn for the visible objects",demo.OverlayShown&&drawn>=1,"drawn="+drawn);
                demo.ToggleOverlay();
                for(int f=0;f<10;f++){yield return null;}
                Check("overlay: off again draws nothing",!demo.OverlayShown&&demo.Overlay.DrawnCount==0,"drawn="+demo.Overlay.DrawnCount);
            }
            Check("never 0 or 2+ representations drawn at level>=1 (whole run)",ladderBadFrames==0,"badFrames="+ladderBadFrames+"/"+ladderFrames);
        }

        private static IEnumerator LadderSweep(VirtualObjectLadderDemo demo,Camera camera,string mode){
            double near=VirtualObjectLadderLayout.NearestDistance,far=VirtualObjectLadderLayout.FarthestDistance;
            for(int s=0;s<VirtualObjectLadderLayout.StationCount;s++){
                if(s==6){continue;}
                VirtualObjectLadderDemo.Station station=demo.Stations[s];
                if(!station.Enabled){continue;}
                bool coloured=station.Kind==LadderStationKind.GameObject||station.Kind==LadderStationKind.ProceduralMesh||station.Kind==LadderStationKind.Script||station.Kind==LadderStationKind.FailClosed;
                demo.SetView(s,far);
                yield return Settle(demo,s,900);
                int previous=-1;bool monotone=true;int changes=0;bool colourOk=true;
                var trail=new System.Text.StringBuilder();
                for(int pass=0;pass<2;pass++){
                    previous=pass==0?-1:previous;
                    int direction=pass==0?1:-1;
                    for(int k=0;k<LadderSamples;k++){
                        double t=(double)k/(LadderSamples-1);
                        double d=pass==0?far*Math.Pow(near/far,t):near*Math.Pow(far/near,t);
                        demo.SetView(s,d);
                        yield return Settle(demo,s,900);
                        VirtualObjectLadderDemo.Row row=demo.ReadRow(s);
                        if(previous>=0){
                            if((row.Level-previous)*direction<0){monotone=false;}
                            if(row.Level!=previous){changes++;}
                        }
                        previous=row.Level;
                        trail.Append(row.Level);
                        string colourText="";
                        if(coloured){
                            // 新しく Show した実行時の Renderer は、描かれるまで数フレームかかることがある。0.25 秒おきに最大 8 回撮り、描かれるまでの撮り直しの回数を残す。
                            int attempts=0;bool ok=false;int[] counts=null;int dominant=0;
                            while(attempts<8&&!ok){
                                if(attempts>0){yield return Wait(0.25);demo.Apply();}
                                attempts++;
                                Texture2D image=Shoot(camera,1280,720,"sweep_"+mode+"_"+s+"_"+pass+"_"+k+".png");
                                counts=CropCounts(image,row.Pixels*720.0/camera.pixelHeight);
                                UnityEngine.Object.DestroyImmediate(image);
                                dominant=VirtualObjectLadderLayout.DominantLevel(counts,15);
                                // 段 ≥ 1 なら、その段の色が最も多い。段 0 なら、どの段の色も少ない（ほぼ無い）
                                ok=row.Level>=1?dominant==row.Level:counts[1]+counts[2]+counts[3]<15;
                            }
                            if(attempts>maxColourAttempts){maxColourAttempts=attempts;}
                            colourText=" crop="+counts[1]+"/"+counts[2]+"/"+counts[3]+" dominant="+dominant+" attempts="+attempts;
                            if(!ok){colourOk=false;}
                        }
                        Line("SAMPLE "+mode+" "+station.Name+" pass"+pass+" k="+k,"distance="+F(d,"0.00")+" px="+F(row.Pixels,"0.0")+" ideal="+row.Ideal+" desired="+row.Desired+" level="+row.Level
                            +" ready="+row.DesiredReady+" transitions="+row.Transitions+" shown="+demo.ShownCount(s)+colourText);
                    }
                    trail.Append('|');
                }
                Line("TRAIL "+mode+" "+station.Name,trail.ToString());
                Check(mode+" "+station.Name+" sweep monotone (in: non-decreasing, out: non-increasing)",monotone,"trail="+trail);
                Check(mode+" "+station.Name+" reaches the top level up close and level 0 far away",trail.ToString().StartsWith("0",StringComparison.Ordinal)&&trail.ToString().Contains("3|"),"trail="+trail);
                Check(mode+" "+station.Name+" level changes are 3 up and 3 down",changes==6,"changes="+changes);
                if(coloured){Check(mode+" "+station.Name+" the level's colour is on the image (target drawn)",colourOk,"");}
            }
            Line("MAX_COLOUR_ATTEMPTS",maxColourAttempts.ToString(CultureInfo.InvariantCulture));
            Check(mode+" never 0 or 2+ representations drawn at level>=1 (every frame)",ladderBadFrames==0,"badFrames="+ladderBadFrames+"/"+ladderFrames);

        }

        private static IEnumerator LadderFloor(VirtualObjectLadderDemo demo,Camera camera,string mode){
            if(demo.Stations[4].Enabled){
                demo.SetView(4,3);
                yield return Settle(demo,4,1200);
                yield return Wait(2);
                Texture2D floor=Shoot(camera,1280,720,"vgcell_floor_"+mode+".png");
                ImageCounts counts=Count(floor.GetPixels32());
                UnityEngine.Object.DestroyImmediate(floor);
                VirtualObjectLadderDemo.Row row=demo.ReadRow(4);
                Line("VGCELL "+mode,"standardPlacement="+demo.VgPlate.UsesStandardPlacement+" level="+row.Level+" desired="+row.Desired+" ready="+row.DesiredReady+" drawnCells="+demo.VgPlate.LastDrawnCells+" notReady="+demo.VgPlate.LastNotReadyCells+" "+Describe(counts));
                Check(mode+" vgcell: the VG floor is drawn (not just background)",counts.Dark<counts.Total*0.9&&demo.VgPlate.LastDrawnCells>0,Describe(counts)+" drawn="+demo.VgPlate.LastDrawnCells);
                Check(mode+" vgcell: placement matches the rendering mode (radial = Omni placement, standard = Unity world space)",demo.VgPlate.UsesStandardPlacement==(mode=="standard"),"standardPlacement="+demo.VgPlate.UsesStandardPlacement);
                Check(mode+" vgcell: the station reaches the top level once its cells are resident",row.Level==3,"level="+row.Level+" failure="+(row.Failure??"null"));
            }

        }

        private static double EditorTime()=>UnityEditor.EditorApplication.timeSinceStartup;

        // 段が望みの段に落ち着くまで待つ（3 フレーム続けて Desired == Level）。1 フレームごとに「描かれている表現の数」の不変条件も数える。
        private static IEnumerator Settle(VirtualObjectLadderDemo demo,int index,int maxFrames){
            int stable=0;
            for(int f=0;f<maxFrames;f++){
                demo.Apply();
                yield return null;
                TrackShown(demo,index);
                VirtualObjectLadderDemo.Row row=demo.ReadRow(index);
                if(row.Desired==row.Level){if(++stable>=3){yield break;}}else{stable=0;}
            }
        }

        private static void TrackShown(VirtualObjectLadderDemo demo,int index){
            VirtualObjectLadderDemo.Row row=demo.ReadRow(index);
            if(!row.Enabled){return;}
            ladderFrames++;
            int shown=demo.ShownCount(index);
            if(row.Level>=1?shown!=1:shown!=0){ladderBadFrames++;}
        }

        // 画面中央の切り出し（直径 pixels の球の 0.75 倍の半幅）で、段の色の画素を数える。隣のステーションは 10 m 離れているので、この範囲に入らない。
        private static int[] CropCounts(Texture2D image,double sphereDiameterPixels){
            int half=(int)Math.Max(20,Math.Min(image.height/2.0,sphereDiameterPixels*0.75));
            int cx=image.width/2,cy=image.height/2;
            int x0=Math.Max(0,cx-half),y0=Math.Max(0,cy-half);
            int w=Math.Min(image.width-x0,2*half),h=Math.Min(image.height-y0,2*half);
            Color[] cropped=image.GetPixels(x0,y0,w,h);
            return VirtualObjectLadderLayout.CountLevels(Array.ConvertAll(cropped,c=>(Color32)c));
        }
    }
}
