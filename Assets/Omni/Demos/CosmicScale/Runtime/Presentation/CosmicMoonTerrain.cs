using System;
using Omni.Moon;
using UnityEngine;
using VirtualGeometry.World;
using L=Omni.Logical;
using Q=UnityEngine.Quaternion;

namespace Omni.CosmicScale{
    /// <summary>
    /// CosmicScale の月の差し込み。月そのものはデモ共通の月の Prefab（Demos/Shared/Moon/Moon.prefab、<see cref="MoonSurface"/>）の写しで、
    /// 高さ（pack の LOLA・細部・砂・生成クレーター）と色は月の共通の部品が作る。この部品は CosmicScale だけの物を足す: Cell の最大の階層（<see cref="MaximumLevel"/>）と、ボールの接地。
    /// 落ちたボールの接地点には接地の領域（<see cref="PlanetLayerSource.SetContactRegions"/>）を登録し、その Cell を階層 <see cref="ContactLevel"/>（quad 約 2.5 mm）まで細かくして
    /// 退避させず、ボールのメッシュと地形の三角形（描く三角形そのもの）から接地の位置を厳密に解く（<see cref="PlanetTerrainContact"/>。隙間もめり込みも無い）。
    /// 接地点の高さは pack から届くので、届くまで毎フレーム解き直す（解く前は <see cref="CosmicMoonApproach.DefaultLanding"/>。Director は着地の区間の前で解けるのを待つ）。
    /// 解いた位置は <see cref="CosmicMoonApproach.Landing"/> へ書く。月の位置・向きは Logical の Transform（同じ GameObject）、描画の配置は VG の <c>OmniPlanetPlacement</c>（同じ GameObject）。
    /// 2026-11-19 に CosmicScale 専用の月（起動時に読む LOLA の高さと CosmicMoonTerrain.shader）から、デモ共通の月の Prefab へ置き換えた。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-90)]
    [RequireComponent(typeof(MoonSurface))]
    public sealed class CosmicMoonTerrain:MonoBehaviour,IMoonSurfaceCells{
        /// <summary>接地の領域の Cell の階層（月で quad = R·(π/2)·2^-L/64 ≈ 2.5 mm、Cell ≈ 16 cm）と、領域の半径（m）。</summary>
        public const int ContactLevel=24;
        public const float ContactRadius=0.6f;
        public const int MaximumLevel=26;
        /// <summary>Cell の頂点を作る 1 フレームの予算（ミリ秒）。</summary>
        public const float BuildMillisecondsPerFrame=6f;
        [SerializeField] private Mesh soccerMesh,golfMesh;
        [SerializeField] private bool terrainGeomorph=true;

        private MoonSurface m_Surface;
        private bool m_ContactRegistered;
        private int m_LandingAttempts;

        public void Configure(Mesh soccer,Mesh golf){
            this.soccerMesh=soccer;this.golfMesh=golf;
        }

        private MoonSurface Surface=>this.m_Surface!=null?this.m_Surface:(this.m_Surface=this.GetComponent<MoonSurface>());
        /// <summary>月の地形の Cell を作る供給元（月の共通の部品が持つ）。用意する前は null。</summary>
        public PlanetHeightTerrainSource Source=>this.Surface!=null&&this.Surface.Initialized?this.Surface.Terrain:null;
        /// <summary>接地が使う高さ（月の共通の部品が組み立てた物）。用意する前は null。</summary>
        public IPlanetHeightProvider Heights=>this.Surface!=null?this.Surface.SurfaceHeights:null;
        /// <summary>地形の形の階層間補間。起動引数 -vgGeomorph があればその指定を優先する。</summary>
        public bool TerrainGeomorph{get=>this.terrainGeomorph;set{this.terrainGeomorph=value;if(this.Source!=null){this.Source.Geomorph=value;}}}
        public bool Initialized=>this.Source!=null;
        /// <summary>接地を解こうとした回数（接地点の高さが届くまで毎フレーム試す）。</summary>
        public int LandingAttempts=>this.m_LandingAttempts;
        /// <summary>接地を地形から解いたか（解く前は <see cref="CosmicMoonApproach.DefaultLanding"/>）。</summary>
        public bool LandingSolved{get;private set;}
        public double LandingMilliseconds{get;private set;}
        /// <summary>接地を解き、接地の Cell と、そこへ降りる道が生成済みか（<see cref="PlanetLayerSource.ContactRegionsReady"/>）。着地の区間はこれが true になってから進める。</summary>
        public bool ContactReady=>this.LandingSolved&&this.Source!=null&&this.Source.ContactRegionsReady;
        /// <summary>解いた接地の記録（検証用）。ボールごとの落下の距離、接触の種類、使った三角形の数。</summary>
        public string LandingReport{get;private set;}

        // ---- IMoonSurfaceCells（月の共通の部品が、地形を用意するときに呼ぶ）----

        int IMoonSurfaceCells.MaximumLevel=>MaximumLevel;
        float IMoonSurfaceCells.TargetPixels=>MoonSurface.DefaultTargetPixels;
        IPlanetHeightProvider IMoonSurfaceCells.WrapHeights(PlanetCraterHeightProvider heights)=>heights;
        IPlanetCellPropertySource IMoonSurfaceCells.WrapCellProperties(IPlanetCellPropertySource inner)=>inner;
        void IMoonSurfaceCells.ConfigureTerrain(PlanetHeightTerrainSource terrain){
            terrain.BuildMillisecondsPerFrame=BuildMillisecondsPerFrame;
            terrain.Geomorph=this.terrainGeomorph;
        }

        private static readonly int ContactBallsId=Shader.PropertyToID("_LunarContactBalls");
        private static readonly int ContactLightId=Shader.PropertyToID("_LunarContactLight");
        // 接触の影の主光源は、着地した後も主光源の変化（着地の区間で地平線すれすれ → 標準）に追従させる。
        private Q m_LandingInverse=Q.identity;
        private bool m_HasLandingInverse;

        private void Update(){
            // Play では接地を解けるまで毎フレーム試す（Edit Mode は解く前の見積もりのまま）。
            if(Application.isPlaying&&!this.LandingSolved){this.SolveLanding();}
            if(this.LandingSolved&&this.m_HasLandingInverse){this.WriteContactLight(this.m_LandingInverse);}
        }

        private void WriteContactLight(Q inverse){
            Vector3 light=CosmicScaleDirector.ActiveKeyLight;
            CosmicVector lightLocal=CosmicVector.Rotate(inverse,new CosmicVector(light.x,light.y,light.z));
            Shader.SetGlobalVector(ContactLightId,new Vector4((float)lightLocal.X,(float)lightLocal.Y,(float)lightLocal.Z,0));
        }

        // 着地したボール 2 つ（基準点からの相対、月の局所）と、主光源の向き（月の局所）を、共通の月のシェーダー（LunarContactShade.hlsl）の global へ。
        private void WriteContactGlobals(CosmicVector pointRead,CosmicVector soccerWorld,CosmicVector golfWorld,Func<CosmicVector,CosmicVector> toLocal,Q inverse){
            CosmicVector soccerLocal=toLocal(soccerWorld)-pointRead,golfLocal=toLocal(golfWorld)-pointRead;
            this.m_LandingInverse=inverse;this.m_HasLandingInverse=true;
            Shader.SetGlobalVectorArray(ContactBallsId,new[]{
                new Vector4((float)soccerLocal.X,(float)soccerLocal.Y,(float)soccerLocal.Z,(float)CosmicMoonApproach.SoccerRadius),
                new Vector4((float)golfLocal.X,(float)golfLocal.Y,(float)golfLocal.Z,(float)CosmicMoonApproach.GolfRadius),
            });
            this.WriteContactLight(inverse);
        }

        private void OnDisable(){
            this.LandingSolved=false;this.m_ContactRegistered=false;this.m_LandingAttempts=0;this.m_HasLandingInverse=false;
            // 着地した球を消す（半径 0 = 無し）。他の場面の月に接触の影を残さない。
            Shader.SetGlobalVectorArray(ContactBallsId,new Vector4[2]);
            CosmicMoonApproach.ClearLanding();
        }

        /// <summary>
        /// ボール 2 つを月へ落としたときの接地の位置を、地形の三角形とボールのメッシュから解き、<see cref="CosmicMoonApproach.Landing"/> へ書く。接地点の高さが届いていなければ false。
        /// ボールは世界の +X へ落ちる（月の中心から −X の側の面）。月の向きは <see cref="CosmicLayout.OrientationOf"/>。
        /// </summary>
        public bool SolveLanding(){
            PlanetHeightTerrainSource source=this.Source;
            if(source==null||source.Selector==null||this.soccerMesh==null||this.golfMesh==null){
                this.LandingReport="接地を解く準備ができていません: source="+(source!=null)+" selector="+(source?.Selector!=null)+" soccer="+(this.soccerMesh!=null)+" golf="+(this.golfMesh!=null);
                return false;
            }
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
            // 登録が接地点の高さの取得も始める（届くまで TryBuildContactTerrain は失敗する）。
            if(!this.m_ContactRegistered){source.SetContactRegions(new[]{new PlanetContactRegion(in point,ContactRadius,ContactLevel)},true);this.m_ContactRegistered=true;}
            this.m_LandingAttempts++;
            var terrain=new PlanetTriangleSoup();
            if(!source.TryBuildContactTerrain(in point,ContactRadius,ContactLevel,terrain)){this.LandingReport="接地点の高さを待っています（階層 "+ContactLevel+"、"+this.m_LandingAttempts+" 回目）。";return false;}
            var report=new System.Text.StringBuilder();
            CosmicVector soccer=SolveBall(this.soccerMesh,CosmicMoonApproach.SoccerRadius*2,CosmicMoonApproach.SoccerLateral,Local,pointRead,up,fall,terrain,inverse,out string soccerReport);
            CosmicVector golf=SolveBall(this.golfMesh,CosmicMoonApproach.GolfRadius*2,CosmicMoonApproach.GolfLateral,Local,pointRead,up,fall,terrain,inverse,out string golfReport);
            if(double.IsNaN(soccer.X)||double.IsNaN(golf.X)){this.LandingReport="接地を解けません: "+soccerReport+" / "+golfReport;return false;}
            CosmicMoonApproach.Landing=new CosmicBallLanding(soccer,golf);
            this.LandingSolved=true;
            // 基準点（着地点）を決める（着地点の近くの Cell の頂点の桁を保つ）。
            source.SetReferencePoint(in point);
            this.WriteContactGlobals(pointRead,soccer,golf,Local,inverse);
            this.LandingMilliseconds=(System.Diagnostics.Stopwatch.GetTimestamp()-start)*1000.0/System.Diagnostics.Stopwatch.Frequency;
            report.Append("soccer ").Append(soccerReport).Append("; golf ").Append(golfReport).Append("; terrainTriangles=").Append(terrain.TriangleCount);
            this.LandingReport=report.ToString();
            return true;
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
