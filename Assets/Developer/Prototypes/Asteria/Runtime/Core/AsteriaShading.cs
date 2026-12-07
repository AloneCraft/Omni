using System;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 探検（物語の後の自由カメラ M3g）で選べる時刻。物語の時刻（脚本 B〜D の主星の向き）は変えません。
    /// 影を作らないので、昼は主星を高く（55°）して影の無さを目立たせず、低い主星（〜15°）は避けます。
    /// </summary>
    public enum AsteriaTimeOfDay{
        /// <summary>昼（主星の高度 55°、南西）。</summary>
        Day,
        /// <summary>夕暮れ（高度 3°、西。主星の光は大気を通って橙になり、灯りが点き始める）。</summary>
        Dusk,
        /// <summary>夜（高度 −20°、西北西。薄明が終わり、灯りが全部点く）。</summary>
        Night,
    }

    /// <summary>
    /// Asteria.unity の LogicalWorld に付き、寸法表（Data/AsteriaWorld.json）から配置の規則を作り、Asteria のシェーダーへ global の値を渡します。
    /// ・海岸と結晶の格子（L7 の格子点の大陸と結晶の値、RGFloat）と区（L8）の稼働（R8、ミップマップ付き）を、起動時に 6 面のテクスチャへ焼きます
    ///   （保存しない実行時の生成物）。
    /// ・赤道帯・子午線・峡谷などの規則の値を global に書きます（BRG は材質を一度しか写さないため、材質の値にしない）。
    /// ・カメラごとに、カメラの惑星座標（倍精度で求めた Logical の差）と主星の向きを書きます。
    /// 惑星（Planet の AsteriaPlanetSurface）はここから同じ配置の規則を受け取り、高さ源を作ります。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class AsteriaShading:MonoBehaviour{
        private static readonly int CameraPlanetId=Shader.PropertyToID("_AsteriaCameraPlanet");
        private static readonly int SunDirectionId=Shader.PropertyToID("_AsteriaSunDirection");
        private static readonly int SunColorId=Shader.PropertyToID("_AsteriaSunColor");
        private static readonly int ParamsId=Shader.PropertyToID("_AsteriaParams");
        private static readonly int CoastGridId=Shader.PropertyToID("_AsteriaCoastGrid");
        private static readonly int DistrictsId=Shader.PropertyToID("_AsteriaDistricts");
        private static readonly int CameraBodiesId=Shader.PropertyToID("_AsteriaCameraBodies");
        private static readonly int CameraAltitudeId=Shader.PropertyToID("_AsteriaCameraAltitude");
        private static readonly int NearOffsetId=Shader.PropertyToID("_AsteriaNearOffset");
        private static readonly int CityAwakeId=Shader.PropertyToID("_AsteriaCityAwake");
        private static readonly int SkyRotationId=Shader.PropertyToID("_AsteriaSkyRotation");
        private static readonly int BlackHoleLightId=Shader.PropertyToID("_AsteriaBlackHoleLight");
        private static readonly int BlackHoleLightColorId=Shader.PropertyToID("_AsteriaBlackHoleLightColor");
        private static readonly int LandmarkGlowId=Shader.PropertyToID("_AsteriaLandmarkGlow");
        /// <summary>天体の数の上限（0 = 惑星、1.. = 衛星。シェーダーの配列の大きさと同じ）。</summary>
        public const int MaxBodies=3;

        [SerializeField]private TextAsset m_World;
        [SerializeField]private Transform m_Planet;
        /// <summary>衛星の中心（寸法表の moons の順。天体の番号 1, 2, …）。</summary>
        [SerializeField]private Transform[] m_Moons=Array.Empty<Transform>();

        /// <summary>惑星（天体 0）の Transform。</summary>
        public Transform PlanetTransform=>this.m_Planet;
        /// <summary>衛星の数と、index 番目の衛星（0 = イシュア、1 = ノクティス）の Transform。</summary>
        public int MoonCount=>this.m_Moons.Length;
        public Transform MoonTransform(int index)=>index>=0&&index<this.m_Moons.Length?this.m_Moons[index]:null;
        /// <summary>
        /// 主星が真上にある地点（緯度・経度、度）。時刻の状態はこれだけで、経度から自転の回転（時角）が決まり、主星・ブラックホール・星空が一緒に回ります（<see cref="AsteriaCelestial"/>）。
        /// 既定 (5, −40) は、デモの日（主星の赤緯 +5°）の名所の塔の 14:43。物語の時刻からの計算は M5 で置き換えます。
        /// </summary>
        [SerializeField]private Vector2 m_SubsolarLatLon=new Vector2(5,-40);
        [SerializeField]private float m_NightLights=1.5f;
        /// <summary>
        /// 夜の星明かり（lx。既定 <see cref="AsteriaBlackHoleLight.StarlightLux"/> = 0.002 lx、地球の月の無い夜空と同じ桁）。夜の明るさの主役はブラックホールの直射と散乱で、星明かりは残りの小さな環境光。
        /// 以前の環境光（m_Ambient = 0.02。照明の単位で約 325 lx に当たる名目の値）は使いません（名前を変えたので、Scene に残る古い値は読まれない）。
        /// </summary>
        [SerializeField]private float m_StarlightLux=(float)AsteriaBlackHoleLight.StarlightLux;
        [SerializeField]private float m_Exposure=1.0f;
        /// <summary>
        /// 都市の目覚め（0..1）。1 なら灯りの消えた地区も夜に点く（物語の後の探検。脚本 D2 の灯りの波で街が目覚めたあと）。
        /// 0 なら灯りは稼働する地区（区の約 25%）だけ。物語の中で D2 より前は M5 の物語が 0 にし、灯りの波で 1 へ動かします。
        /// </summary>
        [SerializeField,Range(0,1)]private float m_CityAwake=1.0f;
        /// <summary>空に見える超大質量ブラックホール（影・光子リング・重力レンズ・降着円盤。方向・仰角・明るさ・フレア）。設計は DevelopmentDocs/Plans/AsteriaBlackHole.md。</summary>
        [SerializeField]private AsteriaBlackHoleSettings m_BlackHole=new AsteriaBlackHoleSettings();
        /// <summary>暗さへの目の順応（自動露出。URP の Color Adjustments の Post Exposure を、いまの場所の明るさで動かす）。計算は <see cref="AsteriaAdaptation"/>。</summary>
        [SerializeField]private AsteriaAdaptationSettings m_Adaptation=new AsteriaAdaptationSettings();

        // 実行時の生成物（Editor のドメイン再読込で古い値が戻らないよう、保存しない）
        [NonSerialized]private AsteriaWorld world;
        [NonSerialized]private AsteriaLayout layout;
        [NonSerialized]private Texture2DArray gridTexture;
        [NonSerialized]private Texture2DArray districtTexture;
        [NonSerialized]private readonly Vector4[] cameraBodies=new Vector4[MaxBodies];
        [NonSerialized]private AsteriaBlackHoleSky blackHole;
        /// <summary>空の時刻と季節（自転の回転、主星とブラックホールの慣性の空の向き）。</summary>
        [NonSerialized]private AsteriaCelestial celestial;
        /// <summary>ブラックホールの光の放射照度の前回の値（f と仰角が同じなら計算し直さない）。</summary>
        [NonSerialized]private float lightFraction=float.NaN,lightElevation=float.NaN;
        [NonSerialized]private Vector3 lightColor;
        /// <summary>順応の状態（いまの EV）。</summary>
        [NonSerialized]private readonly AsteriaAdaptationState adaptation=new AsteriaAdaptationState();
        /// <summary>次の順応の更新で即座に収束させる（時刻の設定・Scene の読み込み直後・設定の切替）。</summary>
        [NonSerialized]private bool adaptationJump=true;
        /// <summary>人工の灯りの倍率（目の順応の補償。<see cref="AsteriaPostProcess.LightsScale"/>）。</summary>
        [NonSerialized]private float lightsScale=1f;
        /// <summary>最後に描いたカメラ（Game と Scene View）から各天体の中心への差（<see cref="cameraBodies"/> の写し。Play 外の status の見積り用）。</summary>
        [NonSerialized]private readonly Vector4[] lastCameraBodies=new Vector4[MaxBodies];
        [NonSerialized]private bool haveCameraBodies;
        /// <summary>順応の見積りの作業用（カメラから各天体の中心への差）。</summary>
        [NonSerialized]private readonly Vector4[] viewBodies=new Vector4[MaxBodies];
        /// <summary>天体の半径（m。0 = 惑星、1.. = 衛星。寸法表の順）。</summary>
        [NonSerialized]private double[] bodyRadii;
        /// <summary>順応の照度を宇宙の照度へ移し始める地面からの高度（m。惑星の大気の上端の高度。衛星も同じ値を使う）。</summary>
        [NonSerialized]private double spaceFadeStart;
        [NonSerialized]private AsteriaPostProcess postProcess;
        /// <summary>順応に使うブラックホールの法線照度（lx）の前回の値と、その f・仰角・有効（同じなら計算し直さない）。</summary>
        [NonSerialized]private double adaptationHoleLux,adaptationHoleFraction=double.NaN,adaptationHoleElevation=double.NaN;
        [NonSerialized]private bool adaptationHoleEnabled;
        /// <summary>ブラックホールの表を 1 回の更新で作る時間の上限（ミリ秒）。</summary>
        private const double BlackHoleTableBudgetMilliseconds=3.0;

        /// <summary>寸法表（初めて読むときに解析します）。</summary>
        public AsteriaWorld World{
            get{
                this.EnsureInitialized();
                return this.world;
            }
        }

        /// <summary>配置の規則。</summary>
        public AsteriaLayout Layout{
            get{
                this.EnsureInitialized();
                return this.layout;
            }
        }

        /// <summary>主星へ向かう単位方向（天体座標）。</summary>
        public Vector3 SunDirection{
            get{
                AsteriaFrames.BodyFromLatLon(this.m_SubsolarLatLon.x,this.m_SubsolarLatLon.y,out double x,out double y,out double z);
                return new Vector3((float)x,(float)y,(float)z);
            }
        }

        /// <summary>Editor の組み立てから参照を設定します。</summary>
        public void Configure(TextAsset world,Transform planet,Transform[] moons){
            this.m_World=world;
            this.m_Planet=planet;
            this.m_Moons=moons??Array.Empty<Transform>();
            this.world=null;
            this.layout=null;
            this.celestial=null;
            this.bodyRadii=null;
            this.adaptationJump=true;
            this.ReleaseTexture();
            if(this.isActiveAndEnabled){this.EnsureInitialized();}
        }

        /// <summary>
        /// 主星が真上にある地点を変えます（撮影や物語の時刻から）。jump が true（既定）なら時刻の飛びとして、目の順応（<see cref="Adaptation"/>）を即座に収束させる。
        /// 物語が時刻を毎フレーム少しずつ進める場合は false を渡すと、順応が時定数で追従します。
        /// </summary>
        public void SetSubsolarPoint(double latitudeDeg,double longitudeDeg,bool jump=true){
            this.m_SubsolarLatLon=new Vector2((float)latitudeDeg,(float)longitudeDeg);
            if(jump){this.adaptationJump=true;}
        }

        /// <summary>主星が真上にある地点（緯度・経度、度）。</summary>
        public Vector2 SubsolarPoint=>this.m_SubsolarLatLon;

        /// <summary>都市の目覚め（0..1。灯りの消えた地区も点く割合）。</summary>
        public float CityAwake{
            get=>this.m_CityAwake;
            set=>this.m_CityAwake=Mathf.Clamp01(value);
        }

        /// <summary>空の時刻と季節（寸法表の自転軸の傾きと名所の塔から作る）。</summary>
        public AsteriaCelestial Celestial{
            get{
                this.EnsureInitialized();
                return this.celestial;
            }
        }

        /// <summary>自転の回転 θ（度。天体座標 → 空の慣性座標。主星の直下点の経度から決まる）。</summary>
        public double SkyRotationDegrees=>this.Celestial.RotationDegrees(this.m_SubsolarLatLon.y);

        /// <summary>名所の塔の地方の太陽時（時、0 以上 24 未満）。</summary>
        public double LocalSolarTime=>this.Celestial.LocalSolarTime(this.m_SubsolarLatLon.y);

        /// <summary>
        /// デモの日（主星の赤緯 +5°、ブラックホールは反対側の季節）の名所の塔の地方の太陽時 hours（時）にします。主星・ブラックホール・星空が自転の回転で一緒に回ります。
        /// 18:00 に日没、18:10 にブラックホールの中心が東に昇り、19:30 に中心の高度 約 20°（設計書 §13）。
        /// </summary>
        public void SetLocalTime(double hours,bool jump=true){
            this.Celestial.SubsolarAtLocalTime(hours,out double lat,out double lon);
            this.SetSubsolarPoint(lat,lon,jump);
        }

        /// <summary>ブラックホールの中心へ向かう単位方向（天体座標。いまの自転の回転で慣性の空から戻した向き）。</summary>
        public Vector3 BlackHoleDirection{
            get{
                AsteriaCelestial c=this.Celestial;
                c.BlackHoleInertial(out double ix,out double iy,out double iz);
                AsteriaCelestial.BodyFromInertial(c.RotationDegrees(this.m_SubsolarLatLon.y),ix,iy,iz,out double x,out double y,out double z);
                return new Vector3((float)x,(float)y,(float)z);
            }
        }

        /// <summary>
        /// 地点（緯度・経度、度）から見て、主星が高度 elevationDeg・方位 azimuthDeg（北 0°、東 90°）にあるよう、主星が真上にある地点を置きます。
        /// 惑星は回さず主星の向きを動かします。直下点の経度から自転の回転（時角）が決まるので、ブラックホールと星空も同じ時刻の向きへ回ります（直下点の緯度は主星の赤緯として使う）。
        /// </summary>
        public void SetSunAt(double latitudeDeg,double longitudeDeg,double elevationDeg,double azimuthDeg,bool jump=true){
            SubsolarFor(latitudeDeg,longitudeDeg,elevationDeg,azimuthDeg,out double lat,out double lon);
            this.SetSubsolarPoint(lat,lon,jump);
        }

        /// <summary>地点から見た主星の高度・方位から、主星が真上にある地点（緯度・経度、度）を求めます。</summary>
        public static void SubsolarFor(double latitudeDeg,double longitudeDeg,double elevationDeg,double azimuthDeg,out double subsolarLatitudeDeg,out double subsolarLongitudeDeg){
            double lat=latitudeDeg*(Math.PI/180),lon=longitudeDeg*(Math.PI/180);
            AsteriaFrames.BodyFromLatLon(latitudeDeg,longitudeDeg,out double ux,out double uy,out double uz);
            // 天体座標での東（経度の増える向き）と北（緯度の増える向き）
            double ex=Math.Cos(lon),ey=-Math.Sin(lon),ez=0;
            double nx=-Math.Sin(lat)*Math.Sin(lon),ny=-Math.Sin(lat)*Math.Cos(lon),nz=Math.Cos(lat);
            double e=elevationDeg*(Math.PI/180),a=azimuthDeg*(Math.PI/180);
            double sx=Math.Cos(e)*(Math.Cos(a)*nx+Math.Sin(a)*ex)+Math.Sin(e)*ux;
            double sy=Math.Cos(e)*(Math.Cos(a)*ny+Math.Sin(a)*ey)+Math.Sin(e)*uy;
            double sz=Math.Cos(e)*(Math.Cos(a)*nz+Math.Sin(a)*ez)+Math.Sin(e)*uz;
            // 天体座標 (cos φ sin λ, cos φ cos λ, sin φ) の逆
            subsolarLatitudeDeg=Math.Asin(Math.Clamp(sz,-1,1))*(180/Math.PI);
            subsolarLongitudeDeg=Math.Atan2(sx,sy)*(180/Math.PI);
        }

        /// <summary>
        /// 地点（緯度・経度、度）から見て、高度 elevationDeg・方位 azimuthDeg（北 0°、東 90°）にある方向の天体座標の単位ベクトル（SubsolarFor と同じ約束）。
        /// </summary>
        public static void DirectionFor(double latitudeDeg,double longitudeDeg,double elevationDeg,double azimuthDeg,out double x,out double y,out double z){
            double lat=latitudeDeg*(Math.PI/180),lon=longitudeDeg*(Math.PI/180);
            AsteriaFrames.BodyFromLatLon(latitudeDeg,longitudeDeg,out double ux,out double uy,out double uz);
            double ex=Math.Cos(lon),ey=-Math.Sin(lon),ez=0;
            double nx=-Math.Sin(lat)*Math.Sin(lon),ny=-Math.Sin(lat)*Math.Cos(lon),nz=Math.Cos(lat);
            double e=elevationDeg*(Math.PI/180),a=azimuthDeg*(Math.PI/180);
            x=Math.Cos(e)*(Math.Cos(a)*nx+Math.Sin(a)*ex)+Math.Sin(e)*ux;
            y=Math.Cos(e)*(Math.Cos(a)*ny+Math.Sin(a)*ey)+Math.Sin(e)*uy;
            z=Math.Cos(e)*(Math.Cos(a)*nz+Math.Sin(a)*ez)+Math.Sin(e)*uz;
        }

        /// <summary>空のブラックホールの設定（有効・仰角・明るさ・フレア・方向）。</summary>
        public AsteriaBlackHoleSettings BlackHole=>this.m_BlackHole;

        /// <summary>空のブラックホールの表ができて、描ける状態か。</summary>
        public bool BlackHoleReady=>this.blackHole!=null&&this.blackHole.IsReady;

        /// <summary>探検の時刻の主星の高度・方位（度。方位は北 0°、東 90°）。</summary>
        public static void TimeOfDaySun(AsteriaTimeOfDay time,out double elevationDeg,out double azimuthDeg){
            switch(time){
                case AsteriaTimeOfDay.Day:elevationDeg=55;azimuthDeg=225;break;
                case AsteriaTimeOfDay.Dusk:elevationDeg=3;azimuthDeg=265;break;
                case AsteriaTimeOfDay.Night:elevationDeg=-20;azimuthDeg=290;break;
                default:throw new ArgumentOutOfRangeException(nameof(time),time,null);
            }
        }

        /// <summary>地点（緯度・経度、度。自由カメラの真下など）で、探検の時刻の主星になるよう主星を置きます。</summary>
        public void SetTimeOfDay(AsteriaTimeOfDay time,double latitudeDeg,double longitudeDeg,bool jump=true){
            TimeOfDaySun(time,out double elevation,out double azimuth);
            this.SetSunAt(latitudeDeg,longitudeDeg,elevation,azimuth,jump);
        }

        /// <summary>地点（緯度・経度、度）から見た主星の高度（度）。</summary>
        public double SunElevationAt(double latitudeDeg,double longitudeDeg){
            AsteriaFrames.BodyFromLatLon(latitudeDeg,longitudeDeg,out double ux,out double uy,out double uz);
            Vector3 s=this.SunDirection;
            return Math.Asin(Math.Clamp(ux*s.x+uy*s.y+uz*s.z,-1,1))*(180/Math.PI);
        }

        private void OnEnable(){
            this.adaptationJump=true;
            RenderPipelineManager.beginCameraRendering+=this.BeginCamera;
            // AddComponent の直後（Configure の前）は寸法表が未設定なので、Configure まで待ちます。
            if(this.m_World!=null){this.EnsureInitialized();}
        }

        private void OnDisable(){
            RenderPipelineManager.beginCameraRendering-=this.BeginCamera;
            Shader.SetGlobalVector(CameraPlanetId,Vector4.zero);
            Shader.SetGlobalVector(NearOffsetId,Vector4.zero);
            Array.Clear(this.cameraBodies,0,this.cameraBodies.Length);
            Shader.SetGlobalVectorArray(CameraBodiesId,this.cameraBodies);
            // ブラックホールの光を消し、空の回転を戻す（他の Scene の Asteria のシェーダーに古い値を残さない）
            Shader.SetGlobalVector(BlackHoleLightColorId,Vector4.zero);
            Shader.SetGlobalMatrix(SkyRotationId,Matrix4x4.identity);
            this.lightFraction=float.NaN;
            this.haveCameraBodies=false;
            if(this.postProcess!=null&&this.postProcess.AppliedEv!=0f){this.postProcess.SetExposure(0f,1f);}
            this.lightsScale=1f;
            this.WriteLandmarkGlow();
            this.ReleaseTexture();
        }

        private void ReleaseTexture(){
            Release(ref this.gridTexture);
            Release(ref this.districtTexture);
            this.blackHole?.Release();
            this.blackHole=null;
        }

        private static void Release(ref Texture2DArray texture){
            if(texture==null){return;}
            if(Application.isPlaying){Destroy(texture);}else{DestroyImmediate(texture);}
            texture=null;
        }

        private void EnsureInitialized(){
            if(this.layout!=null&&this.gridTexture!=null&&this.districtTexture!=null){return;}
            if(this.m_World==null){throw new InvalidOperationException("AsteriaShading に寸法表（AsteriaWorld.json）が設定されていません。AsteriaSceneBuilder を実行してください。");}
            this.world??=AsteriaWorld.FromAsset(this.m_World);
            if(Math.Abs(this.world.Node("megastructures","meridian").Number("longitudeDeg"))>1e-12){
                throw new NotSupportedException("地表のシェーダーは子午線の経度 0° を前提にしています（AsteriaLayout.hlsl）。");
            }
            this.layout??=new AsteriaLayout(this.world);
            this.celestial??=new AsteriaCelestial(this.world);
            if(this.bodyRadii==null){
                AsteriaMoon[] moons=AsteriaMoon.Read(this.world);
                this.bodyRadii=new double[1+moons.Length];
                this.bodyRadii[0]=this.layout.Radius;
                for(int i=0;i<moons.Length;i++){this.bodyRadii[i+1]=moons[i].Radius;}
                this.spaceFadeStart=this.world.Node("planet","atmosphere").Number("topAltitude");
            }
            this.UploadLayout();
        }

        private void UploadLayout(){
            int n=1<<this.layout.CoastCellLevel,m=n+1;
            if(this.gridTexture==null){
                // 格子点の値はシェーダーが整数座標で読み（Load）、C# と同じ三角形補間をします（フィルタリングしない）。
                float[] grid=this.layout.BakeCoastGrid();
                this.gridTexture=new Texture2DArray(m,m,6,TextureFormat.RGFloat,false,true){
                    name="AsteriaCoastGrid",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave,
                };
                var slice=new float[m*m*2];
                for(int face=0;face<6;face++){
                    Array.Copy(grid,face*m*m*2,slice,0,m*m*2);
                    this.gridTexture.SetPixelData(slice,0,face);
                }
                this.gridTexture.Apply(false,true);
            }
            Shader.SetGlobalTexture(CoastGridId,this.gridTexture);
            if(this.districtTexture==null){
                // 区（L8）の稼働。区の中心が texel の中心なので、双線形で区の間を補間し、遠景はミップマップの平均で引きます。
                const int d=256;
                byte[] districts=this.layout.BakeDistrictActivity();
                this.districtTexture=new Texture2DArray(d,d,6,TextureFormat.R8,true,true){
                    name="AsteriaDistricts",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.HideAndDontSave,
                };
                var slice=new byte[d*d];
                for(int face=0;face<6;face++){
                    Array.Copy(districts,face*d*d,slice,0,d*d);
                    this.districtTexture.SetPixelData(slice,0,face);
                }
                this.districtTexture.Apply(true,true);
            }
            Shader.SetGlobalTexture(DistrictsId,this.districtTexture);
            uint seed=this.layout.Seed;
            Shader.SetGlobalFloat("_AsteriaPlanetRadius",(float)this.layout.Radius);
            this.UploadMoonTerrain();
            // 空の向き（天体座標 → 空の慣性座標。自転の回転）は時刻で変わるので Update が毎フレーム書きます。
            // 空のブラックホールの表（起動後の数フレームで作る）。BlackHoleSky は Update が進めます。
            this.blackHole??=new AsteriaBlackHoleSky();
            Shader.SetGlobalVector("_AsteriaLayout0",new Vector4((float)this.layout.Radius,seed&0xFFFF,seed>>16,n));
            Shader.SetGlobalVector("_AsteriaLayout3",new Vector4((float)this.layout.SeaThreshold,(float)this.layout.CrystalThreshold,(float)this.layout.CoastCellSize,0));
            Shader.SetGlobalVector("_AsteriaLayout1",new Vector4((float)this.layout.ActiveFraction,(float)AsteriaLayout.CentralCityRadius,(float)this.layout.PlazaRadius,(float)this.layout.CanyonHalfWidth));
            Shader.SetGlobalVector("_AsteriaLayout2",new Vector4((float)this.layout.BeltHalfAngle,(float)this.layout.MeridianHalfWidth,(float)this.layout.HubRadius,(float)this.layout.SouthNodeRadius));
            AsteriaLayout.Disc[] crystals=this.layout.CrystalFields;
            AsteriaLayout.Disc[] rings=this.layout.OceanRings;
            AsteriaLayout.ArcEnds[] arcs=this.layout.CanyonArcs;
            const int Max=4;
            if(crystals.Length>Max||rings.Length>Max||arcs.Length>Max){throw new NotSupportedException("結晶の円・海上のリング・峡谷の弧は、それぞれ 4 つまでです（AsteriaLayout.hlsl）。");}
            Shader.SetGlobalVector("_AsteriaLayoutCounts",new Vector4(crystals.Length,rings.Length,arcs.Length,(float)this.layout.OceanRingHalfWidth));
            Shader.SetGlobalVector("_AsteriaSpire",Disc(this.layout.Spire,0));
            Shader.SetGlobalVector("_AsteriaLayered",Disc(this.layout.Layered,this.layout.Layered.Radius));
            Shader.SetGlobalVector("_AsteriaArtificialSea",Disc(this.layout.ArtificialSea,this.layout.ArtificialSea.Radius));
            var crystalArray=new Vector4[Max];
            var ringArray=new Vector4[Max];
            var arcA=new Vector4[Max];
            var arcB=new Vector4[Max];
            for(int i=0;i<crystals.Length;i++){crystalArray[i]=Disc(crystals[i],crystals[i].Radius);}
            for(int i=0;i<rings.Length;i++){ringArray[i]=Disc(rings[i],rings[i].Radius);}
            double[] arcStarts=this.layout.CanyonArcStarts;
            for(int i=0;i<arcs.Length;i++){
                arcA[i]=new Vector4((float)arcs[i].Ax,(float)arcs[i].Ay,(float)arcs[i].Az,(float)arcStarts[i]);
                arcB[i]=new Vector4((float)arcs[i].Bx,(float)arcs[i].By,(float)arcs[i].Bz,0);
            }
            Shader.SetGlobalVectorArray("_AsteriaCrystals",crystalArray);
            Shader.SetGlobalVectorArray("_AsteriaOceanRings",ringArray);
            Shader.SetGlobalVectorArray("_AsteriaCanyonA",arcA);
            Shader.SetGlobalVectorArray("_AsteriaCanyonB",arcB);
            Shader.SetGlobalVector("_AsteriaCanyon",new Vector4((float)this.layout.CanyonRun,(float)this.layout.CanyonStep,this.layout.CanyonSteps,0));
            // レイヤードシティの板の規則と、近景の区画の印（AsteriaLayeredCity が作るまでは、全部作っていない扱い）
            AsteriaNode lc=this.world.Node("landmarks","layeredCity");
            double[] plateLevels=lc.Numbers("plateLevels");
            Shader.SetGlobalVector("_AsteriaLayeredGrid",new Vector4((float)lc.Number("platePitch"),(float)lc.Number("plateSize"),plateLevels.Length-1,0));
            Shader.SetGlobalTexture("_AsteriaLayeredTiles",Texture2D.blackTexture);
            Shader.SetGlobalVector("_AsteriaLayeredTileInfo",new Vector4((float)AsteriaLayeredCityModel.TileSize,(float)Math.Ceiling(lc.Number("radius")/AsteriaLayeredCityModel.TileSize),0,0));
            // 都市の計画の遠景のラスタ（AsteriaCity が計画を作るまでは窓の幅 0 = 無効で、元の模様のまま）
            Shader.SetGlobalVector("_AsteriaCityPlanRect",Vector4.zero);
            Shader.SetGlobalVector("_AsteriaCityRegionRect",Vector4.zero);
            Shader.SetGlobalTexture("_AsteriaCityRegionPlan",Texture2D.blackTexture);
            Shader.SetGlobalTexture("_AsteriaCityRegionLights",Texture2D.blackTexture);
            Shader.SetGlobalTexture("_AsteriaCityPlan",Texture2D.blackTexture);
            Shader.SetGlobalTexture("_AsteriaCityLights",Texture2D.blackTexture);
            Shader.SetGlobalTexture("_AsteriaCityTiles",Texture2D.blackTexture);
            Shader.SetGlobalVector("_AsteriaCityTileInfo",new Vector4((float)AsteriaCityModel.TileSize,0,0,0));
            // 地表の VG の地形のメッシュの間隔のおよその画素数（遠くで峡谷を浅くする割合を高さ源に合わせる）と、峡谷の回廊の幅
            Shader.SetGlobalVector("_AsteriaCanyonBand",new Vector4(AsteriaPlanetSurface.TargetPixels,0,(float)this.layout.CanyonLandMargin,0));
        }

        /// <summary>
        /// 衛星の地形の値（AsteriaMoonShading.hlsl）。イシュアの裂谷の周波数・幅・極冠と、ノクティスの衝突盆地と採掘の段丘。
        /// 配列は衛星の数によらず固定の大きさです（シェーダーの配列と同じ）。
        /// </summary>
        private void UploadMoonTerrain(){
            AsteriaMoon[] moons=AsteriaMoon.Read(this.world);
            var basins=new Vector4[AsteriaMoonTerrain.BasinCount];
            foreach(AsteriaMoon moon in moons){
                var terrain=new AsteriaMoonTerrain(moon,this.world.Seed);
                if(terrain.Icy){
                    Shader.SetGlobalVector("_AsteriaIceMoon",new Vector4((float)terrain.RiftFrequency,(float)terrain.RiftWidthMin,(float)terrain.RiftWidthMax,(float)terrain.PolarCapLatitudeDeg));
                    Shader.SetGlobalVector("_AsteriaIceMoonSeed",new Vector4(terrain.Seed&0xFFFF,terrain.Seed>>16,(float)moon.Radius,moon.Body));
                }else{
                    for(int k=0;k<AsteriaMoonTerrain.BasinCount;k++){
                        terrain.Basin(k,out double x,out double y,out double z,out double radius);
                        basins[k]=new Vector4((float)x,(float)y,(float)z,(float)radius);
                    }
                    Shader.SetGlobalVector("_AsteriaRockMoon",new Vector4((float)terrain.PitRadius,(float)terrain.BenchWidth,(float)moon.Radius,moon.Body));
                }
            }
            Shader.SetGlobalVectorArray("_AsteriaRockBasins",basins);
        }

        private static Vector4 Disc(AsteriaLayout.Disc d,double w)=>new Vector4((float)d.X,(float)d.Y,(float)d.Z,(float)w);

        /// <summary>
        /// 名所の灯り（x = 金の縁、y = 窓。エンディングの点灯は M5 で物語が書き換えます）と、人工の灯り全体の倍率 z（目の順応の補償 2^(−補償 × EV)。Play 外と EV 0 では 1）。
        /// </summary>
        private void WriteLandmarkGlow(){
            Shader.SetGlobalVector(LandmarkGlowId,new Vector4(1,1,this.lightsScale,0));
        }

        private void Update(){
            if(this.layout==null||this.celestial==null){return;}
            Vector3 sun=this.SunDirection;
            // w = 主星の放射照度の倍率（照明の単位 1 = 大気の外の主星 198.86 W/m²）
            Shader.SetGlobalVector(SunDirectionId,new Vector4(sun.x,sun.y,sun.z,1));
            // 5,013 K の黒体（線形 sRGB、最大成分 1 に正規化）
            Shader.SetGlobalVector(SunColorId,new Vector4(1.0f,0.80f,0.65f,this.m_Exposure));
            // z = 夜の星明かり（照明の単位）
            Shader.SetGlobalVector(ParamsId,new Vector4(Time.time,this.m_NightLights,(float)(Math.Max(this.m_StarlightLux,0f)/AsteriaBlackHoleLight.UnitIlluminanceLux),0));
            Shader.SetGlobalVector(CityAwakeId,new Vector4(this.m_CityAwake,0,0,0));
            this.WriteLandmarkGlow();
            // 自転の回転（時角）。星空・アンドロメダの帯・ブラックホールの像は慣性の空にあり、主星の直下点の経度で一緒に回る
            double rotation=this.celestial.RotationDegrees(this.m_SubsolarLatLon.y);
            Shader.SetGlobalMatrix(SkyRotationId,AsteriaCelestial.SkyRotation(rotation));
            this.UpdateBlackHole(rotation);
        }

        /// <summary>
        /// ブラックホールの値を書きます。空の像の方向と円盤の軸の像の向きは慣性の空（黄道の上。<see cref="AsteriaCelestial"/>）で、光源の向きはそれを自転の回転で天体座標へ戻した向き。
        /// 第 2 の光源の放射照度（<see cref="AsteriaBlackHoleLight"/>）は f と仰角が変わったときだけ計算し直します。
        /// 空の像の表（約 20 ms）は 1 回 3 ms の予算で数フレームかけて作り、できるまでは描きません（光源は表を使わないので先に点く）。
        /// </summary>
        private void UpdateBlackHole(double rotation){
            AsteriaCelestial c=this.celestial;
            c.BlackHoleInertial(out double nx,out double ny,out double nz);
            AsteriaBlackHoleSettings settings=this.m_BlackHole;
            bool on=settings!=null&&settings.Enabled;
            if(on&&(settings.EddingtonFraction!=this.lightFraction||settings.ElevationDegrees!=this.lightElevation)){
                AsteriaBlackHoleLight.Irradiance(settings.EddingtonFraction,settings.ElevationDegrees,out double r,out double g,out double b);
                this.lightColor=new Vector3((float)r,(float)g,(float)b);
                this.lightFraction=settings.EddingtonFraction;
                this.lightElevation=settings.ElevationDegrees;
            }
            on&=AsteriaBlackHoleLight.Luminance(this.lightColor.x,this.lightColor.y,this.lightColor.z)>1e-12;
            AsteriaCelestial.BodyFromInertial(rotation,nx,ny,nz,out double bx,out double by,out double bz);
            Shader.SetGlobalVector(BlackHoleLightId,new Vector4((float)bx,(float)by,(float)bz,(float)AsteriaBlackHoleLight.AngularRadius));
            Shader.SetGlobalVector(BlackHoleLightColorId,on?new Vector4(this.lightColor.x,this.lightColor.y,this.lightColor.z,1):Vector4.zero);
            if(this.blackHole==null){return;}
            if(!this.blackHole.Advance(BlackHoleTableBudgetMilliseconds)){return;}
            c.BlackHoleImageUp(out double ux,out double uy,out double uz);
            this.blackHole.Apply(settings,new Vector3((float)nx,(float)ny,(float)nz),new Vector3((float)ux,(float)uy,(float)uz),Time.time);
        }

        /// <summary>いまのブラックホールの光の放射照度（照明の単位の線形 sRGB、大気の外・法線入射。無効なら 0）。</summary>
        public Vector3 BlackHoleIrradiance{
            get{
                AsteriaBlackHoleSettings settings=this.m_BlackHole;
                if(settings==null||!settings.Enabled){return Vector3.zero;}
                AsteriaBlackHoleLight.Irradiance(settings.EddingtonFraction,settings.ElevationDegrees,out double r,out double g,out double b);
                return new Vector3((float)r,(float)g,(float)b);
            }
        }

        private static Vector4 Relative(L.Position3 eye,Transform body){
            return Relative(eye,body,out _);
        }

        /// <param name="distance">カメラと天体の中心の距離（m、倍精度）。求められなければ NaN。</param>
        private static Vector4 Relative(L.Position3 eye,Transform body,out double distance){
            return Relative(eye,body,out distance,out _);
        }

        /// <param name="exact">倍精度の差（x、y、z）と有効かどうか。求められなければ有効でない。</param>
        private static Vector4 Relative(L.Position3 eye,Transform body,out double distance,out (double x,double y,double z,bool valid) exact){
            if(body!=null&&AsteriaMath.TryGetWorldPosition(body,out L.Position3 center)&&AsteriaMath.TryDifference(eye,center,out double x,out double y,out double z)){
                distance=Math.Sqrt(x*x+y*y+z*z);
                exact=(x,y,z,true);
                return new Vector4((float)x,(float)y,(float)z,1);
            }
            distance=double.NaN;
            exact=default;
            return Vector4.zero;
        }

        // ─────────────────────────── 暗さへの目の順応（自動露出） ───────────────────────────

        /// <summary>暗さへの目の順応の設定（自動露出の有効・強さ・最大 EV・時定数・人工の灯りの補償・固定の EV）。</summary>
        public AsteriaAdaptationSettings Adaptation=>this.m_Adaptation;

        /// <summary>順応の状態（いまの EV・目標の EV・地上の照度）。Play 中の LateUpdate が更新する。</summary>
        public AsteriaAdaptationState AdaptationState=>this.adaptation;

        /// <summary>次の更新で、目の順応を目標へ即座に収束させる（自動化の adapt:on など）。</summary>
        public void MarkAdaptationJump(){
            this.adaptationJump=true;
        }

        /// <summary>
        /// いまの場所の明るさから、目の順応を目標へ即座に収束させて後処理へ書きます（撮影の直前に呼ぶ。Play 中だけ）。
        /// カメラの位置が分からなければ何もしません。
        /// </summary>
        public void SnapAdaptation(){
            this.adaptationJump=true;
            this.AdvanceAdaptation(0.0);
        }

        /// <summary>
        /// 順応に使う照度（lx）の見積り: カメラに最も近い天体の、カメラの真下の地面の照度を、地面からの高度で宇宙の照度へ移したもの（<see cref="AsteriaAdaptation.ViewIlluminance"/>）。
        /// カメラの位置が分からなければ NaN。
        /// </summary>
        public double SceneIlluminanceLux=>this.ViewIlluminance(out _,out _);

        /// <summary>status 用の 1 行（順応の状態）。body は見積りに使った天体（planet / moon1 / moon2）、altitude はその地面からのカメラの高度。</summary>
        public string DescribeAdaptation(){
            AsteriaAdaptationSettings a=this.m_Adaptation;
            string mode=a.UseFixedEv?"fixed":(a.AutoExposure?"auto":"off");
            double lux=this.ViewIlluminance(out int body,out double altitude);
            string bodyName=body<0?"none":(body==0?"planet":"moon"+body.ToString(System.Globalization.CultureInfo.InvariantCulture));
            AsteriaAdaptationState s=this.adaptation;
            float applied=this.postProcess!=null?this.postProcess.AppliedEv:0f;
            return FormattableString.Invariant($"adapt mode={mode} ev={s.CurrentEv:+0.00;-0.00;0.00} target={s.TargetEv:+0.00;-0.00;0.00} sceneLux={lux:0.###} body={bodyName} altitude={altitude:0}m settled={s.Settled} snapped={s.Snapped} strength={a.AdaptationStrength:0.##} maxEv={a.MaxExposureEv:0.##} referenceLux={a.ReferenceLux:0} tauDark={a.DarkAdaptationSeconds:0.##}s tauLight={a.LightAdaptationSeconds:0.##}s lightsCompensation={a.LightsCompensation:0.##} lightsScale={this.lightsScale:0.####} applied={applied:+0.00;-0.00;0.00}");
        }

        /// <summary>カメラから各天体の中心への差を bodies に書きます（0 = 惑星、1.. = 衛星。w = 1 が有効）。Play 中は Main Camera、なければ最後に描いたカメラ。</summary>
        private bool TryViewBodies(Vector4[] bodies){
            Array.Clear(bodies,0,bodies.Length);
            Camera main=Application.isPlaying?Camera.main:null;
            if(main!=null&&AsteriaMath.TryGetEye(main,out L.Position3 eye)){
                bodies[0]=Relative(eye,this.m_Planet);
                for(int i=0;i<this.m_Moons.Length&&i+1<bodies.Length;i++){bodies[i+1]=Relative(eye,this.m_Moons[i]);}
                return true;
            }
            if(this.haveCameraBodies){
                Array.Copy(this.lastCameraBodies,bodies,bodies.Length);
                return true;
            }
            return false;
        }

        /// <summary>
        /// 順応に使う照度（lx）。カメラに最も近い天体（地面からの高度が最小。惑星は大気あり、衛星は大気なし）の、カメラの真下の地面の照度を求め、
        /// 高度が惑星の大気の上端を超えると宇宙の照度へ移します（その 10 倍の高度で移り終える）。天体の位置が分からなければ NaN（body = −1）。
        /// </summary>
        private double ViewIlluminance(out int body,out double altitude){
            body=-1;
            altitude=double.NaN;
            if(this.bodyRadii==null||!this.TryViewBodies(this.viewBodies)){return double.NaN;}
            Vector3 up=Vector3.up;
            double best=double.PositiveInfinity;
            for(int i=0;i<this.viewBodies.Length&&i<this.bodyRadii.Length;i++){
                Vector4 b=this.viewBodies[i];
                if(b.w<0.5f){continue;}
                double distance=Math.Sqrt((double)b.x*b.x+(double)b.y*b.y+(double)b.z*b.z);
                if(!(distance>0)){continue;}
                double h=distance-this.bodyRadii[i];
                if(h<best){
                    best=h;
                    body=i;
                    up=new Vector3((float)(b.x/distance),(float)(b.y/distance),(float)(b.z/distance));
                }
            }
            if(body<0){return double.NaN;}
            altitude=best;
            double ground=AsteriaAdaptation.SceneIlluminance(Vector3.Dot(up,this.SunDirection),Vector3.Dot(up,this.BlackHoleDirection),this.BlackHoleNormalLux(),Math.Max(this.m_StarlightLux,0f),body==0);
            return AsteriaAdaptation.ViewIlluminance(ground,altitude,this.spaceFadeStart,this.spaceFadeStart*AsteriaAdaptation.SpaceFadeRatio);
        }

        /// <summary>ブラックホールの法線入射の照度（lx。無効なら 0）。f・仰角・有効が前回と同じなら前回の値。</summary>
        private double BlackHoleNormalLux(){
            AsteriaBlackHoleSettings settings=this.m_BlackHole;
            bool enabled=settings!=null&&settings.Enabled;
            if(!enabled){this.adaptationHoleEnabled=false;this.adaptationHoleLux=0.0;return 0.0;}
            if(!this.adaptationHoleEnabled||settings.EddingtonFraction!=this.adaptationHoleFraction||settings.ElevationDegrees!=this.adaptationHoleElevation){
                AsteriaBlackHoleLight.Irradiance(settings.EddingtonFraction,settings.ElevationDegrees,out double r,out double g,out double b);
                this.adaptationHoleLux=AsteriaBlackHoleLight.Lux(r,g,b);
                this.adaptationHoleFraction=settings.EddingtonFraction;
                this.adaptationHoleElevation=settings.ElevationDegrees;
                this.adaptationHoleEnabled=true;
            }
            return this.adaptationHoleLux;
        }

        /// <summary>目の順応を dt 秒進め、EV を後処理へ書きます（Play 中だけ）。</summary>
        private void AdvanceAdaptation(double dt){
            if(!Application.isPlaying||this.layout==null||this.celestial==null){return;}
            double lux=this.ViewIlluminance(out _,out _);
            if(double.IsNaN(lux)){return;}
            bool jump=this.adaptationJump;
            this.adaptationJump=false;
            double ev=this.adaptation.Advance(this.m_Adaptation,lux,dt,jump);
            if(this.postProcess==null){this.postProcess=FindAnyObjectByType<AsteriaPostProcess>();}
            // 人工の灯りの補償は、露出を後処理へ書けるときだけ（書けなければ灯りも EV 0 のまま）
            this.lightsScale=this.postProcess!=null?AsteriaPostProcess.LightsScale((float)ev,this.m_Adaptation.LightsCompensation):1f;
            this.postProcess?.SetExposure((float)ev,this.lightsScale);
            // 撮影の直前の即座の収束でも、同じフレームの描画に灯りの倍率が効くよう、ここでも書く
            this.WriteLandmarkGlow();
        }

        private void LateUpdate(){
            this.AdvanceAdaptation(Time.unscaledDeltaTime);
        }

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            if(this.layout==null){return;}
            this.Update();
            // カメラから各天体の中心への差（倍精度の Logical の差を float へ）。天体の近くでは小さな値になり、模様の位置が正確です。
            Array.Clear(this.cameraBodies,0,this.cameraBodies.Length);
            double altitude=0;
            var nearOffset=Vector4.zero;
            if(AsteriaMath.TryGetEye(camera,out L.Position3 eye)){
                this.cameraBodies[0]=Relative(eye,this.m_Planet,out double distance,out var exact);
                // 地面の近接の細部の位置: カメラの惑星座標を周期で割った余り（倍精度で求めてから float へ）
                if(exact.valid){nearOffset=new Vector4((float)AsteriaNearDetail.Offset(exact.x),(float)AsteriaNearDetail.Offset(exact.y),(float)AsteriaNearDetail.Offset(exact.z),(float)AsteriaNearDetail.Period);}
                if(double.IsFinite(distance)){altitude=distance-this.layout.Radius;}
                for(int i=0;i<this.m_Moons.Length&&i+1<MaxBodies;i++){this.cameraBodies[i+1]=Relative(eye,this.m_Moons[i]);}
                if(camera.cameraType==CameraType.Game||camera.cameraType==CameraType.SceneView){
                    Array.Copy(this.cameraBodies,this.lastCameraBodies,MaxBodies);
                    this.haveCameraBodies=true;
                }
            }
            Shader.SetGlobalVector(CameraPlanetId,this.cameraBodies[0]);
            Shader.SetGlobalVectorArray(CameraBodiesId,this.cameraBodies);
            // 地表の模様の高さ（AsteriaPlanetAltitude）の基準。倍精度の差から求めるので、地上でも mm の精度です。
            Shader.SetGlobalVector(CameraAltitudeId,new Vector4((float)altitude,0,0,0));
            Shader.SetGlobalVector(NearOffsetId,nearOffset);
        }
    }
}
