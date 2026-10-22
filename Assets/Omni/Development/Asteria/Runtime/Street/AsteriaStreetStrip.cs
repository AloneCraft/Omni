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
    /// 位置は名所の塔の緯度・経度、基準半径からの高さ <see cref="Altitude"/> の空中の足場（地形との重なりを避けて、光と映り込みだけを確かめる。精度は実験 E3）。
    /// 既定では置かない。<see cref="Show"/> で BRG へ登録し、毎カメラの描画前に線光源をカメラ相対で Shader へ渡す。材質は AsteriaStructure の Kind 3・y = 6。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class AsteriaStreetStrip:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        /// <summary>通りの長さ（Z）・壁から壁までの幅（X）・壁の高さ（m）。</summary>
        public const float Length=60f,Width=24f,WallHeight=12f;
        /// <summary>床と壁の格子（m。Radial は頂点ごとの写像なので、長い辺を分ける）。</summary>
        public const float Cell=2f;

        [SerializeField]private AsteriaShading m_Shading;
        [SerializeField]private Material m_FloorMaterial;
        [SerializeField]private Material m_WallMaterial;

        private readonly List<GameObject> owners=new();
        private readonly List<Mesh> meshes=new();
        private readonly List<RadialBatchInstanceHandle> handles=new();
        private readonly List<AsteriaLineLight> lights=new();
        private bool shown;
        private double centerX,centerY,centerZ;
        private Quaternion rotation=Quaternion.identity;

        /// <summary>置いているか。</summary>
        public bool Shown=>this.shown;
        /// <summary>通りの原点（局所座標 0）の天体座標（m）と向き。置いたあと。</summary>
        public double CenterX=>this.centerX;
        public double CenterY=>this.centerY;
        public double CenterZ=>this.centerZ;
        public Quaternion Rotation=>this.rotation;
        public int LightCount=>this.lights.Count;
        public int TriangleCount{get;private set;}
        /// <summary>足場の高さ（基準半径から、m）。Show の前に決める。</summary>
        public double Altitude{get;set;}=2000;
        /// <summary>導線の発光の放射輝度の倍率（Shader の発光と線光源の両方に同じ値が入る）。</summary>
        public float RadianceScale{get;set;}=12f;

        public void Configure(AsteriaShading shading,Material floor,Material wall){
            this.m_Shading=shading;this.m_FloorMaterial=floor;this.m_WallMaterial=wall;
        }

        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.m_FloorMaterial!=null){destination.Add(this.m_FloorMaterial);}
            if(this.m_WallMaterial!=null){destination.Add(this.m_WallMaterial);}
        }

        /// <summary>通りの局所座標 → 天体座標（倍精度。回転は float の四元数、局所の寸法は数十 m なので誤差は µm）。</summary>
        public void LocalToBody(Vector3 local,out double x,out double y,out double z){
            Vector3 o=this.rotation*local;
            x=this.centerX+o.x;y=this.centerY+o.y;z=this.centerZ+o.z;
        }

        /// <summary>通りを置いて線光源を有効にする（既に置いていれば何もしない）。</summary>
        public void Show(){
            if(this.shown){return;}
            if(this.m_Shading==null||this.m_FloorMaterial==null||this.m_WallMaterial==null){
                throw new InvalidOperationException("AsteriaStreetStrip の参照が不足しています。AsteriaSceneBuilder を実行してください。");
            }
            AsteriaNode hero=this.m_Shading.World.Node("landmarks","heroTower");
            double lat=hero.Number("latitudeDeg"),lon=hero.Number("longitudeDeg");
            AsteriaFrames.BodyFromLatLon(lat,lon,out double ux,out double uy,out double uz);
            double latR=lat*Math.PI/180,lonR=lon*Math.PI/180;
            var up=new Vector3((float)ux,(float)uy,(float)uz);
            var north=new Vector3((float)(-Math.Sin(latR)*Math.Sin(lonR)),(float)(-Math.Sin(latR)*Math.Cos(lonR)),(float)Math.Cos(latR));
            this.rotation=Quaternion.LookRotation(north,up);
            double r=this.m_Shading.Layout.Radius+this.Altitude;
            this.centerX=ux*r;this.centerY=uy*r;this.centerZ=uz*r;
            this.BuildScene();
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
        }

        private void OnBeginCamera(ScriptableRenderContext context,Camera camera){
            if(!this.shown){return;}
            double ex=0,ey=0,ez=0;
            bool have=AsteriaMath.TryGetEye(camera,out L.Position3 eye)&&
                      AsteriaMath.TryGetWorldPosition(this.m_Shading.PlanetTransform,out L.Position3 center)&&
                      AsteriaMath.TryDifference(eye,center,out ex,out ey,out ez);
            AsteriaLineLights.Upload(this.lights,have,ex,ey,ez);
        }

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
            var floor=new MeshBuilder();
            floor.Grid(new Vector3(-half,0f,0f),Vector3.right,Width,Vector3.forward,Length,Vector3.up);
            var walls=new MeshBuilder();
            // 左の壁（x = −half、街路側 +X が表）と右の壁（x = +half、街路側 −X が表）
            walls.Grid(new Vector3(-half,0f,0f),Vector3.forward,Length,Vector3.up,WallHeight,Vector3.right);
            walls.Grid(new Vector3(half,0f,0f),Vector3.forward,Length,Vector3.up,WallHeight,Vector3.left);
            var ribbons=new MeshBuilder();
            this.lights.Clear();
            var orange=new Vector3(1.00f,0.42f,0.08f)*this.RadianceScale;
            var cyan=new Vector3(0.18f,0.78f,1.00f)*this.RadianceScale;
            const float segment=7.5f;
            // 床の誘導線（橙。x = ±8、帯の幅 0.12 m）
            for(int side=-1;side<=1;side+=2){
                for(int k=0;k<8;k++){
                    this.AddLine(ribbons,new Vector3(side*8f,0.02f,k*segment),new Vector3(side*8f,0.02f,(k+1)*segment),Vector3.up,0.06f,40f,orange);
                }
            }
            // 中央の破線（青。長さ 2 m を 3.75 m ごと）
            for(int k=0;k<16;k++){
                float z=1.0f+k*3.75f;
                this.AddLine(ribbons,new Vector3(0f,0.02f,z),new Vector3(0f,0.02f,z+2f),Vector3.up,0.06f,30f,cyan);
            }
            // 壁の配管の光（高さ 3.2 m は青、7.8 m は橙。壁の手前 0.1 m）
            for(int side=-1;side<=1;side+=2){
                Vector3 toStreet=side<0?Vector3.right:Vector3.left;
                float x=side*(half-0.1f);
                for(int k=0;k<8;k++){
                    this.AddLine(ribbons,new Vector3(x,3.2f,k*segment),new Vector3(x,3.2f,(k+1)*segment),toStreet,0.05f,40f,cyan);
                    this.AddLine(ribbons,new Vector3(x,7.8f,k*segment),new Vector3(x,7.8f,(k+1)*segment),toStreet,0.05f,40f,orange);
                }
            }
            this.AddOwner("StreetFloor",floor.ToMesh("StreetFloor"),this.m_FloorMaterial);
            this.AddOwner("StreetWalls",walls.ToMesh("StreetWalls"),this.m_WallMaterial);
            this.AddOwner("StreetLines",ribbons.ToMesh("StreetLines"),this.m_WallMaterial);
            this.TriangleCount=0;
            foreach(Mesh m in this.meshes){this.TriangleCount+=(int)(m.GetIndexCount(0)/3);}
        }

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
        }

        private void AddOwner(string name,Mesh mesh,Material material){
            var owner=new GameObject(name){hideFlags=HideFlags.DontSave};
            // Logical Transform は SetParent より先に付けます（祖先の検査のため）。
            var pose=owner.AddComponent<L.Transform>();
            owner.transform.SetParent(this.transform,false);
            pose.LocalPosition=AsteriaMath.Vector(this.centerX,this.centerY,this.centerZ);
            pose.LocalRotation=AsteriaMath.Rotation(this.rotation);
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
            this.owners.Clear();this.meshes.Clear();this.handles.Clear();this.lights.Clear();
        }

        private void OnDestroy(){
            if(this.shown){RenderPipelineManager.beginCameraRendering-=this.OnBeginCamera;}
            this.shown=false;
            this.ClearScene();
            AsteriaLineLights.Clear();
        }
    }
}
