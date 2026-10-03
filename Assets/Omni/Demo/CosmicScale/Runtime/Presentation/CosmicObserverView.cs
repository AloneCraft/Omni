using System;
using Omni.Observer;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.CosmicScale{
    /// <summary>
    /// ワイプ（製品の RadialObserverRig）の見せ方。ワイプは Radial で圧縮した世界（奥行きを対数で縮めた描画空間、単位 m）を、
    /// 主カメラの位置（ワープ中心 C）を注視して外から見ます。
    /// ・距離: 製品の既定はワイプのカメラを C から 40 S（S は Radial の尺度）に固定しますが、後半の巨大な天体は圧縮後も C から
    ///   5,000 m 以上に広がり、遠くのクリップ面で切れていました。主役の次の段までの見えている天体について、外縁（中心までの距離 + 見た目の半径）を
    ///   圧縮後の距離へ写し、その最大がワイプに収まる距離へ離します（RadialObserverRig.DistanceInScale を毎フレーム書く）。
    /// ・模型: C に主カメラの向きのワイヤーフレームのカメラの模型（長さ <see cref="ModelLengthMeters"/> で一定）を、ワイプのカメラにだけ描きます
    ///   （Graphics.RenderMesh の camera 指定）。ワイプの中の見かけの大きさが、圧縮した世界での距離を表します。
    /// ・数値: ワイプのカメラと C の実際の距離（Cinemachine が動かした後の位置）を <see cref="Distance"/> として HUD に渡します。
    /// ・目印: ワイプのカメラを描く直前に global の _CosmicObserverPass を 1、ほかのカメラでは 0 にします（ワイプでは視線の復元が近似なので、
    ///   シェーダーがブラックホールの空の置き換えや銀河の星を省き、歩数を減らす）。
    /// RadialObserverRig（実行順 100）が距離を読む前に書くため、実行順は director（−100）と Rig の間にします。
    /// </summary>
    [DefaultExecutionOrder(50)]
    public sealed class CosmicObserverView:MonoBehaviour{
        /// <summary>カメラの模型の長さ（圧縮した世界の m）。Radial の線形域の直径（線形半径 100 m）と同じにします。</summary>
        public const float ModelLengthMeters=200f;
        /// <summary>ワイプのカメラの距離 ÷ 内容の半径の下限。製品の枠取りは近遠クリップの球を距離の 0.4 倍にするので 2.5 より大きくします。</summary>
        public const float MinimumFit=2.6f;
        private static readonly int ColorId=Shader.PropertyToID("_Color");
        private static readonly int ObserverPassId=Shader.PropertyToID("_CosmicObserverPass");

        [SerializeField]private CosmicScaleDirector m_Director;
        [SerializeField]private RadialObserverRig m_Rig;
        [SerializeField]private Material m_ModelMaterial;
        [SerializeField]private Color m_ModelColor=new Color(0.62f,0.92f,1f,1f);
        [Tooltip("ワイプのカメラの距離の下限（Radial の尺度 S の倍数）。シーン生成時の Rig の値（Prefab の既定 40）。")]
        [SerializeField]private float m_BaseDistanceInScale=40f;

        private Mesh m_Model;
        private Camera[] m_Cameras=Array.Empty<Camera>();

        public void Configure(CosmicScaleDirector director,RadialObserverRig rig,Material modelMaterial){
            this.m_Director=director;this.m_Rig=rig;this.m_ModelMaterial=modelMaterial;
            // 実行中は Rig の値を書き換えるので、下限は生成時に読んで保存します（再生中の再コンパイルの後に、書き換えた値を下限と取り違えない）。
            if(rig!=null){this.m_BaseDistanceInScale=rig.DistanceInScale;}
        }

        /// <summary>ワイプが表示されていて、距離と模型の画面位置が求まっているか。</summary>
        public bool HasView{get;private set;}
        /// <summary>ワイプのカメラから主カメラ（C）までの、圧縮した世界での距離（m）。</summary>
        public float Distance{get;private set;}
        /// <summary>模型（C）の画面上の位置（画素、左下が原点）。</summary>
        public Vector2 ModelScreenPosition{get;private set;}
        /// <summary>ワイプの画面上の範囲（画素、左下が原点）。</summary>
        public Rect ViewPixelRect{get;private set;}
        /// <summary>直近に求めたワイプのカメラの目標距離（m）。</summary>
        public float TargetDistance{get;private set;}

        private void OnEnable(){RenderPipelineManager.beginCameraRendering+=this.BeginCamera;}
        private void OnDisable(){
            this.HasView=false;
            RenderPipelineManager.beginCameraRendering-=this.BeginCamera;
            Shader.SetGlobalFloat(ObserverPassId,0);
        }

        private void BeginCamera(ScriptableRenderContext context,Camera camera){
            bool observer=this.m_Rig!=null&&camera!=null&&camera.transform.IsChildOf(this.m_Rig.transform);
            Shader.SetGlobalFloat(ObserverPassId,observer?1f:0f);
        }
        private void OnDestroy(){if(this.m_Model!=null){Destroy(this.m_Model);}}

        private void Update(){
            if(this.m_Rig==null||this.m_Director==null||!this.m_Director.Started||this.m_Director.State==null){return;}
            RadialCamera source=this.m_Rig.ActiveSource;
            if(source==null&&this.m_Director.RenderCamera!=null){source=this.m_Director.RenderCamera.GetComponent<RadialCamera>();}
            if(source==null){return;}
            RadialSettings settings=RadialSettings.FromDriver(source);
            float scale=settings.RadialScale;
            float reach=ContentReach(settings,this.m_Director.Layout,this.m_Director.State);
            Camera view=this.VisibleCamera();
            float fov=view!=null?view.fieldOfView:50f;
            float fit=Mathf.Max(MinimumFit,1.05f/Mathf.Sin(fov*0.5f*Mathf.Deg2Rad));
            this.TargetDistance=Mathf.Max(this.m_BaseDistanceInScale*scale,reach*fit);
            this.m_Rig.DistanceInScale=this.TargetDistance/scale;
        }

        /// <summary>
        /// 主役の次の段までの見えている天体の外縁を、圧縮後の C からの距離へ写した最大値（m）。
        /// 天体の中心までの距離に見た目の半径を足した距離を写します（方向は保たれ、距離だけが対数で縮むため、
        /// その距離の球の中に圧縮後の天体が収まります）。
        /// </summary>
        public static float ContentReach(RadialSettings settings,CosmicLayout layout,CosmicShotState state){
            float reach=0;
            int last=Math.Min(state.Focus+1,CosmicCatalog.Count-1);
            for(int i=0;i<=last;i++){
                if(state.Fade[i]<=0.01f){continue;}
                double outer=CosmicMath.Difference(layout[i].Center,state.CameraPosition).Length+layout[i].VisualRadius;
                if(settings.TryMapDistance(CosmicMath.Number(outer),out float mapped)&&mapped>reach){reach=mapped;}
            }
            return reach;
        }

        private void LateUpdate(){
            this.HasView=false;
            if(this.m_Rig==null||this.m_Director==null||this.m_Director.State==null||!this.m_Rig.isActiveAndEnabled){return;}
            if(this.m_Cameras.Length==0){this.m_Cameras=this.m_Rig.GetComponentsInChildren<Camera>(true);}
            Vector3 origin=this.m_Rig.transform.position;
            Quaternion rotation=this.m_Director.State.CameraRotation;
            if(this.m_Model==null){this.m_Model=BuildModel();}
            Matrix4x4 matrix=Matrix4x4.TRS(origin,rotation,Vector3.one*ModelLengthMeters);
            if(this.m_ModelMaterial!=null){this.m_ModelMaterial.SetColor(ColorId,this.m_ModelColor);}
            foreach(Camera camera in this.m_Cameras){
                if(camera==null||!camera.isActiveAndEnabled){continue;}
                if(this.m_ModelMaterial!=null){
                    var parameters=new RenderParams(this.m_ModelMaterial){camera=camera,worldBounds=new Bounds(origin,Vector3.one*(ModelLengthMeters*4f))};
                    Graphics.RenderMesh(parameters,this.m_Model,0,matrix);
                }
                if(this.HasView){continue;}
                Vector3 screen=camera.WorldToScreenPoint(origin);
                this.Distance=Vector3.Distance(camera.transform.position,origin);
                this.ModelScreenPosition=new Vector2(screen.x,screen.y);
                this.ViewPixelRect=camera.pixelRect;
                this.HasView=screen.z>0;
            }
        }

        private Camera VisibleCamera(){
            if(this.m_Cameras.Length==0&&this.m_Rig!=null){this.m_Cameras=this.m_Rig.GetComponentsInChildren<Camera>(true);}
            foreach(Camera camera in this.m_Cameras){if(camera!=null&&camera.isActiveAndEnabled){return camera;}}
            return null;
        }

        /// <summary>
        /// 映画のカメラの線画（長さ 1、+Z が前）。箱の本体、上の2つのリール、前のレンズの筒（四角錐台）、薄い色の視野の向き。
        /// 頂点色の a で線の濃さを分けます。
        /// </summary>
        public static Mesh BuildModel(){
            var points=new System.Collections.Generic.List<Vector3>();
            var colors=new System.Collections.Generic.List<Color>();
            void Line(Vector3 a,Vector3 b,float alpha){points.Add(a);points.Add(b);colors.Add(new Color(1,1,1,alpha));colors.Add(new Color(1,1,1,alpha));}
            void Box(Vector3 min,Vector3 max,float alpha){
                Vector3 C(int i)=>new Vector3((i&1)==0?min.x:max.x,(i&2)==0?min.y:max.y,(i&4)==0?min.z:max.z);
                int[] edges={0,1,2,3,4,5,6,7,0,2,1,3,4,6,5,7,0,4,1,5,2,6,3,7};
                for(int e=0;e<edges.Length;e+=2){Line(C(edges[e]),C(edges[e+1]),alpha);}
            }
            void Circle(Vector3 center,float radius,int segments,float alpha){
                for(int s=0;s<segments;s++){
                    float a0=s*Mathf.PI*2f/segments,a1=(s+1)*Mathf.PI*2f/segments;
                    Line(center+new Vector3(0,Mathf.Sin(a0),Mathf.Cos(a0))*radius,center+new Vector3(0,Mathf.Sin(a1),Mathf.Cos(a1))*radius,alpha);
                }
            }
            void Square(float z,float half,float aspect,float alpha,Vector3[] corners){
                corners[0]=new Vector3(-half*aspect,-half,z);corners[1]=new Vector3(half*aspect,-half,z);corners[2]=new Vector3(half*aspect,half,z);corners[3]=new Vector3(-half*aspect,half,z);
                for(int c=0;c<4;c++){Line(corners[c],corners[(c+1)%4],alpha);}
            }
            // 本体（z = −0.5 .. 0.12）。
            Box(new Vector3(-0.17f,-0.22f,-0.5f),new Vector3(0.17f,0.2f,0.12f),1f);
            // リール（本体の上、前後に2つ）と、本体へつなぐ短い柱。
            Circle(new Vector3(0,0.4f,-0.33f),0.17f,24,1f);
            Circle(new Vector3(0,0.37f,-0.04f),0.14f,24,1f);
            Line(new Vector3(0,0.2f,-0.33f),new Vector3(0,0.23f,-0.33f),1f);
            Line(new Vector3(0,0.2f,-0.04f),new Vector3(0,0.23f,-0.04f),1f);
            // レンズの筒（四角錐台、z = 0.12 .. 0.5）。
            var back=new Vector3[4];var front=new Vector3[4];
            Square(0.12f,0.08f,1.2f,1f,back);
            Square(0.5f,0.16f,1.2f,1f,front);
            for(int c=0;c<4;c++){Line(back[c],front[c],1f);}
            // 視野の向き（主カメラの縦 50°、16:9）。レンズの先から薄い線で伸ばします。
            float tanHalf=Mathf.Tan((float)CosmicShot.VerticalFovDegrees*0.5f*Mathf.Deg2Rad);
            const float reach=1.6f;
            var far=new Vector3[4];
            Square(0.5f+reach,tanHalf*reach,16f/9f,0.3f,far);
            for(int c=0;c<4;c++){Line(front[c],far[c],0.3f);}
            var mesh=new Mesh{name="CosmicObserverCameraModel"};
            mesh.SetVertices(points);mesh.SetColors(colors);
            var indices=new int[points.Count];for(int i=0;i<indices.Length;i++){indices[i]=i;}
            mesh.SetIndices(indices,MeshTopology.Lines,0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
