using System;
using System.Diagnostics;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using VirtualGeometry.Omni;
using L=Omni.Logical;

namespace Omni.Earth2{
    /// <summary>
    /// 1 つのカメラの 1 回の描画で描く地表(選んだ区画の GPU の一覧と、Radial の値)。カメラごとに 1 つ持ち、毎回の描画で中身を作り直す。
    /// 描く段(<see cref="Earth2TerrainPass"/>)からは <see cref="Earth2TerrainDraw.TryPrepare"/> と <see cref="Earth2TerrainDraw.Draw"/> を呼ぶだけにする
    /// (あとで VG の描画の機能の段へ移すとき、呼ぶ場所を付け替えるだけで済むように)。
    /// </summary>
    public sealed class Earth2TerrainFrame:IDisposable{
        public GraphicsBuffer Buffer;
        public int Count;
        public Omni.Rendering.Radial.DrawTransform Transform;
        public Omni.Rendering.Radial.GpuFrame GpuFrame;
        public Earth2SelectionStats Stats;
        /// <summary>選んで送るのにかかった時間(ms)。</summary>
        public double PrepareMilliseconds;
        /// <summary>奥行きの段で作った一覧が、続く色の段でまだ使えるか(同じ描画の中だけ)。</summary>
        public bool PreparedForColor;
        /// <summary>描けなかった理由(描けたら null)。</summary>
        public string Failure;
        /// <summary>選んだときの基準の高さ(目の真下の地面の高さ m)と基準の球の半径。区画はこの球で選び、頂点は地面の高さとの差だけ動かす。</summary>
        public double ReferenceHeight,ReferenceRadius;
        /// <summary>波ごとの目の位置の端数(Earth2HeightModel.OctaveEyeFractions。シェーダーの _Earth2OctaveEye)。</summary>
        public readonly Vector4[] OctaveEye=new Vector4[Earth2TerrainDraw.OctaveSlots];
        internal readonly float4[] OctaveScratch=new float4[Earth2HeightModel.Octaves];

        internal Earth2Tile[] Tiles=Array.Empty<Earth2Tile>();
        internal float4[] Upload=Array.Empty<float4>();
        internal int4[] Stack=Array.Empty<int4>();
        internal readonly float4[] Planes=new float4[6];
        internal readonly Plane[] UnityPlanes=new Plane[6];

        public void Dispose(){this.Buffer?.Release();this.Buffer=null;this.Count=0;}
    }

    /// <summary>地表の描画の中身(選択・一覧づくり・描画)。描く段の部品から呼ぶだけの静的な関数。</summary>
    public static class Earth2TerrainDraw{
        public static readonly int TilesId=Shader.PropertyToID("_Earth2Tiles");
        public static readonly int PlanetId=Shader.PropertyToID("_Earth2Planet");
        public static readonly int DebugId=Shader.PropertyToID("_Earth2Debug");
        public static readonly int GebcoId=Shader.PropertyToID("_Earth2Gebco");
        public static readonly int GebcoSizeId=Shader.PropertyToID("_Earth2GebcoSize");
        public static readonly int OctaveEyeId=Shader.PropertyToID("_Earth2OctaveEye");
        /// <summary>シェーダーの _Earth2OctaveEye の長さ(Earth2HeightModel.Octaves 以上)。</summary>
        public const int OctaveSlots=16;
        private static readonly Unity.Profiling.ProfilerMarker PrepareMarker=new Unity.Profiling.ProfilerMarker("Earth2.Terrain.Prepare");

        /// <summary>
        /// このカメラで描く区画を選び、GPU の一覧へ送り、Radial の値を作る。描けないとき(カメラの Radial の値が無いなど)は false と frame.Failure。
        /// 物体空間は「目が原点・天体の局所の軸」。区画の中心の目からの差は倍精度で引いてから float にする。
        /// standard が true なら、Scene View の比較表示の変形前(写像しない、目からの物理の差 P − E)の値で作る(<see cref="Omni.ExternalDrawPaths.DrawsStandardComparison"/>)。
        /// </summary>
        public static bool TryPrepare(Camera camera,Transform planet,in Earth2SelectionSettings baseSettings,Earth2HeightModel heights,int capacity,Earth2TerrainFrame frame,bool standard=false){
            using var profile=PrepareMarker.Auto();
            long start=Stopwatch.GetTimestamp();
            frame.Count=0;frame.Failure=null;frame.Stats=default;
            try{
                Earth2SelectionSettings settings=baseSettings;
                string invalid=Earth2Quadtree.Validate(in settings);
                if(invalid!=null){frame.Failure=invalid;return false;}
                if(!OmniRadialCull.TryGetSnapshot(camera,out Omni.Rendering.Radial.ViewSnapshot snapshot,out float near,out string failure)){frame.Failure=failure;return false;}
                if(!L.RenderPose.TryResolve(planet,out L.RenderPose planetPose)){frame.Failure="天体の Logical 姿勢を解決できない。";return false;}
                // 目を天体の局所へ: Logical で差を取り、基底の逆で戻してから倍精度にする。
                if(!L.Position3.TryDifference(snapshot.Eye,planetPose.Position,out L.Vector3 eyeFromPlanet)||
                    !planetPose.Basis.TryInverse(out L.Matrix3x3 inverse)||
                    !L.Matrix3x3.TryMultiplyVector(in inverse,in eyeFromPlanet,out L.Vector3 eyeLocal)||
                    !eyeLocal.X.TryToDouble(out double ex)||!eyeLocal.Y.TryToDouble(out double ey)||!eyeLocal.Z.TryToDouble(out double ez)){
                    frame.Failure="目の天体の局所の位置を求められない。";return false;
                }
                // 描画の物体空間: 目の位置に、天体の基底で置く。
                if(!L.RenderPose.TryCreate(snapshot.Eye,planetPose.Basis,planetPose.PrecisionGuaranteed,out L.RenderPose eyePose)||
                    !Omni.Rendering.Radial.DrawTransform.TryCreate(standard?snapshot.Eye:snapshot.WarpCenter,in eyePose,out frame.Transform)){
                    frame.Failure="目の位置の Radial の値を作れない。";return false;
                }
                if(!OmniRadialCull.TryToMatrix(in planetPose.Basis,out Matrix4x4 basis)){frame.Failure="天体の基底を float にできない。";return false;}
                if(standard){
                    // 変形前は写像しないので、目からの物理の視野で区画を選べる(客観の変形後は視野が写像後と合わず全面を通す)。
                    frame.GpuFrame=Omni.ExternalDrawPaths.CreateStandardComparisonFrame(snapshot.GpuFrame);
                    BuildPhysicalPlanes(in snapshot,near,frame.UnityPlanes);
                }else{
                    frame.GpuFrame=snapshot.GpuFrame;
                    OmniRadialCull.BuildPlanes(in snapshot,near,frame.UnityPlanes);
                }
                for(int i=0;i<6;i++){Plane p=frame.UnityPlanes[i];frame.Planes[i]=new float4(p.normal.x,p.normal.y,p.normal.z,p.distance);}
                var localToWorld=new double3x3(
                    basis.m00,basis.m01,basis.m02,
                    basis.m10,basis.m11,basis.m12,
                    basis.m20,basis.m21,basis.m22);
                if(frame.Tiles.Length!=capacity){frame.Tiles=new Earth2Tile[capacity];frame.Upload=new float4[capacity*3];}
                int stackLength=Earth2Quadtree.StackLength(settings.MaxLevel);
                if(frame.Stack.Length<stackLength){frame.Stack=new int4[stackLength];}
                var eye=new double3(ex,ey,ez);
                // 基準の球: 目の真下の地面の高さを足す(地上の近くで、区画の細かさを地面からの距離で決めるため)。
                // 海を海面にそろえるので、地平線を作る球は海面(基準の球より基準の高さだけ低い)。
                double reference=0;
                if(heights!=null){
                    double eyeRadius=math.length(eye);
                    reference=eyeRadius>0?heights.SurfaceHeight(eye/eyeRadius*heights.Radius):0;
                    Earth2HeightModel.OctaveEyeFractions(eye,frame.OctaveScratch);
                    for(int i=0;i<Earth2HeightModel.Octaves;i++){float4 f=frame.OctaveScratch[i];frame.OctaveEye[i]=new Vector4(f.x,f.y,f.z,0);}
                }
                settings.Radius=baseSettings.Radius+reference;
                settings.OccluderHeight=-reference;
                frame.ReferenceHeight=reference;frame.ReferenceRadius=settings.Radius;
                var tileHeights=new Earth2ModelHeights{Model=heights,ReferenceHeight=reference};
                int count=heights!=null
                    ?Earth2Quadtree.Select(in settings,eye,frame.Planes,localToWorld,frame.Tiles,frame.Stack,ref tileHeights,out frame.Stats)
                    :Earth2Quadtree.Select(in settings,eye,frame.Planes,localToWorld,frame.Tiles,frame.Stack,out frame.Stats);
                for(int i=0;i<count;i++){Earth2Quadtree.WriteInstance(in settings,in frame.Tiles[i],eye,frame.Upload,i);}
                if(count>0){
                    if(frame.Buffer==null||frame.Buffer.count<count*3){
                        frame.Buffer?.Release();
                        frame.Buffer=new GraphicsBuffer(GraphicsBuffer.Target.Structured,Mathf.NextPowerOfTwo(count*3),16){name="Earth2Tiles"};
                    }
                    frame.Buffer.SetData(frame.Upload,0,0,count*3);
                }
                frame.Count=count;
                if(count==0){frame.Failure="描く区画が無い(全部が視野の外か地平線の向こう)。";}
                return count>0;
            }finally{
                frame.PrepareMilliseconds=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
            }
        }

        // 目が原点・world の軸の物理の視野の面(far は無限遠)。OmniRadialCull.BuildPlanes の、視野が使える場合と同じ形。
        private static void BuildPhysicalPlanes(in Omni.Rendering.Radial.ViewSnapshot snapshot,float near,Plane[] planes){
            Omni.Rendering.Radial.Frustum frustum=snapshot.Frustum;
            Quaternion rotation=Quaternion.LookRotation(frustum.Forward,frustum.Up);
            Matrix4x4 worldToView=Matrix4x4.Scale(new Vector3(1.0f,1.0f,-1.0f))*Matrix4x4.Rotate(Quaternion.Inverse(rotation));
            Matrix4x4 projection=Matrix4x4.Perspective(frustum.VerticalFieldOfViewDegrees,frustum.Aspect,near,near*1e6f);
            GeometryUtility.CalculateFrustumPlanes(projection*worldToView,planes);
            planes[5]=new Plane(-frustum.Forward,1e30f);
        }

        /// <summary>選んだ区画を、インスタンス描画 1 回で描く。properties は毎回中身を書き直す。</summary>
        public static void Draw(RasterCommandBuffer cmd,Earth2TerrainFrame frame,Mesh grid,Material material,int pass,float planetRadius,Texture gebco,float debug,MaterialPropertyBlock properties){
            if(frame.Count<=0||frame.Buffer==null||grid==null||material==null||pass<0){return;}
            properties.Clear();
            Omni.RadialGlobalRenderSystem.WriteRadialTransformParameters(properties,in frame.Transform);
            Omni.RadialGlobalRenderSystem.WriteGpuFrameParameters(properties,in frame.GpuFrame);
            properties.SetBuffer(TilesId,frame.Buffer);
            // x: 基準の球の半径、y: 基準の高さ、z: 球の半径(海面)、w: 1 なら地面の高さを足す
            properties.SetVector(PlanetId,new Vector4((float)frame.ReferenceRadius,(float)frame.ReferenceHeight,planetRadius,gebco!=null?1:0));
            if(gebco!=null){
                properties.SetTexture(GebcoId,gebco);
                properties.SetVector(GebcoSizeId,new Vector4(gebco.width,gebco.height,0,0));
                properties.SetVectorArray(OctaveEyeId,frame.OctaveEye);
            }
            properties.SetFloat(DebugId,debug);
            cmd.DrawMeshInstancedProcedural(grid,0,material,pass,frame.Count,properties);
        }

        /// <summary>
        /// 区画の格子(<see cref="Earth2Quadtree.GridCells"/>+1 頂点の正方形)。頂点の位置は (i, j, 0) の番号だけで、球の上の位置はシェーダーが作る。
        /// 三角形は外から見て時計回り(Earth2Quadtree の面の向き)。対角線は (i, j+1)-(i+1, j)(シェーダーの寄せ方と同じ)。
        /// 縁には、下へ垂れる「すそ」(z = 1 の頂点。シェーダーが外向きと逆へ下げる)を付ける。
        /// すそが要る理由: 隣の区画は境目の頂点をそれぞれ自分の中心から float で求めるので、位置が丸めの分(相対 約 1e-7)だけずれ、
        /// 細かい側の頂点が粗い側の辺の途中に乗る所(段の境目)もある。これで境目に 1 画素の穴がまれに開いた(2026-11-22、2560×1440 で 1〜7 画素)。
        /// すその面は区画の外を向くので、穴の奥に隣の区画のすそが写り、地表と同じ色で塞がる。
        /// </summary>
        public static Mesh CreateGrid(){
            int n=Earth2Quadtree.GridCells,side=n+1,border=4*n;
            var vertices=new Vector3[side*side+border];
            for(int j=0;j<side;j++){for(int i=0;i<side;i++){vertices[j*side+i]=new Vector3(i,j,0);}}
            // 縁の頂点を一周の順に並べる((0,0) → (n,0) → (n,n) → (0,n) → (0,0))。
            var ring=new int[border];
            for(int s=0;s<n;s++){
                ring[s]=s;ring[n+s]=s*side+n;ring[2*n+s]=n*side+(n-s);ring[3*n+s]=(n-s)*side;
            }
            for(int s=0;s<border;s++){Vector3 v=vertices[ring[s]];vertices[side*side+s]=new Vector3(v.x,v.y,1);}
            var indices=new ushort[n*n*6+border*6];
            int k=0;
            for(int j=0;j<n;j++){
                for(int i=0;i<n;i++){
                    ushort a=(ushort)(j*side+i),b=(ushort)((j+1)*side+i),c=(ushort)(j*side+i+1),d=(ushort)((j+1)*side+i+1);
                    indices[k++]=a;indices[k++]=b;indices[k++]=c;
                    indices[k++]=c;indices[k++]=b;indices[k++]=d;
                }
            }
            // すその四角形。格子の平面で、外から見る向きは −Z(番号の i が右、j が上)、下は +Z。表が区画の外を向く順にする。
            for(int s=0;s<border;s++){
                int a=ring[s],b=ring[(s+1)%border];
                int sa=side*side+s,sb=side*side+(s+1)%border;
                Vector3 pa=vertices[a],pb=vertices[b],center=new Vector3(n*0.5f,n*0.5f,0);
                Vector3 outward=((pa+pb)*0.5f-center);outward.z=0;
                bool flip=Vector3.Dot(Vector3.Cross(vertices[sa]-pa,pb-pa),outward)<0;
                if(!flip){indices[k++]=(ushort)a;indices[k++]=(ushort)sa;indices[k++]=(ushort)b;indices[k++]=(ushort)b;indices[k++]=(ushort)sa;indices[k++]=(ushort)sb;}
                else{indices[k++]=(ushort)a;indices[k++]=(ushort)b;indices[k++]=(ushort)sa;indices[k++]=(ushort)b;indices[k++]=(ushort)sb;indices[k++]=(ushort)sa;}
            }
            var mesh=new Mesh{name="Earth2Grid",hideFlags=HideFlags.DontSave};
            mesh.SetVertices(vertices);
            mesh.SetIndexBufferParams(indices.Length,IndexFormat.UInt16);
            mesh.SetIndexBufferData(indices,0,0,indices.Length);
            mesh.subMeshCount=1;
            mesh.SetSubMesh(0,new SubMeshDescriptor(0,indices.Length),MeshUpdateFlags.DontRecalculateBounds);
            // 位置はシェーダーが作るので、Unity に省かれないよう大きな範囲にする(インスタンス描画は Unity の錐台で省かれないが、念のため)。
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one*1e9f);
            return mesh;
        }
    }
}
