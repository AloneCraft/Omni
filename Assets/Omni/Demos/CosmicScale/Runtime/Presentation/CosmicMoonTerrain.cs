using System;
using System.Collections.Generic;
using UnityEngine;
using VirtualGeometry.World;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>
    /// 月の地形（VG の <see cref="PlanetHeightTerrainSource"/>）。高さは LOLA の実データ（5760×2880 を 2880×1440 に平均した全球の標高）に、
    /// 波長が 7.6 km より短い細部（Hurst 指数 0.87 の gradient noise）と、波長 1 m 以下の砂（レゴリス）の細かい凸凹を足したもの。
    /// 落ちたボールの接地点には接地の領域（<see cref="PlanetLayerSource.SetContactRegions"/>）を登録し、その Cell を階層 <see cref="ContactLevel"/>（quad 約 2.5 mm）まで細かくして
    /// 退避させず、ボールのメッシュと地形の三角形（描く三角形そのもの）から接地の位置を厳密に解く（<see cref="PlanetTerrainContact"/>。隙間もめり込みも無い）。
    /// 解いた位置は <see cref="CosmicMoonApproach.Landing"/> へ書く。月の位置・向きは Logical の Transform（同じ GameObject）、描画の配置は VG の <c>OmniPlanetPlacement</c>（同じ GameObject）。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class CosmicMoonTerrain:MonoBehaviour{
        /// <summary>接地の領域の Cell の階層（月で quad = R·(π/2)·2^-L/64 ≈ 2.5 mm、Cell ≈ 16 cm）と、領域の半径（m）。</summary>
        public const int ContactLevel=24;
        public const float ContactRadius=0.6f;
        public const int MaximumLevel=26;
        /// <summary>
        /// LOLA の帯域より上の細部（増幅）: その振幅、Hurst 指数。遮断波長は LOLA の 2 画素の波長（このデモの実データの細かさで決まる）。
        /// 細部・砂の値とシードは、月を描く全てのデモで共通の正本（<see cref="Omni.Demos.Bodies.BodySurfaceProfiles.Moon"/>）から読む（2026-11-12 に細部のシードを 20261015 から共通の 20261019 へ揃えた）。
        /// </summary>
        public static double DetailAmplitudeMeters=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.DetailAmplitudeMeters;
        public static double DetailHurst=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.DetailHurst;
        /// <summary>砂の凸凹: 遮断波長（m）、その振幅（m）、Hurst 指数。波長 10 cm で約 8 mm、1 cm で約 1.3 mm。</summary>
        public static double RegolithWavelengthMeters=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithWavelengthMeters;
        public static double RegolithAmplitudeMeters=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithAmplitudeMeters;
        public static double RegolithHurst=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithHurst;
        /// <summary>細部・砂の最も短い波長（m）。描く細かさの品質の値（このデモ）。</summary>
        public const double MinimumWavelengthMeters=0.0026;
        private static uint DetailSeed=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.DetailSeed;
        private static uint RegolithSeed=>Omni.Demos.Bodies.BodySurfaceProfiles.Moon.RegolithSeed;

        [SerializeField] private TextAsset heightData;
        [SerializeField] private int heightWidth=5760,heightHeight=2880;
        [SerializeField] private Material material;
        [SerializeField] private Mesh soccerMesh,golfMesh;
        [SerializeField] private bool pixelNoiseShading=true;
        [SerializeField] private bool terrainGeomorph=true;

        private PlanetHeightTerrainSource source;
        private IPlanetHeightProvider heights;
        private bool initialized;
        private double initializeMilliseconds;

        public void Configure(TextAsset data,int width,int height,Material terrainMaterial,Mesh soccer,Mesh golf){
            this.heightData=data;this.heightWidth=width;this.heightHeight=height;this.material=terrainMaterial;this.soccerMesh=soccer;this.golfMesh=golf;
        }

        public PlanetHeightTerrainSource Source=>this.source;
        public IPlanetHeightProvider Heights=>this.heights;
        /// <summary>細部の陰影を画素の大きさで選ぶ。形と接地の高さは変えない。有効中の変更は Cell を再生成する。</summary>
        public bool PixelNoiseShading{get=>this.pixelNoiseShading;set{if(this.pixelNoiseShading==value){return;}this.pixelNoiseShading=value;if(this.initialized){this.ConfigureTerrain();}}}
        /// <summary>地形の形の階層間補間。起動引数 -vgGeomorph があればその指定を優先する。</summary>
        public bool TerrainGeomorph{get=>this.terrainGeomorph;set{this.terrainGeomorph=value;if(this.source!=null){this.source.Geomorph=value;}}}
        public bool Initialized=>this.initialized;
        public double InitializeMilliseconds=>this.initializeMilliseconds;
        /// <summary>接地を地形から解いたか（解く前は <see cref="CosmicMoonApproach.DefaultLanding"/>）。</summary>
        public bool LandingSolved{get;private set;}
        public double LandingMilliseconds{get;private set;}
        /// <summary>接地を解き、接地の Cell と、そこへ降りる道が生成済みか（<see cref="PlanetLayerSource.ContactRegionsReady"/>）。着地の区間はこれが true になってから進める。</summary>
        public bool ContactReady=>this.LandingSolved&&this.source!=null&&this.source.ContactRegionsReady;
        /// <summary>解いた接地の記録（検証用）。ボールごとの落下の距離、接触の種類、使った三角形の数。</summary>
        public string LandingReport{get;private set;}

        // 接触の影の主光源は、着地した後も主光源の変化（着地の区間で地平線すれすれ → 標準）に追従させる。
        private Q m_LandingInverse=Q.identity;
        private bool m_HasLandingInverse;

        private void Update(){
            if(!this.LandingSolved||!this.m_HasLandingInverse){return;}
            this.WriteContactLight(this.m_LandingInverse);
        }

        private void WriteContactLight(Q inverse){
            Vector3 light=CosmicScaleDirector.ActiveKeyLight;
            CosmicVector lightLocal=CosmicVector.Rotate(inverse,new CosmicVector(light.x,light.y,light.z));
            Shader.SetGlobalVector(ContactLightId,new Vector4((float)lightLocal.X,(float)lightLocal.Y,(float)lightLocal.Z,0));
        }

        private void Start(){
            this.Initialize();
            // Play では起動時に接地を解く（Edit Mode は解く前の見積もりのまま）。
            if(Application.isPlaying){this.SolveLanding();}
        }

        private void OnDisable(){
            this.initialized=false;this.LandingSolved=false;this.source=null;this.heights=null;
            CosmicMoonApproach.ClearLanding();
        }

        /// <summary>高さの供給元を作り、VG の Layer に設定して、接地の領域を登録する。接地の解（<see cref="SolveLanding"/>）は呼び出し側が行う。</summary>
        public void Initialize(){
            if(this.initialized){return;}
            this.source=this.GetComponent<PlanetHeightTerrainSource>();
            if(this.source==null||this.heightData==null){return;}
            long start=System.Diagnostics.Stopwatch.GetTimestamp();
            double radius=CosmicMoonApproach.MoonRadius;
            IPlanetHeightProvider basis=CreateLolaProvider(this.heightData,this.heightWidth,this.heightHeight,radius);
            double texel=2*Math.PI*radius/this.heightWidth*2;
            var detail=new PlanetAmplifiedHeightProvider(basis,radius,texel*2,DetailAmplitudeMeters,DetailHurst,MinimumWavelengthMeters,DetailSeed);
            this.heights=new PlanetAmplifiedHeightProvider(detail,radius,RegolithWavelengthMeters,RegolithAmplitudeMeters,RegolithHurst,MinimumWavelengthMeters,RegolithSeed);
            if(this.material!=null){this.source.Material=this.material;}
            this.source.BuildMillisecondsPerFrame=6f;
            this.ConfigureTerrain();
            this.initialized=true;
            this.initializeMilliseconds=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
        }

        private void ConfigureTerrain(){
            PlanetNoiseShadingSource shading=this.pixelNoiseShading?PlanetNoiseShadingSource.Create(this.heights,this.source.PoolCapacity):null;
            float pixels=this.initialized?this.source.TargetPixels:4f;
            this.source.CellProperties=shading;
            this.source.Configure(shading??this.heights,(float)CosmicMoonApproach.MoonRadius,MaximumLevel,pixels);
            this.source.Geomorph=this.terrainGeomorph;
        }

        /// <summary>LOLA の格子（float32、メートル。北の行から南へ、経度 −180° から東へ）から、全球の高さの供給元を作る。幅と高さが偶数なら 2×2 の平均で半分にして持つ。</summary>
        public static IPlanetHeightProvider CreateLolaProvider(TextAsset data,int width,int height,double radius){
            var values=data.GetData<float>().ToArray();
            if(values.Length!=width*height){throw new InvalidOperationException("月の標高の画像の大きさが合いません: "+values.Length+" != "+width+"×"+height);}
            if(width%2==0&&height%2==0){
                values=PlanetEquirectangularHeightProvider.Downsample(values,width,height,out int w,out int h);width=w;height=h;
            }
            return new PlanetEquirectangularHeightProvider(values,width,height,radius);
        }

        /// <summary>
        /// ボール 2 つを月へ落としたときの接地の位置を、地形の三角形とボールのメッシュから解き、<see cref="CosmicMoonApproach.Landing"/> へ書く。
        /// ボールは世界の +X へ落ちる（月の中心から −X の側の面）。月の向きは <see cref="CosmicLayout.OrientationOf"/>。
        /// </summary>
        public bool SolveLanding(){
            this.Initialize();
            if(!this.initialized||this.source.Selector==null||this.soccerMesh==null||this.golfMesh==null){return false;}
            long start=System.Diagnostics.Stopwatch.GetTimestamp();
            double radius=CosmicMoonApproach.MoonRadius;
            Q rotation=CosmicLayout.OrientationOf(CosmicCatalog.Find("Moon"));
            Q inverse=Q.Inverse(rotation);
            // 世界の軸の方向を、月の局所の方向へ。
            CosmicVector Local(CosmicVector world)=>CosmicVector.Rotate(inverse,world);
            CosmicVector fall=Local(CosmicMoonApproach.FallDirection);
            CosmicVector up=-fall;
            // 地面の基準点（局所、半径の球面上。高さは見ない）。
            CosmicVector pointDouble=up*radius;
            L.Vector3 point=CosmicMath.Vector(pointDouble);
            CosmicVector pointRead=CosmicMath.Read(point);
            // 接地の領域を登録（描く Cell を階層に固定する）。
            // prefetch: 月が視錐台に入る前から、接地の Cell へ降りる道と周囲を作って残す（近づく・着地・引く間に、粗い Cell が見えたり、接地の三角形と描く三角形が違ったりしない）。
            this.source.SetContactRegions(new[]{new PlanetContactRegion(in point,ContactRadius,ContactLevel)},true);
            var terrain=new PlanetTriangleSoup();
            if(!this.source.TryBuildContactTerrain(in point,ContactRadius,ContactLevel,terrain)){return false;}
            var report=new System.Text.StringBuilder();
            CosmicVector soccer=SolveBall(this.soccerMesh,CosmicMoonApproach.SoccerRadius*2,CosmicMoonApproach.SoccerLateral,Local,pointRead,up,fall,terrain,inverse,out string soccerReport);
            CosmicVector golf=SolveBall(this.golfMesh,CosmicMoonApproach.GolfRadius*2,CosmicMoonApproach.GolfLateral,Local,pointRead,up,fall,terrain,inverse,out string golfReport);
            if(double.IsNaN(soccer.X)||double.IsNaN(golf.X)){this.LandingReport="接地を解けません: "+soccerReport+" / "+golfReport;return false;}
            CosmicMoonApproach.Landing=new CosmicBallLanding(soccer,golf);
            this.LandingSolved=true;
            // 基準点（着地点）を決め、着地したボール 2 つの位置をシェーダーへ書く（接触の影）。
            this.source.SetReferencePoint(in point);
            this.WriteContactGlobals(pointRead,soccer,golf,Local,inverse);
            this.LandingMilliseconds=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            report.Append("soccer ").Append(soccerReport).Append("; golf ").Append(golfReport).Append("; terrainTriangles=").Append(terrain.TriangleCount);
            this.LandingReport=report.ToString();
            return true;
        }

        private static readonly int ContactBallsId=Shader.PropertyToID("_CosmicContactBalls");
        private static readonly int ContactLightId=Shader.PropertyToID("_CosmicContactLight");

        // 着地したボール 2 つ（基準点からの相対、惑星の局所）と、主光源の向き（惑星の局所）を、shader の global へ。
        private void WriteContactGlobals(CosmicVector pointRead,CosmicVector soccerWorld,CosmicVector golfWorld,Func<CosmicVector,CosmicVector> toLocal,Q inverse){
            CosmicVector soccerLocal=toLocal(soccerWorld)-pointRead,golfLocal=toLocal(golfWorld)-pointRead;
            this.m_LandingInverse=inverse;this.m_HasLandingInverse=true;
            Shader.SetGlobalVectorArray(ContactBallsId,new[]{
                new Vector4((float)soccerLocal.X,(float)soccerLocal.Y,(float)soccerLocal.Z,(float)CosmicMoonApproach.SoccerRadius),
                new Vector4((float)golfLocal.X,(float)golfLocal.Y,(float)golfLocal.Z,(float)CosmicMoonApproach.GolfRadius),
            });
            this.WriteContactLight(inverse);
        }

        // 1 つのボールを、地面の基準点の真上（横にずらして）から世界の +X（局所では fall）へ落とし、接地したときの中心の位置を、月の中心からの差（世界の軸）で返す。解けなければ NaN。
        private static CosmicVector SolveBall(Mesh mesh,double diameter,double lateralWorldY,Func<CosmicVector,CosmicVector> toLocal,CosmicVector pointRead,CosmicVector up,CosmicVector fall,
            PlanetTriangleSoup terrain,Q inverse,out string report){
            report="";
            const double StartHeight=30000;
            CosmicVector lateral=toLocal(new CosmicVector(0,lateralWorldY,0));
            CosmicVector start=up*StartHeight+lateral;
            Vector3[] vertices=mesh.vertices;int[] triangles=mesh.triangles;
            var body=new PlanetTriangleSoup();
            for(int i=0;i<vertices.Length;i++){
                // ボールの物体空間（世界の姿勢は単位。CosmicLayout.OrientationOf はボールで単位）の頂点を、月の局所へ。
                CosmicVector v=CosmicVector.Rotate(inverse,new CosmicVector(vertices[i].x*diameter,vertices[i].y*diameter,vertices[i].z*diameter));
                body.AddVertex(new PlanetDouble3(start.X+v.X,start.Y+v.Y,start.Z+v.Z));
            }
            body.Indices.AddRange(triangles);
            if(!PlanetTerrainContact.TrySolve(body,terrain,new PlanetDouble3(fall.X,fall.Y,fall.Z),out PlanetContactResult result)){report="no contact";return new CosmicVector(double.NaN,double.NaN,double.NaN);}
            report="travel="+result.Travel.ToString("R")+" kind="+result.Kind+" bodyTriangles="+result.BodyTriangles;
            CosmicVector centerLocal=pointRead+start+fall*result.Travel;
            return CosmicVector.Rotate(CosmicLayout.OrientationOf(CosmicCatalog.Find("Moon")),centerLocal);
        }
    }
}
