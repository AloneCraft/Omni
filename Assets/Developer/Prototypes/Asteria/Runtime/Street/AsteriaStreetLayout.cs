using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni.Asteria{
    /// <summary>
    /// 夜の通りの層（計画書 DevelopmentDocs/Plans/AsteriaNightStreet.md「E4 の設計」の 2。段 = 層の集合で、段 k は段 k−1 の層に層を足したもの）。
    /// 段 0: 床・建物の箱・床の導線。段 1: 外装（トリムシート）・壁の配管とダクト・構造柱とアーチ・配管橋。段 2: キャットウォーク・壁の機械・軌道・床の印。
    /// </summary>
    public enum AsteriaStreetLayer{
        Floor=0,Boxes=1,Lines=2,
        Facade=3,Pipes=4,Structure=5,Bridges=6,
        Catwalk=7,Machines=8,Rail=9,FloorMarks=10,
    }

    /// <summary>層のメッシュの項目 1 つ（建物 1 棟・区画の片側の設備など）。Build（通りの面）か Trim（トリムシートの外装）のどちらか。</summary>
    public readonly struct AsteriaStreetItem{
        public readonly Action<AsteriaStreetMeshBuilder> Build;
        public readonly Action<AsteriaMeshKit> Trim;
        /// <summary>面の分割の最大の辺（m。0 は箱の既定 <see cref="AsteriaStreetLayout.BoxEdge"/>）。</summary>
        public readonly float MaxEdge;
        public AsteriaStreetItem(Action<AsteriaStreetMeshBuilder> build,float maxEdge=0f){this.Build=build;this.Trim=null;this.MaxEdge=maxEdge;}
        public AsteriaStreetItem(Action<AsteriaMeshKit> trim){this.Build=null;this.Trim=trim;this.MaxEdge=0f;}
    }

    /// <summary>通りの建物 1 棟（通りの局所。箱の通りに面した面は x = ±(<see cref="AsteriaStreetLayout.WallX"/> + <see cref="AsteriaStreetLayout.BoxOutset"/>)）。</summary>
    public readonly struct AsteriaStreetBuilding{
        /// <summary>−1 = 西（左）、+1 = 東（右）。</summary>
        public readonly int Side;
        /// <summary>キットの型（AsteriaKitCatalog の Type）。</summary>
        public readonly string Type;
        public readonly float S0,S1,Depth,Height;
        /// <summary>変種と灯りの並びの種（決定論）。</summary>
        public readonly uint Key;
        public AsteriaStreetBuilding(int side,string type,float s0,float s1,float depth,float height,uint key){
            this.Side=side;this.Type=type;this.S0=s0;this.S1=s1;this.Depth=depth;this.Height=height;this.Key=key;
        }
        /// <summary>箱の通りに面した面と奥の面の x（符号つき）。</summary>
        public float NearX=>this.Side*(AsteriaStreetLayout.WallX+AsteriaStreetLayout.BoxOutset);
        public float FarX=>this.Side*(AsteriaStreetLayout.WallX+AsteriaStreetLayout.BoxOutset+this.Depth);
    }

    /// <summary>通りの発光の線 1 本（見える帯と、同じ値の線光源。光を落とさない線は Kind = Unspecified）。</summary>
    public readonly struct AsteriaStreetLine{
        public readonly Vector3 A,B;
        /// <summary>帯の面の向き（床の線は上、壁の線は通りの側）。</summary>
        public readonly Vector3 Normal;
        public readonly float Radius;
        public readonly Vector3 Radiance;
        public readonly AsteriaLineLightKind Kind;
        public readonly AsteriaStreetLayer Layer;
        /// <summary>床に貼る平らな帯（true）か、断面 2r × 2r の角柱（false）か。</summary>
        public readonly bool Flat;
        /// <summary>線光源として Shader へ渡すか（false は発光だけ。アーチの下面の線）。</summary>
        public readonly bool Light;
        public AsteriaStreetLine(Vector3 a,Vector3 b,Vector3 normal,float radius,Vector3 radiance,AsteriaLineLightKind kind,AsteriaStreetLayer layer,bool flat,bool light=true){
            this.A=a;this.B=b;this.Normal=normal;this.Radius=radius;this.Radiance=radiance;this.Kind=kind;this.Layer=layer;this.Flat=flat;this.Light=light;
        }
        /// <summary>線光源の中心線の始点・終点（床の帯は面から半径だけ浮かせる。角柱は中心）。</summary>
        public Vector3 LightA=>this.Flat?this.A+this.Normal*this.Radius:this.A;
        public Vector3 LightB=>this.Flat?this.B+this.Normal*this.Radius:this.B;
    }

    /// <summary>
    /// 夜の通りの決定論の配置（Unity のオブジェクトを作らない。計画書「決定案」の位置・寸法と、Blender の目標画 Blender~/street_lookdev.py の final5 の区画の設備）。
    /// 通りの局所座標は x = 東、y = 上（床の上面が 0）、z = s = 北（原点 O = 発着台の中心の真下）。
    /// 目標画との違い（根拠つき）: (1) 区画の始点は s = −12 + 24 m（目標画は −24 + 24 m）。昇降台（s = ±3.5 m）が降りる所にアーチ（s = 0）を通さないため。
    /// (2) 高架の軌道は x = −6.5 m（目標画は −4.5 m）。昇降台の柱（x = ±4 m）と台（±3.5 m）に重ねないため。(3) 配管橋は区画の中央 s = 72・144・240・336 m、高さ 22 m
    /// （高さ 20 m の橋はダクトの束（上端 20 m）を貫くため）。(4) 建物は Blender のキットの形ではなく、キットの型ごとの寸法の箱にトリムシートを敷く（都市の外装と同じ規則）。
    /// </summary>
    public sealed class AsteriaStreetLayout{
        // ─────────────── 寸法（計画書「決定案」） ───────────────
        /// <summary>建物の通りに面した面（外装の面）の |x|（m）。床は壁から壁まで 25 m。</summary>
        public const float WallX=12.5f;
        /// <summary>段 0 の箱の面は、外装の面の 0.4 m 奥（外装は箱から <see cref="AsteriaKitFacade.WallOutset"/> だけ外へ出るので、外装の面が x = ±WallX に来る）。</summary>
        public const float BoxOutset=AsteriaKitFacade.WallOutset;
        /// <summary>床の |x|（外装と箱の足元の下まで敷く。隙間を開けない）。</summary>
        public const float FloorHalfWidth=13.2f;
        public const float FloorStart=-26f,FloorEnd=660f;
        public const float BuildingStart=-12f,BuildingEnd=640f;
        /// <summary>床の格子と、箱・外装・設備の長い辺の分割（m）。床の縁は地面へ SkirtDepth m 下ろす。</summary>
        public const float FloorCell=2f,BoxEdge=8f,SkirtDepth=1f;
        /// <summary>床の誘導線・壁際の線の |x|、中央の破線の長さと間隔（m）。</summary>
        public const float GuideX=7.6f,EdgeLineX=11.7f,DashLength=3f,DashPitch=7f;
        /// <summary>区画（目標画の BAY）。始点 s = BayStart + Bay × m、m = 0..BayCount−1。</summary>
        public const float Bay=24f,BayStart=-12f;
        public const int BayCount=27;
        /// <summary>壁の導管の高さ、キャットウォークの高さ、アーチの起点の高さとせり上がり、構造柱の中心の壁からの深さ（m）。</summary>
        public const float DuctLow=4.6f,DuctHigh=8.8f,CatwalkZ=6.4f,Spring=24f,ArchRise=6f,ColumnDepth=0.75f;
        /// <summary>高架の軌道の中心の x と高さ（m）。</summary>
        public const float RailX=-6.5f,RailZ=16f;
        /// <summary>配管橋の s（m。区画の中央）と高さ（m）。</summary>
        public static readonly float[] BridgeS={72f,144f,240f,336f};
        public const float BridgeZ=22f;
        /// <summary>導線の発光の放射輝度の倍率（発光の帯と線光源の両方に同じ値が入る）。</summary>
        public const float RadianceScale=12f;
        public static readonly Vector3 Orange=new(1.00f,0.42f,0.08f),Cyan=new(0.18f,0.78f,1.00f),Red=new(1.00f,0.08f,0.04f);

        // 塗り（目標画の材質の色と粗さ。リニア）。目標画の材質は金属（metallic 0.3〜0.9）で拡散が (1 − metallic) 倍に弱いので、
        // 拡散と線光源の誘電体の鏡面だけの通りの Shader では、反射率を「色 × (1 − metallic) × 1.5」にする（1.5 は金属の鏡面の照り返しの分の目安。目視で合わせた）
        public static readonly AsteriaStreetSurface Metal=AsteriaStreetSurface.Paint(new Vector3(0.06f,0.065f,0.075f)*(0.25f*1.5f),0.38f);
        public static readonly AsteriaStreetSurface Dark=AsteriaStreetSurface.Paint(new Vector3(0.015f,0.016f,0.02f)*(0.5f*1.5f),0.5f);
        public static readonly AsteriaStreetSurface Pipe=AsteriaStreetSurface.Paint(new Vector3(0.20f,0.21f,0.23f)*(0.1f*1.5f),0.28f);
        public static readonly AsteriaStreetSurface Grate=AsteriaStreetSurface.Paint(new Vector3(0.04f,0.04f,0.045f)*(0.2f*1.5f),0.45f);
        public static readonly AsteriaStreetSurface Steel=AsteriaStreetSurface.Paint(new Vector3(0.17f,0.18f,0.20f)*(0.2f*1.5f),0.42f);
        public static readonly AsteriaStreetSurface Crate=AsteriaStreetSurface.Paint(new Vector3(0.35f,0.22f,0.06f)*0.7f,0.5f);

        /// <summary>層 → 支える層（計画書の「浮きの防止」。支える層が描かれていない層は描かない）。</summary>
        public static IReadOnlyList<AsteriaStreetLayer> Supports(AsteriaStreetLayer layer){
            switch(layer){
                case AsteriaStreetLayer.Boxes:case AsteriaStreetLayer.Lines:return new[]{AsteriaStreetLayer.Floor};
                case AsteriaStreetLayer.Facade:case AsteriaStreetLayer.Pipes:case AsteriaStreetLayer.Structure:case AsteriaStreetLayer.Bridges:return new[]{AsteriaStreetLayer.Boxes};
                case AsteriaStreetLayer.Catwalk:case AsteriaStreetLayer.Machines:case AsteriaStreetLayer.Rail:return new[]{AsteriaStreetLayer.Facade,AsteriaStreetLayer.Boxes};
                case AsteriaStreetLayer.FloorMarks:return new[]{AsteriaStreetLayer.Floor};
                default:return Array.Empty<AsteriaStreetLayer>();
            }
        }

        /// <summary>段 tier で足す層（段 0 = 床・箱・線、1 = 外装・配管・構造・橋、2 = キャットウォーク・機械・軌道・床の印）。</summary>
        public static IReadOnlyList<AsteriaStreetLayer> TierLayers(int tier){
            switch(tier){
                case 0:return new[]{AsteriaStreetLayer.Floor,AsteriaStreetLayer.Boxes,AsteriaStreetLayer.Lines};
                case 1:return new[]{AsteriaStreetLayer.Facade,AsteriaStreetLayer.Pipes,AsteriaStreetLayer.Structure,AsteriaStreetLayer.Bridges};
                case 2:return new[]{AsteriaStreetLayer.Catwalk,AsteriaStreetLayer.Machines,AsteriaStreetLayer.Rail,AsteriaStreetLayer.FloorMarks};
                default:throw new ArgumentOutOfRangeException(nameof(tier));
            }
        }
        public const int TierCount=3;
        /// <summary>層が最初に入る段。</summary>
        public static int TierOf(AsteriaStreetLayer layer)=>layer<=AsteriaStreetLayer.Lines?0:layer<=AsteriaStreetLayer.Bridges?1:2;
        /// <summary>床だけは床の材質（床の画素の印を立てる）。ほかは壁の材質。</summary>
        public static bool UsesFloorMaterial(AsteriaStreetLayer layer)=>layer==AsteriaStreetLayer.Floor;

        // ─────────────── 配置 ───────────────
        private readonly List<AsteriaStreetBuilding> buildings=new();
        private readonly List<AsteriaStreetLine> lines=new();
        private readonly AsteriaKitCatalog catalog;

        /// <summary>建物（両側。s の昇順）。</summary>
        public IReadOnlyList<AsteriaStreetBuilding> Buildings=>this.buildings;
        /// <summary>発光の線（線光源と見える帯の正本）。</summary>
        public IReadOnlyList<AsteriaStreetLine> Lines=>this.lines;
        /// <summary>外装を敷かなかった建物（カタログが無い・型が無い）。</summary>
        public int FacadeSkipped{get;private set;}

        /// <param name="catalog">都市キットの採用結果（外装の様式）。null なら外装は敷かない（Fail Closed: 段 1 の外装の層は空）。</param>
        public AsteriaStreetLayout(AsteriaKitCatalog catalog){
            this.catalog=catalog;
            this.PlaceBuildings();
            this.PlaceLines();
        }

        /// <summary>建物の型ごとの寸法（通りに沿った長さ、奥行き、高さ。m）。キットの公称（build_kit.py の TYPES）を通りに合わせて縮めた値。高さは排熱塔（z = 26〜33 m）が載る 36 m 以上。</summary>
        private static (float Along,float Depth,float Height) Dimensions(string type){
            switch(type){
                case "Works":return (64f,48f,36f);
                case "Tower":return (40f,40f,160f);
                case "Slab":return (80f,24f,72f);
                case "Block":return (56f,48f,48f);
                case "Civic":return (64f,56f,44f);
                default:return (48f,40f,40f);
            }
        }
        // 目標画の並び（street_lookdev.py の seq。西は 0 番、東は 3 番から）
        private static readonly string[] Sequence={"Works","Tower","Slab","Block","Works","Tower","Block","Slab","Civic","Works"};

        private void PlaceBuildings(){
            foreach(int side in new[]{-1,1}){
                int i=side<0?0:3;
                float s=BuildingStart;
                int count=0;
                while(s<BuildingEnd-1e-3f){
                    string type=Sequence[i%Sequence.Length];i++;
                    (float along,float depth,float height)=Dimensions(type);
                    uint key=Hash((uint)(side+2),(uint)count);
                    height+=(key%3)*4f;
                    float s1=s+along;
                    // 最後の 1 棟は区間の終わり（640 m）で切る。短く余るときは前の棟を伸ばす
                    if(BuildingEnd-s1<16f){s1=BuildingEnd;}
                    this.buildings.Add(new AsteriaStreetBuilding(side,type,s,s1,depth,height,key));
                    s=s1;count++;
                }
            }
        }

        /// <summary>決定論の 32 bit の混ぜ合わせ（建物の種）。</summary>
        public static uint Hash(uint a,uint b){
            uint h=a*0x9E3779B1u^(b+0x7F4A7C15u)*0x85EBCA77u;
            h^=h>>15;h*=0x2C1B3C6Du;h^=h>>12;h*=0x297A2D39u;h^=h>>15;
            return h;
        }

        /// <summary>壁（side = −1 西 / +1 東）の外装の面から通りの側へ d m の x。</summary>
        public static float Wx(int side,float d)=>side*(WallX-d);
        /// <summary>区画 m の始点の s。</summary>
        public static float BayS(int m)=>BayStart+Bay*m;
        /// <summary>壁 side から通りへ向く向き。</summary>
        public static Vector3 ToStreet(int side)=>side<0?Vector3.right:Vector3.left;

        private void PlaceLines(){
            Vector3 orange=Orange*RadianceScale,cyan=Cyan*RadianceScale;
            // 段 0: 床の誘導線（橙、x = ±7.6、幅 0.12 m）・壁際の線（青、±11.7、幅 0.05 m）・中央の破線（青、3 m を 7 m ごと、幅 0.18 m）。床の上 2 cm を通す
            const float floorY=0.02f;
            foreach(int side in new[]{-1,1}){
                for(float s=FloorStart;s<FloorEnd-1e-3f;s+=Bay){
                    float e=Mathf.Min(FloorEnd,s+Bay);
                    this.lines.Add(new AsteriaStreetLine(new Vector3(side*GuideX,floorY,s),new Vector3(side*GuideX,floorY,e),Vector3.up,0.06f,orange,AsteriaLineLightKind.FloorGuide,AsteriaStreetLayer.Lines,true));
                    this.lines.Add(new AsteriaStreetLine(new Vector3(side*EdgeLineX,floorY,s),new Vector3(side*EdgeLineX,floorY,e),Vector3.up,0.025f,cyan,AsteriaLineLightKind.FloorEdge,AsteriaStreetLayer.Lines,true));
                }
            }
            for(float s=FloorStart+2f;s+DashLength<=FloorEnd;s+=DashPitch){
                this.lines.Add(new AsteriaStreetLine(new Vector3(0f,floorY,s),new Vector3(0f,floorY,s+DashLength),Vector3.up,0.09f,cyan,AsteriaLineLightKind.FloorDash,AsteriaStreetLayer.Lines,true));
            }
            // 段 1: 壁の導管の光（下 4.6 m は青、上 8.8 m は橙。導管の通りの側、壁から 0.38 m）。区画ごとの線分（区画ごとのまとめで 1 本になる）
            foreach(int side in new[]{-1,1}){
                Vector3 n=ToStreet(side);
                for(int m=0;m<BayCount;m++){
                    float s0=Mathf.Max(BuildingStart,BayS(m)),s1=Mathf.Min(BuildingEnd,BayS(m)+Bay);
                    this.lines.Add(new AsteriaStreetLine(new Vector3(Wx(side,0.38f),DuctLow,s0),new Vector3(Wx(side,0.38f),DuctLow,s1),n,0.025f,cyan,AsteriaLineLightKind.WallPipe,AsteriaStreetLayer.Pipes,false));
                    this.lines.Add(new AsteriaStreetLine(new Vector3(Wx(side,0.38f),DuctHigh,s0),new Vector3(Wx(side,0.38f),DuctHigh,s1),n,0.025f,orange,AsteriaLineLightKind.WallPipe,AsteriaStreetLayer.Pipes,false));
                }
                // 最後の区画の後（区画の終わり 636 m から 640 m）
                float tail=BayS(BayCount);
                if(tail<BuildingEnd){
                    this.lines.Add(new AsteriaStreetLine(new Vector3(Wx(side,0.38f),DuctLow,tail),new Vector3(Wx(side,0.38f),DuctLow,BuildingEnd),n,0.025f,cyan,AsteriaLineLightKind.WallPipe,AsteriaStreetLayer.Pipes,false));
                    this.lines.Add(new AsteriaStreetLine(new Vector3(Wx(side,0.38f),DuctHigh,tail),new Vector3(Wx(side,0.38f),DuctHigh,BuildingEnd),n,0.025f,orange,AsteriaLineLightKind.WallPipe,AsteriaStreetLayer.Pipes,false));
                }
            }
            // 段 1: 構造柱の縦の線（青、柱の前面のリブの間、z = 0.5〜22.5）とアーチの下面の線（青。14 分割の放物線の発光だけ）
            for(int m=0;m<BayCount;m++){
                float s=BayS(m);
                foreach(int side in new[]{-1,1}){
                    this.lines.Add(new AsteriaStreetLine(new Vector3(Wx(side,1.37f),0.5f,s),new Vector3(Wx(side,1.37f),22.5f,s),ToStreet(side),0.03f,cyan,AsteriaLineLightKind.Structure,AsteriaStreetLayer.Structure,false));
                }
                ArchLines(s,cyan,this.lines);
            }
            // 段 1: 配管橋の下面の線（青）
            foreach(float s in BridgeS){
                this.lines.Add(new AsteriaStreetLine(new Vector3(-(WallX+3f),BridgeZ,s-0.92f),new Vector3(WallX+3f,BridgeZ,s-0.92f),Vector3.down,0.03f,cyan,AsteriaLineLightKind.Structure,AsteriaStreetLayer.Bridges,false));
            }
            // 段 2: キャットウォークの縁（橙、壁から 1.83 m、床から 6.38 m）と高架の軌道の下面の線（青）
            foreach(int side in new[]{-1,1}){
                for(int m=0;m<BayCount;m++){
                    float s0=Mathf.Max(BuildingStart,BayS(m)),s1=Mathf.Min(BuildingEnd,BayS(m)+Bay);
                    this.lines.Add(new AsteriaStreetLine(new Vector3(Wx(side,1.83f),CatwalkZ-0.02f,s0),new Vector3(Wx(side,1.83f),CatwalkZ-0.02f,s1),ToStreet(side),0.025f,orange,AsteriaLineLightKind.CatwalkEdge,AsteriaStreetLayer.Catwalk,false));
                }
            }
            for(float s=FloorStart;s<FloorEnd-1e-3f;s+=Bay){
                float e=Mathf.Min(FloorEnd,s+Bay);
                this.lines.Add(new AsteriaStreetLine(new Vector3(RailX+1.12f,RailZ-0.4f,s),new Vector3(RailX+1.12f,RailZ-0.4f,e),Vector3.right,0.03f,cyan,AsteriaLineLightKind.WallPipe,AsteriaStreetLayer.Rail,false));
            }
        }

        /// <summary>アーチの柱頭の x（中心の壁からの深さ ColumnDepth）と、高さの放物線 z(x)。</summary>
        public static float ArchHalfSpan=>WallX-ColumnDepth;
        public static float ArchZ(float x)=>Spring+ArchRise*(1f-(x/ArchHalfSpan)*(x/ArchHalfSpan));

        /// <summary>
        /// アーチ 1 本の下面の線: 見える帯（14 分割の放物線）。線光源にはしない（発光だけ）: 高さ 24〜30 m の線は届く距離（25 m）の中に床がほとんど入らず、
        /// 2 本の弦の線光源にすると区画あたり約 6 項目を足す（費用と画の差は計画書「通りの本実装 第 1 弾」の線光源の費用）。
        /// </summary>
        private static void ArchLines(float s,Vector3 radiance,List<AsteriaStreetLine> into){
            const int n=14;
            float xe=ArchHalfSpan;
            for(int i=0;i<n;i++){
                float x0=-xe+2f*xe*i/n,x1=-xe+2f*xe*(i+1)/n;
                Vector3 a=new(x0,ArchZ(x0),s),b=new(x1,ArchZ(x1),s);
                Vector3 dir=(b-a).normalized;
                Vector3 normalUp=new Vector3(-dir.y,dir.x,0f);   // 梁の上向きの法線
                into.Add(new AsteriaStreetLine(a-normalUp*0.36f,b-normalUp*0.36f,-normalUp,0.03f,radiance,AsteriaLineLightKind.Structure,AsteriaStreetLayer.Structure,false,light:false));
            }
        }

        /// <summary>線光源（光源として渡す線だけ）。</summary>
        public IEnumerable<AsteriaStreetLine> LightLines(){
            foreach(AsteriaStreetLine l in this.lines){if(l.Light){yield return l;}}
        }

        /// <summary>層 layer の発光の帯。</summary>
        private IEnumerable<AsteriaStreetLine> VisibleLines(AsteriaStreetLayer layer){
            foreach(AsteriaStreetLine l in this.lines){if(l.Layer==layer){yield return l;}}
        }

        /// <summary>外接直方体（通りの局所。壁・建物の高さを含む）。</summary>
        public Bounds LocalBounds{get{
            float maxDepth=0f,maxHeight=0f;
            foreach(AsteriaStreetBuilding b in this.buildings){maxDepth=Mathf.Max(maxDepth,b.Depth);maxHeight=Mathf.Max(maxHeight,b.Height);}
            float half=WallX+BoxOutset+maxDepth;
            var bounds=new Bounds();
            bounds.SetMinMax(new Vector3(-half,-SkirtDepth,FloorStart),new Vector3(half,maxHeight+AsteriaKitFacade.RoofLift,FloorEnd));
            return bounds;
        }}

        // ─────────────── 層の項目 ───────────────

        /// <summary>層 layer のメッシュの項目（決定論。同じ配置からは同じ並び）。</summary>
        public IReadOnlyList<AsteriaStreetItem> Items(AsteriaStreetLayer layer){
            var items=new List<AsteriaStreetItem>();
            switch(layer){
                case AsteriaStreetLayer.Floor:
                    for(float s=FloorStart;s<FloorEnd-1e-3f;s+=Bay){
                        float s0=s,s1=Mathf.Min(FloorEnd,s+Bay);
                        items.Add(new AsteriaStreetItem(b=>FloorSection(b,s0,s1),FloorCell));
                    }
                    break;
                case AsteriaStreetLayer.Boxes:
                    foreach(AsteriaStreetBuilding building in this.buildings){
                        AsteriaStreetBuilding bb=building;
                        // 箱の色は建物の外装（段 1）と同じ様式の壁の帯・屋根の帯の平均（様式が分からなければシート全体の平均）
                        int wall=-1,roof=-1;
                        if(this.catalog!=null&&this.catalog.TryResolve(building.Type,building.Key,out AsteriaKitCatalog.Variant styled)){wall=styled.Style.Wall;roof=styled.Style.Roof;}
                        int w=wall,r=roof;
                        items.Add(new AsteriaStreetItem(b=>BuildingBox(b,bb,w,r)));
                    }
                    break;
                case AsteriaStreetLayer.Lines:case AsteriaStreetLayer.Bridges:
                    this.AddLineItems(items,layer);
                    if(layer==AsteriaStreetLayer.Bridges){foreach(float s in BridgeS){float ss=s;items.Add(new AsteriaStreetItem(b=>PipeBridge(b,ss)));}}
                    break;
                case AsteriaStreetLayer.Facade:
                    this.FacadeSkipped=0;
                    foreach(AsteriaStreetBuilding building in this.buildings){
                        if(this.catalog==null||!this.catalog.TryResolve(building.Type,building.Key,out AsteriaKitCatalog.Variant variant)){this.FacadeSkipped++;continue;}
                        AsteriaStreetBuilding bb=building;AsteriaKitCatalog.FacadeStyle style=variant.Style;
                        items.Add(new AsteriaStreetItem(k=>BuildingFacade(k,bb,style)));
                    }
                    break;
                case AsteriaStreetLayer.Pipes:
                    foreach(int side in new[]{-1,1}){
                        for(int m=0;m<BayCount;m++){int sd=side,mm=m;items.Add(new AsteriaStreetItem(b=>PipesBay(b,sd,mm)));}
                    }
                    this.AddLineItems(items,layer);
                    break;
                case AsteriaStreetLayer.Structure:
                    for(int m=0;m<BayCount;m++){int mm=m;items.Add(new AsteriaStreetItem(b=>StructureBay(b,mm)));}
                    this.AddLineItems(items,layer);
                    break;
                case AsteriaStreetLayer.Catwalk:
                    foreach(int side in new[]{-1,1}){
                        for(int m=0;m<BayCount;m++){int sd=side,mm=m;items.Add(new AsteriaStreetItem(b=>CatwalkBay(b,sd,mm)));}
                    }
                    this.AddLineItems(items,layer);
                    break;
                case AsteriaStreetLayer.Machines:
                    foreach(int side in new[]{-1,1}){
                        // 区画の片側を 2 つの項目に分ける（1 項目の作成の時間を短くし、Prepare の 1 回の超過を小さくする）
                        for(int m=0;m<BayCount;m++){int sd=side,mm=m;items.Add(new AsteriaStreetItem(b=>MachinesBay(b,sd,mm,true)));items.Add(new AsteriaStreetItem(b=>MachinesBay(b,sd,mm,false)));}
                    }
                    break;
                case AsteriaStreetLayer.Rail:
                    for(int m=0;m<BayCount;m++){int mm=m;items.Add(new AsteriaStreetItem(b=>RailBay(b,mm)));}
                    this.AddLineItems(items,layer);
                    break;
                case AsteriaStreetLayer.FloorMarks:
                    for(int m=0;m<BayCount;m++){int mm=m;items.Add(new AsteriaStreetItem(b=>FloorMarksBay(b,mm)));}
                    break;
            }
            return items;
        }

        private void AddLineItems(List<AsteriaStreetItem> items,AsteriaStreetLayer layer){
            var batch=new List<AsteriaStreetLine>();
            foreach(AsteriaStreetLine l in this.VisibleLines(layer)){
                batch.Add(l);
                if(batch.Count>=64){AsteriaStreetLine[] copy=batch.ToArray();items.Add(new AsteriaStreetItem(b=>{foreach(AsteriaStreetLine x in copy){EmitLine(b,x);}}));batch.Clear();}
            }
            if(batch.Count>0){AsteriaStreetLine[] copy=batch.ToArray();items.Add(new AsteriaStreetItem(b=>{foreach(AsteriaStreetLine x in copy){EmitLine(b,x);}}));}
        }

        /// <summary>発光の帯 1 本（床の帯は面から 1 cm 浮かせた平らな四角形、ほかは断面 2r × 2r の角柱）。分割は長さ 8 m 以下。</summary>
        public static void EmitLine(AsteriaStreetMeshBuilder b,AsteriaStreetLine l){
            AsteriaStreetSurface glow=AsteriaStreetSurface.Emit(l.Radiance);
            Vector3 dir=l.B-l.A;
            float length=dir.magnitude;
            if(length<1e-5f){return;}
            dir/=length;
            Vector3 side=Vector3.Cross(dir,l.Normal).normalized*l.Radius;
            if(l.Flat){
                Vector3 lift=l.Normal*0.01f;
                b.Quad(l.A-side+lift,l.B-side+lift,l.B+side+lift,l.A+side+lift,l.Normal,glow);
                return;
            }
            Vector3 n=l.Normal.normalized;
            b.Box((l.A+l.B)*0.5f,new Vector3(2f*l.Radius,2f*l.Radius,length),side.normalized,n,dir,glow);
        }

        // ── 段 0 ──
        private static void FloorSection(AsteriaStreetMeshBuilder b,float s0,float s1){
            float h=FloorHalfWidth;
            b.Quad(new Vector3(-h,0f,s0),new Vector3(h,0f,s0),new Vector3(h,0f,s1),new Vector3(-h,0f,s1),Vector3.up,AsteriaStreetSurface.Plain);
            // 縁のスカート（地面へ 1 m 下ろす。床の外の縁が地形との境で浮いて見えないように）
            b.Quad(new Vector3(-h,0f,s1),new Vector3(-h,0f,s0),new Vector3(-h,-SkirtDepth,s0),new Vector3(-h,-SkirtDepth,s1),Vector3.left,AsteriaStreetSurface.Plain);
            b.Quad(new Vector3(h,0f,s0),new Vector3(h,0f,s1),new Vector3(h,-SkirtDepth,s1),new Vector3(h,-SkirtDepth,s0),Vector3.right,AsteriaStreetSurface.Plain);
            if(s0<=FloorStart+1e-3f){b.Quad(new Vector3(h,0f,s0),new Vector3(-h,0f,s0),new Vector3(-h,-SkirtDepth,s0),new Vector3(h,-SkirtDepth,s0),Vector3.back,AsteriaStreetSurface.Plain);}
            if(s1>=FloorEnd-1e-3f){b.Quad(new Vector3(-h,0f,s1),new Vector3(h,0f,s1),new Vector3(h,-SkirtDepth,s1),new Vector3(-h,-SkirtDepth,s1),Vector3.forward,AsteriaStreetSurface.Plain);}
        }

        /// <summary>建物の箱の 4 隅（足元・上端。隣り合う順）。</summary>
        public static void Corners(AsteriaStreetBuilding building,out Vector3[] bottom,out Vector3[] top){
            float x0=Mathf.Min(building.NearX,building.FarX),x1=Mathf.Max(building.NearX,building.FarX);
            bottom=new[]{new Vector3(x0,0f,building.S0),new Vector3(x1,0f,building.S0),new Vector3(x1,0f,building.S1),new Vector3(x0,0f,building.S1)};
            top=new Vector3[4];
            for(int k=0;k<4;k++){top[k]=bottom[k]+Vector3.up*building.Height;}
        }

        private static void BuildingBox(AsteriaStreetMeshBuilder b,AsteriaStreetBuilding building,int wallBand,int roofBand){
            float x0=Mathf.Min(building.NearX,building.FarX),x1=Mathf.Max(building.NearX,building.FarX);
            var center=new Vector3((x0+x1)*0.5f,building.Height*0.5f,(building.S0+building.S1)*0.5f);
            // 面はトリムシートの帯の平均（壁は壁の帯、屋根は屋根の帯。段 1 の外装の遠景の明るさと色に揃える。窓の並びは段 1 から）
            b.Box(center,new Vector3(x1-x0,building.Height,building.S1-building.S0),AsteriaStreetSurface.TrimAverageOf(wallBand,roofBand),Vector3.down);
            // 屋上の赤い標識灯（目標画の beacon。通りの側の縁の中央、発光だけ）
            float zb=Mathf.Min(building.Height-0.5f,58f);
            b.Box(new Vector3(building.Side*(WallX+0.05f),zb,(building.S0+building.S1)*0.5f),new Vector3(0.4f,0.3f,0.4f),AsteriaStreetSurface.Emit(Red*RadianceScale*0.8f));
        }

        // ── 段 1 ──
        private static void BuildingFacade(AsteriaMeshKit kit,AsteriaStreetBuilding building,AsteriaKitCatalog.FacadeStyle style){
            Corners(building,out Vector3[] bottom,out Vector3[] top);
            AsteriaKitFacade.AddBox(kit,bottom,top,true,building.Key,style);
        }

        private static void PipesBay(AsteriaStreetMeshBuilder b,int side,int m){
            float s0=Mathf.Max(BuildingStart,BayS(m)),s1=Mathf.Min(BuildingEnd,m==BayCount-1?BuildingEnd:BayS(m)+Bay);
            // 壁の導管 2 段（半径 0.22、壁から 0.15 m）と、その上の太いダクトの束（半径 0.5、壁から 0.7 m、z = 12.5・16・19.5）
            foreach(float z in new[]{DuctLow,DuctHigh}){b.Cylinder(new Vector3(Wx(side,0.15f),z,s0),new Vector3(Wx(side,0.15f),z,s1),0.22f,10,Pipe,false);}
            foreach(float z in new[]{12.5f,16f,19.5f}){b.Cylinder(new Vector3(Wx(side,0.7f),z,s0),new Vector3(Wx(side,0.7f),z,s1),0.5f,12,Metal,false);}
            // 縦の配管（分岐ユニットの縦管、z = 0〜26。区画の +4・+12・+20）と縦の流れの光
            foreach(float off in new[]{4f,12f,20f}){
                float s=BayS(m)+off;
                if(s<BuildingStart||s>BuildingEnd){continue;}
                b.Cylinder(new Vector3(Wx(side,0.15f),0f,s),new Vector3(Wx(side,0.15f),26f,s),0.14f,8,Pipe,true);
                b.Box(new Vector3(Wx(side,0.30f),13f,s),new Vector3(0.03f,26f,0.03f),AsteriaStreetSurface.Emit(Cyan*RadianceScale));
            }
        }

        private static void StructureBay(AsteriaStreetMeshBuilder b,int m){
            float s=BayS(m);
            foreach(int side in new[]{-1,1}){
                // 構造柱（壁の足元から z = 24。ベースプレート、5 本の帯、前面の 2 枚のリブ、柱頭）
                const float h=24f;
                b.Box(new Vector3(Wx(side,ColumnDepth),h/2,s),new Vector3(1.2f,h,0.9f),Steel,Vector3.down);
                b.Box(new Vector3(Wx(side,0.9f),0.15f,s),new Vector3(1.7f,0.3f,1.5f),Dark,Vector3.down);
                foreach(float z in new[]{3f,8f,13f,18f,22f}){b.Box(new Vector3(Wx(side,ColumnDepth+0.03f),z,s),new Vector3(1.4f,0.12f,1.1f),Dark);}
                foreach(int k in new[]{-1,1}){b.Box(new Vector3(Wx(side,1.5f),11.5f,s+k*0.34f),new Vector3(0.35f,22f,0.08f),Steel);}
                b.Box(new Vector3(Wx(side,ColumnDepth),h,s),new Vector3(1.4f,0.6f,1.2f),Dark);
            }
            // アーチ状のリブ付き梁（柱頭 z = 24 から中央 z = 30 の放物線。I 形の断面、区間ごとのリブ板、柱頭の節）
            const int n=14;
            float xe=ArchHalfSpan;
            for(int i=0;i<n;i++){
                float x0=-xe+2f*xe*i/n,x1=-xe+2f*xe*(i+1)/n;
                var a=new Vector3(x0,ArchZ(x0),s);var c=new Vector3(x1,ArchZ(x1),s);
                Vector3 dir=(c-a).normalized;
                var up=new Vector3(-dir.y,dir.x,0f);
                Vector3 mid=(a+c)*0.5f;
                float ln=Vector3.Distance(a,c)+0.02f;
                b.Box(mid,new Vector3(ln,0.5f,0.30f),dir,up,Vector3.forward,Steel);
                foreach(int sg in new[]{1,-1}){b.Box(mid+up*(0.29f*sg),new Vector3(ln,0.08f,1.0f),dir,up,Vector3.forward,Steel);}
                b.Box(mid,new Vector3(0.09f,0.5f,0.88f),dir,up,Vector3.forward,Dark);
            }
            foreach(int side in new[]{-1,1}){b.Box(new Vector3(side*xe,Spring,s),new Vector3(1.4f,0.6f,1.4f),Dark);}
        }

        private static void PipeBridge(AsteriaStreetMeshBuilder b,float s){
            float half=WallX+3f;
            b.Cylinder(new Vector3(-half,BridgeZ,s),new Vector3(half,BridgeZ,s),0.9f,16,Pipe,false);
            b.Cylinder(new Vector3(-half,BridgeZ+0.6f,s+2.2f),new Vector3(half,BridgeZ+0.6f,s+2.2f),0.5f,12,Metal,false);
            // 光の輪（橙、7 本）
            for(int k=0;k<7;k++){
                float x=-(WallX-0.5f)+k*(2f*(WallX-0.5f)/6f);
                b.Cylinder(new Vector3(x-0.06f,BridgeZ,s),new Vector3(x+0.06f,BridgeZ,s),0.95f,16,AsteriaStreetSurface.Emit(Orange*RadianceScale),false);
            }
        }

        // ── 段 2 ──
        private static void CatwalkBay(AsteriaStreetMeshBuilder b,int side,int m){
            float s0=Mathf.Max(BuildingStart,BayS(m)),s1=Mathf.Min(BuildingEnd,m==BayCount-1?BuildingEnd:BayS(m)+Bay);
            // 床板（幅 1.6 m、壁から 0.25〜1.85 m、厚さ 0.12 m）。手すり・支柱は段 3（300 m で 0.1 画素になる）
            b.Box(new Vector3(Wx(side,1.05f),CatwalkZ,(s0+s1)*0.5f),new Vector3(1.6f,0.12f,s1-s0),Grate);
        }

        /// <summary>区画 m の片側の壁の機械。wallUnits = true は動力の箱・配管の分岐ユニット・伸縮継ぎ手・排熱塔、false は貨物のゲート・リフト・充電ドック。</summary>
        private static void MachinesBay(AsteriaStreetMeshBuilder b,int side,int m,bool wallUnits){
            float yb=BayS(m);
            if(!wallUnits){CargoBay(b,side,m,yb);return;}
            // 動力の箱（+2・+22。幅 1.8（s）・奥行き 1.2・高さ 2.2、前面を通りへ）
            foreach(float off in new[]{2f,22f}){PowerCabinet(b,side,yb+off);}
            // 配管の分岐ユニット（+4・+12・+20）と伸縮継ぎ手（+8・+16）
            foreach(float off in new[]{4f,12f,20f}){PipeUnit(b,side,yb+off);}
            foreach(float off in new[]{8f,16f}){ExpansionJoint(b,side,yb+off);}
            // 排熱・換気塔（+12、z = 26〜）
            VentTower(b,side,yb+12f);
        }

        private static void CargoBay(AsteriaStreetMeshBuilder b,int side,int m,float yb){
            // 貨物の積み替えゲートと昇降リフト、充電ドック 4 基（西は [ゲート+リフト, ドック]、東は逆）
            float g0=yb+(side<0?4.4f:12.4f);
            CargoGate(b,side,g0+2.5f);
            CargoLift(b,side,g0+6.2f);
            float d0=yb+(side<0?12.4f:4.4f);
            for(int k=0;k<4;k++){ChargingDock(b,side,d0+0.9f+1.8f*k,(k+m)%4!=3);}
        }

        /// <summary>
        /// 壁に沿った箱（大きさ size = (x: 壁からの奥行き方向, y: 高さ, z: s 方向)、中心は壁から d、高さ z、s）。壁の面に接する箱（d − size.x / 2 ≤ 1 cm）は壁側の面を作らない
        /// （外装の面の裏で見えない。open を指定したときはそちらを優先）。
        /// </summary>
        private static void WBox(AsteriaStreetMeshBuilder b,int side,Vector3 size,float d,float s,float z,AsteriaStreetSurface surface,Vector3? open=null){
            if(open==null&&d-size.x*0.5f<=0.01f){open=-ToStreet(side);}
            b.Box(new Vector3(Wx(side,d),z,s),size,surface,open);
        }

        private static void PowerCabinet(AsteriaStreetMeshBuilder b,int side,float s){
            const float w=1.8f,d=1.2f,h=2.2f;
            float center=0.6f+0.6f;
            WBox(b,side,new Vector3(d,h,w),center,s,h/2,Metal,Vector3.down);
            WBox(b,side,new Vector3(d+0.1f,0.08f,w+0.1f),center,s,h+0.04f,Dark);
            // 扇風口（前面）と状態灯 3 つ
            Vector3 front=ToStreet(side);
            float fx=Wx(side,center+d/2+0.02f);
            b.Cylinder(new Vector3(fx,h*0.6f,s),new Vector3(fx+front.x*0.06f,h*0.6f,s),0.32f,8,Dark,true);
            for(int k=0;k<3;k++){
                WBox(b,side,new Vector3(0.02f,0.04f,0.06f),center+d/2+0.01f,s-w/2+0.2f+k*0.12f,h-0.2f,AsteriaStreetSurface.Emit((k==2?Orange:Cyan)*RadianceScale));
            }
        }

        private static void PipeUnit(AsteriaStreetMeshBuilder b,int side,float s){
            foreach((float zd,float dy,Vector3 lamp) in new[]{(DuctLow,1.5f,Orange),(DuctHigh,-1.5f,Cyan)}){
                WBox(b,side,new Vector3(0.62f,0.62f,0.62f),0.15f,s,zd,Steel);
                foreach(int k in new[]{-1,1}){
                    b.Cylinder(new Vector3(Wx(side,0.15f),zd,s+k*0.42f-0.04f),new Vector3(Wx(side,0.15f),zd,s+k*0.42f+0.04f),0.34f,8,Dark,true);
                }
                float sv=s+dy;
                b.Cylinder(new Vector3(Wx(side,0.15f),zd,sv-0.275f),new Vector3(Wx(side,0.15f),zd,sv+0.275f),0.30f,8,Steel,true);
                b.Cylinder(new Vector3(Wx(side,0.15f),zd+0.15f,sv),new Vector3(Wx(side,0.15f),zd+0.85f,sv),0.09f,8,Pipe,false);
                b.Cylinder(new Vector3(Wx(side,0.15f),zd+0.88f,sv),new Vector3(Wx(side,0.15f),zd+0.92f,sv),0.28f,8,Dark,true);
                WBox(b,side,new Vector3(0.06f,0.06f,0.06f),0.40f,sv,zd+0.45f,AsteriaStreetSurface.Emit(lamp*RadianceScale));
            }
        }

        private static void ExpansionJoint(AsteriaStreetMeshBuilder b,int side,float s){
            foreach(float zd in new[]{DuctLow,DuctHigh}){
                b.Cylinder(new Vector3(Wx(side,0.15f),zd,s-0.35f),new Vector3(Wx(side,0.15f),zd,s+0.35f),0.27f,8,Dark,true);
                for(int k=0;k<4;k++){
                    float sk=s-0.27f+k*0.18f;
                    b.Cylinder(new Vector3(Wx(side,0.15f),zd,sk-0.025f),new Vector3(Wx(side,0.15f),zd,sk+0.025f),0.31f,8,Steel,false);
                }
            }
        }

        private static void VentTower(AsteriaStreetMeshBuilder b,int side,float s){
            const float z0=26f,w=2.4f;
            WBox(b,side,new Vector3(1.5f,4.2f,w),0.75f,s,z0+2.1f,Steel);
            WBox(b,side,new Vector3(0.05f,3.4f,w-0.4f),1.52f,s,z0+2.1f,AsteriaStreetSurface.Emit(Orange*RadianceScale*0.9f));
            Vector3 front=ToStreet(side);
            for(int k=0;k<8;k++){
                // ルーバー（前へ 35° 傾けた板）
                float a=35f*Mathf.Deg2Rad;
                Vector3 axisX=front*Mathf.Cos(a)+Vector3.down*Mathf.Sin(a);
                Vector3 axisY=Vector3.Cross(Vector3.forward,axisX).normalized;
                if(Vector3.Dot(axisY,Vector3.up)<0f){axisY=-axisY;}
                b.Box(new Vector3(Wx(side,1.66f),z0+0.5f+k*0.45f,s),new Vector3(0.34f,0.05f,w-0.3f),axisX,axisY,Vector3.forward,Dark);
            }
            WBox(b,side,new Vector3(1.7f,0.2f,w+0.2f),0.85f,s,z0+4.3f,Dark);
            foreach(int k in new[]{-1,1}){
                var c=new Vector3(Wx(side,0.95f),z0+4.4f,s+k*0.65f);
                b.Cylinder(c,c+Vector3.up*1.8f,0.38f,12,Pipe,true);
                b.Cylinder(c+Vector3.up*1.74f,c+Vector3.up*1.8f,0.405f,12,AsteriaStreetSurface.Emit(Orange*RadianceScale),false);
            }
        }

        private static void CargoGate(AsteriaStreetMeshBuilder b,int side,float s){
            const float gw=4.0f,gh=3.0f,pw=0.35f;
            WBox(b,side,new Vector3(0.05f,gh,gw),0.03f,s,gh/2,Dark);
            foreach(int k in new[]{-1,1}){
                WBox(b,side,new Vector3(0.7f,gh+0.4f,pw),0.35f,s+k*(gw/2+pw/2),(gh+0.4f)/2,Steel,Vector3.down);
                WBox(b,side,new Vector3(0.03f,gh,0.04f),0.715f,s+k*(gw/2),gh/2,AsteriaStreetSurface.Emit(Orange*RadianceScale));
            }
            WBox(b,side,new Vector3(0.7f,0.4f,gw+2*pw),0.35f,s,gh+0.2f,Steel);
            WBox(b,side,new Vector3(0.03f,0.05f,gw+2*pw-0.1f),0.715f,s,gh+0.2f,AsteriaStreetSurface.Emit(Cyan*RadianceScale));
            for(int k=0;k<5;k++){WBox(b,side,new Vector3(0.08f,0.17f,gw-0.1f),0.12f,s,gh-0.1f-k*0.2f,Dark);}
            WBox(b,side,new Vector3(0.04f,0.04f,gw-0.1f),0.17f,s,gh-1.05f,AsteriaStreetSurface.Emit(Orange*RadianceScale));
            // 受け台（壁から 2.1 m）と貨物、縁の光の流れ
            WBox(b,side,new Vector3(2.4f,0.45f,1.8f),2.1f,s,0.225f,Dark,Vector3.down);
            WBox(b,side,new Vector3(2.4f,0.04f,1.8f),2.1f,s,0.47f,Metal);
            foreach(int k in new[]{-1,1}){WBox(b,side,new Vector3(2.4f,0.03f,0.03f),2.1f,s+k*0.9f,0.495f,AsteriaStreetSurface.Emit(Cyan*RadianceScale));}
            WBox(b,side,new Vector3(1.2f,0.8f,1.2f),2.1f,s,0.89f,Crate);
            WBox(b,side,new Vector3(0.02f,0.05f,0.6f),1.49f,s,1.15f,AsteriaStreetSurface.Emit(Orange*RadianceScale));
        }

        private static void CargoLift(AsteriaStreetMeshBuilder b,int side,float s){
            const float rh=11f;
            foreach(int k in new[]{-1,1}){
                WBox(b,side,new Vector3(0.24f,rh,0.24f),0.62f,s+k*0.9f,rh/2,Steel,Vector3.down);
                WBox(b,side,new Vector3(0.03f,rh,0.04f),0.75f,s+k*0.9f,rh/2,AsteriaStreetSurface.Emit(Cyan*RadianceScale));
                b.Cylinder(new Vector3(Wx(side,1.45f),2.5f,s+k*0.7f),new Vector3(Wx(side,1.45f),rh,s+k*0.7f),0.03f,6,Dark,false);
            }
            WBox(b,side,new Vector3(0.7f,0.5f,2.3f),0.6f,s,rh+0.25f,Dark);
            WBox(b,side,new Vector3(0.03f,0.05f,2.1f),0.96f,s,rh+0.25f,AsteriaStreetSurface.Emit(Cyan*RadianceScale));
            WBox(b,side,new Vector3(1.5f,0.14f,2.0f),1.45f,s,2.4f,Grate);
            WBox(b,side,new Vector3(0.03f,0.04f,1.9f),2.215f,s,2.4f,AsteriaStreetSurface.Emit(Orange*RadianceScale));
            WBox(b,side,new Vector3(1.0f,0.8f,1.2f),1.4f,s,2.87f,Crate);
        }

        private static void ChargingDock(AsteriaStreetMeshBuilder b,int side,float s,bool occupied){
            const float w=1.5f,d=1.15f,h=0.9f,t=0.07f;
            Vector3 cyan=Cyan*RadianceScale;
            WBox(b,side,new Vector3(0.04f,h,w),0.02f,s,h/2,Dark);
            WBox(b,side,new Vector3(d,t,w),d/2,s,h,Steel);
            foreach(int k in new[]{-1,1}){
                WBox(b,side,new Vector3(d,h,t),d/2,s+k*(w/2-t/2),h/2,Steel,Vector3.down);
                WBox(b,side,new Vector3(0.03f,h-0.06f,0.035f),d+0.012f,s+k*(w/2-0.05f),h/2,AsteriaStreetSurface.Emit(cyan));
            }
            WBox(b,side,new Vector3(0.03f,0.035f,w-0.1f),d+0.012f,s,h-0.06f,AsteriaStreetSurface.Emit(cyan));
            WBox(b,side,new Vector3(0.03f,0.012f,w-0.1f),d+0.012f,s,0.008f,AsteriaStreetSurface.Emit(cyan));
            WBox(b,side,new Vector3(d-0.15f,0.02f,w-0.25f),d/2+0.05f,s,h-0.05f,AsteriaStreetSurface.Emit(cyan*0.2f));
            // 床の円い待機位置（光）と、凹みの上から導管へ立ち上がる給電の導線
            b.Cylinder(new Vector3(Wx(side,0.62f),0.001f,s),new Vector3(Wx(side,0.62f),0.021f,s),0.5f,10,AsteriaStreetSurface.Emit(cyan*0.55f),true);
            WBox(b,side,new Vector3(0.05f,0.05f,0.5f),0.05f,s,0.45f,AsteriaStreetSurface.Emit(Orange*RadianceScale));
            b.Cylinder(new Vector3(Wx(side,0.30f),h+0.07f,s),new Vector3(Wx(side,0.30f),h+0.07f+3.7f,s),0.05f,6,Pipe,false);
            WBox(b,side,new Vector3(0.03f,3.7f,0.03f),0.355f,s,h+0.07f+1.85f,AsteriaStreetSurface.Emit(cyan));
            // 円盤ロボット（止まっている。直径 0.9 m・高さ 0.18 m の 12 角柱と上面の灯り）。動かすのは次の弾
            if(occupied){
                var c=new Vector3(Wx(side,0.62f),0.03f,s);
                b.Cylinder(c,c+Vector3.up*0.18f,0.45f,10,Metal,true);
                b.Cylinder(c+Vector3.up*0.18f,c+Vector3.up*0.2f,0.12f,8,AsteriaStreetSurface.Emit(cyan*0.55f),true);
            }
        }

        private static void RailBay(AsteriaStreetMeshBuilder b,int m){
            float s0=m==0?FloorStart:BayS(m),s1=m==BayCount-1?FloorEnd:BayS(m)+Bay;
            // 高架の軌道の梁（幅 2.2・高さ 1.2、x = −6.5、z = 16）と、西の壁から張り出す腕木（区画の +6、z = 17）
            b.Box(new Vector3(RailX,RailZ,(s0+s1)*0.5f),new Vector3(2.2f,1.2f,s1-s0),Metal);
            float armX0=-WallX,armX1=RailX-1.1f;
            b.Box(new Vector3((armX0+armX1)*0.5f,RailZ+1f,BayS(m)+6f),new Vector3(armX1-armX0,0.9f,0.8f),Metal);
        }

        private static void FloorMarksBay(AsteriaStreetMeshBuilder b,int m){
            float yb=BayS(m);
            // 横断排水溝（区画の +0、壁際の溝の間）: 暗い溝と 0.8 m ごとの格子
            float ln=2f*(WallX-1.5f);
            b.Box(new Vector3(0f,0.006f,yb),new Vector3(ln,0.012f,0.5f),Dark,Vector3.down);
            for(int k=0;k<(int)(ln/0.8f);k++){b.Box(new Vector3(-ln/2+0.4f+k*0.8f,0.01f,yb),new Vector3(0.1f,0.02f,0.46f),Grate,Vector3.down);}
            // 床の点検ハッチ（+12、x = ±5.6）
            foreach(float x in new[]{-5.6f,5.6f}){
                float s=yb+12f;
                b.Box(new Vector3(x,0.007f,s),new Vector3(1.5f,0.014f,1.5f),Grate,Vector3.down);
                b.Box(new Vector3(x,0.012f,s),new Vector3(1.3f,0.024f,1.3f),Metal,Vector3.down);
                b.Box(new Vector3(x,0.014f,s),new Vector3(0.5f,0.03f,0.1f),Dark,Vector3.down);
                b.Box(new Vector3(x,0.016f,s-0.68f),new Vector3(1.2f,0.01f,0.03f),AsteriaStreetSurface.Emit(Cyan*RadianceScale),Vector3.down);
            }
            // ゲートの前の積み替え区画（橙の枠。壁から 0.9〜4.7 m）と壁際の縦の排水溝
            foreach(int side in new[]{-1,1}){
                float s=yb+(side<0?4.4f:12.4f)+2.5f;
                const float d0=0.9f,d1=4.7f,zw=4.6f,lw=0.1f;
                Vector3 glow=Orange*RadianceScale;
                b.Box(new Vector3(Wx(side,d1),0.011f,s),new Vector3(lw,0.02f,zw),AsteriaStreetSurface.Emit(glow),Vector3.down);
                foreach(int k in new[]{-1,1}){b.Box(new Vector3(Wx(side,(d0+d1)/2),0.011f,s+k*zw/2),new Vector3(d1-d0,0.02f,lw),AsteriaStreetSurface.Emit(glow),Vector3.down);}
                float g0=Mathf.Max(BuildingStart,yb),g1=Mathf.Min(BuildingEnd,m==BayCount-1?BuildingEnd:yb+Bay);
                b.Box(new Vector3(Wx(side,0.35f),0.006f,(g0+g1)*0.5f),new Vector3(0.35f,0.012f,g1-g0),Dark,Vector3.down);
            }
        }

        // ─────────────── 歩行の障害物 ───────────────

        /// <summary>
        /// 歩行の障害物（静止物の外接箱。通りの局所 x・s、広げる前）。歩ける区間（s = −15.5〜260 m）にあり、頭の高さ（2.3 m）より下まで届く物:
        /// 構造柱（リブとベースプレートを含む）、動力の箱、ゲートの柱と受け台、リフトのレール、充電ドック。壁から 0.5 m 以内の物（導管・縦管）は歩行の範囲 |x| ≤ 12 m の外。
        /// </summary>
        public static List<AsteriaWalkBox> WalkSolids(){
            var boxes=new List<AsteriaWalkBox>();
            void Add(int side,float dNear,float dFar,float s,float sizeS){
                float x0=Wx(side,dNear),x1=Wx(side,dFar);
                boxes.Add(new AsteriaWalkBox(Mathf.Min(x0,x1),Mathf.Max(x0,x1),s-sizeS/2,s+sizeS/2));
            }
            for(int m=0;m<BayCount;m++){
                float yb=BayS(m);
                if(yb>AsteriaWalkArea.NorthEnd+Bay||yb+Bay<AsteriaWalkArea.SouthEnd-Bay){continue;}
                foreach(int side in new[]{-1,1}){
                    Add(side,0f,1.75f,yb,1.5f);                     // 柱とベースプレート、前面のリブ（壁から 1.675 m）
                    foreach(float off in new[]{2f,22f}){Add(side,0f,1.8f,yb+off,1.9f);}   // 動力の箱（蓋を含む）
                    float g=yb+(side<0?4.4f:12.4f)+2.5f;
                    Add(side,0f,3.3f,g,1.8f);                       // ゲートの受け台（壁から 0.9〜3.3 m）
                    foreach(int k in new[]{-1,1}){Add(side,0f,0.7f,g+k*2.175f,0.35f);}    // ゲートの柱
                    float l=yb+(side<0?4.4f:12.4f)+6.2f;
                    Add(side,0f,2.2f,l,2.0f);                       // リフトのレールと台（台の下 2.33 m は頭の高さより低い）
                    float d0=yb+(side<0?12.4f:4.4f);
                    Add(side,0f,1.162f,d0+0.9f+1.8f*1.5f,1.8f*3f+1.5f);   // 充電ドック 4 基（凹みと縁）
                }
            }
            return boxes;
        }
    }
}
