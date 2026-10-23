using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Asteria{
    /// <summary>
    /// 実験 E1（Docs/Plans/AsteriaNightStreet.md「実験」）の舞台: 長さ 60 m・幅 24 m の通りの切れ端（床 1 枚、両側の壁、導線の発光の細い帯）と、
    /// 帯と同じ値から作る線光源 64 本。通りの局所座標は X = 東、Y = 上、Z = 北（Z の向きに通りが伸びる）。
    /// 置き場は計画書の「決定案」の通りの原点 O: 名所の塔の Site（<see cref="AsteriaLandmarks.HeroSite"/>。地面の中心の東・上・北の Logical の子）の局所 (0, 0.0461, 226) m（高さは床の上面 0.05 m から、塔の中心の接平面と O での球面の差 3.9 mm を引いた値）
    /// （発着台の中心の真下、<see cref="AsteriaLandmarkModel.PadNorthOffset"/>）。床の上面は地面 + <see cref="FloorLift"/>（球面の落ち込みを引いて O で地面 + 0.05 m）。向きは塔と同じ（X = 東、Z = 北）で、
    /// メッシュは Site の子の GameObject（実行時に作り、Scene には保存しない）。
    /// 既定では置かない。<see cref="Show"/> で BRG へ登録し、線光源を通りの原点を基準にした区画の一覧にして 1 回だけ Shader へ渡す（<see cref="AsteriaLineLights"/>）。
    /// 毎カメラの描画前は、通りの原点のカメラ相対の位置と軸だけを渡す。材質は AsteriaStructure の Kind 3・y = 6。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaStreetStrip:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>通りの長さ（Z）・壁から壁までの幅（X）・壁の高さ（m）。</summary>
        public const float Length=60f,Width=24f,WallHeight=12f;
        /// <summary>床と壁の格子（m。Radial は頂点ごとの写像なので、長い辺を分ける）。</summary>
        public const float Cell=2f;
        /// <summary>原点 O での床の上面の、地面からの高さ（m。床が地形と重ならないように）。</summary>
        public const double FloorLift=0.05;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_FloorMaterial;
        [SerializeField]private Material m_WallMaterial;

        private readonly List<GameObject> owners=new();
        private readonly List<Mesh> meshes=new();
        private readonly List<RadialBatchInstanceHandle> handles=new();
        private readonly List<AsteriaLineLight> lights=new();
        // 各光源の端点の通りの局所座標（精度の検査 street:debug:5・6 の真値。メッシュの頂点と同じ float の値）
        private readonly List<(Vector3 A,Vector3 B)> localLights=new();
        private static readonly int ProbeAId=Shader.PropertyToID("_AsteriaStreetProbeA");
        private static readonly int ProbeBId=Shader.PropertyToID("_AsteriaStreetProbeB");
        private readonly AsteriaStreetSsr ssr=new();
        private bool shown;
        private double centerX,centerY,centerZ;
        private Quaternion rotation=Quaternion.identity;
        // 置いた Site（メッシュの親）と、Site の局所での原点 O（m）
        private Transform site;
        private double originSiteY,originSiteZ;

        /// <summary>置いているか。</summary>
        public bool Shown=>this.shown;
        /// <summary>通りの原点（局所座標 0）の天体座標（m）と向き。置いたあと。</summary>
        public double CenterX=>this.centerX;
        public double CenterY=>this.centerY;
        public double CenterZ=>this.centerZ;
        public Quaternion Rotation=>this.rotation;
        public int LightCount=>this.lights.Count;
        /// <summary>床の画面空間の反射（実験 E2。既定は無効）。</summary>
        public AsteriaStreetSsr Ssr=>this.ssr;

        /// <summary>
        /// 床の画素の印（Stencil の bit。AsteriaStructure の ForwardLit が材質ごとの _AsteriaStencilRef・_AsteriaStencilWriteMask で書く）。
        /// 床の材質が bit を立て（Ref = bit）、壁の材質（壁と導線の発光の帯。床の上 3 cm に貼る）が同じ bit を消す（Ref = 0、WriteMask = bit）。
        /// 描画の順序によらず、最前面の不透明が床・壁の材質で、床なら bit が立ったまま残る（深度は 3 cm の差を距離に依らず分けられないので、画面空間の反射はこの印で床の画素を決める）。
        /// </summary>
        public const int FloorStencilBit=1;
        public const string StencilRefProperty="_AsteriaStencilRef",StencilWriteMaskProperty="_AsteriaStencilWriteMask";

        /// <summary>床と壁の材質へ、床の画素の印（<see cref="FloorStencilBit"/>）を書く設定を入れる（AsteriaSceneBuilder が材質の資産へ適用する。値の正本はここ）。</summary>
        public static void ConfigureFloorStencil(Material floor,Material wall){
            floor.SetFloat(StencilRefProperty,FloorStencilBit);floor.SetFloat(StencilWriteMaskProperty,FloorStencilBit);
            wall.SetFloat(StencilRefProperty,0f);wall.SetFloat(StencilWriteMaskProperty,FloorStencilBit);
        }

        /// <summary>床と壁の材質が、床の画素の印を書く設定か（古い材質の資産は印を書かない。その場合 SSR はパスを足さず、forward が鏡面を足す）。</summary>
        public static bool MarksFloorStencil(Material floor,Material wall){
            if(floor==null||wall==null||!floor.HasProperty(StencilRefProperty)||!floor.HasProperty(StencilWriteMaskProperty)||!wall.HasProperty(StencilRefProperty)||!wall.HasProperty(StencilWriteMaskProperty)){return false;}
            int floorRef=(int)floor.GetFloat(StencilRefProperty),floorMask=(int)floor.GetFloat(StencilWriteMaskProperty);
            int wallRef=(int)wall.GetFloat(StencilRefProperty),wallMask=(int)wall.GetFloat(StencilWriteMaskProperty);
            return (floorMask&FloorStencilBit)!=0&&(floorRef&FloorStencilBit)!=0&&(wallMask&FloorStencilBit)!=0&&(wallRef&FloorStencilBit)==0;
        }
        public int TriangleCount{get;private set;}
        /// <summary>置いた原点 O の、名所の塔の Site の局所での高さ（m。FloorLift から球面の落ち込みを引いた値）と北への距離（m）。置いたあと。</summary>
        public double OriginSiteY=>this.originSiteY;
        public double OriginSiteZ=>this.originSiteZ;
        /// <summary>導線の発光の放射輝度の倍率（Shader の発光と線光源の両方に同じ値が入る）。</summary>
        public float RadianceScale{get;set;}=12f;
        /// <summary>
        /// 検査用（street:repeat:&lt;n&gt;。光源の数を増やしても区画の一覧が動くかと費用を確かめる。製品には残さない）: 切れ端（60 m・光源 64 本の分割のまま）を s の向きへ n 回繰り返す（s = 0〜60n m）。
        /// 置く前に設定する（置いた後は置き直す）。
        /// </summary>
        public int Copies{get=>this.copies;set=>this.copies=Mathf.Clamp(value,1,16);}
        private int copies=1;
        /// <summary>検査用（street:range:&lt;m&gt;。0 = 設計の値）: すべての光源の届く距離を上書きする（区画の一覧の本数と費用が届く距離でどう変わるかを測る。見た目は変わる）。</summary>
        public float RangeOverride{get;set;}
        /// <summary>繰り返しを含む床の長さ（m）。</summary>
        public float TotalLength=>Length*this.copies;

        public void Configure(AsteriaShading shading,Material floor,Material wall){
            this.m_Shading=shading;this.m_FloorMaterial=floor;this.m_WallMaterial=wall;
        }

        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_FloorMaterial!=null){destination.Add(this.m_FloorMaterial);}
            if(this.m_WallMaterial!=null){destination.Add(this.m_WallMaterial);}
        }

        /// <summary>通りの局所座標 → 天体座標（倍精度。回転は float の四元数を倍精度の行列にして掛ける）。</summary>
        public void LocalToBody(Vector3 local,out double x,out double y,out double z){
            RotateDouble(this.rotation,local.x,local.y,local.z,out double ox,out double oy,out double oz);
            x=this.centerX+ox;y=this.centerY+oy;z=this.centerZ+oz;
        }

        /// <summary>四元数 q（float）を倍精度の回転行列にして (x, y, z) を回す（原点 O は Site から 226 m 離れるので、float の回転の積では 0.01 mm 程度の丸めが出る）。</summary>
        public static void RotateDouble(Quaternion q,double x,double y,double z,out double rx,out double ry,out double rz){
            double qx=q.x,qy=q.y,qz=q.z,qw=q.w;
            double n=Math.Sqrt(qx*qx+qy*qy+qz*qz+qw*qw);
            qx/=n;qy/=n;qz/=n;qw/=n;
            rx=(1-2*(qy*qy+qz*qz))*x+2*(qx*qy-qz*qw)*y+2*(qx*qz+qy*qw)*z;
            ry=2*(qx*qy+qz*qw)*x+(1-2*(qx*qx+qz*qz))*y+2*(qy*qz-qx*qw)*z;
            rz=2*(qx*qz-qy*qw)*x+2*(qy*qz+qx*qw)*y+(1-2*(qx*qx+qy*qy))*z;
        }

        /// <summary>通りを置いて線光源を有効にする（既に置いていれば何もしない）。</summary>
        public void Show(){
            if(this.shown){return;}
            if(this.m_Shading==null||this.m_FloorMaterial==null||this.m_WallMaterial==null){
                throw new InvalidOperationException("AsteriaStreetStrip の参照が不足しています。AsteriaSceneBuilder を実行してください。");
            }
            // 名所の塔の Site（AsteriaLandmarks が Start で作る）を探して、その子として原点 O に置く。無ければ置かない（Fail Closed）
            AsteriaLandmarks landmarks=FindAnyObjectByType<AsteriaLandmarks>();
            if(landmarks==null||landmarks.HeroSite.Transform==null){
                throw new InvalidOperationException("名所の塔の Site がありません（AsteriaLandmarks の Start の後に置きます）。");
            }
            AsteriaLandmarks.SiteFrame frame=landmarks.HeroSite;
            this.site=frame.Transform;
            this.rotation=frame.Rotation;
            this.originSiteZ=AsteriaLandmarkModel.PadNorthOffset(this.m_Shading.World);
            // Site の局所の水平面は塔の中心での接平面なので、北へ originSiteZ 離れた O では球面が sagitta だけ下がる。O の床の上面を地面 + FloorLift にする
            double r=frame.Radius+frame.Ground;
            this.originSiteY=FloorLift-(r-Math.Sqrt(r*r-this.originSiteZ*this.originSiteZ));
            RotateDouble(this.rotation,0.0,this.originSiteY,this.originSiteZ,out double ox,out double oy,out double oz);
            this.centerX=frame.X+ox;this.centerY=frame.Y+oy;this.centerZ=frame.Z+oz;
            this.BuildScene();
            // 光源は通りの原点と向きを基準に区画の一覧へ 1 回だけ（光源が変わらなければ作り直さない）
            AsteriaLineLights.SetLights(this.lights,this.centerX,this.centerY,this.centerZ,this.rotation);
            this.shown=true;
            RenderPipelineManager.beginCameraRendering+=this.OnBeginCamera;
        }

        /// <summary>片付けて光を止める。</summary>
        public void Hide(){
            if(!this.shown){return;}
            RenderPipelineManager.beginCameraRendering-=this.OnBeginCamera;
            this.shown=false;
            for(int i=0;i<this.owners.Count;i++){
                if(this.handles[i].IsValid){RadialBatchRendererRegistry.Unregister(this.handles[i]);}
                this.handles[i]=default;
                if(this.owners[i]!=null){this.owners[i].GetComponent<MeshRenderer>().enabled=false;}
            }
            // 解除と同じフレームの破棄を避ける（AsteriaTileSet と同じ。Scene BRG の Fatal Fault の前例）。次の Show までに OnDestroy か ClearScene で破棄する。
            AsteriaLineLights.Clear();
            this.ssr.Release();
        }

        private void OnBeginCamera(ScriptableRenderContext context,Camera camera){
            if(!this.shown){return;}
            double ex=0,ey=0,ez=0;
            bool have=AsteriaMath.TryGetEye(camera,out L.Position3 eye)&&
                      AsteriaMath.TryGetWorldPosition(this.m_Shading.PlanetTransform,out L.Position3 center)&&
                      AsteriaMath.TryDifference(eye,center,out ex,out ey,out ez);
            // 通りの原点のカメラ相対の位置（倍精度の差を float に）と軸、光源の数（区画の一覧は Show で置いたもの）
            AsteriaLineLights.BeginCamera(have,ex,ey,ez);
            if(have){this.UploadProbeFrame();}
            this.ssr.BeginCamera(camera,have,Width*0.5f,this.TotalLength,this.m_FloorMaterial!=null?this.m_FloorMaterial.GetVector("_AsteriaStructure").z:0.05f,MarksFloorStencil(this.m_FloorMaterial,this.m_WallMaterial));
        }

        /// <summary>
        /// 精度の検査用（street:debug:5・6）に、調べる光源の局所の端点（メッシュと同じ float の値）を渡す。原点のカメラ相対の位置と軸は <see cref="AsteriaLineLights.BeginCamera"/> が渡す。
        /// </summary>
        private void UploadProbeFrame(){
            int index=Mathf.Clamp(AsteriaLineLights.ProbeIndex,0,Mathf.Max(0,this.localLights.Count-1));
            if(this.localLights.Count>0){
                Shader.SetGlobalVector(ProbeAId,this.localLights[index].A);
                Shader.SetGlobalVector(ProbeBId,this.localLights[index].B);
            }
        }

        /// <summary>光源の端点の通りの局所座標（精度の検査の真値）。</summary>
        public (Vector3 A,Vector3 B) LocalLight(int index)=>this.localLights[index];

        // ─────────────────────────── 組み立て ───────────────────────────

        private sealed class MeshBuilder{
            public readonly List<Vector3> Positions=new(),Normals=new();
            public readonly List<Vector2> Uv=new(),Part=new();
            public readonly List<Vector4> Extra=new(),Tangents=new();
            public readonly List<int> Triangles=new();

            /// <summary>平らな四角形（a→b→c→d）。法線 normal の側が表。tag = 1 は発光（color が UV2 の rgb）。</summary>
            public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Vector3 normal,float tag,Vector3 color){
                int start=this.Positions.Count;
                Vector3[] p={a,b,c,d};
                for(int i=0;i<4;i++){
                    this.Positions.Add(p[i]);this.Normals.Add(normal);
                    this.Uv.Add(Vector2.zero);this.Part.Add(new Vector2(0f,tag));
                    this.Extra.Add(new Vector4(color.x,color.y,color.z,0f));
                    this.Tangents.Add(Vector4.zero);
                }
                // Unity の表の三角形は、(b−a)×(c−a) が法線の側を向く並び（左手系で時計回り）。逆なら並びを反転する。
                bool front=Vector3.Dot(Vector3.Cross(b-a,c-a),normal)>0f;
                if(front){this.Triangles.AddRange(new[]{start,start+1,start+2,start,start+2,start+3});}
                else{this.Triangles.AddRange(new[]{start,start+2,start+1,start,start+3,start+2});}
            }

            /// <summary>格子 cell に分けた平らな面。corner から axisU（長さ lengthU）と axisV（長さ lengthV）。</summary>
            public void Grid(Vector3 corner,Vector3 axisU,float lengthU,Vector3 axisV,float lengthV,Vector3 normal){
                int nu=Mathf.Max(1,Mathf.CeilToInt(lengthU/Cell)),nv=Mathf.Max(1,Mathf.CeilToInt(lengthV/Cell));
                for(int j=0;j<nv;j++){
                    for(int i=0;i<nu;i++){
                        Vector3 a=corner+axisU*(lengthU*i/nu)+axisV*(lengthV*j/nv);
                        Vector3 b=corner+axisU*(lengthU*(i+1)/nu)+axisV*(lengthV*j/nv);
                        Vector3 c=corner+axisU*(lengthU*(i+1)/nu)+axisV*(lengthV*(j+1)/nv);
                        Vector3 d=corner+axisU*(lengthU*i/nu)+axisV*(lengthV*(j+1)/nv);
                        this.Quad(a,b,c,d,normal,0f,Vector3.zero);
                    }
                }
            }

            public Mesh ToMesh(string name){
                var mesh=new Mesh{name=name,hideFlags=HideFlags.DontSave,indexFormat=IndexFormat.UInt32};
                mesh.SetVertices(this.Positions);
                mesh.SetNormals(this.Normals);
                mesh.SetUVs(0,this.Uv);
                mesh.SetUVs(1,this.Part);
                mesh.SetUVs(2,this.Extra);
                mesh.SetTangents(this.Tangents);
                mesh.SetTriangles(this.Triangles,0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        private void BuildScene(){
            this.ClearScene();
            float half=Width*0.5f;
            float total=this.TotalLength;
            var floor=new MeshBuilder();
            floor.Grid(new Vector3(-half,0f,0f),Vector3.right,Width,Vector3.forward,total,Vector3.up);
            var walls=new MeshBuilder();
            // 左の壁（x = −half、街路側 +X が表）と右の壁（x = +half、街路側 −X が表）
            walls.Grid(new Vector3(-half,0f,0f),Vector3.forward,total,Vector3.up,WallHeight,Vector3.right);
            walls.Grid(new Vector3(half,0f,0f),Vector3.forward,total,Vector3.up,WallHeight,Vector3.left);
            var ribbons=new MeshBuilder();
            this.lights.Clear();this.localLights.Clear();
            var orange=new Vector3(1.00f,0.42f,0.08f)*this.RadianceScale;
            var cyan=new Vector3(0.18f,0.78f,1.00f)*this.RadianceScale;
            const float segment=7.5f;
            // 検査用の繰り返し（Copies）は、同じ 64 本の並びを s の向きへ Length ずつずらす（光源の番号は繰り返しの中の順のまま、繰り返しごとに続く）
            for(int copy=0;copy<this.copies;copy++){
                float s0=copy*Length;
                // 床の誘導線（橙。x = ±8、帯の幅 0.12 m）
                for(int side=-1;side<=1;side+=2){
                    for(int k=0;k<8;k++){
                        this.AddLine(ribbons,new Vector3(side*8f,0.02f,s0+k*segment),new Vector3(side*8f,0.02f,s0+(k+1)*segment),Vector3.up,0.06f,this.Range(40f),orange);
                    }
                }
                // 中央の破線（青。長さ 2 m を 3.75 m ごと）
                for(int k=0;k<16;k++){
                    float z=s0+1.0f+k*3.75f;
                    this.AddLine(ribbons,new Vector3(0f,0.02f,z),new Vector3(0f,0.02f,z+2f),Vector3.up,0.06f,this.Range(30f),cyan);
                }
                // 壁の配管の光（高さ 3.2 m は青、7.8 m は橙。壁の手前 0.1 m）
                for(int side=-1;side<=1;side+=2){
                    Vector3 toStreet=side<0?Vector3.right:Vector3.left;
                    float x=side*(half-0.1f);
                    for(int k=0;k<8;k++){
                        this.AddLine(ribbons,new Vector3(x,3.2f,s0+k*segment),new Vector3(x,3.2f,s0+(k+1)*segment),toStreet,0.05f,this.Range(40f),cyan);
                        this.AddLine(ribbons,new Vector3(x,7.8f,s0+k*segment),new Vector3(x,7.8f,s0+(k+1)*segment),toStreet,0.05f,this.Range(40f),orange);
                    }
                }
            }
            this.AddOwner("StreetFloor",floor.ToMesh("StreetFloor"),this.m_FloorMaterial);
            this.AddOwner("StreetWalls",walls.ToMesh("StreetWalls"),this.m_WallMaterial);
            this.AddOwner("StreetLines",ribbons.ToMesh("StreetLines"),this.m_WallMaterial);
            this.TriangleCount=0;
            foreach(Mesh m in this.meshes){this.TriangleCount+=(int)(m.GetIndexCount(0)/3);}
        }

        private float Range(float design)=>this.RangeOverride>0f?this.RangeOverride:design;

        /// <summary>導線 1 本: 見える発光の帯（半幅 radius、面 normal の側）と、同じ値の線光源。</summary>
        private void AddLine(MeshBuilder ribbons,Vector3 a,Vector3 b,Vector3 normal,float radius,float range,Vector3 radiance){
            Vector3 dir=(b-a).normalized;
            Vector3 side=Vector3.Cross(dir,normal).normalized*radius;
            Vector3 lift=normal*0.01f;
            ribbons.Quad(a-side+lift,b-side+lift,b+side+lift,a+side+lift,normal,1f,radiance);
            // 光源は帯の中心線（面から radius だけ浮かせる。円筒の中心）
            Vector3 la=a+normal*radius,lb=b+normal*radius;
            this.LocalToBody(la,out double ax,out double ay,out double az);
            this.LocalToBody(lb,out double bx,out double by,out double bz);
            this.lights.Add(new AsteriaLineLight(ax,ay,az,bx,by,bz,radius,range,radiance));
            this.localLights.Add((la,lb));
        }

        private void AddOwner(string name,Mesh mesh,Material material){
            var owner=new GameObject(name){hideFlags=HideFlags.DontSave};
            // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
            var pose=owner.AddComponent<L.Transform>();
            // 名所の塔の Site の子（Site の局所の原点 O、回転なし = 塔と同じ向き）
            owner.transform.SetParent(this.site,false);
            pose.LocalPosition=AsteriaMath.Vector(0.0,this.originSiteY,this.originSiteZ);
            pose.LocalRotation=L.Quaternion.Identity;
            pose.SyncUnityTransform();
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            this.owners.Add(owner);
            this.meshes.Add(mesh);
            this.handles.Add(RadialBatchRendererRegistry.Register(renderer));
        }

        private void ClearScene(){
            for(int i=0;i<this.owners.Count;i++){
                if(this.handles[i].IsValid){RadialBatchRendererRegistry.Unregister(this.handles[i]);}
                if(this.owners[i]!=null){Destroy(this.owners[i]);}
            }
            foreach(Mesh m in this.meshes){if(m!=null){Destroy(m);}}
            this.owners.Clear();this.meshes.Clear();this.handles.Clear();this.lights.Clear();this.localLights.Clear();
        }

        private void OnDestroy(){
            if(this.shown){RenderPipelineManager.beginCameraRendering-=this.OnBeginCamera;}
            this.shown=false;
            this.ClearScene();
            AsteriaLineLights.Clear();
            this.ssr.Release();
        }
    }
}
