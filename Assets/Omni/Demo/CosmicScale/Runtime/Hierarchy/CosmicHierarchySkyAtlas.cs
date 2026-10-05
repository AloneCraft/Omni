using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.CosmicScale{
    /// <summary>
    /// 天の川の淡い光の小さな地図（立方体の 6 面 × <see cref="Cells"/>² を横に並べた RenderTexture、CosmicHierarchySkyBake.shader が描く）。
    /// 淡い光は画面上でなだらかなので、全画面の画素ごとに視線を積分せず、カメラの位置から見た空をこの小さな地図へ描き、
    /// スカイボックスは向きで引くだけにします（Windows Player D3D12 1080p で、スカイボックスが 1 フレーム 4〜6 ms、いて座A* の空が
    /// 突入とレンズの場面で 6〜7 ms かかっていたのを、地図の更新（約 0.2〜0.9 ms、カメラが動いたときだけ）に置き換えます。2026-10-05 の計測）。
    /// ・カメラの位置の地図: カメラが <see cref="Tolerance"/>（kpc）以上動いたときだけ描き直します（月〜太陽の場面では動かないので 1 回だけ）。
    /// ・いて座A* の地図: 位置が固定なので、開始時に 1 回だけ描きます（レンズの画面外と突入の背景）。
    /// 地図には「明るさの面密度」（画素の大きさ・順応の倍率を掛ける前の色）を入れ、画素の大きさと順応の倍率はスカイボックスの側で掛けます。
    /// 向きと面の座標は CosmicMilkyWayLight.CubeFace/CubeDirection（星の地図と同じ）です。
    /// </summary>
    public sealed class CosmicHierarchySkyAtlas{
        public const int Cells=256;
        /// <summary>カメラの位置の地図を描き直す移動量（kpc、約 2 pc）。</summary>
        public const float Tolerance=0.002f;

        private static readonly int AtlasId=Shader.PropertyToID("_CosmicHierarchySkyAtlas");
        private static readonly int SgrAId=Shader.PropertyToID("_CosmicHierarchySgrAAtlas");
        private static readonly int InfoId=Shader.PropertyToID("_CosmicHierarchySkyAtlasInfo");
        private static readonly int OriginId=Shader.PropertyToID("_CosmicHierarchySkyBakeOrigin");

        private readonly Material m_Material;
        private readonly CommandBuffer m_Command=new CommandBuffer{name="CosmicHierarchy sky atlas"};
        private RenderTexture m_Sky,m_SgrA;
        private Vector3 m_SkyOrigin;
        private bool m_SkyReady,m_SgrAReady;
        private int m_Draws;

        public CosmicHierarchySkyAtlas(Material bake){this.m_Material=bake;}

        /// <summary>カメラの位置の地図を描いた回数（診断用）。</summary>
        public int Draws=>this.m_Draws;
        public bool SkyReady=>this.m_SkyReady;
        public bool SgrAReady=>this.m_SgrAReady;

        private static RenderTexture Create(string name){
            var texture=new RenderTexture(6*Cells,Cells,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear){
                name=name,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp,useMipMap=false,autoGenerateMips=false,hideFlags=HideFlags.HideAndDontSave};
            texture.Create();
            return texture;
        }

        private void Draw(RenderTexture target,Vector3 originKpc){
            this.m_Material.SetVector(OriginId,new Vector4(originKpc.x,originKpc.y,originKpc.z,Cells));
            this.m_Command.Clear();
            this.m_Command.SetRenderTarget(target);
            this.m_Command.DrawProcedural(Matrix4x4.identity,this.m_Material,0,MeshTopology.Triangles,3);
            Graphics.ExecuteCommandBuffer(this.m_Command);
        }

        /// <summary>いて座A* の位置（天の川の座標の原点）から見た空を描きます。天の川の座標の軸の global（_CosmicHierarchyMilkyWayX/Y/Z）を書いたあとに呼びます。</summary>
        public void BakeSgrA(){
            if(this.m_Material==null){return;}
            if(this.m_SgrA==null){this.m_SgrA=Create("CosmicHierarchy SgrA sky");}
            this.Draw(this.m_SgrA,Vector3.zero);
            this.m_SgrAReady=true;
            Shader.SetGlobalTexture(SgrAId,this.m_SgrA);
            this.WriteInfo();
        }

        /// <summary>カメラの位置（天の川の座標系、kpc）の地図を、動いたときだけ描き直します。</summary>
        public void Update(Vector3 originKpc){
            if(this.m_Material==null){return;}
            if(this.m_SkyReady&&(originKpc-this.m_SkyOrigin).sqrMagnitude<=Tolerance*Tolerance){return;}
            if(this.m_Sky==null){this.m_Sky=Create("CosmicHierarchy sky");}
            this.Draw(this.m_Sky,originKpc);
            this.m_SkyOrigin=originKpc;
            this.m_Draws++;
            if(!this.m_SkyReady){this.m_SkyReady=true;Shader.SetGlobalTexture(AtlasId,this.m_Sky);this.WriteInfo();}
        }

        private void WriteInfo(){Shader.SetGlobalVector(InfoId,new Vector4(this.m_SkyReady?1:0,this.m_SgrAReady?1:0,Cells,0));}

        private static void Dispose(Object o){if(Application.isPlaying){Object.Destroy(o);}else{Object.DestroyImmediate(o);}}

        /// <summary>地図を使わない状態へ戻して、RenderTexture を解放します（Scene を出るとき）。</summary>
        public void Release(){
            this.m_SkyReady=false;this.m_SgrAReady=false;this.WriteInfo();
            if(this.m_Sky!=null){this.m_Sky.Release();Dispose(this.m_Sky);this.m_Sky=null;}
            if(this.m_SgrA!=null){this.m_SgrA.Release();Dispose(this.m_SgrA);this.m_SgrA=null;}
            this.m_Command.Release();
        }
    }
}
