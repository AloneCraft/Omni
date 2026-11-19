using Omni.Moon;
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.EarthToMoon{
    /// <summary>EarthToMoonの固定ピクセルHUDを、Game Viewの下端・右端アンカーへ配置します。</summary>
    internal static class EarthToMoonHudLayout{
        internal const float ButtonWidth=156;
        internal const float ButtonHeight=34;
        internal const float FooterHeight=128;
        internal const float FooterHorizontalInset=42;
        internal const float ProgressHeight=18;
        internal const float HelpHeight=18;
        internal const float CaptionHorizontalInset=160;
        internal const float CaptionFooterGap=27;
        internal const float CaptionBottom=FooterHeight+CaptionFooterGap;

        internal static void ConfigureFooter(VisualElement footer,VisualElement row,Label help){
            if(footer==null){throw new ArgumentNullException(nameof(footer));}
            if(row==null){throw new ArgumentNullException(nameof(row));}
            if(help==null){throw new ArgumentNullException(nameof(help));}

            footer.style.position=Position.Absolute;footer.style.left=0;footer.style.right=0;footer.style.bottom=0;
            footer.style.height=FooterHeight;footer.style.minHeight=FooterHeight;footer.style.maxHeight=FooterHeight;
            footer.style.paddingLeft=FooterHorizontalInset;footer.style.paddingRight=FooterHorizontalInset;
            footer.style.paddingBottom=8;
            // 狭幅では縮小・改行せず、右側をフッター境界で隠します。
            footer.style.overflow=Overflow.Hidden;
            row.style.flexDirection=FlexDirection.Row;row.style.flexWrap=Wrap.NoWrap;row.style.alignItems=Align.FlexStart;row.style.flexShrink=0;
            help.style.whiteSpace=WhiteSpace.NoWrap;help.style.height=HelpHeight;help.style.minHeight=HelpHeight;help.style.maxHeight=HelpHeight;
            help.style.flexShrink=0;help.style.marginBottom=4;
        }

        internal static void ConfigureProgress(VisualElement progress){
            if(progress==null){throw new ArgumentNullException(nameof(progress));}
            progress.style.width=Length.Percent(100);progress.style.alignSelf=Align.Stretch;
            progress.style.height=ProgressHeight;progress.style.minHeight=ProgressHeight;progress.style.maxHeight=ProgressHeight;
            progress.style.flexGrow=1;progress.style.flexShrink=0;
        }

        internal static void ConfigureButton(Button button){
            if(button==null){throw new ArgumentNullException(nameof(button));}
            // 全ボタンを同じ固定クリック領域にし、幅不足時も縮小・折り返しをしません。
            button.style.width=ButtonWidth;button.style.minWidth=ButtonWidth;button.style.maxWidth=ButtonWidth;
            button.style.height=ButtonHeight;button.style.minHeight=ButtonHeight;button.style.maxHeight=ButtonHeight;
            button.style.flexGrow=0;button.style.flexShrink=0;button.style.whiteSpace=WhiteSpace.NoWrap;button.style.marginBottom=7;
        }

        internal static void ConfigureTopLeft(VisualElement element){
            if(element==null){throw new ArgumentNullException(nameof(element));}
            element.style.position=Position.Absolute;element.style.left=FooterHorizontalInset;element.style.top=30;
            element.style.flexShrink=0;element.style.whiteSpace=WhiteSpace.NoWrap;
        }

        internal static void ConfigureTopRight(VisualElement element,float top){
            if(element==null){throw new ArgumentNullException(nameof(element));}
            element.style.position=Position.Absolute;element.style.right=FooterHorizontalInset;element.style.top=top;
            element.style.flexShrink=0;element.style.whiteSpace=WhiteSpace.NoWrap;
        }

        /// <summary>字幕を固定高の下部HUDより一定距離上へ配置します。</summary>
        internal static void ConfigureCaption(Label caption){
            if(caption==null){throw new ArgumentNullException(nameof(caption));}
            caption.style.position=Position.Absolute;caption.style.left=CaptionHorizontalInset;caption.style.right=CaptionHorizontalInset;
            caption.style.bottom=CaptionBottom;caption.style.unityTextAlign=TextAnchor.MiddleCenter;
            // 長い字幕は横幅に合わせて折り返すが、下端と文字サイズは変えません。
            caption.style.whiteSpace=WhiteSpace.Normal;
        }
    }

    /// <summary>EarthToMoon.unityのDemo HUD(UIDocument)。字幕(日英。実行環境の言語、Webは英語のみ)、章送り、月面帰還、Logical計測値を表示します。</summary>
    [ExecuteAlways]
    public sealed class EarthToMoonHud:MonoBehaviour{
        [SerializeField]private EarthToMoonDirector m_Director;
        private EarthToMoonWalker m_Walker;
        private VisualElement m_Root,m_Telemetry,m_Veil;
        private Label m_Mode,m_Chapter,m_Caption,m_Time,m_Metrics,m_Fps,m_Lighting;
        private EarthToMoonPointerSeek m_Progress;
        private Button m_Sequence;
        private Font m_Font;
        private double m_NextUpdate,m_NextFpsUpdate,m_FpsReadyAt;
        private float m_SmoothedFrameSeconds;
        private bool m_PerformanceDiagnosticsHidden;
        internal static bool ShouldHidePerformanceDiagnostics(bool isEditor,float captureDeltaTime){return isEditor&&captureDeltaTime>0;}
        public void Configure(EarthToMoonDirector director){this.m_Director=director;}
        private static string T(string english,string japanese)=>EarthToMoonText.Tr(english,japanese);
        private void OnEnable(){this.Build();}
        private void OnDisable(){if(this.m_Director!=null){this.m_Director.FreeCameraEntered-=this.BlurSeek;}if(this.m_Font!=null){DestroyImmediate(this.m_Font);}this.m_Root=null;}
        private void BlurSeek(){this.m_Progress?.Blur();}
        private void Build(){
            UIDocument doc=this.GetComponent<UIDocument>();if(doc==null||this.m_Director==null){return;}
            this.m_Director.FreeCameraEntered-=this.BlurSeek;this.m_Director.FreeCameraEntered+=this.BlurSeek;
            this.m_Walker=this.m_Director.GetComponent<EarthToMoonWalker>();
            this.m_Root=doc.rootVisualElement;if(this.m_Root==null){return;}this.m_Root.Clear();
            this.m_Root.pickingMode=PickingMode.Ignore;
            // ボタンのマウスオーバー説明（button.tooltip）。
            Omni.OmniHudTooltip.Attach(this.m_Root,fontSize:15);
            // 日本語のときだけOSのフォントを作り、OnDisableで破棄します。英語(Web・日本語以外の環境)はUnity内蔵のフォントで、所有しません。
            if(this.m_Font!=null){DestroyImmediate(this.m_Font);this.m_Font=null;}
            Font font;
            if(EarthToMoonText.Japanese){this.m_Font=Font.CreateDynamicFontFromOSFont(new[]{"Yu Gothic","Meiryo","Arial"},20);font=this.m_Font;}
            else{font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");}
            this.m_Root.style.unityFont=font;this.m_Root.style.color=new Color(0.9f,0.94f,0.97f);
            // 再生開始前の待機中は、粗い地表(海の上に浮いて見えるステーション)を見せないよう画面を覆います。HUDはこの上に描きます。
            this.m_Veil=new VisualElement();this.m_Veil.pickingMode=PickingMode.Ignore;this.m_Veil.style.position=Position.Absolute;
            this.m_Veil.style.left=0;this.m_Veil.style.top=0;this.m_Veil.style.right=0;this.m_Veil.style.bottom=0;
            this.m_Veil.style.backgroundColor=new Color(0.01f,0.015f,0.02f,1);this.m_Veil.style.display=DisplayStyle.None;this.m_Root.Add(this.m_Veil);
            VisualElement top=new VisualElement();EarthToMoonHudLayout.ConfigureTopLeft(top);
            top.pickingMode=PickingMode.Ignore;this.m_Root.Add(top);
            Label brand=Text("O M N I   /   0 . 1",16);brand.style.color=new Color(0.4f,0.88f,0.86f);top.Add(brand);
            top.Add(Text("EARTH TO MOON",36));top.Add(Text(T("FROM AN EQUATORIAL ISLAND TO THE MOON  /  ONE LOGICAL WORLD","赤道の島から月面へ  /  ONE LOGICAL WORLD"),14));
            string gateText="EARTH TO MOON / P1 SKELETON";
            this.m_Mode=Text("CINEMATIC",14);EarthToMoonHudLayout.ConfigureTopRight(this.m_Mode,36);
            this.m_Mode.style.color=new Color(0.4f,0.88f,0.86f);this.m_Root.Add(this.m_Mode);
            Label gate=Text(gateText,12);EarthToMoonHudLayout.ConfigureTopRight(gate,62);this.m_Root.Add(gate);
            this.m_Fps=Text("FPS  --\nFRAME  -- ms",13);EarthToMoonHudLayout.ConfigureTopRight(this.m_Fps,86);
            // FPS表示だけは明示的な改行で三行表示を維持します。
            this.m_Fps.style.whiteSpace=WhiteSpace.Normal;this.m_Fps.style.unityTextAlign=TextAnchor.UpperRight;this.m_Fps.style.color=new Color(0.4f,0.88f,0.86f);this.m_Root.Add(this.m_Fps);
            this.m_SmoothedFrameSeconds=0;this.m_FpsReadyAt=UnityEngine.Time.realtimeSinceStartupAsDouble+1;this.m_NextFpsUpdate=this.m_FpsReadyAt;
            // URP Forward で一括描画を止めているときだけ、その理由を右上に出す（標準の URP の制限の説明）。
            this.m_Lighting=Text("",12);EarthToMoonHudLayout.ConfigureTopRight(this.m_Lighting,150);
            this.m_Lighting.style.whiteSpace=WhiteSpace.Normal;this.m_Lighting.style.maxWidth=440;this.m_Lighting.style.unityTextAlign=TextAnchor.UpperRight;
            this.m_Lighting.style.color=new Color(1f,0.78f,0.4f);this.m_Lighting.style.display=DisplayStyle.None;this.m_Root.Add(this.m_Lighting);
            this.m_Chapter=Text("",18);this.m_Chapter.style.position=Position.Absolute;this.m_Chapter.style.left=EarthToMoonHudLayout.FooterHorizontalInset;this.m_Chapter.style.top=145;
            this.m_Chapter.style.flexShrink=0;this.m_Chapter.style.whiteSpace=WhiteSpace.NoWrap;this.m_Root.Add(this.m_Chapter);
            this.m_Caption=Text("",24);EarthToMoonHudLayout.ConfigureCaption(this.m_Caption);
            this.m_Caption.style.whiteSpace=WhiteSpace.Normal;this.m_Caption.style.backgroundColor=new Color(0.015f,0.025f,0.04f,0.84f);
            this.m_Caption.style.paddingTop=12;this.m_Caption.style.paddingBottom=12;this.m_Root.Add(this.m_Caption);
            VisualElement bottom=new VisualElement();
            bottom.style.backgroundColor=new Color(0.015f,0.025f,0.04f,0.93f);
            this.m_Root.Add(bottom);
            this.m_Progress=new EarthToMoonPointerSeek((float)this.m_Director.Duration);this.m_Progress.style.marginTop=10;
            EarthToMoonHudLayout.ConfigureProgress(this.m_Progress);
            this.m_Progress.Requested=seconds=>this.m_Director.PointerSeek(seconds);
            this.m_Progress.DragChanged=drag=>this.m_Director.PointerSeeking=drag;bottom.Add(this.m_Progress);
            bottom.RegisterCallback<PointerEnterEvent>(e=>this.m_Director.PointerOverUi=true);
            bottom.RegisterCallback<PointerLeaveEvent>(e=>this.m_Director.PointerOverUi=false);
            VisualElement row=new VisualElement();row.style.marginTop=8;bottom.Add(row);
            this.AddButton(row,T("Play / Pause","再生 / 一時停止"),()=>this.m_Director.TogglePause(),T("Pause or resume the cinematic (Space).","演出を一時停止／再開します（Space）。"));
            this.AddButton(row,T("Replay","最初から再生"),()=>this.m_Director.Replay(),T("Restart from the beginning (R).","最初から再生し直します（R）。"));
            this.AddButton(row,T("Free cam / Float","自由カメラ / 浮遊"),()=>this.m_Director.EnterFree(),T("Leave the cinematic and fly freely with WASD and Q/E. Press G within 2 km of the surface to walk.","演出をやめて、WASD と Q/E で自由に飛びます。地表から 2 km 以内で G を押すと歩けます。"));
            this.AddButton(row,T("Back to cinematic","演出へ復帰"),()=>this.m_Director.ResumeCinematic(),T("Return to the cinematic by retracing the path you flew.","飛んだ経路をそのまま戻って、演出へ復帰します。"));
            this.m_Sequence=this.AddButton(row,T("Check lunar side","月側を確認"),()=>{this.m_Director.SelectSequence(!this.m_Director.Definition.LunarPreview);this.m_Progress.highValue=(float)this.m_Director.Duration;},T("Switch to the lunar-side sequence to check the Moon. Press again to return to the main sequence.","月側の確認用の演出へ切り替えます。もう一度押すと本編へ戻ります。"));
            this.AddButton(row,T("Telemetry","計測値"),()=>{this.m_Telemetry.style.display=DisplayStyle.Flex;},T("Show the measured values (altitude, distance, controls).","計測値（高度・距離・操作の状態）を表示します。"));
            this.m_Time=Text("",13);this.m_Time.style.marginLeft=18;this.m_Time.style.flexShrink=0;this.m_Time.style.marginBottom=7;row.Add(this.m_Time);
            Label help=Text(T("WASD move  |  G walk  |  Q/E up/down  |  Right-drag look  |  Wheel speed  |  Shift boost  |  Space play/pause  |  R restart","WASD 移動  ·  G 歩行  ·  Q/E 上下  ·  右ドラッグ 視点  ·  ホイール 速度  ·  Shift 加速  ·  Space 再生/停止  ·  R 最初から"),13);
            bottom.Add(help);EarthToMoonHudLayout.ConfigureFooter(bottom,row,help);
            this.m_Telemetry=new VisualElement();EarthToMoonHudLayout.ConfigureTopRight(this.m_Telemetry,165);
            this.m_Telemetry.style.backgroundColor=new Color(0.01f,0.02f,0.03f,0.8f);this.m_Telemetry.style.paddingLeft=14;this.m_Telemetry.style.paddingRight=14;
            this.m_Metrics=Text("",14);this.m_Telemetry.Add(this.m_Metrics);this.m_Telemetry.style.display=DisplayStyle.None;this.m_Root.Add(this.m_Telemetry);
        }
        private static Label Text(string value,int size){Label l=new Label(value);l.style.fontSize=size;l.pickingMode=PickingMode.Ignore;return l;}
        private Button AddButton(VisualElement row,string title,Action action,string tip=null){
            Button b=new Button(action){text=title,tooltip=tip};b.focusable=false;b.tabIndex=-1;b.style.marginRight=7;b.style.paddingLeft=13;b.style.paddingRight=13;
            b.style.backgroundColor=new Color(0.08f,0.16f,0.2f);b.style.color=Color.white;b.style.fontSize=13;
            EarthToMoonHudLayout.ConfigureButton(b);row.Add(b);return b;
        }
        private void Update(){
            if(this.m_Director==null){return;}if(this.m_Root==null||this.m_Root.childCount==0){this.Build();}
            this.UpdateFrameRate();
            if(this.m_Root==null||UnityEngine.Time.realtimeSinceStartupAsDouble<this.m_NextUpdate){return;}
            this.m_NextUpdate=UnityEngine.Time.realtimeSinceStartupAsDouble+0.1;
            bool lightingNotice=Omni.BatchRendering.OmniForwardLightingNotice.IsActive;
            this.m_Lighting.style.display=lightingNotice?DisplayStyle.Flex:DisplayStyle.None;
            if(lightingNotice){this.m_Lighting.text=Omni.BatchRendering.OmniForwardLightingNotice.Text(EarthToMoonText.Japanese);}
            EarthToMoonDefinition d=this.m_Director.Definition;
            // 章は Timeline のアセットの字幕のクリップから求め(クリップが正本)、章名と字幕は章番号から実行環境の言語で引きます。
            bool hasChapter=this.m_Director.TryChapterAt(this.m_Director.TimeSeconds,out int chapter,out int ordinal);
            this.m_Chapter.text=hasChapter?$"{ordinal+1:00}  /  {EarthToMoonRideModel.Title(chapter)}":"";
            if(this.m_Sequence!=null){
                if(d.LunarPreview){this.m_Sequence.text=T("Back to main","本編へ戻る");}else{this.m_Sequence.text=T("Check lunar side","月側を確認");}
            }
            this.m_Mode.text=T("MAIN / AUTO","本編 / 自動移動");if(d.LunarPreview){this.m_Mode.text=T("LUNAR CHECK / AUTO","月側確認 / 自動移動");}this.m_Caption.text=hasChapter?EarthToMoonRideModel.Caption(chapter):"";
            if(!this.m_Director.Playing){
                if(d.LunarPreview){this.m_Mode.text=T("LUNAR CHECK / PAUSED","月側確認 / 一時停止");}else{this.m_Mode.text=T("MAIN / PAUSED","本編 / 一時停止");}
            }
            if(this.m_Director.Free){this.m_Mode.text=T("FREE CAM / FLOAT","自由カメラ / 浮遊");this.m_Caption.text=T("Float out of the interior with WASD and Q/E. Press G within 2 km of the surface to walk. 'Back to cinematic' retraces the same path.","WASD・Q/Eで室内から外へ浮遊できます。地表から2km以内でGを押すと歩けます。「演出へ復帰」で同じ経路を戻ります。");}
            if(this.m_Director.Free&&this.m_Walker!=null){
                if(this.m_Walker.Active){
                    this.m_Mode.text=T("FREE CAM / WALK","自由カメラ / 歩行");
                    this.m_Caption.text=T("Walk with WASD, run with Shift, jump with Space. Look around with right-drag, press G to float again.","WASDで歩き、Shiftで走り、Spaceで跳びます。右ドラッグで見回し、Gで浮遊へ戻ります。");
                    if(this.m_Walker.OnMoon){this.m_Caption.text=T("Walking on the Moon (gravity is about 1/6 of Earth's). Hop along with WASD, press G to float again.","月面を歩いています(重力は地球の約1/6)。WASDで跳ねながら進み、Gで浮遊へ戻ります。");}
                }else if(this.m_Walker.LastRefusal.Length>0){
                    this.m_Caption.text=this.m_Walker.LastRefusal;
                }
            }
            if(this.m_Director.Returning){this.m_Mode.text=T("RETURNING TO CINEMATIC","演出へ復帰中");this.m_Caption.text=T("Retracing the recorded path.","記録した経路を戻っています。");}
            if(this.m_Director.WarmingUp){this.m_Mode.text=T("PREPARING","準備中");this.m_Caption.text=T("Loading surface detail. Playback starts when ready.","地表の詳細を読み込んでいます。準備ができると再生を始めます。");}
            if(this.m_Director.WarmingUp){this.m_Veil.style.display=DisplayStyle.Flex;}else{this.m_Veil.style.display=DisplayStyle.None;}
            this.m_Progress.SetValueWithoutNotify((float)this.m_Director.TimeSeconds);
            this.m_Time.text=$"{this.m_Director.TimeSeconds:000.0} / {d.Duration:000} s";
            string surface=string.Empty;
            if(this.m_Director.MoonSurface!=null){var lod=this.m_Director.MoonSurface.Diagnostics;surface=T($"\nMoon VG level {lod.DeepestLevel}  cells {lod.DrawnCells}  pending {lod.NotReadyCells}",$"\n月面 VG 階層 {lod.DeepestLevel}  Cell {lod.DrawnCells}  未準備 {lod.NotReadyCells}");}
            this.m_Metrics.text=T(
                $"LOGICAL WORLD\nAbove surface {this.m_Director.EarthAltitude/1000:N2} km\nAbove Moon {this.m_Director.Altitude:N2} m\nFrom Earth center {this.m_Director.DistanceFromEarth/1000:N1} km\nControl speed {this.m_Director.Speed:N2} m/s{surface}",
                $"LOGICAL WORLD\n地表から {this.m_Director.EarthAltitude/1000:N2} km\n月面から {this.m_Director.Altitude:N2} m\n地球中心から {this.m_Director.DistanceFromEarth/1000:N1} km\n操作速度 {this.m_Director.Speed:N2} m/s{surface}");
        }
        /// <summary>瞬間値のちらつきを避けるため、非スケール時間を0.5秒の指数移動平均で表示します。</summary>
        private void UpdateFrameRate(){
            if(this.m_Fps==null||!Application.isPlaying){return;}
            bool hideDiagnostics=ShouldHidePerformanceDiagnostics(Application.isEditor,UnityEngine.Time.captureDeltaTime);
            if(hideDiagnostics!=this.m_PerformanceDiagnosticsHidden){
                this.m_PerformanceDiagnosticsHidden=hideDiagnostics;
                if(hideDiagnostics){this.m_Fps.style.display=DisplayStyle.None;}else{this.m_Fps.style.display=DisplayStyle.Flex;}
                this.m_SmoothedFrameSeconds=0;
                double resetAt=UnityEngine.Time.realtimeSinceStartupAsDouble;
                this.m_FpsReadyAt=resetAt+1;
                this.m_NextFpsUpdate=this.m_FpsReadyAt;
                this.m_Fps.text="FPS  --\nFRAME  -- ms";
            }
            if(hideDiagnostics){return;}
            float delta=UnityEngine.Time.unscaledDeltaTime;if(delta<=0||!float.IsFinite(delta)){return;}
            float alpha=1-Mathf.Exp(-delta/0.5f);
            if(this.m_SmoothedFrameSeconds<=0){this.m_SmoothedFrameSeconds=delta;}else{this.m_SmoothedFrameSeconds=Mathf.Lerp(this.m_SmoothedFrameSeconds,delta,alpha);}
            double now=UnityEngine.Time.realtimeSinceStartupAsDouble;if(now<this.m_NextFpsUpdate){return;}this.m_NextFpsUpdate=now+0.25;
            if(now<this.m_FpsReadyAt||this.m_SmoothedFrameSeconds<=0){this.m_Fps.text="FPS  --\nFRAME  -- ms";return;}
            float fps=1/this.m_SmoothedFrameSeconds,ms=this.m_SmoothedFrameSeconds*1000;
            string environment=string.Empty;if(Application.isEditor){environment="EDITOR / ";}
            string value=$"FPS  {fps:0.0}\nFRAME  {ms:0.0} ms\n{environment}{this.m_Director.FramePacingLabel}";
            if(this.m_Fps.text!=value){this.m_Fps.text=value;}
            if(fps>=59.5f){this.m_Fps.style.color=new Color(0.4f,0.88f,0.86f);}
            else if(fps>=55){this.m_Fps.style.color=new Color(1f,0.78f,0.25f);}
            else{this.m_Fps.style.color=new Color(1f,0.34f,0.3f);}
        }
    }
}
