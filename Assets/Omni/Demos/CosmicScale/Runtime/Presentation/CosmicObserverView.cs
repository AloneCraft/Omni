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
    /// ・俯瞰（2026-10-05 のユーザーの指示）: 主カメラ（C）から主カメラ自身の上の向き（ローカルの Y）だけ離れた点に置き、主カメラの下の向きから
    ///   前へ <see cref="OverviewTiltDegrees"/>（視野で決まる）傾けた向きで見下ろします（周回しない。画面の上が主カメラの前、右が主カメラの右。<see cref="OverviewRotation"/>）。
    ///   俯瞰カメラが主カメラの上の軸の上にあるので、主カメラの視錐台の左右の面（どちらもこの軸を含む）は真横から見え、上下の辺が重なって 2 本の線になります
    ///   （世界の真上に置くと、主カメラの縦の傾きのぶんだけ上下の辺が分かれ、4 本に見えていた）。傾けているので C は画面の下から
    ///   <see cref="OverviewCameraFraction"/> の高さに写り、高さ（<see cref="OverviewHeight"/>）は注視点の圧縮後の位置 T が下から <see cref="OverviewTargetFraction"/> に
    ///   来る値にして、C から T までを画面の縦いっぱいに広げます。視野は縦 20°（既定 <see cref="DefaultFieldOfView"/>。HUD のスライダーで 1〜90° に変えられる。Edit Mode でも Game View で操作できる、<see cref="FieldOfView"/>）で、
    ///   主役を水平から約 74° の深い角度で見下ろします（圧縮で主カメラの方へ潰れた天体の上側・極が見える）。
    ///   Follow = C（Rig の原点）、位置は CinemachineFollow の FollowOffset（World Space）、向きは Follow の目標の回転（CinemachineRotateWithFollowTarget）。
    ///   <see cref="m_HeightOverride"/> で高さを手で決めることもできます。
    ///   注視点は主カメラの注視点（主役の中心と次の天体の間を連続に動き、各段の主役の位置ではちょうど主役の中心）です。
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
    /// Edit Mode（Play していないとき）も動きます（2026-10-06 のユーザーの指示。Rig は RunInEditMode をオンにして Edit Mode でも登録する）。
    /// </summary>
    [ExecuteAlways]
    [DefaultExecutionOrder(50)]
    public sealed class CosmicObserverView:MonoBehaviour{
        /// <summary>カメラの模型の長さ（圧縮した世界の m）の上限。</summary>
        public const float ModelLengthMeters=200f;
        /// <summary>注視点までの Unity 距離に対する、模型の長さの上限の比。</summary>
        public const float ModelLengthPerDistance=0.25f;

        /// <summary>
        /// カメラの模型の長さ（m）: <see cref="ModelLengthMeters"/> と、注視点までの Unity 距離 × <see cref="ModelLengthPerDistance"/> の小さい方。
        /// 冒頭のサッカーボール（主役まで 0.26 m）では、200 m の模型が絵を覆うため距離に合わせて縮めます。
        /// </summary>
        public static float ModelLength(float subjectDistance)=>Mathf.Min(ModelLengthMeters,Mathf.Max(subjectDistance,0f)*ModelLengthPerDistance);
        /// <summary>定規の目盛りの数の上限（0 m を含む）。</summary>
        public const int MaximumRulerTicks=12;
        /// <summary>C（主カメラ）を写す、俯瞰の画面の下からの高さ（画面の高さに対する比）。</summary>
        public const float OverviewCameraFraction=0.1f;
        /// <summary>
        /// 俯瞰カメラの縦の視野の既定値（度）。C を画面の下から <see cref="OverviewCameraFraction"/>、注視点を <see cref="OverviewTargetFraction"/> に置く並びでは、
        /// 主役を見下ろす角度は視野だけで決まります（90° では水平から約 13° の浅い角度で、圧縮で主カメラの方へ潰れた天体の面しか見えず、
        /// 極が見えなかった）。20° で水平から約 74° になります（2026-10-05 のユーザーの判断。40°・30°・20°・15°・1° を撮り比べて 20° にし、
        /// Play 中に HUD で変えられるようにした。以前は 90°、その前は 55°）。
        /// </summary>
        public const float DefaultFieldOfView=20f;
        /// <summary>HUD のスライダーで選べる視野の範囲（度）。1° はほぼ平行投影（Radial は平行投影では恒等になるので 0 にはしない）。</summary>
        public const float MinimumFieldOfView=1f,MaximumFieldOfView=90f;
        /// <summary>視錐台の内部のプリセットの既定の視野（度）。内側から 6 つの面を見渡すので広くします。</summary>
        public const float InsideDefaultFieldOfView=60f;

        /// <summary>
        /// 俯瞰カメラの視点（プリセット。自由に動かすのは難しいので固定の視点から選ぶ、2026-10-06 のユーザーの指示）。主カメラ C を原点、+Z を前として、
        /// Above（真上）= 主カメラの上から見下ろす基準の視点 (0, +Y, 0)、LeftNear（左の袖）= (−X, 0, 0)、LeftFar（左の果て）= (−X, 0, Z)、
        /// RightNear（右の袖）= (+X, 0, 0)、RightFar（右の果て）= (+X, 0, Z)（Z は視錐台の奥行き = 写した far。横の視点は境界の位置から、軸に直角に水平に見る。
        /// 天体の大きさが左右で違うので左右の両方）、Inside（内部）= 視錐台の内側から前方を見渡す。
        /// </summary>
        public enum OverviewPreset{Above,LeftNear,LeftFar,RightNear,RightFar,Inside}

        /// <summary>視点の自動の切り替え（Off = 手動、Sequential = 順番、Random = ランダム）。</summary>
        public enum OverviewCycle{Off,Sequential,Random}
        /// <summary>自動の切り替えの間隔（秒、移動の時間を含む）と、視点を移る時間（秒）。</summary>
        public const float CycleSeconds=8f,TransitionSeconds=1.5f;
        /// <summary>横の視点で視錐台を収める画面の横の範囲（左端 0、右端 1）。右の約 3 割は視点のボタンと画角のスライダー。</summary>
        public const float SideViewScreenMin=0.04f,SideViewScreenMax=0.66f;
        /// <summary>
        /// 俯瞰カメラを主カメラの下の向きから前へ傾ける角度（度）。真下の C が画面の下から <see cref="OverviewCameraFraction"/> に写る角度
        /// atan((1 − 2 × 0.1) × tan(視野 ÷ 2))。tanHalfFov は縦の視野の半分の tan。
        /// </summary>
        public static float OverviewTiltDegrees(float tanHalfFov)=>Mathf.Atan((1f-2f*OverviewCameraFraction)*tanHalfFov)*Mathf.Rad2Deg;
        /// <summary>注視点 T を置く、俯瞰の画面の下からの高さ（画面の高さに対する比。上の残りは定規の文字の余白）。</summary>
        public const float OverviewTargetFraction=0.9f;
        /// <summary>
        /// 主役の天体の圧縮後の縁（<see cref="SubjectEdgeDirections"/>）を入れる、俯瞰の画面の下からの高さの上限（画面の高さに対する比）。
        /// 注視点を上寄りに置くと、主役の奥の半分が画面の上で切れていたため（2026-10-05 のユーザーの指示）、縁も画面に入れます。
        /// </summary>
        public const float OverviewSubjectEdgeFraction=0.97f;
        /// <summary>
        /// 俯瞰に入れる主役の縁の向き（主カメラの右・上・前の軸での単位ベクトル）。前の半球と横の一周の 17 方向です。
        /// 俯瞰は主カメラの上から見下ろすので、主役の上の縁は奥の縁より画面の上に写ります。奥と左右だけを入れていたときは、
        /// 砂粒の段で主役の上が俯瞰の画面の上で切れていました。手前の半球は主カメラに近く画面の下に写るので入れません。
        /// </summary>
        public static readonly Vector3[] SubjectEdgeDirections=BuildSubjectEdgeDirections();

        private static Vector3[] BuildSubjectEdgeDirections(){
            var directions=new System.Collections.Generic.List<Vector3>();
            for(int z=0;z<=1;z++){
                for(int y=-1;y<=1;y++){
                    for(int x=-1;x<=1;x++){
                        if(x==0&&y==0&&z==0){continue;}
                        directions.Add(new Vector3(x,y,z).normalized);
                    }
                }
            }
            return directions.ToArray();
        }

        /// <summary>T を横には、俯瞰の画面の中央から左右の端までのこの割合の内側に入れます。</summary>
        public const float OverviewFitFraction=0.9f;
        /// <summary>俯瞰を表示中の主カメラ（上半分）、俯瞰（下半分）、隠したときの主カメラ（全体）の rect。</summary>
        public static readonly Rect MainSplitRect=new Rect(0,0.5f,1,0.5f),OverviewRect=new Rect(0,0,1,0.5f),FullRect=new Rect(0,0,1,1);
        private static readonly int ColorId=Shader.PropertyToID("_Color");

        [SerializeField]private CosmicScaleDirector m_Director;
        [SerializeField]private RadialObserverRig m_Rig;
        [SerializeField]private Material m_ModelMaterial;
        [SerializeField]private Color m_ModelColor=new Color(0.62f,0.92f,1f,1f);
        [Header("Overview camera (Cinemachine)")]
        [Tooltip("俯瞰の CinemachineCamera（Rig の周回枠と同じ出力チャンネル、高い優先度）。Follow = Follow Target（位置と向き）。")]
        [SerializeField]private CinemachineCamera m_OverviewCamera;
        [Tooltip("俯瞰の位置: Follow の目標から World Space の FollowOffset (0, 高さ, 0) の点。")]
        [SerializeField]private CinemachineFollow m_Follow;
        [Tooltip("主カメラの位置（Rig の原点）に置き、俯瞰カメラの向き（主カメラの下の向きから前へ傾けた向き）を持つ目標。")]
        [SerializeField]private Transform m_FollowTarget;
        [Tooltip("0 より大きければ、自動の代わりにこの高さ（圧縮した世界の m、主カメラの上の向き）に置きます。")]
        [SerializeField,Min(0f)]private float m_HeightOverride;

        private Mesh m_Model,m_Frustum;
        private Vector4 m_FrustumShape;
        // 主カメラが描画している間の near・far（x、y。z > 0 なら読めた）。
        private Vector3 m_RenderClip;
        private Vector3 m_Target;
        private readonly Vector2[] m_RulerTicks=new Vector2[MaximumRulerTicks];
        private Camera[] m_Cameras=Array.Empty<Camera>();
        private readonly float[] m_PresetFieldOfView={DefaultFieldOfView,DefaultFieldOfView,DefaultFieldOfView,DefaultFieldOfView,DefaultFieldOfView,InsideDefaultFieldOfView};
        private OverviewPreset m_Preset;
        private OverviewCycle m_Cycle;
        private double m_NextSwitch;
        private readonly System.Random m_Random=new System.Random(20261006);
        // 視点を移る途中: 移り始めた時刻と、移り始めの姿勢（主カメラの座標系）・視野。今の姿勢は毎フレーム覚える。
        private bool m_HasShownPose,m_Transitioning;
        private double m_TransitionStart;
        private Vector3 m_FromPosition,m_ShownPosition;
        private Quaternion m_FromRotation=Quaternion.identity,m_ShownRotation=Quaternion.identity;
        private float m_FromFieldOfView,m_ShownFieldOfView=DefaultFieldOfView;
        private Mesh m_FrustumFaces;
        private Material m_FaceMaterial;

        /// <summary>俯瞰カメラの視点（HUD のボタンが変える）。視野はプリセットごとに覚えます。</summary>
        public OverviewPreset Preset{
            get=>this.m_Preset;
            set{
                OverviewPreset preset=Enum.IsDefined(typeof(OverviewPreset),value)?value:OverviewPreset.Above;
                if(preset==this.m_Preset){return;}
                // 今見えている姿勢から、新しい視点へ滑らかに移ります（瞬時に切り替えると、どこを見ているのか分からなくなる）。
                if(this.m_HasShownPose){
                    this.m_FromPosition=this.m_ShownPosition;this.m_FromRotation=this.m_ShownRotation;this.m_FromFieldOfView=this.m_ShownFieldOfView;
                    this.m_TransitionStart=Now;this.m_Transitioning=true;
                }
                this.m_Preset=preset;
            }
        }

        /// <summary>視点の自動の切り替え。入れると、すぐに次の視点へ移り始めます。</summary>
        public OverviewCycle Cycle{
            get=>this.m_Cycle;
            set{
                OverviewCycle cycle=Enum.IsDefined(typeof(OverviewCycle),value)?value:OverviewCycle.Off;
                if(cycle==this.m_Cycle){return;}
                this.m_Cycle=cycle;
                this.m_NextSwitch=Now;
            }
        }

        /// <summary>視点を移っている途中か（Edit Mode で描き直しを続けるため）。</summary>
        public bool IsMoving=>this.m_Transitioning||this.m_Cycle!=OverviewCycle.Off;

        private static double Now=>Time.realtimeSinceStartupAsDouble;

        /// <summary>
        /// 自動の切り替えで次に選ぶ視点。順番は列挙の順に一周し、ランダムは今と同じ視点を選ばない（draw は 0 以上の乱数）。
        /// </summary>
        public static OverviewPreset NextPreset(OverviewPreset current,bool random,int draw){
            int count=Enum.GetValues(typeof(OverviewPreset)).Length;
            if(!random){return (OverviewPreset)(((int)current+1)%count);}
            int pick=Math.Abs(draw)%(count-1);
            if(pick>=(int)current){pick++;}
            return (OverviewPreset)pick;
        }

        /// <summary>移る途中の重み（0 = 移り始め、1 = 着いた）。経過 ÷ 移る時間を、始めと終わりがなめらかな SmoothStep に通します。</summary>
        public static float TransitionWeight(double elapsed)=>Mathf.SmoothStep(0f,1f,Mathf.Clamp01((float)(elapsed/TransitionSeconds)));

        /// <summary>主カメラから注視点への距離の定規（C から T の線分）が意味を持つ視点か（真上からの視点だけ）。</summary>
        public bool ShowsRuler=>this.m_Preset==OverviewPreset.Above&&!this.m_Transitioning;

        /// <summary>俯瞰の縦の視野（度、<see cref="MinimumFieldOfView"/>〜<see cref="MaximumFieldOfView"/>）。HUD のスライダーが変えます。</summary>
        public float FieldOfView{
            get=>this.m_PresetFieldOfView[(int)this.m_Preset];
            set=>this.m_PresetFieldOfView[(int)this.m_Preset]=Mathf.Clamp(float.IsFinite(value)?value:DefaultFieldOfView,MinimumFieldOfView,MaximumFieldOfView);
        }

        /// <summary>
        /// 上以外のプリセットの、主カメラの座標系（C が原点、+Z が前、+X が右、+Y が上、圧縮した世界の m）での俯瞰カメラの位置と向き。
        /// length は視錐台の奥行き（写した far、無ければ注視点までの距離）、mainFov・mainAspect は主カメラの縦の画角と縦横比、
        /// tanHalfFov・aspect は俯瞰の縦の画角の tan(半角)と縦横比。
        /// 横の視点: 境界の位置の横から（Right は +X 側から −X を見る。画面の右が主カメラの前）。袖（Near）は主カメラの真横 z = 0、果て（Far）は
        /// far の面の真横 z = length。距離は、視錐台の奥行き全体と上下の広がりが画面に入り、側面の翼（far の幅 × 1.15）より外に出る距離。
        /// Inside: 視錐台の内側（near の面のすぐ先、軸のわずかに上）から、前方をやや下向きに見る。主カメラの後ろ（C の手前）は視錐台の外なので、
        /// 周りの面を内側から見るには near の面より先に置く必要がある。
        /// </summary>
        public static void PresetPose(OverviewPreset preset,float length,float mainFov,float mainAspect,float tanHalfFov,float aspect,out Vector3 position,out Quaternion rotation){
            length=Mathf.Max(length,1f);
            float tanV=Mathf.Tan(mainFov*0.5f*Mathf.Deg2Rad);
            switch(preset){
                case OverviewPreset.LeftNear:
                case OverviewPreset.LeftFar:
                case OverviewPreset.RightNear:
                case OverviewPreset.RightFar:{
                    float side=preset==OverviewPreset.RightNear||preset==OverviewPreset.RightFar?1f:-1f;
                    bool far=preset==OverviewPreset.LeftFar||preset==OverviewPreset.RightFar;
                    // 境界の位置からは、奥行きの全体（長さ length）が画面の片側に寄るので、半分の幅は奥行きの全体で取ります。
                    float halfHeight=length*tanV*1.1f,halfWidth=length*1.1f;
                    float fit=Mathf.Max(halfWidth/(tanHalfFov*aspect),halfHeight/tanHalfFov);
                    float wing=length*tanV*mainAspect*1.15f;
                    float distance=Mathf.Max(fit,wing);
                    // 右上のボタンと画角のスライダーに重ならないよう、視錐台（z = 0〜length）を画面の横 SideViewScreenMin〜SideViewScreenMax に収める
                    // 範囲で、袖・果ての位置に最も近い奥行きへカメラをずらします（2026-10-06 のユーザーの指示「右の UI にかぶる。カメラを動かして対処」）。
                    // 左の視点は主カメラの前（+Z）が画面の左、右の視点は画面の右に写るので、ずらす向きが左右で逆になります。
                    float halfScreen=2f*distance*tanHalfFov*aspect; // 画面の横幅（距離 distance での m）
                    float low,high;
                    if(side<0f){low=length-(0.5f-SideViewScreenMin)*halfScreen;high=(SideViewScreenMax-0.5f)*halfScreen;}
                    else{low=length-(SideViewScreenMax-0.5f)*halfScreen;high=(0.5f-SideViewScreenMin)*halfScreen;}
                    float z=far?length:0f;
                    z=low<=high?Mathf.Clamp(z,low,high):0.5f*(low+high);
                    position=new Vector3(side*distance,0f,z);
                    rotation=Quaternion.LookRotation(new Vector3(-side,0f,0f),Vector3.up);
                    break;
                }
                case OverviewPreset.Inside:
                    position=new Vector3(0f,length*0.02f,length*0.1f);
                    rotation=Quaternion.LookRotation(new Vector3(0f,-0.08f,1f),Vector3.up);
                    break;
                default:
                    position=Vector3.zero;rotation=Quaternion.identity;
                    break;
            }
        }

        public void Configure(CosmicScaleDirector director,RadialObserverRig rig,Material modelMaterial,
            CinemachineCamera overviewCamera,CinemachineFollow follow,Transform followTarget){
            this.m_Director=director;this.m_Rig=rig;this.m_ModelMaterial=modelMaterial;
            this.m_OverviewCamera=overviewCamera;this.m_Follow=follow;this.m_FollowTarget=followTarget;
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
        /// <summary>主カメラの far の面の中心（視錐台の +Z へ描画中の far だけ進んだ点）を俯瞰へ写した画面の位置と、その描画空間の距離（m）。
        /// HUD が far の面の印を出します（2026-10-06 のユーザーの選択「俯瞰の映し方のまま、far の位置の印と距離を出す」）。</summary>
        public bool HasFar{get;private set;}
        private float m_MappedFar;
        public Vector2 FarScreenPosition{get;private set;}
        public float FarRenderDistance{get;private set;}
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
        /// 俯瞰カメラの向き。mainRotation は主カメラの向き、tanHalfFov は俯瞰の縦の視野の半分の tan。主カメラの下の向きから前へ
        /// <see cref="OverviewTiltDegrees"/> 傾け、画面の上を主カメラの前の側にします。
        /// </summary>
        public static Quaternion OverviewRotation(Quaternion mainRotation,float tanHalfFov){
            float tilt=OverviewTiltDegrees(tanHalfFov)*Mathf.Deg2Rad;
            var forward=new Vector3(0,-Mathf.Cos(tilt),Mathf.Sin(tilt));
            var up=new Vector3(0,Mathf.Sin(tilt),Mathf.Cos(tilt));
            return mainRotation*Quaternion.LookRotation(forward,up);
        }

        /// <summary>
        /// 俯瞰の画面での位置（左下が (0, 0)、右上が (1, 1)）。point = 点 − C、camera = 俯瞰カメラ − C、rotation は俯瞰カメラの向き、
        /// tanHalfFov と aspect は俯瞰の画面の縦の画角の tan(半角) と縦横比。z はカメラの前への奥行き（負なら後ろ）。
        /// </summary>
        public static Vector3 OverviewScreen(Vector3 point,Vector3 camera,Quaternion rotation,float tanHalfFov,float aspect){
            Vector3 local=Quaternion.Inverse(rotation)*(point-camera);
            if(local.z<=1e-6f){return new Vector3(0.5f,0.5f,local.z);}
            return new Vector3(0.5f+0.5f*local.x/(local.z*tanHalfFov*aspect),0.5f+0.5f*local.y/(local.z*tanHalfFov),local.z);
        }

        /// <summary>
        /// 俯瞰カメラの C からの高さ（m、主カメラの上の向き）。target = T − C。前にある T が画面の下から <see cref="OverviewTargetFraction"/> に来る高さを
        /// 解析的に求め（T の向きが主カメラの下の向きから 傾き + atan((2 × 割合 − 1) × tan) の角度になる高さ）、T が横へはみ出すとき・前にないときは、
        /// 画面に収まる（縦 0〜割合、横は左右の <see cref="OverviewFitFraction"/> の内側）まで高くします。
        /// </summary>
        public static float OverviewHeight(Vector3 target,Quaternion mainRotation,float tanHalfFov,float aspect)=>
            OverviewHeight(target,mainRotation,tanHalfFov,aspect,OverviewTargetFraction);

        /// <summary>
        /// <see cref="OverviewHeight(Vector3,Quaternion,float,float)"/> の、前にある点を下から <paramref name="fraction"/> に置く版です
        /// （高いほど点は画面の下へ寄るので、複数の点に対する高さの最大値で、すべての点がそれぞれの割合より下に入る）。
        /// </summary>
        public static float OverviewHeight(Vector3 target,Quaternion mainRotation,float tanHalfFov,float aspect,float fraction){
            Quaternion rotation=OverviewRotation(mainRotation,tanHalfFov);
            Vector3 up=mainRotation*Vector3.up,forward=mainRotation*Vector3.forward;
            float elevation=Vector3.Dot(target,up),ahead=Vector3.Dot(target,forward);
            float angle=OverviewTiltDegrees(tanHalfFov)*Mathf.Deg2Rad+Mathf.Atan((2f*fraction-1f)*tanHalfFov);
            float scale=Mathf.Max(target.magnitude,1e-3f);
            // 探し始める高さ: 前にある点は、下から fraction の高さに写る高さ（縦で決まる最小の高さ）。後ろと真横の点は下限から。
            // 下限（点の高さのすぐ上、距離の 5%）は前後で共通なので、点が主カメラの真横を前から後ろへ回るとき（ahead → 0）も高さは連続です
            // （以前は後ろの点を「点の高さ + 距離」から始めて、収まればそのまま返していたので、SloanWall の中心が後ろへ回る所で高さが 2.2 倍に跳んだ）。
            float floor=Mathf.Max(elevation+scale*1e-3f,scale*0.05f);
            float height=ahead>0?Mathf.Max(elevation+ahead/Mathf.Tan(angle),floor):floor;
            bool Fits(float h){
                Vector3 p=OverviewScreen(target,up*h,rotation,tanHalfFov,aspect);
                return p.z>0&&p.y>=-1e-4f&&p.y<=fraction+1e-4f&&Mathf.Abs(p.x-0.5f)<=0.5f*OverviewFitFraction+1e-4f;
            }
            if(Fits(height)){return height;}
            // 収まる最小の高さを二分法で求めます（1.25 倍刻みの高さのままだと、収まる高さが段々に跳んで俯瞰がワープして見える）。
            float low=height,high=height;
            for(int i=0;i<64&&!Fits(high);i++){low=high;high*=1.25f;}
            for(int i=0;i<24;i++){
                float middle=0.5f*(low+high);
                if(Fits(middle)){high=middle;}else{low=middle;}
            }
            return high;
        }

        /// <summary>
        /// 俯瞰の高さ: 注視点 T を下から <see cref="OverviewTargetFraction"/> に置く高さ（<see cref="OverviewHeight(Vector3,Quaternion,float,float)"/>）を、
        /// 再生位置 u の前後の天体の縁（<see cref="SubjectEdgeHeight"/>）が入る高さへ、重みの割合だけ（比で: 高さ × (縁の高さ ÷ 高さ)^重み）上げます。
        /// 次の天体が主役より桁で大きいとき（サッカーボールの次の月は縁の高さが約 50 倍）、差で混ぜると重みが上がり始めた所で高さが急に何割も変わるため、比で混ぜます。
        /// 天体 k の重みは |u − k| ≤ 0.5 で 1（主役の縁はすべて入る）、|u − k| = 1 で 0 へ連続に下がり、見えていない天体（Fade）は軽くなります。
        /// 縁を入れるのは比較の並びの天体（<see cref="CosmicPhase.Row"/>）だけです。入れ子の構造（グレートウォールや観測可能な宇宙）はカメラを包むほど大きく、
        /// カメラが外へ出る所で見え方が u の 0.005 で 0.01 から 0.23 へ上がるほど急に現れるので、縁の高さを重みで入れると高さが跳びました。
        /// 主役（u の四捨五入）の縁だけを入れていたときは、主役が隣の天体へ移るたびに高さが跳び、俯瞰がワープして見えました（2026-10-05）。
        /// </summary>
        public static float OverviewHeightFor(RadialSettings settings,CosmicLayout layout,CosmicShotState state,Vector3 target,float tanHalfFov,float aspect){
            float baseHeight=OverviewHeight(target,state.CameraRotation,tanHalfFov,aspect),height=baseHeight;
            if(layout==null){return height;}
            int lower=Mathf.Clamp((int)Math.Floor(state.U),0,CosmicCatalog.Count-1),upper=Math.Min(lower+1,CosmicCatalog.Count-1);
            for(int k=lower;k<=upper;k++){
                if(!CosmicCatalog.All[k].IsRowLike){continue;}
                float weight=Mathf.Clamp01(2f-2f*Mathf.Abs((float)(state.U-k)))*Mathf.Clamp01(state.Fade[k]);
                // 中空の物（鉄原子）は、カメラがその中から外へ出るにつれて縁の重みを連続に上げます（中心までの距離 ÷ 半径が 1.05〜3。カメラが速く後退する区間なので広めに）。
                if(CosmicCatalog.All[k].Hollow){
                    double ratio=CosmicMath.Difference(state.CenterOf(layout,k),state.CameraPosition).Length/Math.Max(layout[k].VisualRadius,1e-300);
                    weight*=(float)CosmicMath.SmoothStep(1.05,3.0,ratio);
                }
                // カメラが天体の表面に着く所（月へのボールの着陸）では縁の高さが縁の点の写り方で跳ぶので、表面までの高さを対数で見て（着陸と引きは対数で動く）、低いほど重みを連続に 0 へ下げます。
                else{
                    double radius=Math.Max(layout[k].VisualRadius,1e-300);
                    double surface=Math.Max(CosmicMath.Difference(state.CenterOf(layout,k),state.CameraPosition).Length-radius,1.0);
                    weight*=(float)CosmicMath.SmoothStep(0.3,0.9,Math.Log(surface)/Math.Max(Math.Log(radius),1.0));
                }
                if(weight<=0f){continue;}
                float edge=SubjectEdgeHeight(settings,layout,state,k,tanHalfFov,aspect);
                if(edge>baseHeight){height=Mathf.Max(height,baseHeight*Mathf.Pow(edge/baseHeight,weight));}
            }
            return height;
        }

        /// <summary>
        /// 天体 k の圧縮後の縁（論理の中心から見た目の半径だけ <see cref="SubjectEdgeDirections"/> の向きへ離れた点を写した位置）を、
        /// すべて俯瞰の画面の下から <see cref="OverviewSubjectEdgeFraction"/> までに入れる高さ（カメラが天体の中にいるときは 0）。
        /// </summary>
        public static float SubjectEdgeHeight(RadialSettings settings,CosmicLayout layout,CosmicShotState state,int k,float tanHalfFov,float aspect){
            Quaternion mainRotation=state.CameraRotation;
            CosmicVector toSubject=CosmicMath.Difference(state.CenterOf(layout,k),state.CameraPosition);
            double distance=toSubject.Length,radius=layout[k].VisualRadius;
            float height=0f;
            if(!(distance>radius&&radius>0)){return height;}
            foreach(Vector3 direction in SubjectEdgeDirections){
                CosmicVector edge=toSubject+CosmicVector.Rotate(mainRotation,new CosmicVector(direction.x*radius,direction.y*radius,direction.z*radius));
                if(settings.TryMap(CosmicMath.Vector(edge),out Unity.Mathematics.float3 mappedEdge)){
                    height=Mathf.Max(height,OverviewHeight(new Vector3(mappedEdge.x,mappedEdge.y,mappedEdge.z),mainRotation,tanHalfFov,aspect,OverviewSubjectEdgeFraction));
                }
            }
            return height;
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
            DestroyMesh(this.m_Model);
            DestroyMesh(this.m_Frustum);
            DestroyMesh(this.m_FrustumFaces);
            if(this.m_FaceMaterial!=null){if(Application.isPlaying){Destroy(this.m_FaceMaterial);}else{DestroyImmediate(this.m_FaceMaterial);}}
        }

        private static void DestroyMesh(Mesh mesh){
            if(mesh==null){return;}
            if(Application.isPlaying){Destroy(mesh);}else{DestroyImmediate(mesh);}
        }

        private void Update(){this.Refresh();}

        /// <summary>俯瞰カメラの目標・高さ・視野を、director の今の状態から書きます（毎フレームと、Edit Mode の保存の前）。</summary>
        public void Refresh(){
            if(this.m_Rig==null||this.m_Director==null||!this.m_Director.Started||this.m_Director.State==null){return;}
            RadialCamera source=this.m_Rig.ActiveSource;
            if(source==null&&this.m_Director.RenderCamera!=null){source=this.m_Director.RenderCamera.GetComponent<RadialCamera>();}
            if(source==null){return;}
            RadialSettings settings=RadialSettings.FromDriver(source);
            CosmicShotState state=this.m_Director.State;
            // 主カメラの論理 far（観測可能な宇宙の奥側の縁、CosmicShot.LogicalFarAt）を写した描画空間の距離。視錐台の far の面と HUD の印に使います
            // （Unity のカメラの far は Scene の 1,000 m のままで、Radial は写した far が収まる限りそれを変えない。実際に描く範囲は論理 far で決まる）。
            this.m_MappedFar=settings.TryMapDistance(CosmicMath.Number(state.LogicalFar),out float mappedFar)?mappedFar:0f;
            // 注視点 = 主カメラの位置 + 前方 × 注視点までの距離。C からの差（Logical）を圧縮後の位置 T へ写します。
            CosmicVector toAim=CosmicVector.Rotate(state.CameraRotation,new CosmicVector(0,0,state.Distance));
            if(!settings.TryMap(CosmicMath.Vector(toAim),out Unity.Mathematics.float3 mapped)){return;}
            var target=new Vector3(mapped.x,mapped.y,mapped.z);
            this.m_Target=target;
            this.SubjectFloatDistance=target.magnitude;
            Vector3 origin=this.m_Rig.transform.position;
            Quaternion mainRotation=state.CameraRotation;
            float tanHalfFov=Mathf.Tan(this.FieldOfView*0.5f*Mathf.Deg2Rad);
            float aspect=Screen.height>0?Screen.width*OverviewRect.width/(Screen.height*OverviewRect.height):16f/9f*2f;
            // 自動の切り替え: 間隔ごとに次の視点へ（順番・ランダム）。
            if(this.m_Cycle!=OverviewCycle.Off&&Now>=this.m_NextSwitch){
                this.Preset=NextPreset(this.m_Preset,this.m_Cycle==OverviewCycle.Random,this.m_Random.Next());
                this.m_NextSwitch=Now+CycleSeconds;
            }
            // 視点の姿勢（主カメラの座標系）。真上は高さを毎フレーム求め、ほかは視錐台の奥行きから決めます。
            Vector3 localPosition;Quaternion localRotation;
            if(this.m_Preset==OverviewPreset.Above){
                float height=this.m_HeightOverride>0?this.m_HeightOverride:OverviewHeightFor(settings,this.m_Director.Layout,state,target,tanHalfFov,aspect);
                localPosition=new Vector3(0,height,0);
                localRotation=OverviewRotation(Quaternion.identity,tanHalfFov);
            }else{
                Camera mainCamera=this.m_Director.RenderCamera;
                float length=this.m_MappedFar>0?this.m_MappedFar:Mathf.Max(target.magnitude,1f);
                PresetPose(this.m_Preset,length,mainCamera!=null?mainCamera.fieldOfView:50f,mainCamera!=null&&mainCamera.aspect>0?mainCamera.aspect:(float)CosmicShot.MaxMainAspect,
                    tanHalfFov,aspect,out localPosition,out localRotation);
            }
            float fieldOfView=this.FieldOfView;
            // 視点を移る途中は、移り始めの姿勢から補間します（Cinemachine のカメラは目標に追従するので、目標を滑らかに動かす。
            // Cinemachine の Damping は、再生中の主カメラへの普段の追従まで遅らせるので使わない）。
            if(this.m_Transitioning){
                float w=TransitionWeight(Now-this.m_TransitionStart);
                localPosition=Vector3.Lerp(this.m_FromPosition,localPosition,w);
                localRotation=Quaternion.Slerp(this.m_FromRotation,localRotation,w);
                fieldOfView=Mathf.Lerp(this.m_FromFieldOfView,fieldOfView,w);
                if(w>=1f){this.m_Transitioning=false;}
            }
            this.m_ShownPosition=localPosition;this.m_ShownRotation=localRotation;this.m_ShownFieldOfView=fieldOfView;this.m_HasShownPose=true;
            if(this.m_FollowTarget!=null){this.m_FollowTarget.SetPositionAndRotation(origin,mainRotation*localRotation);}
            this.Height=localPosition.magnitude;
            if(this.m_Follow!=null){this.m_Follow.FollowOffset=mainRotation*localPosition;}
            if(this.m_OverviewCamera!=null){
                // 圧縮した世界の内容は C から ContentReach の球の中にあり、俯瞰カメラは C から Height の点にあります。
                float reach=ContentReach(settings,this.m_Director.Layout,state);
                LensSettings lens=this.m_OverviewCamera.Lens;
                lens.FieldOfView=this.m_ShownFieldOfView;
                // 主カメラの視錐台（far の面まで）も切らないよう、far の面の角までの距離（高さ + far × 2.4。分割した主画面の横の半角 59° の
                // 角は far の約 2.2 倍）も含めます。
                float frustumReach=this.m_MappedFar>0?this.Height+this.m_MappedFar*2.4f:0f;
                lens.FarClipPlane=Mathf.Max(Mathf.Max((this.Height+reach)*1.3f,frustumReach),10f);
                lens.NearClipPlane=Mathf.Max(lens.FarClipPlane*1e-4f,0.01f);
                this.m_OverviewCamera.Lens=lens;
            }
        }

        /// <summary>
        /// 主役の次の段までの見えている天体の外縁を、圧縮後の C からの距離へ写した最大値（m）。
        /// 天体の中心までの距離に見た目の半径を足した距離を写します（方向は保たれ、距離だけが対数で縮むため、
        /// その距離の球の中に圧縮後の天体が収まります）。
        /// 再生位置 u に沿って連続に変わるよう、天体 floor(u) + 2 は u の小数部 0〜0.5 で重み 0 から 1 へ、
        /// 見え方（Fade）が 0〜0.1 の天体も重みを連続に上げて入れます（以前は主役の切り替えと Fade の閾値で far が跳んでいた）。
        /// 重みが 1 の天体の最大値から、重みの途中の天体の写した距離へ、比で（最大値 × (距離 ÷ 最大値)^重み）近づけます
        /// （次の次の天体が桁で遠い月のとき、差で混ぜると重みが上がり始めた所で広がりが急に何割も変わるため）。
        /// </summary>
        public static float ContentReach(RadialSettings settings,CosmicLayout layout,CosmicShotState state){
            int lower=Math.Max(0,(int)Math.Floor(state.U));
            int last=Math.Min(lower+2,CosmicCatalog.Count-1);
            float fraction=(float)(state.U-Math.Floor(state.U));
            Span<float> mappedReach=stackalloc float[last+1];
            Span<float> weights=stackalloc float[last+1];
            float full=0;
            for(int i=0;i<=last;i++){
                weights[i]=Mathf.Clamp01(state.Fade[i]/0.1f)*(i==lower+2?Mathf.Clamp01(2f*fraction):1f);
                mappedReach[i]=0;
                if(weights[i]<=0f){continue;}
                double outer=CosmicMath.Difference(state.CenterOf(layout,i),state.CameraPosition).Length+layout[i].VisualRadius;
                if(!settings.TryMapDistance(CosmicMath.Number(outer),out float mapped)){weights[i]=0;continue;}
                mappedReach[i]=mapped;
                if(weights[i]>=1f&&mapped>full){full=mapped;}
            }
            float reach=full;
            for(int i=0;i<=last;i++){
                if(!(weights[i]>0f)||weights[i]>=1f||!(mappedReach[i]>reach)){continue;}
                reach=full>0f?Mathf.Max(reach,full*Mathf.Pow(mappedReach[i]/full,weights[i])):Mathf.Max(reach,weights[i]*mappedReach[i]);
            }
            return reach;
        }

        private void LateUpdate(){
            this.HasView=false;this.HasFar=false;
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
            // 視錐台の near は主カメラの描画中の値、far は論理 far を写した距離で作ります（段ごとに変わるので、変わったときだけ作り直す）。
            Vector2 clip=this.m_RenderClip.z>0?new Vector2(this.m_RenderClip.x,this.m_RenderClip.y):main!=null?new Vector2(main.nearClipPlane,main.farClipPlane):Vector2.zero;
            if(this.m_MappedFar>clip.x&&this.m_MappedFar<clip.y){clip.y=this.m_MappedFar;}
            var shape=main!=null?new Vector4(clip.x,clip.y,main.fieldOfView,main.aspect):Vector4.zero;
            bool frustum=shape.x>0&&shape.y>shape.x&&shape.z>0&&shape.w>0;
            if(frustum&&(this.m_Frustum==null||shape!=this.m_FrustumShape)){
                if(this.m_Frustum==null){this.m_Frustum=new Mesh{name="CosmicObserverCameraFrustum",hideFlags=HideFlags.DontSave};}
                BuildFrustum(this.m_Frustum,shape.x,shape.y,shape.z,shape.w);
                if(this.m_FrustumFaces==null){this.m_FrustumFaces=new Mesh{name="CosmicObserverCameraFrustumFaces",hideFlags=HideFlags.DontSave};}
                BuildFrustumFaces(this.m_FrustumFaces,shape.x,shape.y,shape.z,shape.w);
                this.m_FrustumShape=shape;
            }
            if(this.m_FaceMaterial==null&&this.m_ModelMaterial!=null&&this.m_ModelMaterial.shader!=null){
                // 面だけ深度テストあり（不透明の天体より奥の面は隠れる）・内側から見て表（外側は裏面で消える）・明滅。線とカメラの模型は常に手前のまま。
                this.m_FaceMaterial=new Material(this.m_ModelMaterial.shader){name="CosmicObserverFrustumFaces",hideFlags=HideFlags.DontSave};
                this.m_FaceMaterial.SetFloat("_ZTest",(float)UnityEngine.Rendering.CompareFunction.LessEqual);
                this.m_FaceMaterial.SetFloat("_Cull",(float)UnityEngine.Rendering.CullMode.Back);
                this.m_FaceMaterial.SetFloat("_Pulse",FacePulse);
                this.m_FaceMaterial.SetColor(ColorId,Color.white);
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
                        if(this.m_FaceMaterial!=null&&this.m_FrustumFaces!=null){
                            var faceParameters=new RenderParams(this.m_FaceMaterial){camera=camera,worldBounds=new Bounds(origin,Vector3.one*(shape.y*4f))};
                            Graphics.RenderMesh(faceParameters,this.m_FrustumFaces,0,frustumMatrix);
                        }
                    }
                }
                if(this.HasView){continue;}
                Vector3 screen=camera.WorldToScreenPoint(origin);
                Vector3 target=camera.WorldToScreenPoint(origin+this.m_Target);
                this.ModelScreenPosition=new Vector2(screen.x,screen.y);
                this.TargetScreenPosition=new Vector2(target.x,target.y);
                this.HasView=screen.z>0&&target.z>0;
                if(frustum){
                    Vector3 farScreen=camera.WorldToScreenPoint(origin+rotation*new Vector3(0,0,shape.y));
                    this.FarScreenPosition=new Vector2(farScreen.x,farScreen.y);this.FarRenderDistance=shape.y;this.HasFar=farScreen.z>0;
                }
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
            var mesh=new Mesh{name="CosmicObserverCameraModel",hideFlags=HideFlags.DontSave};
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
        /// <summary>視錐台の面の最大の濃さ（アルファ）。面は透明 ⇔ この濃さで明滅します。</summary>
        public const float FacePulse=0.16f;

        /// <summary>
        /// 視錐台の 6 面（near・far・左・右・上・下）の面のメッシュ。向き（巻き順）は視錐台の内側から見て表（Cull Back で、外側からは裏面になって見えない）。
        /// 頂点色は面ごとの色合い（a = 1）。形は <see cref="BuildFrustum"/> と同じ座標です。
        /// </summary>
        public static void BuildFrustumFaces(Mesh mesh,float near,float far,float verticalFovDegrees,float aspect){
            float tanHalf=Mathf.Tan(verticalFovDegrees*0.5f*Mathf.Deg2Rad);
            Vector3 Corner(float z,int c)=>new Vector3((c==1||c==2?1f:-1f)*tanHalf*aspect*z,(c>=2?1f:-1f)*tanHalf*z,z);
            Vector3 center=new Vector3(0,0,(near+far)*0.5f);
            var points=new System.Collections.Generic.List<Vector3>(24);
            var colors=new System.Collections.Generic.List<Color>(24);
            var indices=new System.Collections.Generic.List<int>(36);
            void Face(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color color){
                // 内側（中心の側）が表になる巻き順にします（Unity は、見る側から時計回りの面が表。cross(b − a, c − a) が見る側を向く）。
                Vector3 normal=Vector3.Cross(b-a,c-a);
                if(Vector3.Dot(normal,center-(a+b+c+d)*0.25f)<0f){Vector3 t=b;b=d;d=t;}
                int first=points.Count;
                points.Add(a);points.Add(b);points.Add(c);points.Add(d);
                for(int i=0;i<4;i++){colors.Add(color);}
                indices.Add(first);indices.Add(first+1);indices.Add(first+2);
                indices.Add(first);indices.Add(first+2);indices.Add(first+3);
            }
            Face(Corner(near,0),Corner(near,1),Corner(near,2),Corner(near,3),new Color(1f,0.9f,0.5f,1f));
            Face(Corner(far,0),Corner(far,1),Corner(far,2),Corner(far,3),new Color(0.6f,0.9f,1f,1f));
            Face(Corner(near,0),Corner(near,3),Corner(far,3),Corner(far,0),new Color(0.6f,1f,0.7f,1f));
            Face(Corner(near,1),Corner(near,2),Corner(far,2),Corner(far,1),new Color(1f,0.7f,0.7f,1f));
            Face(Corner(near,2),Corner(near,3),Corner(far,3),Corner(far,2),new Color(0.8f,0.7f,1f,1f));
            Face(Corner(near,0),Corner(near,1),Corner(far,1),Corner(far,0),new Color(1f,0.8f,0.6f,1f));
            mesh.Clear();
            mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(points);mesh.SetColors(colors);
            mesh.SetIndices(indices,MeshTopology.Triangles,0);
            mesh.RecalculateBounds();
        }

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
