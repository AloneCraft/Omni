using System;
using System.Collections.Generic;
using System.Globalization;
using Omni.SolarSystem.Ephemeris;
using UnityEngine;
using UnityEngine.UIElements;

namespace Omni.SolarSystem{
    /// <summary>
    /// SolarSystem.unity の HUD（"SolarSystem HUD" の UIDocument）。UTC 日時・時間倍率・追従中の天体と高度・FPS、時間操作と天体ジャンプの
    /// ボタン、天体名ラベルを表示します。表示は英語で、フォントは Unity 内蔵の LegacyRuntime.ttf を使います（WebGPU でも OS フォント不要）。
    /// 実寸では遠くの天体は画素より小さいので、ラベルと点のマーカーで位置を示します（画面上の半径が大きい天体はマーカーを出しません）。
    /// </summary>
    public sealed class SolarSystemHud:MonoBehaviour{
        [SerializeField]private SolarSystemDirector m_Director;
        private VisualElement m_Root,m_LabelLayer,m_OrbitLayer;
        private readonly List<Vector2>[] m_OrbitLines=new List<Vector2>[SolarBodies.Count];
        private static readonly Color OrbitColor=new Color(0.4f,0.88f,0.86f,0.38f);
        private static readonly Color MoonOrbitColor=new Color(0.75f,0.8f,0.85f,0.3f);
        private Label m_Time,m_Scale,m_Status,m_Fps,m_Warning;
        private Button m_PauseButton;
        private readonly VisualElement[] m_Markers=new VisualElement[SolarBodies.Count];
        private readonly Label[] m_Names=new Label[SolarBodies.Count];
        private readonly SolarSystemLabelPlacement[] m_Placements=new SolarSystemLabelPlacement[SolarBodies.Count];
        private double m_NextUpdate;
        private float m_SmoothedFrameSeconds;
        private static readonly Color Accent=new Color(0.4f,0.88f,0.86f);
        /// <summary>画面上の半径がこの画素数を超えた天体はマーカーを出さず、ラベルだけを円板の上へ置きます。</summary>
        public const float MarkerHideRadiusPixels=20;

        public void Configure(SolarSystemDirector director){this.m_Director=director;}

        private void OnEnable(){this.Build();}
        private void OnDisable(){this.m_Root=null;}

        private void Build(){
            UIDocument document=this.GetComponent<UIDocument>();
            if(document==null||this.m_Director==null){return;}
            this.m_Root=document.rootVisualElement;if(this.m_Root==null){return;}
            this.m_Root.Clear();this.m_Root.pickingMode=PickingMode.Ignore;
            this.m_Root.style.unityFont=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            this.m_Root.style.color=new Color(0.9f,0.94f,0.97f);
            this.m_OrbitLayer=new VisualElement{pickingMode=PickingMode.Ignore};
            this.m_OrbitLayer.style.position=Position.Absolute;this.m_OrbitLayer.style.left=0;this.m_OrbitLayer.style.top=0;
            this.m_OrbitLayer.style.right=0;this.m_OrbitLayer.style.bottom=0;this.m_Root.Add(this.m_OrbitLayer);
            for(int i=0;i<this.m_OrbitLines.Length;i++){this.m_OrbitLines[i]=new List<Vector2>();}
            this.m_OrbitLayer.generateVisualContent+=this.DrawOrbits;
            this.m_LabelLayer=new VisualElement{pickingMode=PickingMode.Ignore};
            this.m_LabelLayer.style.position=Position.Absolute;this.m_LabelLayer.style.left=0;this.m_LabelLayer.style.top=0;
            this.m_LabelLayer.style.right=0;this.m_LabelLayer.style.bottom=0;this.m_Root.Add(this.m_LabelLayer);
            foreach(SolarBody body in SolarBodies.All){
                var marker=new VisualElement{pickingMode=PickingMode.Ignore};
                marker.style.position=Position.Absolute;marker.style.width=10;marker.style.height=10;
                SetBorder(marker,1.5f,Accent);SetRadius(marker,5);
                var name=Text(body.ToString(),13);name.style.position=Position.Absolute;name.style.color=Accent;
                this.m_LabelLayer.Add(marker);this.m_LabelLayer.Add(name);
                this.m_Markers[(int)body]=marker;this.m_Names[(int)body]=name;
            }
            VisualElement top=new VisualElement{pickingMode=PickingMode.Ignore};
            top.style.position=Position.Absolute;top.style.left=42;top.style.top=30;this.m_Root.Add(top);
            Label brand=Text("O M N I   /   S O L A R   S Y S T E M",16);brand.style.color=Accent;top.Add(brand);
            top.Add(Text("REAL SCALE",34));
            top.Add(Text("JPL approximate ephemeris  ·  IAU rotation  ·  NASA imagery",13));
            VisualElement right=new VisualElement{pickingMode=PickingMode.Ignore};
            right.style.position=Position.Absolute;right.style.right=42;right.style.top=30;right.style.alignItems=Align.FlexEnd;this.m_Root.Add(right);
            this.m_Time=Text("",22);right.Add(this.m_Time);
            this.m_Scale=Text("",15);this.m_Scale.style.color=Accent;right.Add(this.m_Scale);
            this.m_Status=Text("",13);this.m_Status.style.unityTextAlign=TextAnchor.UpperRight;this.m_Status.style.whiteSpace=WhiteSpace.Normal;right.Add(this.m_Status);
            this.m_Fps=Text("",12);this.m_Fps.style.marginTop=6;right.Add(this.m_Fps);
            this.m_Warning=Text("",14);this.m_Warning.style.color=new Color(1f,0.45f,0.35f);this.m_Warning.style.marginTop=6;right.Add(this.m_Warning);
            VisualElement bottom=new VisualElement();
            bottom.style.position=Position.Absolute;bottom.style.left=0;bottom.style.right=0;bottom.style.bottom=0;
            bottom.style.paddingLeft=42;bottom.style.paddingRight=42;bottom.style.paddingTop=10;bottom.style.paddingBottom=10;
            bottom.style.backgroundColor=new Color(0.015f,0.025f,0.04f,0.85f);
            bottom.RegisterCallback<PointerEnterEvent>(e=>this.m_Director.PointerOverUi=true);
            bottom.RegisterCallback<PointerLeaveEvent>(e=>this.m_Director.PointerOverUi=false);
            this.m_Root.Add(bottom);
            bottom.RegisterCallback<GeometryChangedEvent>(e=>{
                float height=this.m_Root!=null?this.m_Root.layout.height:0;
                this.m_Director.BottomOccludedFraction=height>0?bottom.layout.height/height:0;
            });
            VisualElement timeRow=Row();bottom.Add(timeRow);
            this.AddButton(timeRow,"<<  Slower",()=>this.m_Director.Clock.Slower(),96);
            this.m_PauseButton=this.AddButton(timeRow,"Pause",()=>this.m_Director.Clock.TogglePause(),80);
            this.AddButton(timeRow,"Faster  >>",()=>this.m_Director.Clock.Faster(),96);
            this.AddButton(timeRow,"Reverse",()=>this.m_Director.Clock.ToggleReverse(),80);
            this.AddButton(timeRow,"Now",()=>this.m_Director.SetEpoch(DateTime.UtcNow),64);
            VisualElement gap=new VisualElement();gap.style.width=24;timeRow.Add(gap);
            foreach(SolarBody body in SolarBodies.Primary){
                SolarBody captured=body;
                this.AddButton(timeRow,body.ToString(),()=>this.m_Director.JumpTo(captured),76);
            }
            VisualElement viewRow=Row();viewRow.style.marginTop=4;bottom.Add(viewRow);
            Label viewTitle=Text("Overview",12);viewTitle.style.width=96;viewRow.Add(viewTitle);
            foreach(SolarBody body in SolarBodies.Primary){
                if(body==SolarBody.Moon){continue;}
                SolarBody captured=body;
                this.AddButton(viewRow,body==SolarBody.Sun?"Whole Sun":body+" orbit",()=>this.m_Director.ShowOverview(captured),body==SolarBody.Sun?84:104);
            }
            this.AddButton(viewRow,"Orbit lines",()=>this.m_Director.OrbitsVisible=!this.m_Director.OrbitsVisible,96);
            Label help=Text("WASD move  ·  Q/E down/up  ·  right-drag look  ·  wheel speed  ·  Shift boost  ·  1-8 planets  9 Moon  0 Sun  ·  Shift+0 whole Sun  Shift+1-8 orbit overview  ·  Esc free flight  ·  , . time scale  ·  / reverse  ·  Space pause  ·  Backspace now  ·  L labels  ·  O orbits",12);
            help.style.marginTop=4;help.style.whiteSpace=WhiteSpace.NoWrap;bottom.Add(help);
        }

        // 1280 幅（WebGPU の受入解像度）では1行に収まらないので折り返します。
        private static VisualElement Row(){var row=new VisualElement();row.style.flexDirection=FlexDirection.Row;row.style.flexWrap=Wrap.Wrap;row.style.alignItems=Align.Center;return row;}
        private static Label Text(string value,int size){var label=new Label(value);label.style.fontSize=size;label.pickingMode=PickingMode.Ignore;label.style.whiteSpace=WhiteSpace.NoWrap;return label;}
        private Button AddButton(VisualElement row,string title,Action action,float width){
            var button=new Button(action){text=title};button.focusable=false;button.tabIndex=-1;
            button.style.width=width;button.style.height=28;button.style.marginRight=6;button.style.fontSize=12;
            button.style.backgroundColor=new Color(0.08f,0.16f,0.2f);button.style.color=Color.white;
            row.Add(button);return button;
        }
        private static void SetBorder(VisualElement element,float width,Color color){
            element.style.borderLeftWidth=width;element.style.borderRightWidth=width;element.style.borderTopWidth=width;element.style.borderBottomWidth=width;
            element.style.borderLeftColor=color;element.style.borderRightColor=color;element.style.borderTopColor=color;element.style.borderBottomColor=color;
        }
        private static void SetRadius(VisualElement element,float radius){
            element.style.borderTopLeftRadius=radius;element.style.borderTopRightRadius=radius;element.style.borderBottomLeftRadius=radius;element.style.borderBottomRightRadius=radius;
        }

        private void Update(){
            if(this.m_Director==null||!this.m_Director.Started){return;}
            if(this.m_Root==null||this.m_Root.childCount==0){this.Build();if(this.m_Root==null){return;}}
            float delta=UnityEngine.Time.unscaledDeltaTime;
            if(delta>0&&float.IsFinite(delta)){this.m_SmoothedFrameSeconds=this.m_SmoothedFrameSeconds<=0?delta:Mathf.Lerp(this.m_SmoothedFrameSeconds,delta,1-Mathf.Exp(-delta/0.5f));}
            double now=UnityEngine.Time.realtimeSinceStartupAsDouble;
            if(now<this.m_NextUpdate){return;}
            this.m_NextUpdate=now+0.1;
            SolarSystemClock clock=this.m_Director.Clock;
            this.m_Time.text=clock.Utc.ToString("yyyy-MM-dd  HH:mm:ss 'UTC'",CultureInfo.InvariantCulture);
            this.m_Scale.text="TIME  "+clock.ScaleLabel;
            this.m_PauseButton.text=clock.Paused?"Play":"Pause";
            SolarSystemCameraController camera=this.m_Director.CameraController;
            double altitude=camera.SurfaceAltitude(camera.Position,this.m_Director,out SolarBody nearest);
            string mode=camera.CurrentMode switch{
                SolarSystemCameraController.Mode.Follow=>"FOLLOWING  "+camera.Target,
                SolarSystemCameraController.Mode.Travel=>"TRAVELLING TO  "+camera.Target,
                _=>"FREE FLIGHT",
            };
            this.m_Status.text=$"{mode}\nNearest  {nearest}  ·  altitude  {FormatDistance(altitude)}\nSpeed  {FormatDistance(camera.LastSpeed)}/s\nSunlight on  {this.m_Director.Lighting.Target}  ({this.m_Director.Lighting.TargetDistance/PlanetEphemeris.AstronomicalUnitMeters:0.000} au)";
            this.m_Fps.text=this.m_SmoothedFrameSeconds>0?$"{1/this.m_SmoothedFrameSeconds:0.0} FPS  ·  {this.m_SmoothedFrameSeconds*1000:0.0} ms":"";
            this.m_Warning.text=clock.RangeLimited?"Ephemeris valid 1900-2050: time stopped at the limit":"";
        }

        private void LateUpdate(){
            if(this.m_Director==null||!this.m_Director.Started||this.m_LabelLayer==null){return;}
            this.UpdateOrbits();
            bool show=this.m_Director.LabelsVisible;
            this.m_LabelLayer.style.display=show?DisplayStyle.Flex:DisplayStyle.None;
            if(!show){return;}
            Camera camera=this.m_Director.RenderCamera;
            if(camera==null||this.m_Root.panel==null){return;}
            SolarSystemLabelProjection.Project(this.m_Director.CameraController.Position,this.m_Director.CameraController.Rotation,
                camera.fieldOfView,camera.pixelWidth,camera.pixelHeight,this.m_Director,this.m_Placements);
            Rect pixelRect=camera.pixelRect;
            foreach(SolarBody body in SolarBodies.All){
                int i=(int)body;
                SolarSystemLabelPlacement placement=this.m_Placements[i];
                VisualElement marker=this.m_Markers[i];Label name=this.m_Names[i];
                if(!placement.Visible||(SolarBodies.IsSatellite(body)&&!this.SatelliteLabelVisible(body))){marker.style.display=DisplayStyle.None;name.style.display=DisplayStyle.None;continue;}
                Vector2 screen=new Vector2(placement.X+pixelRect.x,placement.Y+(Screen.height-pixelRect.yMax));
                Vector2 panel=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,screen);
                bool large=placement.RadiusPixels>MarkerHideRadiusPixels;
                marker.style.display=large?DisplayStyle.None:DisplayStyle.Flex;
                marker.style.left=panel.x-5;marker.style.top=panel.y-5;
                name.style.display=DisplayStyle.Flex;
                float offset=large?Mathf.Min(placement.RadiusPixels,Screen.height)+8:9;
                name.style.left=panel.x+(large?-24:9);name.style.top=panel.y-(large?offset+16:offset+2);
            }
        }

        /// <summary>画面上で親の天体から離れる距離（画素）。衛星のラベルを出す最小の距離です。</summary>
        public const float SatelliteLabelMinimumSeparationPixels=28;
        /// <summary>衛星の軌道線を描く、軌道の見かけの半径（画素）の下限。これより小さいと親の円板の中に潰れます。</summary>
        public const float SatelliteOrbitMinimumRadiusPixels=12;

        /// <summary>
        /// 衛星のラベルとマーカーは、親から <see cref="SatelliteLabelMinimumSeparationPixels"/> 以上離れたとき、
        /// または惑星系（親・その衛星）を追従・移動しているときだけ出します。
        /// </summary>
        private bool SatelliteLabelVisible(SolarBody body){
            SolarBody parent=SolarBodies.Parent(body);
            SolarSystemCameraController camera=this.m_Director.CameraController;
            if(camera.CurrentMode!=SolarSystemCameraController.Mode.Free){
                SolarBody target=camera.Target;
                if(target==parent||target==body||(SolarBodies.IsSatellite(target)&&SolarBodies.Parent(target)==parent)){return true;}
            }
            SolarSystemLabelPlacement child=this.m_Placements[(int)body],owner=this.m_Placements[(int)parent];
            if(!owner.Visible){return true;}
            return Mathf.Sqrt((child.X-owner.X)*(child.X-owner.X)+(child.Y-owner.Y)*(child.Y-owner.Y))>=SatelliteLabelMinimumSeparationPixels;
        }

        private void UpdateOrbits(){
            bool show=this.m_Director.OrbitsVisible;
            this.m_OrbitLayer.style.display=show?DisplayStyle.Flex:DisplayStyle.None;
            Camera camera=this.m_Director.RenderCamera;
            if(!show||camera==null||this.m_Root.panel==null){return;}
            double tt=this.m_Director.Clock.TtSeconds;
            foreach(SolarBody body in SolarBodies.All){
                List<Vector2> line=this.m_OrbitLines[(int)body];
                if(body==SolarBody.Sun){line.Clear();continue;}
                SolarBody center=SolarBodies.IsSatellite(body)?SolarBodies.Parent(body):SolarBody.Sun;
                OrbitEllipse orbit=SolarSystemEphemeris.Orbit(body,tt);
                if(SolarBodies.IsSatellite(body)){
                    // 軌道の見かけの半径が小さいと親の円板の中に潰れるので描かない。
                    double distanceToParent=SolarSystemMath.Difference(this.m_Director.Position(center),this.m_Director.CameraController.Position).Length;
                    double tanHalf=Math.Tan(camera.fieldOfView*Math.PI/360.0);
                    double radiusPixels=orbit.SemiMajorAxis/Math.Max(distanceToParent,1)/tanHalf*camera.pixelHeight*0.5;
                    if(!(radiusPixels>=SatelliteOrbitMinimumRadiusPixels)){line.Clear();continue;}
                }
                SolarSystemOrbitProjection.Project(this.m_Director.CameraController.Position,this.m_Director.CameraController.Rotation,
                    camera.fieldOfView,camera.pixelWidth,camera.pixelHeight,this.m_Director,this.m_Director.Position(center),
                    orbit,line);
            }
            // 画素 → パネル座標はアフィンなので、2 点の変換から係数を求めて全点に使います。
            Rect pixelRect=camera.pixelRect;
            Vector2 origin=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(pixelRect.x,Screen.height-pixelRect.yMax));
            Vector2 unit=RuntimePanelUtils.ScreenToPanel(this.m_Root.panel,new Vector2(pixelRect.x+1000,Screen.height-pixelRect.yMax+1000))-origin;
            this.m_PixelToPanelScale=unit/1000f;this.m_PixelToPanelOrigin=origin;
            this.m_OrbitLayer.MarkDirtyRepaint();
        }

        private Vector2 m_PixelToPanelScale=Vector2.one,m_PixelToPanelOrigin;

        private void DrawOrbits(MeshGenerationContext context){
            Painter2D painter=context.painter2D;
            painter.lineWidth=1.2f;painter.lineJoin=LineJoin.Round;
            foreach(SolarBody body in SolarBodies.All){
                List<Vector2> line=this.m_OrbitLines[(int)body];
                if(line==null||line.Count<2){continue;}
                painter.strokeColor=SolarBodies.IsSatellite(body)?MoonOrbitColor:OrbitColor;
                painter.BeginPath();
                bool open=false;
                foreach(Vector2 point in line){
                    if(float.IsNaN(point.x)){open=false;continue;}
                    Vector2 panel=this.m_PixelToPanelOrigin+Vector2.Scale(point,this.m_PixelToPanelScale);
                    if(open){painter.LineTo(panel);}else{painter.MoveTo(panel);open=true;}
                }
                painter.Stroke();
            }
        }

        public static string FormatDistance(double meters){
            if(double.IsNaN(meters)||double.IsInfinity(meters)){return "--";}
            double absolute=Math.Abs(meters);
            if(absolute>=0.1*PlanetEphemeris.AstronomicalUnitMeters){return (meters/PlanetEphemeris.AstronomicalUnitMeters).ToString("0.000",CultureInfo.InvariantCulture)+" au";}
            if(absolute>=1e6){return (meters/1000).ToString("#,0",CultureInfo.InvariantCulture)+" km";}
            if(absolute>=1000){return (meters/1000).ToString("0.0",CultureInfo.InvariantCulture)+" km";}
            return meters.ToString("0",CultureInfo.InvariantCulture)+" m";
        }
    }
}
