using System;
using Omni;
using Unity.Mathematics;
using UnityEngine;
using VirtualGeometry.World;
using VirtualizedGeometry;
using DrawTransform=Omni.Rendering.Radial.DrawTransform;
using LogicalMatrix3x3=Omni.Logical.Matrix3x3;
using LogicalPosition3=Omni.Logical.Position3;
using LogicalRenderPose=Omni.Logical.RenderPose;
using LogicalScalar=Omni.Logical.Scalar;
using LogicalVector3=Omni.Logical.Vector3;
using ViewSnapshot=Omni.Rendering.Radial.ViewSnapshot;

namespace VirtualGeometry.Omni{
    /// <summary>
    /// 面(惑星)を Omni の Logical 座標に置き、Radial 対数描画で描く <see cref="IPlanetPlacement"/>。
    /// 面の GameObject(<see cref="PlanarTerrainSource"/> など <see cref="PlanetLayerSource"/> と同じもの)に Omni の Logical.Transform と一緒に付ける。
    /// 位置の正本は Logical で、float にするのは eye からの相対差にした後だけ。
    /// cull は eye を原点とする world 軸の物理空間で行い、HZB は使わない(深度が対数写像のため)。
    /// Cell ごとに、Omni が precise な Renderer に書くのと同じ物体ごとの値を MaterialPropertyBlock へ書く。
    /// material には Omni の Radial shader を元にした .vgshader を使う。
    /// </summary>
    // [ExecuteAlways]: Edit Mode でも、外部描画経路の登録(OnEnable)と配置(isActiveAndEnabled)を有効にする。
    // 付けないと、Play を止めた Edit Mode の Game View・Scene View で、VG の面が Omni の配置に乗らず、何も表示されない。
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class OmniPlanetPlacement:MonoBehaviour,IPlanetPlacement{
        private readonly Plane[] planes=new Plane[6];
        private IDisposable externalDraw;
        private ViewSnapshot snapshot;
        private LogicalRenderPose planetPose;
        private Matrix4x4 planetProxy;
        private Matrix4x4 basis;
        private string lastFailure;
        // far は無限遠（OmniRadialCull の全面を通す値と同じ）。
        private const float UnboundedDistance=1e30f;
        private readonly Plane[] displayPlanes=new Plane[6];
        private ObserverDisplayMapping displayMapping;

        /// <summary>最後に描けなかった理由(描けた frame では null)。</summary>
        public string LastFailure=>this.lastFailure;

        public bool UsesProperties=>true;

        /// <summary>最後の frame の、視錐台での絞り込み（cull）の状態（診断用）。CanUseConeCulling が false だと、側面の平面を使わず全面を通す（fail-open）。</summary>
        public string LastCullState{get;private set;}

        private void OnEnable(){
            // Omni の Renderer が無い Scene View でも、Radial の camera packet と描画を有効にさせる。
            this.externalDraw=ExternalDrawPaths.Register(RequireSceneViewContent);
        }

        private void OnDisable(){
            if(this.externalDraw!=null){
                this.externalDraw.Dispose();this.externalDraw=null;
            }
        }

        private static ExternalDrawRequirements RequireSceneViewContent(){
            return ExternalDrawRequirements.SceneViewContent;
        }

        public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform planet,out PlanetPlacementFrame frame){
            frame=default;
            if(!OmniRadialCull.TryGetSnapshot(view.Camera,out this.snapshot,out float near,out string failure)){
                return this.Fail(failure);
            }
            // 前の frame の Describe の答えは使わない(カメラ・時刻で eye と warp 中心が変わる)
            this.beginStamp++;
            if(!LogicalRenderPose.TryResolve(planet,out this.planetPose)){
                return this.Fail("惑星の Logical 姿勢を解決できない。");
            }
            this.ForgetOriginsIfPlanetMoved();
            if(!OmniRadialCull.TryToMatrix(in this.planetPose.Basis,out this.basis)){
                return this.Fail("惑星の基底を float にできない。");
            }
            // 惑星のローカル座標でのカメラ位置は、Logical で差を取り、基底の逆で戻す(Logical のまま選択に渡す)。
            if(!LogicalPosition3.TryDifference(this.snapshot.Eye,this.planetPose.Position,out LogicalVector3 eyeFromPlanet)||
                !this.planetPose.Basis.TryInverse(out LogicalMatrix3x3 inverse)||
                !LogicalMatrix3x3.TryMultiplyVector(in inverse,in eyeFromPlanet,out LogicalVector3 eyeLocal)){
                return this.Fail("カメラの惑星ローカル位置を求められない。");
            }
            this.LastCullState="cone="+this.snapshot.CanUseConeCulling+" usable="+this.snapshot.IsCullingDataUsable+" radial="+this.snapshot.IsRadialActive+" eyeAtWarpCenter="+this.snapshot.IsEyeAtWarpCenter+" near="+near.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+" eyeLocal="+(eyeLocal.TryToFloat3(out Unity.Mathematics.float3 eyeFloat)?eyeFloat.x.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+","+eyeFloat.y.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+","+eyeFloat.z.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture):"?");
            this.planetProxy=planet.localToWorldMatrix;
            Matrix4x4 viewProjection=OmniRadialCull.BuildPlanes(in this.snapshot,near,this.planes);
            float scale=Mathf.Max(this.basis.GetColumn(0).magnitude,Mathf.Max(this.basis.GetColumn(1).magnitude,this.basis.GetColumn(2).magnitude));
            var space=new VirtualGeometryCullSpace(Vector3.zero,this.planes,viewProjection,near,false);
            // cull 空間は eye が原点なので、カメラの cull 空間での位置は 0、惑星のローカルの向きは基底で写す。
            IPlanetDisplayMapping display=this.TryCreateDisplayMapping(in view);
            frame=new PlanetPlacementFrame(in eyeLocal,this.basis,Vector3.zero,scale,space,display);
            this.lastFailure=null;
            return true;
        }

        /// <summary>
        /// 圧縮した空間を別のカメラ（俯瞰。Radial 有効で eye が warp 中心に無い）が見るとき、描画空間の写像を作る。
        /// 実距離の選択は、このカメラでは画面上の大きさも視錐台も合わない（<see cref="OmniRadialCull.BuildPlanes"/> は全面を通す）ので、
        /// <see cref="PlanetCellSelector"/> が写像後の値で誤差と cull を求める。作れないとき（写像が有限でない、near が不正）は null（従来どおり）。
        /// </summary>
        private IPlanetDisplayMapping TryCreateDisplayMapping(in VirtualGeometryClusterView clusterView){
            ViewSnapshot view=this.snapshot;
            if(!view.IsRadialActive||view.IsEyeAtWarpCenter||!view.IsCullingDataUsable||!(view.RenderNearClip>0f)){return null;}
            // 俯瞰の Logical eye は、warp 中心（主カメラ）からの差が、俯瞰の描画空間の位置（Unity の m）そのままの点（実測: eyeFromWarp = Unity の camera の位置）。
            // 写像した位置ではない。描画空間の中の見ているカメラの位置は、この差そのもの。
            if(!LogicalPosition3.TryDifference(view.Eye,view.WarpCenter,out LogicalVector3 eyeFromWarp)||
                !eyeFromWarp.TryToFloat3(out float3 eyeFromWarpFloat)){
                return null;
            }
            float3 viewer=eyeFromWarpFloat;
            // 視錐台は、見ているカメラ（俯瞰）の実際の平面（Unity が cull に使う、画面の縦横比・画角のとおりのもの）を、そのカメラを原点にした平面へ直して使う。
            // Omni の Frustum の縦横比は分割した画面（俯瞰は下半分）と合わず、側面が内側に寄って、写っている Cell を落とした（俯瞰の面がぎざぎざに欠けた）。
            // 側面の 4 枚だけを使い、near・far は無限遠にする（Radial は描画の間だけ near・far を写像後の範囲へ書き換えるため）。
            Plane[] worldPlanes=clusterView.FrustumPlanes;
            if(worldPlanes==null||worldPlanes.Length<4){return null;}
            for(int i=0;i<this.displayPlanes.Length;i++){
                if(i<4){
                    Plane plane=worldPlanes[i];
                    this.displayPlanes[i]=new Plane(plane.normal,plane.distance+Vector3.Dot(plane.normal,clusterView.CameraPosition));
                }else{
                    this.displayPlanes[i]=new Plane(Vector3.up,UnboundedDistance);
                }
            }
            this.displayMapping??=new ObserverDisplayMapping();
            this.displayMapping.Begin(view.Settings,this.basis,eyeFromWarpFloat,viewer,this.displayPlanes,view.RenderNearClip);
            return this.displayMapping;
        }

        /// <summary>
        /// 俯瞰（Radial の圧縮した空間を別のカメラから見るカメラ）の、Cell の見え方。Cell の中心（選択の eye からの相対位置、惑星のローカルの向き）を、
        /// warp 中心からの相対位置へ直して Radial で写像し、見ているカメラの描画空間の位置からの差と、大きさの倍率（描画距離 ÷ 論理距離）にする。
        /// 同じ中心を続けて聞かれる（cull と誤差）ので、直前の 1 件を覚える。
        /// </summary>
        private sealed class ObserverDisplayMapping:IPlanetDisplayMapping{
            private RadialSettings settings;
            private Matrix4x4 localToWorld;
            private float3 eyeFromWarp,viewer;
            private Plane[] planes;
            private float near;
            private bool cached,cachedOk;
            private Vector3 cachedInput,cachedFromViewer;
            private float cachedRadiusInput,cachedScale,cachedCullRadius,cachedErrorRadius;

            public float NearPlane=>this.near;
            public Plane[] ViewerPlanes=>this.planes;

            public void Begin(RadialSettings radial,Matrix4x4 basis,float3 eyeFromWarpValue,float3 viewerValue,Plane[] viewerPlanes,float renderNear){
                this.settings=radial;this.localToWorld=basis;this.eyeFromWarp=eyeFromWarpValue;this.viewer=viewerValue;this.planes=viewerPlanes;this.near=renderNear;this.cached=false;
            }

            public bool TryMap(Vector3 centerFromEye,float radius,out Vector3 centerFromViewer,out float scale,out float cullRadius,out float errorRadius){
                if(this.cached&&centerFromEye==this.cachedInput&&radius==this.cachedRadiusInput){
                    centerFromViewer=this.cachedFromViewer;scale=this.cachedScale;cullRadius=this.cachedCullRadius;errorRadius=this.cachedErrorRadius;return this.cachedOk;
                }
                Vector3 world=this.localToWorld.MultiplyVector(centerFromEye);
                float3 fromWarp=this.eyeFromWarp+new float3(world.x,world.y,world.z);
                centerFromViewer=default;scale=1f;cullRadius=radius;errorRadius=radius;
                bool ok=false;
                if(LogicalVector3.TryFromFloat3(fromWarp,out LogicalVector3 logical)&&this.settings.TryProject(in logical,out float3 mapped,out float log2Scale)){
                    float3 difference=mapped-this.viewer;
                    centerFromViewer=new Vector3(difference.x,difference.y,difference.z);
                    scale=Mathf.Pow(2f,log2Scale);
                    ok=float.IsFinite(scale)&&float.IsFinite(centerFromViewer.x)&&float.IsFinite(centerFromViewer.y)&&float.IsFinite(centerFromViewer.z);
                    if(ok){this.WidenForTheCell(fromWarp,radius,math.length(mapped),ref scale,out cullRadius,out errorRadius);}
                }
                this.cached=true;this.cachedInput=centerFromEye;this.cachedRadiusInput=radius;this.cachedOk=ok;this.cachedFromViewer=centerFromViewer;this.cachedScale=scale;this.cachedCullRadius=cullRadius;this.cachedErrorRadius=errorRadius;
                return ok;
            }

            // Cell が大きいと、圧縮した空間では近い側ほど大きく写る。倍率は最も近い点の値（中心の値以上）にする。
            // errorRadius（誤差のための広がり）は、半径方向の端どうしの描画距離の差の半分と、接線方向の広がり（半径 × 最も近い点の倍率）の大きいほう。
            // cullRadius は、Cell が距離に比べて小さいとき（半径 < 距離の 1/4。点ごとの方向の違いが小さい）は errorRadius と同じ。
            // 大きい Cell は、点ごとに方向も距離も違って圧縮され、中心のまわりの球では囲めない（誤って落とすと面が欠ける）ので、
            // warp 中心から描画距離 g(最も遠い点) までの球に、中心の位置までの差を足した、必ず囲める半径にする。
            private void WidenForTheCell(float3 fromWarp,float radius,float mappedCenterLength,ref float scale,out float cullRadius,out float errorRadius){
                cullRadius=radius*scale;errorRadius=cullRadius;
                float distance=math.length(fromWarp);
                if(!(radius>0f)||!float.IsFinite(distance)||!(distance>0f)){return;}
                float nearest=Mathf.Max(distance-radius,0f),farthest=distance+radius;
                if(!LogicalScalar.TryFromFloat(nearest,out LogicalScalar nearestDistance)||!LogicalScalar.TryFromFloat(farthest,out LogicalScalar farthestDistance)||
                    !this.settings.TryGetLog2Scale(in nearestDistance,out float nearestLog2Scale)||
                    !this.settings.TryMapDistance(in nearestDistance,out float nearestMapped)||!this.settings.TryMapDistance(in farthestDistance,out float farthestMapped)){
                    return;
                }
                float nearestScale=Mathf.Pow(2f,nearestLog2Scale);
                if(!float.IsFinite(nearestScale)||!float.IsFinite(nearestMapped)||!float.IsFinite(farthestMapped)){return;}
                scale=Mathf.Max(scale,nearestScale);
                errorRadius=Mathf.Max(0.5f*Mathf.Abs(farthestMapped-nearestMapped),radius*nearestScale);
                cullRadius=radius<0.25f*distance?errorRadius:Mathf.Max(errorRadius,farthestMapped+mappedCenterLength);
            }
        }

        public bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 objectToWorld,out Matrix4x4 objectToCull,MaterialPropertyBlock properties){
            objectToWorld=default;objectToCull=default;
            // 同じ frame(TryBeginFrame から次の TryBeginFrame まで)で同じ Cell を聞かれたら、前の答えを使う。
            // 連続した公開(Connected)は、全部の region について、同じ共有の基準の Cell を聞く(約 1,000 回同じ計算をしていた。2026-11-22)。
            ref DescribeCache hit=ref this.describeA;bool found=this.describeA.Matches(this.beginStamp,in cell.Origin);
            if(!found&&this.describeB.Matches(this.beginStamp,in cell.Origin)){hit=ref this.describeB;found=true;}
            if(!found){
                if(!this.TryCellOrigin(in cell.Origin,out LogicalPosition3 origin)||
                    !LogicalRenderPose.TryCreate(origin,this.planetPose.Basis,this.planetPose.PrecisionGuaranteed,out LogicalRenderPose pose)||
                    !DrawTransform.TryCreate(this.snapshot.WarpCenter,in pose,out DrawTransform drawTransform)||
                    !LogicalPosition3.TryDifference(origin,this.snapshot.Eye,out LogicalVector3 fromEye)||
                    !fromEye.TryToFloat3(out float3 relative)){
                    this.lastFailure="Cell の Logical 位置を求められない。";
                    return false;
                }
                // 2 つの入れ物を交互に使う(共有の基準の Cell と、region の Cell が交互に来るので、共有の基準の答えが残る)
                hit=ref this.describeNext?ref this.describeB:ref this.describeA;this.describeNext=!this.describeNext;
                // 照明は Omni の契約どおり Unity Proxy の行列から物理位置を作る。
                hit=new DescribeCache(this.beginStamp,in cell.Origin,in drawTransform,
                    this.planetProxy*Matrix4x4.Translate(cell.ApproximateOrigin),Matrix4x4.Translate(relative)*this.basis);
            }
            RadialGlobalRenderSystem.WriteRadialTransformParameters(properties,in hit.Draw);
            RadialGlobalRenderSystem.WriteGpuFrameParameters(properties,in this.snapshot.GpuFrame);
            objectToWorld=hit.World;
            objectToCull=hit.Cull;
            return true;
        }

        /// <summary>
        /// Cell の原点の Logical 位置 = 惑星 + 基底·cell.Origin(どちらも Logical のまま)。描画も cull もここからの相対で行う。
        /// カメラに依らないので、惑星の姿勢が変わらない間は Cell ごとに覚える(固定小数点の 3×3 の掛け算を毎フレーム region ごとにしていた。2026-11-22)。
        /// </summary>
        private bool TryCellOrigin(in LogicalVector3 cellOrigin,out LogicalPosition3 origin){
            if(this.originCache.TryGetValue(cellOrigin,out origin)){return true;}
            if(!LogicalMatrix3x3.TryMultiplyVector(in this.planetPose.Basis,in cellOrigin,out LogicalVector3 offset)||
                !LogicalPosition3.TryAdd(this.planetPose.Position,offset,out origin)){
                return false;
            }
            if(this.originCache.Count>=OriginCacheCapacity){this.originCache.Clear();}
            this.originCache.Add(cellOrigin,origin);
            return true;
        }

        // 惑星の姿勢が変わったら、Cell の原点の覚えを捨てる
        private void ForgetOriginsIfPlanetMoved(){
            if(this.originCachePose.HasValue&&this.originCachePose.Value.Position.Equals(this.planetPose.Position)&&this.originCachePose.Value.Basis.Equals(this.planetPose.Basis)){return;}
            this.originCache.Clear();this.originCachePose=this.planetPose;
        }

        private const int OriginCacheCapacity=16384;
        private readonly System.Collections.Generic.Dictionary<LogicalVector3,LogicalPosition3> originCache=new System.Collections.Generic.Dictionary<LogicalVector3,LogicalPosition3>();
        private LogicalRenderPose? originCachePose;
        // TryBeginFrame ごとに進む番号(Describe の答えを、同じ frame の中だけで使い回すため)
        private int beginStamp;
        private DescribeCache describeA,describeB;private bool describeNext;
        private readonly struct DescribeCache{
            public readonly bool Valid;public readonly int Stamp;public readonly LogicalVector3 CellOrigin;
            public readonly DrawTransform Draw;public readonly Matrix4x4 World,Cull;
            public DescribeCache(int stamp,in LogicalVector3 cellOrigin,in DrawTransform draw,Matrix4x4 world,Matrix4x4 cull){Valid=true;Stamp=stamp;CellOrigin=cellOrigin;Draw=draw;World=world;Cull=cull;}
            public bool Matches(int stamp,in LogicalVector3 cellOrigin)=>Valid&&Stamp==stamp&&CellOrigin.Equals(cellOrigin);
        }

        private bool Fail(string reason){
            this.lastFailure=reason;
            return false;
        }
    }
}
