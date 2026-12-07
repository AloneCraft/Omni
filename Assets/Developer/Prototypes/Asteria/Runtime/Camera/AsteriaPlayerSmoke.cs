#if !UNITY_WEBGL
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// Player の受入用の自動撮影（コマンドライン引数 -asteria-smoke &lt;出力フォルダ&gt; のときだけ動く。通常の起動では何もしない）。
    /// 起動から地表の LOD が落ち着くまで待ち、遠景（初期のカメラ）→ 地面の近く（自由カメラの Teleport）→ 空中通路の順に PNG を保存し、
    /// フレーム時間（平均・最大・99 パーセンタイル）と近景の区画の数を smoke.txt に書いて終了する（終了コード 0）。
    /// 失敗（参照が無い、例外）は smoke.txt に書いて終了コード 1。
    /// </summary>
    public sealed class AsteriaPlayerSmoke:MonoBehaviour{
        private const string Flag="-asteria-smoke";
        private string folder;
        private readonly StringBuilder report=new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize(){
            string[] args=Environment.GetCommandLineArgs();
            int at=Array.IndexOf(args,Flag);
            if(at<0||at+1>=args.Length){return;}
            var go=new GameObject("AsteriaPlayerSmoke"){hideFlags=HideFlags.DontSave};
            DontDestroyOnLoad(go);
            go.AddComponent<AsteriaPlayerSmoke>().folder=args[at+1];
        }

        private IEnumerator Start(){
            Directory.CreateDirectory(this.folder);
            int exit=0;
            while(AsteriaContentGate.Pending){yield return null;}   // 配信の声が届くまで待つ（届かなければ Failed のまま進み、音声の無い台詞が報告に出る）
            yield return this.Run(e=>exit=e);
            File.WriteAllText(Path.Combine(this.folder,"smoke.txt"),this.report.ToString());
            Application.Quit(exit);
        }

        private IEnumerator Run(Action<int> done){
            AsteriaFreeCamera free=FindAnyObjectByType<AsteriaFreeCamera>();
            AsteriaShading shading=FindAnyObjectByType<AsteriaShading>();
            AsteriaGroundScatter scatter=FindAnyObjectByType<AsteriaGroundScatter>();
            // -asteria-detail off で、リングと都市の詳細（試験）を止める（基準の計測。A/B の片側）。既定は on
            string[] arguments=Environment.GetCommandLineArgs();
            int detailAt=Array.IndexOf(arguments,"-asteria-detail");
            bool detailOn=!(detailAt>=0&&detailAt+1<arguments.Length&&arguments[detailAt+1]=="off");
            AsteriaRingDetail ringDetail=FindAnyObjectByType<AsteriaRingDetail>();
            AsteriaCity city=FindAnyObjectByType<AsteriaCity>();
            if(ringDetail!=null){ringDetail.DetailEnabled=detailOn;}
            if(city!=null){city.DetailEnabled=detailOn;}
            // -asteria-kit off で、キット（都市の外装・近景の細部・リングの中間の段・副塔）を止める（A/B の片側）。既定は on
            int kitAt=Array.IndexOf(arguments,"-asteria-kit");
            bool kitOn=!(kitAt>=0&&kitAt+1<arguments.Length&&arguments[kitAt+1]=="off");
            AsteriaLandmarks landmarks=FindAnyObjectByType<AsteriaLandmarks>();
            if(ringDetail!=null){ringDetail.KitEnabled=kitOn;}
            if(city!=null){city.ShellEnabled=kitOn;city.NearEnabled=kitOn;}
            if(landmarks!=null){landmarks.KitSecondaries=kitOn;}
            this.report.AppendLine(FormattableString.Invariant($"kit={(kitOn?"on":"off")} cityShellAvailable={city!=null&&city.ShellAvailable} tier={city?.ShellTier} spireKitAvailable={landmarks!=null&&landmarks.KitAvailable}"));
            this.report.AppendLine(FormattableString.Invariant($"detail={(detailOn?"on":"off")} ringDetailFound={ringDetail!=null} cityFound={city!=null} radialRenderers={Omni.BatchRendering.RadialBatchRendererRegistry.RegisteredRendererCount}"));
            this.report.AppendLine(FormattableString.Invariant($"api={SystemInfo.graphicsDeviceType} device={SystemInfo.graphicsDeviceName} resolution={Screen.width}x{Screen.height}"));
            if(free==null||shading==null||free.Model==null){
                this.report.AppendLine("FAIL: AsteriaFreeCamera / AsteriaShading / モデルがありません。");
                done(1);yield break;
            }
            yield return this.Settle(30);
            yield return this.Capture("01_far",scatter,null);
            // 地面の近く: 自由カメラの Teleport（広場の上、北緯 0.05°・東経 0.12°。中央都市区の中なので地面から 1.7 m まで降りられる。東を向いて少し下）
            AsteriaFrames.BodyFromLatLon(0.05,0.12,out double ux,out double uy,out double uz);
            double ground=free.Model.GroundHeightAt(ux,uy,uz);
            double r=shading.Layout.Radius+ground+1.7;
            free.Teleport(ux*r,uy*r,uz*r,Math.PI/2,-0.12);
            yield return this.Settle(40);
            yield return this.Capture("02_ground",scatter,free);
            if(city!=null){this.report.AppendLine(FormattableString.Invariant($"02_ground kitShell shown={city.ShellShown} triangles={city.ShellTriangles} kitNear shown={city.NearShown} triangles={city.NearTriangles} rebuilds={city.NearRebuilds} maxCallMs={city.NearMaxCallMilliseconds:0.0}"));}
            // 都市の外（北緯 10°・東経 20°）へ移り、下限（20 km）で止まること
            AsteriaFrames.BodyFromLatLon(10,20,out double ox,out double oy,out double oz);
            double outsideGround=free.Model.GroundHeightAt(ox,oy,oz);
            double outsideRadius=shading.Layout.Radius+outsideGround+1.7;
            free.Teleport(ox*outsideRadius,oy*outsideRadius,oz*outsideRadius,Math.PI/2,-0.12);
            yield return this.Settle(10);
            yield return this.Capture("02b_outside_floor",scatter,free);
            if(!free.GoToWalkway(0)){this.report.AppendLine("FAIL: 空中通路へ移れません。");done(1);yield break;}
            yield return this.Settle(20);
            yield return this.Capture("03_walkway",scatter,free);
            // 移民船のそば（船の右 300 m、船を見る）
            AsteriaColonyShip ship=FindAnyObjectByType<AsteriaColonyShip>();
            if(ship!=null&&AsteriaMath.TryGetWorldPosition(ship.transform,out Omni.Logical.Position3 shipPosition)&&AsteriaMath.TryGetWorldPosition(shading.transform,out Omni.Logical.Position3 planetPosition)&&
               AsteriaMath.TryDifference(shipPosition,planetPosition,out double sx,out double sy,out double sz)){
                Vector3 right=ship.transform.rotation*Vector3.right;
                double cx=sx+right.x*300,cy=sy+right.y*300,cz=sz+right.z*300;
                double cr=Math.Sqrt(cx*cx+cy*cy+cz*cz);
                AsteriaFreeCameraModel.Basis(cx/cr,cy/cr,cz/cr,out double ex,out double ey,out double ez,out double nx,out double ny,out double nz);
                double dx=sx-cx,dy=sy-cy,dz=sz-cz,dl=Math.Sqrt(dx*dx+dy*dy+dz*dz);
                dx/=dl;dy/=dl;dz/=dl;
                free.Teleport(cx,cy,cz,Math.Atan2(dx*ex+dy*ey+dz*ez,dx*nx+dy*ny+dz*nz),Math.Asin(Math.Clamp(dx*cx/cr+dy*cy/cr+dz*cz/cr,-1,1)));
                yield return this.Settle(10);
                yield return this.Capture("04_ship",scatter,null);
                this.report.AppendLine(string.Format(CultureInfo.InvariantCulture,"ship level={0} pixels={1:0.#} triangles={2}",ship.CurrentLevel,ship.LastPixels,ship.TriangleCount));
                // 動きの中の見え方: 船の前方（プラズマの皿とレーザーの根元が入る位置）から、連続する 6 フレーム（皿の捨てる画素が替わる。平均で半透明になるか）と、レーザーの発射の周期（12 秒）の 4 点を撮る
                Vector3 shipRotationRight=ship.transform.rotation*new Vector3(55,18,95),shipRotationTarget=ship.transform.rotation*new Vector3(0,0,115);
                double mx=sx+shipRotationRight.x,my=sy+shipRotationRight.y,mz=sz+shipRotationRight.z;
                double mr=Math.Sqrt(mx*mx+my*my+mz*mz);
                AsteriaFreeCameraModel.Basis(mx/mr,my/mr,mz/mr,out double mex,out double mey,out double mez,out double mnx,out double mny,out double mnz);
                double ldx=sx+shipRotationTarget.x-mx,ldy=sy+shipRotationTarget.y-my,ldz=sz+shipRotationTarget.z-mz,ll=Math.Sqrt(ldx*ldx+ldy*ldy+ldz*ldz);
                ldx/=ll;ldy/=ll;ldz/=ll;
                free.Teleport(mx,my,mz,Math.Atan2(ldx*mex+ldy*mey+ldz*mez,ldx*mnx+ldy*mny+ldz*mnz),Math.Asin(Math.Clamp(ldx*mx/mr+ldy*my/mr+ldz*mz/mr,-1,1)));
                yield return this.Settle(5);
                for(int i=0;i<6;i++){yield return this.Capture("04m_"+i,scatter,null);}
                for(int i=0;i<4;i++){
                    yield return this.Settle(3f);
                    yield return this.Capture("04l_"+i,scatter,null);
                    this.report.AppendLine(string.Format(CultureInfo.InvariantCulture,"04l_{0} time={1:0.#}s",i,Time.timeSinceLevelLoad));
                }
            }else{
                this.report.AppendLine("ship: 見つかりません。");
            }
            // 物語の進行: 発着台の場面（C4-1「マスクは外すな」、506 秒開始）の途中から、語りとカメラを一緒に始める。字幕・クレジットが画面に出て、音声が鳴っていることを撮る
            AsteriaStoryDirector story=FindAnyObjectByType<AsteriaStoryDirector>();
            AsteriaNarration narration=FindAnyObjectByType<AsteriaNarration>();
            if(story!=null&&narration!=null&&story.PlayFrom(507.5)){
                // 声が実際に鳴ることを先に見る（配信の声でも埋め込みでも同じ。鳴らなければ音声の無い台詞として報告に残る）
                bool audioSeen=false;float audioWatch=Time.realtimeSinceStartup;
                while(Time.realtimeSinceStartup-audioWatch<1f){if(narration.IsAudioPlaying){audioSeen=true;break;}yield return null;}
                this.report.AppendLine("voice: audioSeen="+audioSeen+" contentClips="+AsteriaContentGate.LoadedClips+" contentFailed="+AsteriaContentGate.Failed+" embeddedClips="+narration.EmbeddedClipCount);
                yield return this.Settle(1.5f);
                this.report.AppendLine(string.Format(CultureInfo.InvariantCulture,"story active={0} shot={1} narration clock={2:0.##}s id={3} audioPlaying={4} japanese={5} missingClips={6} subtitle={7}",story.Active,story.CurrentShotName,narration.ClockSeconds,narration.CurrentId,narration.IsAudioPlaying,narration.Japanese,narration.MissingClips,narration.CurrentSubtitle));
                yield return this.Capture("05_story_subtitle",scatter,null);
                story.Stop();
            }else{
                this.report.AppendLine("story: 開始できません。");
            }
            // スウォーム（A3、84〜100 秒）: 近くの板が BRG へ登録され、描かれていることを撮る
            AsteriaSwarm swarm=FindAnyObjectByType<AsteriaSwarm>();
            AsteriaAmbientMusic music=FindAnyObjectByType<AsteriaAmbientMusic>();
            if(story!=null&&narration!=null&&story.PlayFrom(90)){
                yield return this.Settle(2.5f);
                this.report.AppendLine(string.Format(CultureInfo.InvariantCulture,"swarm shot={0} clock={1:0.##}s active={2} triangles={3} musicGain={4:0.###}",story.CurrentShotName,narration.ClockSeconds,swarm!=null?swarm.ActiveCount:-1,swarm!=null?swarm.TriangleCount:-1,music!=null?music.CurrentGain:-1f));
                yield return this.Capture("06_swarm",scatter,null);
                story.Stop();
            }else{
                this.report.AppendLine("swarm: 開始できません。");
            }
            // 送電中継（A4。視野角を絞った後のビーム）と着陸艇（分離 B2、降下 B3、着陸 C3）: 登録され、描かれていることを撮る
            AsteriaRelay relayComponent=FindAnyObjectByType<AsteriaRelay>();
            AsteriaLander landerComponent=FindAnyObjectByType<AsteriaLander>();
            foreach((string name,double from) in new[]{("08_relay_plate",106.0),("09_relay_beam",122.5),("10_lander_separation",240.0),("11_lander_descent",290.0),("12_lander_landing",493.0)}){
                if(story==null||narration==null||!story.PlayFrom(from)){this.report.AppendLine(name+": 開始できません。");continue;}
                yield return this.Settle(2.0f);
                this.report.AppendLine(string.Format(CultureInfo.InvariantCulture,"{0} shot={1} clock={2:0.##}s relay={3} lander={4} thrust={5:0.##} lift={6:0.##} voiceTreatment={7}",name,story.CurrentShotName,narration.ClockSeconds,relayComponent!=null&&relayComponent.Registered,landerComponent!=null&&landerComponent.Visible,landerComponent!=null?landerComponent.Thrust:-1f,landerComponent!=null?landerComponent.Lift:-1f,narration.CurrentTreatment.LowPassHz));
                yield return this.Capture(name,scatter,null);
                story.Stop();
            }
            // エンディング: D1 の終わり（暗転とタイトルの基準 EndingTime）の 7 秒前から流し、暗転とタイトルカードが出るところまで進めて撮る（タイトルカードは OnGUI）
            if(story!=null&&narration!=null&&story.PlayFrom(AsteriaStoryTimeline.EndingTime-7)){
                yield return this.Settle(4.5f);
                this.report.AppendLine(string.Format(CultureInfo.InvariantCulture,"ending shot={0} clock={1:0.##}s fade={2:0.###} musicGain={3:0.###}",story.CurrentShotName,narration.ClockSeconds,AsteriaStoryDirector.EndingFade(narration.ClockSeconds),music!=null?music.CurrentGain:-1f));
                yield return this.Capture("07_ending",scatter,null);
                yield return this.Settle(3f);
                yield return this.Capture("07b_ending_title",scatter,null);
                this.report.AppendLine(string.Format(CultureInfo.InvariantCulture,"ending after D1: style={0} active={1} ended={2} shot={3} clock={4:0.##}s fade={5:0.###} title={6:0.###}",AsteriaStoryDirector.EndingStyle,story.Active,story.Ended,story.CurrentShotName,narration.ClockSeconds,AsteriaStoryDirector.EndingFade(narration.ClockSeconds),AsteriaStoryDirector.EndingTitleAlpha(narration.ClockSeconds)));
                story.Stop();
            }else{
                this.report.AppendLine("ending: 開始できません。");
            }
            // D2（夜の街へ）: 降下の途中（昇降台と夜の通り）と、終わり（自由カメラの歩行へ渡る）を撮る
            AsteriaLandmarks elevator=FindAnyObjectByType<AsteriaLandmarks>();
            AsteriaStreet streetObject=FindAnyObjectByType<AsteriaStreet>();
            foreach((string name,double from,float settle) in new[]{("07c_descent",AsteriaStoryTimeline.EndingTime+22.0,2.0f),("07d_walk",AsteriaStoryTimeline.Duration-1.0,3.0f)}){
                if(story==null||narration==null||!story.PlayFrom(from)){this.report.AppendLine(name+": 開始できません。");continue;}
                yield return this.Settle(settle);
                this.report.AppendLine(string.Format(CultureInfo.InvariantCulture,"{0} shot={1} clock={2:0.##}s active={3} ended={4} elevator={5:0.##}m street={6} walking={7} heightAboveFloor={8:0.###}m",name,story.CurrentShotName,narration.ClockSeconds,story.Active,story.Ended,
                    elevator!=null?elevator.ElevatorHeight:-1,streetObject!=null&&streetObject.Shown,free!=null&&free.Walking,free!=null&&free.Model!=null?free.Model.HeightAboveFloor:double.NaN));
                yield return this.Capture(name,scatter,null);
                story.Stop();
            }
            // D2 が残した変更（夜の通り・降りた昇降台・夜の主星・歩行）を戻す。戻さないと、続く 13_spire 以降の撮影と計測が、通りを置いたまま・台を下ろしたまま・主星を夜のまま行われる
            if(story!=null){story.RestoreStage();}
            free?.ExitWalk();
            this.report.AppendLine(FormattableString.Invariant($"restore street={(streetObject!=null&&streetObject.Shown)} elevator={(elevator!=null?elevator.ElevatorHeight:-1):0.##}m top={(elevator!=null?elevator.ElevatorTopHeight:-1):0.##}m subsolar={(shading!=null?shading.SubsolarPoint.ToString("0.###",CultureInfo.InvariantCulture):"none")} walking={free!=null&&free.Walking} storyActive={(story!=null&&story.Active)}"));
            // 副塔（キット）: 中央の塔から東へ約 33 km、高度 8 km から西を見る
            if(landmarks!=null&&free!=null){
                AsteriaFrames.BodyFromLatLon(0,0.3,out double sx0,out double sy0,out double sz0);
                double spireGround=free.Model.GroundHeightAt(sx0,sy0,sz0);
                double spireRadius=shading.Layout.Radius+spireGround+8000;
                free.Teleport(sx0*spireRadius,sy0*spireRadius,sz0*spireRadius,Math.PI*1.5,-0.09);
                yield return this.Settle(6f);
                yield return this.Capture("13_spire",scatter,free);
                this.report.AppendLine(FormattableString.Invariant($"13_spire kitSecondaries={landmarks.KitSecondaries} kitTriangles={landmarks.KitTriangleCount}"));
            }
            // 詳細の試験（リング）: 区画の 12 km 手前から、区画の中心を見る（Editor の ringdetail:12000:0:0 と同じ置き方）
            foreach((string ringName,double ringDistance) in new[]{("09_ring_detail",12000.0),("09b_ring_kit",350000.0)}){
            if(ringDetail!=null&&ringDetail.TryGetTileFrame(AsteriaRingDetail.TrialBays.Length/2,out AsteriaRingPiece ringFrame)&&Camera.main!=null){
                var ringPose=Camera.main.GetComponent<Omni.Logical.Transform>();
                var forward=new Vector3((float)ringFrame.RadialX,(float)ringFrame.RadialY,(float)ringFrame.RadialZ);
                var normal=new Vector3((float)ringFrame.NormalX,(float)ringFrame.NormalY,(float)ringFrame.NormalZ);
                Quaternion tile=Quaternion.LookRotation(forward,normal);
                Vector3 world=tile*Vector3.forward;
                if(ringPose!=null&&AsteriaMath.TryGetWorldPosition(ringDetail.transform,out Omni.Logical.Position3 ringOrigin)&&AsteriaMath.TryGetWorldPosition(ringDetail.transform.parent,out Omni.Logical.Position3 ringParent)&&
                   AsteriaMath.TryDifference(ringOrigin,ringParent,out double rox,out double roy,out double roz)){
                    if(free!=null){free.Release();}
                    ringPose.LocalPosition=AsteriaMath.Vector(rox+ringFrame.X+world.x*ringDistance,roy+ringFrame.Y+world.y*ringDistance,roz+ringFrame.Z+world.z*ringDistance);
                    ringPose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(-world,tile*Vector3.up));
                    ringPose.SyncUnityTransform();
                    Camera.main.fieldOfView=60f;
                    yield return this.Settle(6f);
                    yield return this.Capture(ringName,scatter,null);
                    this.report.AppendLine(FormattableString.Invariant($"{ringName} kit available={ringDetail.KitAvailable} enabled={ringDetail.KitEnabled} shown={ringDetail.KitShownCount} triangles={ringDetail.KitTriangleCount} pixels={ringDetail.NearestPixels:0.0}"));
                    var stats=ringDetail.FrameStatistics();
                    this.report.AppendLine(FormattableString.Invariant($"ringdetail enabled={ringDetail.DetailEnabled} tiles={ringDetail.TileCount} shown={ringDetail.ShownCount} triangles={ringDetail.TriangleCount} resident={ringDetail.ResidentBytes}B buildMs={ringDetail.LastBuildMilliseconds:0.0} pixels={ringDetail.NearestPixels:0.0} radialRenderers={Omni.BatchRendering.RadialBatchRendererRegistry.RegisteredRendererCount} frameStats(n/mean/p95/p99/max)={stats.Count}/{stats.Mean:0.00}/{stats.P95:0.00}/{stats.P99:0.00}/{stats.Max:0.00}"));
                }
            }
            }
            // 詳細の試験（都市）: 名所の塔の区画を、中心の上 25 m から 1.2 km 離れ、仰角 10° で見る（Editor の citydetail:1200:0:10 と同じ置き方）
            foreach((string cityName,double cityDistance,double cityElevation) in new[]{("10_city_detail",1200.0,10.0),("10b_city_near",120.0,15.0)}){
            if(city!=null&&city.TryGetDetailFrame(out AsteriaLocalFrame cityFrame)&&Camera.main!=null){
                var cityPose=Camera.main.GetComponent<Omni.Logical.Transform>();
                Quaternion cityTile=cityFrame.Rotation;
                Vector3 cityUp=cityTile*Vector3.up;
                double elevation=cityElevation*Math.PI/180;
                Vector3 cityWorld=cityTile*new Vector3(0,(float)Math.Sin(elevation),(float)Math.Cos(elevation));
                Vector3 cityTarget=cityUp*25f;
                if(cityPose!=null&&AsteriaMath.TryGetWorldPosition(city.transform,out Omni.Logical.Position3 cityOrigin)&&AsteriaMath.TryGetWorldPosition(city.transform.parent,out Omni.Logical.Position3 cityParent)&&
                   AsteriaMath.TryDifference(cityOrigin,cityParent,out double cox,out double coy,out double coz)){
                    if(free!=null){free.Release();}
                    cityPose.LocalPosition=AsteriaMath.Vector(cox+cityFrame.X+cityTarget.x+cityWorld.x*cityDistance,coy+cityFrame.Y+cityTarget.y+cityWorld.y*cityDistance,coz+cityFrame.Z+cityTarget.z+cityWorld.z*cityDistance);
                    cityPose.LocalRotation=AsteriaMath.Rotation(Quaternion.LookRotation(-cityWorld,cityUp));
                    cityPose.SyncUnityTransform();
                    Camera.main.fieldOfView=60f;
                    yield return this.Settle(8f);
                    yield return this.Capture(cityName,scatter,null);
                    this.report.AppendLine(FormattableString.Invariant($"{cityName} kitShell enabled={city.ShellEnabled} shown={city.ShellShown} triangles={city.ShellTriangles} kitNear enabled={city.NearEnabled} shown={city.NearShown} triangles={city.NearTriangles} rebuilds={city.NearRebuilds} maxCallMs={city.NearMaxCallMilliseconds:0.0}"));
                    this.report.AppendLine(FormattableString.Invariant($"citydetail enabled={city.DetailEnabled} shown={city.DetailShown} triangles={city.DetailTriangles} buildMs(last/total/calls)={city.DetailBuildMilliseconds:0.0}/{city.DetailTotalBuildMilliseconds:0.0}/{city.DetailPrepareCalls} tiles={city.TileCount} buildings={city.BuildingCount} vertices={city.VertexCount} radialRenderers={Omni.BatchRendering.RadialBatchRendererRegistry.RegisteredRendererCount}"));
                }
            }
            }
            done(0);
        }

        /// <summary>秒数だけ待ちながらフレーム時間を測る（平均・最大・99 パーセンタイル）。</summary>
        private IEnumerator Settle(float seconds){
            var samples=new System.Collections.Generic.List<float>();
            float end=Time.realtimeSinceStartup+seconds;
            while(Time.realtimeSinceStartup<end){
                samples.Add(Time.unscaledDeltaTime*1000f);
                yield return null;
            }
            samples.Sort();
            if(samples.Count==0){yield break;}
            float sum=0;foreach(float s in samples){sum+=s;}
            this.report.AppendLine(string.Format(CultureInfo.InvariantCulture,"frames={0} avg={1:0.00}ms p99={2:0.00}ms max={3:0.00}ms",samples.Count,sum/samples.Count,samples[Math.Min(samples.Count-1,(int)(samples.Count*0.99))],samples[samples.Count-1]));
        }

        private IEnumerator Capture(string name,AsteriaGroundScatter scatter,AsteriaFreeCamera free){
            string path=Path.Combine(this.folder,name+".png");
            ScreenCapture.CaptureScreenshot(path);
            yield return new WaitForEndOfFrame();
            yield return null;
            yield return null;
            string tiles=scatter!=null?FormattableString.Invariant($" scatterTiles={scatter.TileCount} scatterVertices={scatter.VertexCount}"):"";
            string height=free!=null&&free.Model!=null?FormattableString.Invariant($" height={free.Model.HeightAboveGround:0.##}m"):"";
            this.report.AppendLine(name+": "+(File.Exists(path)?"saved":"MISSING")+tiles+height);
        }
    }
}
#endif
