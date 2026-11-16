using System;
using System.Collections.Generic;
using Omni.BatchRendering;
using Omni.VirtualObject;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.Earth{
    /// <summary>
    /// 地表の岩(<see cref="EarthGroundScatterModel"/>)を、カメラの近くの区画(約 76 m)だけ作る。地球の Root の子(回転なし、原点は地球の中心)に付ける。
    /// 区画は Logical の子として置き、メッシュを Scene BRG に登録する(Scene には保存しない)。Edit Mode でも動く(撮影が使う)。
    /// <para>
    /// VO としての段: 「なし」と「岩」の 2 段。区画を作る範囲は距離ではなく画素で決める: 代表の岩(直径 <see cref="RockDiameter"/> m)が
    /// <see cref="RockPixels"/> 画素に見える距離を、<see cref="MinimumRange"/>〜<see cref="MaximumRange"/> に収めた値。
    /// 足元の地面からの高さがこの範囲を超えたら、全部片付ける。
    /// </para>
    /// <para>
    /// 跳ばない出し入れ: 岩は EarthRock.shader が、範囲の <see cref="FadeStartFraction"/>〜<see cref="FadeEndFraction"/> 倍の距離で
    /// 足元の点へ縮めて消す(画面の上で急に現れない)。区画は、その区画の岩が範囲に入りうるとき(中心までの距離 − 半対角線 ≤ 範囲)に作り、
    /// 範囲の <see cref="ReleaseFactor"/> 倍を超えたら片付ける。片付けるときは BRG の登録を解いて描画を止め、数フレーム後に破棄する。
    /// </para>
    /// 限界: 岩は影を落とさない(太陽の Light は影なし)。足元の暗がりはシェーダーで近似する。区画を作るのは 1 台のカメラ(<see cref="Viewer"/>)の周りだけ。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(L.Transform))]
    public sealed class EarthGroundScatter:MonoBehaviour,IRadialBatchMaterialDependencyProvider{
        public const double RockDiameter=0.8,RockPixels=6,MinimumRange=40,MaximumRange=240,ReleaseFactor=1.3;
        /// <summary>岩を縮め始める距離・消し終わる距離(範囲に対する割合)。</summary>
        public const float FadeStartFraction=0.6f,FadeEndFraction=0.9f;
        /// <summary>1 フレームに作る区画の数。</summary>
        public const int TilesPerFrame=2;
        /// <summary>登録を解いてから破棄するまでのフレーム数(解除と同じフレームの破棄を避ける)。</summary>
        private const int DeferredDestructionFrames=30;
        private static readonly int FadeId=Shader.PropertyToID("_EarthScatterFade");

        [SerializeField] private Material material;
        [SerializeField] private Camera viewer;
        [SerializeField] private EarthSurfaceSetup surface;

        private sealed class Tile{
            public GameObject Owner;
            public Mesh Mesh;
            public MeshRenderer Renderer;
            public RadialBatchInstanceHandle Handle;
            public int Rocks;
        }

        private EarthGroundScatterModel model;
        private L.Transform pose;
        private readonly Dictionary<long,Tile> tiles=new Dictionary<long,Tile>();
        private readonly Queue<(int Frame,GameObject Owner,Mesh Mesh)> deferred=new Queue<(int,GameObject,Mesh)>();
        private readonly HashSet<long> candidates=new HashSet<long>();
        private readonly List<(double Distance,long Key)> wanted=new List<(double,long)>();
        private readonly List<long> release=new List<long>();
        private int frame;

        /// <summary>区画を作る範囲(m)。</summary>
        public double BuildRange{get;private set;}=MaximumRange;
        public double ReleaseRange=>this.BuildRange*ReleaseFactor;
        public Camera Viewer=>this.viewer;
        public int TileCount=>this.tiles.Count;
        /// <summary>まだ作っていない、範囲の中の区画の数(撮影の待ちに使う)。</summary>
        public int PendingCount{get;private set;}
        public int RockCount{get;private set;}
        public int VertexCount{get;private set;}
        /// <summary>最後に区画を 1 つ作るのにかかった時間(ミリ秒)。</summary>
        public double LastBuildMilliseconds{get;private set;}
        /// <summary>岩を置いていない理由(置いているか、置く範囲の外なら null)。</summary>
        public string Status{get;private set;}

        public void Configure(Material rockMaterial,Camera viewerCamera,EarthSurfaceSetup surfaceSetup){
            this.material=rockMaterial;this.viewer=viewerCamera;this.surface=surfaceSetup;
        }

        /// <summary>実行時に作る区画の材質を、BRG の sidecar の生成へ知らせる。</summary>
        public void CollectBatchMaterialDependencies(List<Material> destination){
            if(this.material!=null){destination.Add(this.material);}
        }

        /// <summary>範囲(m): 代表の岩が <see cref="RockPixels"/> 画素に見える距離を、最小〜最大に収めた値。</summary>
        public static double RangeFor(double fovRadians,double screenHeight){
            if(!(screenHeight>0)||!(fovRadians>0)){return MaximumRange;}
            double distance=VirtualObjectSelector.DistanceForPixels(RockDiameter,RockPixels,fovRadians,screenHeight);
            return double.IsFinite(distance)?Math.Clamp(distance,MinimumRange,MaximumRange):MaximumRange;
        }

        private void OnDisable(){
            this.ReleaseAll();
            this.Flush(true);
            this.model=null;
            Shader.SetGlobalVector(FadeId,Vector4.zero);
        }

        private void Update(){
            this.frame++;
            this.Flush(false);
            this.Step();
#if UNITY_EDITOR
            // Edit Mode: 作りかけ・破棄待ちの区画がある間だけ、次のフレームを頼む。
            if(!Application.isPlaying&&(this.PendingCount>0||this.deferred.Count>0)){UnityEditor.EditorApplication.QueuePlayerLoopUpdate();}
#endif
        }

        private void Step(){
            this.PendingCount=0;
            if(this.material==null||this.viewer==null||this.surface==null){this.Fail("岩の材質・カメラ・地表の参照がありません。EarthSceneBuilder を実行してください。");return;}
            var heights=this.surface.Heights;
            if(heights==null){this.Fail("地表がまだ用意されていません。");return;}
            if(this.model==null||!ReferenceEquals(this.model.Heights,heights)){
                // 高さの正本が替わった(地表を用意し直した)ら、作った区画は全部古い。
                this.ReleaseAll();
                this.model=new EarthGroundScatterModel(heights,EarthDefinition.RadiusMeters);
            }
            if(!this.TryViewer(out double ex,out double ey,out double ez)){this.Fail("カメラの位置を Logical から求められません。");return;}
            this.Status=null;
            this.BuildRange=RangeFor(this.viewer.fieldOfView*Math.PI/180.0,this.viewer.pixelHeight);
            Shader.SetGlobalVector(FadeId,new Vector4((float)(this.BuildRange*FadeStartFraction),(float)(this.BuildRange*FadeEndFraction),0,0));
            double r=Math.Sqrt(ex*ex+ey*ey+ez*ez);
            double ux=ex/r,uy=ey/r,uz=ez/r;
            double above=r-EarthDefinition.RadiusMeters-Math.Max(0,this.model.GroundMeters(ux,uy,uz));
            bool near=above<=this.BuildRange;
            this.release.Clear();
            foreach(KeyValuePair<long,Tile> pair in this.tiles){
                if(!near||this.TileDistance(pair.Key,ux,uy,uz)>this.ReleaseRange){this.release.Add(pair.Key);}
            }
            foreach(long key in this.release){this.Release(key);}
            if(!near){return;}
            this.CollectWanted(ux,uy,uz);
            int built=0;
            foreach(var (_,key) in this.wanted){
                if(built>=TilesPerFrame){break;}
                this.Create(key);
                built++;
            }
            this.PendingCount=this.wanted.Count-built;
        }

        private void Fail(string reason){
            this.Status=reason;
            if(this.tiles.Count>0){this.ReleaseAll();}
        }

        /// <summary>区画の岩のうち、真下の点にいちばん近いものまでの、地表に沿った距離の下限(m)。</summary>
        private double TileDistance(long key,double ux,double uy,double uz){
            EarthGroundScatterModel.Center(key,out double cx,out double cy,out double cz);
            return Math.Max(0,this.model.SurfaceDistance(ux,uy,uz,cx,cy,cz)-this.model.TileHalfDiagonal);
        }

        // 範囲の円を、区画の半分の間隔の格子で調べ、当たった区画を集める(立方体の面の境をまたいでも、隣の面の区画を拾う)。
        private void CollectWanted(double ux,double uy,double uz){
            this.candidates.Clear();
            this.wanted.Clear();
            // 真下の点の接平面の 2 軸
            double ax=-uz,ay=0,az=ux;
            double length=Math.Sqrt(ax*ax+az*az);
            if(length<1e-9){ax=1;ay=0;az=0;}else{ax/=length;az/=length;}
            double bx=uy*az-uz*ay,by=uz*ax-ux*az,bz=ux*ay-uy*ax;
            double reach=this.BuildRange+this.model.TileHalfDiagonal*2;
            double step=this.model.TileSize*0.5;
            int count=(int)Math.Ceiling(reach/step);
            double scale=1.0/EarthDefinition.RadiusMeters;
            for(int i=-count;i<=count;i++){
                for(int j=-count;j<=count;j++){
                    double s=i*step,t=j*step;
                    if(s*s+t*t>reach*reach){continue;}
                    double px=ux+(ax*s+bx*t)*scale,py=uy+(ay*s+by*t)*scale,pz=uz+(az*s+bz*t)*scale;
                    double pl=Math.Sqrt(px*px+py*py+pz*pz);
                    this.candidates.Add(EarthGroundScatterModel.KeyAt(px/pl,py/pl,pz/pl));
                }
            }
            foreach(long key in this.candidates){
                if(this.tiles.ContainsKey(key)){continue;}
                double distance=this.TileDistance(key,ux,uy,uz);
                if(distance<=this.BuildRange){this.wanted.Add((distance,key));}
            }
            this.wanted.Sort((a,b)=>a.Distance.CompareTo(b.Distance));
        }

        /// <summary>地球の中心から見たカメラの位置(m、天体座標)。Logical の差を固定小数点で引いてから double にする。</summary>
        private bool TryViewer(out double x,out double y,out double z){
            x=y=z=0;
            if(this.pose==null){this.pose=this.GetComponent<L.Transform>();}
            if(this.pose==null||!this.pose.TryGetWorld(out L.Position3 center,out L.Quaternion _,out L.Scalar _)){return false;}
            if(!EarthSkyRenderer.TryGetEye(this.viewer,out L.Position3 eye)||!L.Position3.TryDifference(in eye,in center,out L.Vector3 delta)){return false;}
            if(!delta.X.TryToDouble(out double wx)||!delta.Y.TryToDouble(out double wy)||!delta.Z.TryToDouble(out double wz)){return false;}
            Matrix4x4 m=Matrix4x4.Rotate(Quaternion.Inverse(this.transform.rotation));
            x=m.m00*wx+m.m01*wy+m.m02*wz;y=m.m10*wx+m.m11*wy+m.m12*wz;z=m.m20*wx+m.m21*wy+m.m22*wz;
            return x*x+y*y+z*z>0;
        }

        private void Create(long key){
            var watch=System.Diagnostics.Stopwatch.StartNew();
            EarthGroundScatterModel.MeshData data=this.model.BuildTile(key,out EarthGroundScatterModel.Frame frame);
            Mesh mesh=data.ToMesh("EarthRocks"+key);
            var owner=new GameObject("Rocks"+key){hideFlags=HideFlags.DontSave};
            // Logical Transform は SetParent より先に付ける(祖先の検査のため)。
            var tilePose=owner.AddComponent<L.Transform>();
            owner.transform.SetParent(this.transform,false);
            if(!L.Scalar.TryFromDouble(frame.X,out L.Scalar px)||!L.Scalar.TryFromDouble(frame.Y,out L.Scalar py)||!L.Scalar.TryFromDouble(frame.Z,out L.Scalar pz)||
               !L.Quaternion.TryFromFloat4(frame.Rotation.x,frame.Rotation.y,frame.Rotation.z,frame.Rotation.w,out L.Quaternion rotation)){
                DestroyNow(owner);DestroyNow(mesh);
                throw new ArithmeticException("岩の区画の置き方を Logical へ変換できません: "+key);
            }
            tilePose.LocalPosition=new L.Vector3(in px,in py,in pz);
            tilePose.LocalRotation=rotation;
            tilePose.SyncUnityTransform();
            owner.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=owner.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=this.material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            var tile=new Tile{Owner=owner,Mesh=mesh,Renderer=renderer,Rocks=data.RockCount};
            if(mesh.vertexCount>0){tile.Handle=RadialBatchRendererRegistry.Register(renderer);}
            else{renderer.enabled=false;}
            this.tiles.Add(key,tile);
            this.VertexCount+=mesh.vertexCount;
            this.RockCount+=data.RockCount;
            this.LastBuildMilliseconds=watch.Elapsed.TotalMilliseconds;
        }

        private void Release(long key){
            if(!this.tiles.TryGetValue(key,out Tile tile)){return;}
            this.tiles.Remove(key);
            if(tile.Handle.IsValid){RadialBatchRendererRegistry.Unregister(tile.Handle);}
            if(tile.Mesh!=null){this.VertexCount-=tile.Mesh.vertexCount;}
            this.RockCount-=tile.Rocks;
            if(tile.Renderer!=null){tile.Renderer.enabled=false;}
            this.deferred.Enqueue((this.frame+DeferredDestructionFrames,tile.Owner,tile.Mesh));
        }

        private void ReleaseAll(){
            foreach(long key in new List<long>(this.tiles.Keys)){this.Release(key);}
        }

        private void Flush(bool force){
            while(this.deferred.Count>0&&(force||this.deferred.Peek().Frame<=this.frame)){
                var pending=this.deferred.Dequeue();
                DestroyNow(pending.Owner);
                DestroyNow(pending.Mesh);
            }
        }

        private static void DestroyNow(UnityEngine.Object target){
            if(target==null){return;}
            if(Application.isPlaying){Destroy(target);}else{DestroyImmediate(target);}
        }
    }
}
