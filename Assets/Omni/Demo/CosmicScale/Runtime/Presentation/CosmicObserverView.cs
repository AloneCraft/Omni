using System;
using Omni.Observer;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Rendering;
using L=Omni.Logical;

namespace Omni.CosmicScale{
    /// <summary>
    /// 俯瞰カメラと上下2分割の画面。製品の RadialObserverRig は、枠のカメラが Radial で圧縮した世界（奥行きを対数で縮めた描画空間、単位 m、
    /// 主カメラの位置 C が Rig の原点）を描けるように登録するところまでを使い、カメラの置き方はデモの Cinemachine カメラで決めます
    /// （Rig の周回枠と同じ出力チャンネルで優先度を高くした CinemachineCamera。製品の周回 RadialObserverOrbit は使われなくなる）。
    /// ・俯瞰: 主カメラの上から見下ろします（周回しない）。Follow = C（Rig の原点）、LookAt = 注視点の圧縮後の位置 T。
    ///   高さは、T から見た C と俯瞰カメラの角度が <see cref="m_ElevationDegrees"/>（既定 60°）になるよう自動で求め、CinemachineFollow の
    ///   FollowOffset（World Space）に書きます。向きは LookAt（CinemachineRotationComposer）が決めるので、高さを手で変えても
    ///   （<see cref="m_HeightOverride"/>）カメラは注視点を向きます。注視点は主カメラの注視点（主役の中心と次の天体の間を連続に動き、
    ///   各段の主役の位置ではちょうど主役の中心）です。
    /// ・画面: 俯瞰を表示中は主カメラが上半分、俯瞰が下半分。隠したとき（O キー、cosmic-wipe=0）は主カメラが全体。
    ///   Rig は Update（実行順 100）で枠の rect を書くので、LateUpdate で毎フレーム上書きします（製品は変えない）。
    /// ・模型: C に主カメラの向きのワイヤーフレームのカメラの模型（長さは <see cref="ModelLength"/>、ふつうは <see cref="ModelLengthMeters"/> で一定）を、
    ///   俯瞰のカメラにだけ描きます（Graphics.RenderMesh の camera 指定）。俯瞰の中の見かけの大きさが、圧縮した世界での距離を表します。
    /// ・視錐台: 主カメラが描画している間の nearClipPlane・farClipPlane と、縦の画角・縦横比から求めた視錐台（near から far までの
    ///   四角錐台と、C から near の面への線）を、模型と同じ位置・向き・Unity の単位（圧縮後の描画空間の m、倍率なし）で薄い線で描きます。
    ///   Radial は描画の間だけ near・far を写像後の範囲へ書き換え、描画の後に Scene の値（near 0.3 m、far 1,000 m）へ戻すので、
    ///   主カメラの beginCameraRendering（Radial の書き換えの後）で読んだ値を使います（Scene の値で描くと、far より先の天体も描かれているのに
    ///   1,000 m で切れているように見えた）。主カメラが実際に描いている範囲が、圧縮した世界のどこまでかを表します。
    /// ・数値: C から注視点までの Unity 距離（圧縮後の描画空間の m、<see cref="SubjectFloatDistance"/>）を HUD に渡します。
    /// ・定規: 俯瞰の中で C から注視点までを測る縦の定規の目盛り。間隔は距離から動的に選び（<see cref="RulerStep"/>）、各目盛りの位置は
    ///   C と注視点を結ぶ線分の上の点を俯瞰のカメラで投影した高さ（遠い側ほど詰まる、遠近の正しい定規）です。
    /// 目標と高さは Cinemachine の Brain（LateUpdate）が読む前に書くため、実行順は director（−100）の後の Update で書きます。
    /// </summary>
    [DefaultExecutionOrder(50)]
    public sealed class CosmicObserverView:MonoBehaviour{
        /// <summary>カメラの模型の長さ（圧縮した世界の m）。Radial の線形域の直径（線形半径 100 m）と同じにします。</summary>
        public const float ModelLengthMeters=200f;
        /// <summary>注視点までの Unity 距離に対する、模型の長さの上限の比。</summary>
        public const float ModelLengthPerDistance=0.25f;

        /// <summary>
        /// カメラの模型の長さ（m）: <see cref="ModelLengthMeters"/> と、注視点までの Unity 距離 × <see cref="ModelLengthPerDistance"/> の小さい方。
        /// 冒頭のサッカーボール（主役まで 0.26 m、線形域の中）では、200 m の模型が絵を覆うため距離に合わせて縮めます。
        /// 月から後（Unity 距離 1,400 m 以上）は 200 m のままです。
        /// </summary>
        public static float ModelLength(float subjectDistance)=>Mathf.Min(ModelLengthMeters,Mathf.Max(subjectDistance,0f)*ModelLengthPerDistance);
        /// <summary>定規の目盛りの数の上限（0 m を含む）。</summary>
        public const int MaximumRulerTicks=12;
        /// <summary>注視点から見た仰角の和（主カメラの仰角 + 指定の角度）の上限（真上から見下ろす特異な向きを避ける）。</summary>
        public const float MaximumElevationSum=85f;
        /// <summary>俯瞰を表示中の主カメラ（上半分）、俯瞰（下半分）、隠したときの主カメラ（全体）の rect。</summary>
        public static readonly Rect MainSplitRect=new Rect(0,0.5f,1,0.5f),OverviewRect=new Rect(0,0,1,0.5f),FullRect=new Rect(0,0,1,1);
        private static readonly int ColorId=Shader.PropertyToID("_Color");

        [SerializeField]private CosmicScaleDirector m_Director;
        [SerializeField]private RadialObserverRig m_Rig;
        [SerializeField]private Material m_ModelMaterial;
        [SerializeField]private Color m_ModelColor=new Color(0.62f,0.92f,1f,1f);
        [Header("Overview camera (Cinemachine)")]
        [Tooltip("俯瞰の CinemachineCamera（Rig の周回枠と同じ出力チャンネル、高い優先度）。Follow = Follow Target、LookAt = Look Target。")]
        [SerializeField]private CinemachineCamera m_OverviewCamera;
        [Tooltip("俯瞰の位置: Follow の目標から World Space の FollowOffset (0, 高さ, 0) の点。")]
        [SerializeField]private CinemachineFollow m_Follow;
        [Tooltip("主カメラの位置（Rig の原点）に置く目標。")]
        [SerializeField]private Transform m_FollowTarget;
        [Tooltip("注視点の圧縮後の位置に毎フレーム置く目標。")]
        [SerializeField]private Transform m_LookTarget;
        [Tooltip("注視点から見た、主カメラと俯瞰カメラの間の角度（度）。高さはこの角度になるよう自動で求めます。")]
        [SerializeField,Range(10f,80f)]private float m_ElevationDegrees=60f;
        [Tooltip("0 より大きければ、自動の代わりにこの高さ（圧縮した世界の m）に置きます。向きは LookAt が決めます。")]
        [SerializeField,Min(0f)]private float m_HeightOverride;

        private Mesh m_Model,m_Frustum;
        private Vector4 m_FrustumShape;
        // 主カメラが描画している間の near・far（x、y。z > 0 なら読めた）。
        private Vector3 m_RenderClip;
        private Vector3 m_Target;
        private readonly Vector2[] m_RulerTicks=new Vector2[MaximumRulerTicks];
        private Camera[] m_Cameras=Array.Empty<Camera>();

        public void Configure(CosmicScaleDirector director,RadialObserverRig rig,Material modelMaterial,
            CinemachineCamera overviewCamera,CinemachineFollow follow,Transform followTarget,Transform lookTarget){
            this.m_Director=director;this.m_Rig=rig;this.m_ModelMaterial=modelMaterial;
            this.m_OverviewCamera=overviewCamera;this.m_Follow=follow;this.m_FollowTarget=followTarget;this.m_LookTarget=lookTarget;
        }

        /// <summary>俯瞰を表示しているか（director の Observer の表示が正）。</summary>
        public bool OverviewVisible=>this.m_Director!=null&&this.m_Director.Observer!=null&&this.m_Director.Observer.activeInHierarchy;
        /// <summary>俯瞰が表示されていて、距離と模型の画面位置が求まっているか。</summary>
        public bool HasView{get;private set;}
        /// <summary>主カメラ（C）から注視点までの、圧縮した世界での距離（m、Unity 距離の定規の値）。</summary>
        public float SubjectFloatDistance{get;private set;}
        /// <summary>直近に求めた俯瞰カメラの高さ（C の上、m）。</summary>
        public float Height{get;private set;}
        /// <summary>模型（C）の画面上の位置（画素、左下が原点）。</summary>
        public Vector2 ModelScreenPosition{get;private set;}
        /// <summary>注視点（T）の画面上の位置（画素、左下が原点）。</summary>
        public Vector2 TargetScreenPosition{get;private set;}
        /// <summary>定規の目盛りの間隔（m）と、目盛りの数（0 m を含む）。</summary>
        public float RulerStepMeters{get;private set;}
        public int RulerTickCount{get;private set;}
        /// <summary>i 番目の目盛り（C から i × 間隔の点）の画面上の位置（画素、左下が原点）。</summary>
        public Vector2 RulerTick(int index)=>this.m_RulerTicks[Mathf.Clamp(index,0,MaximumRulerTicks-1)];

        /// <summary>
        /// 定規の目盛りの間隔: 1・2・5 × 10^n m のうち、距離を 3〜6 個に分ける最小の値（後退で距離が伸びると、間隔も段階的に伸びる）。
        /// </summary>
        /// <summary>
        /// 定規の目盛りの数字（m）。間隔が 1 m 未満なら、間隔の桁まで小数を出します（0.5 m 間隔を整数に丸めると「0, 1, 1, 2, 2 m」と重なった）。
        /// </summary>
        public static string RulerLabel(float meters,float step){
            int decimals=step>0&&step<1f?Mathf.Clamp(Mathf.CeilToInt(-Mathf.Log10(step)-1e-4f),0,3):0;
            return meters.ToString("N"+decimals,System.Globalization.CultureInfo.InvariantCulture);
        }

        public static float RulerStep(float distance){
            if(!(distance>0)){return 1f;}
            float decade=Mathf.Pow(10f,Mathf.Floor(Mathf.Log10(distance))-1f);
            for(int k=0;k<8;k++){
                foreach(float mantissa in RulerMantissas){
                    float step=mantissa*decade;
                    if(distance/step<=6f){return step;}
                }
                decade*=10f;
            }
            return decade;
        }
        private static readonly float[] RulerMantissas={1f,2f,5f};

        /// <summary>主カメラの rect（俯瞰を表示中は上半分、隠したときは全体）。</summary>
        public static Rect MainRect(bool overviewVisible)=>overviewVisible?MainSplitRect:FullRect;

        /// <summary>
        /// 俯瞰カメラの C からの高さ。toCamera = C − T（注視点から主カメラへ）。注視点から見た主カメラの仰角を α とすると、
        /// 俯瞰カメラ（C の真上）の仰角が α + elevation になる高さ h = H·tan(α + elevation) − (C − T)·上 です（H は水平の長さ）。
        /// α + elevation は <see cref="MaximumElevationSum"/> までにします。
        /// </summary>
        public static float OverviewHeight(Vector3 toCamera,float elevationDegrees){
            float horizontal=new Vector2(toCamera.x,toCamera.z).magnitude;
            if(horizontal<1e-4f){return Mathf.Max(toCamera.magnitude,1f);}
            float alpha=Mathf.Atan2(toCamera.y,horizontal)*Mathf.Rad2Deg;
            float sum=Mathf.Min(alpha+elevationDegrees,MaximumElevationSum);
            return Mathf.Max(horizontal*Mathf.Tan(sum*Mathf.Deg2Rad)-toCamera.y,0f);
        }

        private void OnEnable(){UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering+=this.OnBeginCameraRendering;}

        private void OnDisable(){
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering-=this.OnBeginCameraRendering;
            this.HasView=false;
            if(this.m_Director!=null&&this.m_Director.RenderCamera!=null){this.m_Director.RenderCamera.rect=FullRect;}
        }

        private void OnBeginCameraRendering(UnityEngine.Rendering.ScriptableRenderContext context,Camera camera){
            if(this.m_Director!=null&&camera==this.m_Director.RenderCamera){this.m_RenderClip=new Vector3(camera.nearClipPlane,camera.farClipPlane,1);}
        }

        private void OnDestroy(){
            if(this.m_Model!=null){Destroy(this.m_Model);}
            if(this.m_Frustum!=null){Destroy(this.m_Frustum);}
        }

        private void Update(){
            if(this.m_Rig==null||this.m_Director==null||!this.m_Director.Started||this.m_Director.State==null){return;}
            RadialCamera source=this.m_Rig.ActiveSource;
            if(source==null&&this.m_Director.RenderCamera!=null){source=this.m_Director.RenderCamera.GetComponent<RadialCamera>();}
            if(source==null){return;}
            RadialSettings settings=RadialSettings.FromDriver(source);
            CosmicShotState state=this.m_Director.State;
            // 注視点 = 主カメラの位置 + 前方 × 注視点までの距離。C からの差（Logical）を圧縮後の位置 T へ写します。
            CosmicVector toAim=CosmicVector.Rotate(state.CameraRotation,new CosmicVector(0,0,state.Distance));
            if(!settings.TryMap(CosmicMath.Vector(toAim),out Unity.Mathematics.float3 mapped)){return;}
            var target=new Vector3(mapped.x,mapped.y,mapped.z);
            this.m_Target=target;
            this.SubjectFloatDistance=target.magnitude;
            Vector3 origin=this.m_Rig.transform.position;
            if(this.m_FollowTarget!=null){this.m_FollowTarget.SetPositionAndRotation(origin,Quaternion.identity);}
            if(this.m_LookTarget!=null){this.m_LookTarget.SetPositionAndRotation(origin+target,Quaternion.identity);}
            this.Height=this.m_HeightOverride>0?this.m_HeightOverride:OverviewHeight(-target,this.m_ElevationDegrees);
            if(this.m_Follow!=null){this.m_Follow.FollowOffset=new Vector3(0,this.Height,0);}
            if(this.m_OverviewCamera!=null){
                // 圧縮した世界の内容は C から ContentReach の球の中にあり、俯瞰カメラは C から Height の点にあります。
                float reach=ContentReach(settings,this.m_Director.Layout,state);
                LensSettings lens=this.m_OverviewCamera.Lens;
                lens.FarClipPlane=Mathf.Max((this.Height+reach)*1.3f,10f);
                lens.NearClipPlane=Mathf.Max(lens.FarClipPlane*1e-4f,0.01f);
                this.m_OverviewCamera.Lens=lens;
            }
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
            bool visible=this.OverviewVisible&&this.m_Rig!=null&&this.m_Rig.isActiveAndEnabled;
            Camera main=this.m_Director!=null?this.m_Director.RenderCamera:null;
            if(main!=null){
                Rect rect=MainRect(visible);
                if(main.rect!=rect){main.rect=rect;}
            }
            if(!visible||this.m_Director.State==null){return;}
            if(this.m_Cameras.Length==0){this.m_Cameras=this.m_Rig.GetComponentsInChildren<Camera>(true);}
            Vector3 origin=this.m_Rig.transform.position;
            Quaternion rotation=this.m_Director.State.CameraRotation;
            if(this.m_Model==null){this.m_Model=BuildModel();}
            float modelLength=ModelLength(this.SubjectFloatDistance);
            Matrix4x4 matrix=Matrix4x4.TRS(origin,rotation,Vector3.one*modelLength);
            // 視錐台は主カメラの今の値で作ります（Radial は描く範囲に合わせて far を毎フレーム変えるため、変わったときだけ作り直す）。
            Vector2 clip=this.m_RenderClip.z>0?new Vector2(this.m_RenderClip.x,this.m_RenderClip.y):main!=null?new Vector2(main.nearClipPlane,main.farClipPlane):Vector2.zero;
            var shape=main!=null?new Vector4(clip.x,clip.y,main.fieldOfView,main.aspect):Vector4.zero;
            bool frustum=shape.x>0&&shape.y>shape.x&&shape.z>0&&shape.w>0;
            if(frustum&&(this.m_Frustum==null||shape!=this.m_FrustumShape)){
                if(this.m_Frustum==null){this.m_Frustum=new Mesh{name="CosmicObserverCameraFrustum"};}
                BuildFrustum(this.m_Frustum,shape.x,shape.y,shape.z,shape.w);this.m_FrustumShape=shape;
            }
            Matrix4x4 frustumMatrix=Matrix4x4.TRS(origin,rotation,Vector3.one);
            if(this.m_ModelMaterial!=null){this.m_ModelMaterial.SetColor(ColorId,this.m_ModelColor);}
            foreach(Camera camera in this.m_Cameras){
                if(camera==null||!camera.isActiveAndEnabled){continue;}
                if(camera.rect!=OverviewRect){camera.rect=OverviewRect;}
                if(this.m_ModelMaterial!=null){
                    var parameters=new RenderParams(this.m_ModelMaterial){camera=camera,worldBounds=new Bounds(origin,Vector3.one*(modelLength*4f))};
                    Graphics.RenderMesh(parameters,this.m_Model,0,matrix);
                    if(frustum){
                        var frustumParameters=new RenderParams(this.m_ModelMaterial){camera=camera,worldBounds=new Bounds(origin,Vector3.one*(shape.y*4f))};
                        Graphics.RenderMesh(frustumParameters,this.m_Frustum,0,frustumMatrix);
                    }
                }
                if(this.HasView){continue;}
                Vector3 screen=camera.WorldToScreenPoint(origin);
                Vector3 target=camera.WorldToScreenPoint(origin+this.m_Target);
                this.ModelScreenPosition=new Vector2(screen.x,screen.y);
                this.TargetScreenPosition=new Vector2(target.x,target.y);
                this.HasView=screen.z>0&&target.z>0;
                // 定規の目盛り: C から注視点へ向かう線分の上の 0、間隔、2×間隔 … の点を投影します。
                float length=this.m_Target.magnitude;
                float step=RulerStep(length);
                int count=Mathf.Min(Mathf.FloorToInt(length/step)+1,MaximumRulerTicks);
                for(int i=0;i<count;i++){
                    Vector3 tick=camera.WorldToScreenPoint(origin+this.m_Target*(i*step/Mathf.Max(length,1e-3f)));
                    this.m_RulerTicks[i]=new Vector2(tick.x,tick.y);
                }
                this.RulerStepMeters=step;this.RulerTickCount=count;
            }
        }

        /// <summary>
        /// 映画のカメラの線画（長さ 1、+Z が前）。箱の本体、上の2つのリール、前のレンズの筒（四角錐台）。
        /// 視野は別の視錐台（<see cref="BuildFrustum"/>）で、主カメラの実際の near・far で描きます。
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
            var mesh=new Mesh{name="CosmicObserverCameraModel"};
            mesh.SetVertices(points);mesh.SetColors(colors);
            var indices=new int[points.Count];for(int i=0;i<indices.Length;i++){indices[i]=i;}
            mesh.SetIndices(indices,MeshTopology.Lines,0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 主カメラの視錐台の線画（カメラの位置が原点、+Z が前、単位は Unity の m）を <paramref name="mesh"/> へ書きます。
        /// near の面と far の面の四角形、その4つの角を結ぶ辺、原点から near の面の角への線。縦の画角 <paramref name="verticalFovDegrees"/>、
        /// 横は縦横比 <paramref name="aspect"/>（Camera.fieldOfView・Camera.aspect と同じ定義）。頂点色の a は薄い線の濃さです。
        /// </summary>
        public static void BuildFrustum(Mesh mesh,float near,float far,float verticalFovDegrees,float aspect){
            float tanHalf=Mathf.Tan(verticalFovDegrees*0.5f*Mathf.Deg2Rad);
            Vector3 Corner(float z,int c)=>new Vector3((c==1||c==2?1f:-1f)*tanHalf*aspect*z,(c>=2?1f:-1f)*tanHalf*z,z);
            var points=new System.Collections.Generic.List<Vector3>(32);
            var colors=new System.Collections.Generic.List<Color>(32);
            void Line(Vector3 a,Vector3 b,float alpha){points.Add(a);points.Add(b);colors.Add(new Color(1,1,1,alpha));colors.Add(new Color(1,1,1,alpha));}
            for(int c=0;c<4;c++){
                int d=(c+1)%4;
                Line(Corner(near,c),Corner(near,d),0.45f);
                Line(Corner(far,c),Corner(far,d),0.45f);
                Line(Corner(near,c),Corner(far,c),0.3f);
                Line(Vector3.zero,Corner(near,c),0.3f);
            }
            mesh.Clear();
            mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(points);mesh.SetColors(colors);
            var indices=new int[points.Count];for(int i=0;i<indices.Length;i++){indices[i]=i;}
            mesh.SetIndices(indices,MeshTopology.Lines,0);
            mesh.RecalculateBounds();
        }
    }
}
