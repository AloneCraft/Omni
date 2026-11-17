using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.ProceduralTree{
    /// <summary>
    /// 木の絵(インポスター)の 1 枚の絵(アトラス)。木ごとに、まわり <see cref="Azimuths"/> 方向 × 高さ <see cref="ElevationDegrees"/> から
    /// 平行投影で撮り、色と物体空間の法線(A は樹冠の奥の深さ)を GPU の 2 枚の絵に並べる。CPU へは写さない(保存もしない)。
    /// <para>
    /// 並べ方: 1 升は横 TileWidth × 縦 TileHeight 画素(木は縦に長いので、縦長の升)。木 1 本の区画は横 <see cref="Azimuths"/> × 縦 <see cref="ElevationDegrees"/> の升。
    /// 木の区画を横に TreesPerRow 本ずつ並べる。升 (a, e) は、木の物体空間で、方位 a × 360 / Azimuths 度(+Z から +X の向き)・
    /// 仰角 ElevationDegrees[e] の方向から見た絵。絵の右 = 見る向きと上の外積の向き、絵の上(V が増える向き)= 木の上の側。
    /// </para>
    /// <para>
    /// 木ごとの <see cref="Bounds"/> = (中心の高さ、横の半幅、縦の半幅): どの升も、中心 (0, 中心の高さ, 0) から横 ± 半幅・縦 ± 半幅を写す
    /// (縦の半幅は、全部の仰角で木が収まる大きさ)。
    /// </para>
    /// <para>
    /// 色の A は覆い(描いた所 1、空き 0)。空きの画素は色も法線も 0 なので、縮小した段(mip)でも「値 ÷ 色の A」で元の色と法線に戻せる。
    /// </para>
    /// </summary>
    public sealed class ProceduralTreeImpostorAtlas:IDisposable{
        public const int Azimuths=8;
        public static readonly float[] ElevationDegrees={0f,40f};
        public const string BakePassName="ImpostorBake";
        private static readonly int BakeMatrixId=Shader.PropertyToID("_ProceduralTreeBakeMatrix");

        public RenderTexture Albedo{get;private set;}
        public RenderTexture Normal{get;private set;}
        public int TileWidth{get;private set;}
        public int TileHeight{get;private set;}
        public int TreesPerRow{get;private set;}
        public int TreeCount{get;private set;}
        /// <summary>木ごとの (中心の高さ m、横の半幅 m、縦の半幅 m、0)。</summary>
        public Vector4[] Bounds{get;private set;}
        /// <summary>アトラスの升の数(横、縦)。</summary>
        public Vector2Int Tiles=>new Vector2Int(this.TreesPerRow*Azimuths,((this.TreeCount+this.TreesPerRow-1)/this.TreesPerRow)*ElevationDegrees.Length);
        /// <summary>GPU の絵の大きさの合計(バイト、mip を含む概算)。</summary>
        public long Bytes=>this.Albedo==null?0:(long)(this.Albedo.width*(long)this.Albedo.height*4*2*4/3);

        /// <summary>木の絵を撮る。trees: 木ごとのメッシュ(submesh 0 = 樹皮、1 = 小枝)と 2 つの材質。URP が一度描いた後に呼ぶ。</summary>
        public static ProceduralTreeImpostorAtlas Bake(IReadOnlyList<(Mesh mesh,Material bark,Material spray)> trees,int tileWidth=96,int tileHeight=192,int treesPerRow=4){
            if(trees==null||trees.Count==0){throw new ArgumentException("木がありません。",nameof(trees));}
            var atlas=new ProceduralTreeImpostorAtlas{TileWidth=tileWidth,TileHeight=tileHeight,TreesPerRow=Math.Max(1,Math.Min(treesPerRow,trees.Count)),TreeCount=trees.Count,Bounds=new Vector4[trees.Count]};
            Vector2Int tiles=atlas.Tiles;
            int width=tiles.x*tileWidth,height=tiles.y*tileHeight;
            atlas.Albedo=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){
                name="ProceduralTreeImpostorAlbedo",useMipMap=true,autoGenerateMips=false,filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.DontSave};
            atlas.Normal=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear){
                name="ProceduralTreeImpostorNormal",useMipMap=true,autoGenerateMips=false,filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp,hideFlags=HideFlags.DontSave};
            atlas.Albedo.Create();atlas.Normal.Create();
            var depth=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.Depth);
            var commands=new CommandBuffer{name="Procedural Tree Impostor Bake"};
            try{
                var targets=new RenderTargetIdentifier[]{atlas.Albedo,atlas.Normal};
                commands.SetRenderTarget(targets,depth);
                commands.ClearRenderTarget(true,true,Color.clear);
                for(int t=0;t<trees.Count;t++){
                    (Mesh mesh,Material bark,Material spray)=trees[t];
                    int barkPass=bark.FindPass(BakePassName),sprayPass=spray.FindPass(BakePassName);
                    if(barkPass<0||sprayPass<0){
                        // URP がまだ一度も描いていないと(batch の起動直後など)、URP 用の SubShader が選ばれず、パスが見つからない
                        throw new InvalidOperationException("木のシェーダー("+bark.shader.name+")に木の絵を撮るパス("+BakePassName+")が見つかりません。"
                            +"描き方の仕組み='"+Shader.globalRenderPipeline+"'(空なら URP がまだ起動していません。先にカメラで 1 回描いてください)。");
                    }
                    atlas.Bounds[t]=Fit(mesh.bounds);
                    for(int e=0;e<ElevationDegrees.Length;e++){
                        for(int a=0;a<Azimuths;a++){
                            Vector2Int tile=atlas.TileOf(t,a,e);
                            commands.SetViewport(new Rect(tile.x*tileWidth,tile.y*tileHeight,tileWidth,tileHeight));
                            commands.SetGlobalMatrix(BakeMatrixId,ViewProjection(atlas.Bounds[t],a,e));
                            commands.DrawMesh(mesh,Matrix4x4.identity,bark,0,barkPass);
                            commands.DrawMesh(mesh,Matrix4x4.identity,spray,1,sprayPass);
                        }
                    }
                }
                commands.GenerateMips(atlas.Albedo);
                commands.GenerateMips(atlas.Normal);
                Graphics.ExecuteCommandBuffer(commands);
            }finally{
                commands.Release();
                RenderTexture.ReleaseTemporary(depth);
            }
            return atlas;
        }

        /// <summary>メッシュの外接箱から (中心の高さ、横の半幅、縦の半幅)。横は木の軸(物体の Y 軸)からいちばん遠い所まで。</summary>
        public static Vector4 Fit(Bounds b){
            float halfHeight=b.extents.y;
            float reach=Mathf.Max(Mathf.Abs(b.min.x),Mathf.Abs(b.max.x),Mathf.Abs(b.min.z),Mathf.Abs(b.max.z))*1.03f;
            float halfWidth=Mathf.Max(reach,0.1f);
            // 仰角 el から見ると、縦は 半高さ × cos el + 横の届き × sin el
            float halfVertical=halfHeight;
            foreach(float degrees in ElevationDegrees){
                float el=degrees*Mathf.Deg2Rad;
                halfVertical=Mathf.Max(halfVertical,halfHeight*Mathf.Cos(el)+reach*Mathf.Sin(el));
            }
            return new Vector4(b.center.y,halfWidth,halfVertical*1.02f,0);
        }

        /// <summary>木 t の升 (a, e) の、アトラスの升の位置(左下が 0)。</summary>
        public Vector2Int TileOf(int tree,int azimuth,int elevation)=>
            new Vector2Int((tree%this.TreesPerRow)*Azimuths+azimuth,(tree/this.TreesPerRow)*ElevationDegrees.Length+elevation);

        /// <summary>木の物体空間で、方位 a・仰角 e の方向から見る平行投影の、物体 → クリップの行列(GPU の向き)。bounds は <see cref="Fit"/> の値。</summary>
        public static Matrix4x4 ViewProjection(Vector4 bounds,int azimuth,int elevation){
            float az=azimuth*2*Mathf.PI/Azimuths,el=ElevationDegrees[elevation]*Mathf.Deg2Rad;
            var toViewer=new Vector3(Mathf.Cos(el)*Mathf.Sin(az),Mathf.Sin(el),Mathf.Cos(el)*Mathf.Cos(az));
            var center=new Vector3(0,bounds.x,0);
            float reach=Mathf.Max(bounds.y,bounds.z);
            Vector3 eye=center+toViewer*reach*3;
            // Camera と同じ作り(worldToCameraMatrix = TRS(目, 向き, (1, 1, −1)) の逆)
            Matrix4x4 view=Matrix4x4.TRS(eye,Quaternion.LookRotation(-toViewer,Vector3.up),new Vector3(1,1,-1)).inverse;
            Matrix4x4 projection=GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(-bounds.y,bounds.y,-bounds.z,bounds.z,reach*0.5f,reach*6),true);
            return projection*view;
        }

        public void Dispose(){
            if(this.Albedo!=null){this.Albedo.Release();Destroy(this.Albedo);this.Albedo=null;}
            if(this.Normal!=null){this.Normal.Release();Destroy(this.Normal);this.Normal=null;}
        }

        /// <summary>GPU の絵が失われていないか(画面の切り替えなどで消えることがある)。</summary>
        public bool IsValid=>this.Albedo!=null&&this.Albedo.IsCreated()&&this.Normal!=null&&this.Normal.IsCreated();

        private static void Destroy(UnityEngine.Object o){
            if(o==null){return;}
            if(Application.isPlaying){UnityEngine.Object.Destroy(o);}else{UnityEngine.Object.DestroyImmediate(o);}
        }
    }
}
