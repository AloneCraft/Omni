using UnityEngine;
using VirtualizedGeometry;
using LogicalVector3=Omni.Logical.Vector3;

namespace VirtualGeometry.World{
    /// <summary>camera ごとに、惑星をどの空間に置いて選択・cull・描画するかの値。</summary>
    public readonly struct PlanetPlacementFrame{
        /// <summary>惑星のローカル座標でのカメラの位置(Logical。Cell の選択に使う)。</summary>
        public readonly LogicalVector3 CameraLocal;
        /// <summary>惑星のローカル座標の向きを cull 空間へ写す行列(線形部分だけを使う)。</summary>
        public readonly Matrix4x4 LocalToCull;
        /// <summary>cull 空間でのカメラの位置。</summary>
        public readonly Vector3 CameraCull;
        public readonly float LocalToCullScale;
        public readonly VirtualGeometryCullSpace CullSpace;
        /// <summary>
        /// 描画空間の写像（Radial で圧縮した空間を別のカメラから見るとき）。null なら、選択は実距離と実際の視錐台で行う。
        /// 写像があるカメラは、実距離では画面上の大きさも視錐台も合わないので、<see cref="PlanetCellSelector"/> は写像後の値で誤差と cull を求める。
        /// </summary>
        public readonly IPlanetDisplayMapping Display;

        public PlanetPlacementFrame(in LogicalVector3 cameraLocal,Matrix4x4 localToCull,Vector3 cameraCull,float localToCullScale,VirtualGeometryCullSpace cullSpace,IPlanetDisplayMapping display=null){
            this.CameraLocal=cameraLocal;this.LocalToCull=localToCull;this.CameraCull=cameraCull;this.LocalToCullScale=localToCullScale;this.CullSpace=cullSpace;this.Display=display;
        }
    }

    /// <summary>
    /// Radial で圧縮した描画空間での、Cell の見え方（<see cref="PlanetCellSelector"/> が誤差と cull に使う）。
    /// 実距離の画面上の大きさは、圧縮した空間を別のカメラ（俯瞰）から見るときには合わない。
    /// </summary>
    public interface IPlanetDisplayMapping{
        /// <summary>
        /// Cell の bounds（中心は選択のカメラ eye からの相対位置、惑星のローカル座標の向き。radius は実際の半径）を、描画空間へ写す。
        /// centerFromViewer は中心の、見ているカメラからの相対位置。scale は Cell の最も近い点での大きさの倍率（描画空間の大きさ ÷ 実際の大きさ。画面の誤差に使う。
        /// 圧縮した空間では近い点ほど大きく写るので、中心の倍率より大きい）。cullRadius は bounds を必ず囲む球の、描画空間での半径（cull に使う。大きい Cell は、
        /// 点ごとに方向と距離が違って圧縮され、中心の倍率 × 半径では囲めない）。errorRadius は誤差のための、近い側までの実質の広がり（cullRadius 以下）。
        /// 写せないときは false（呼び出し側は実距離と従来の cull に戻す。落とさない）。
        /// </summary>
        bool TryMap(Vector3 centerFromEye,float radius,out Vector3 centerFromViewer,out float scale,out float cullRadius,out float errorRadius);
        /// <summary>描画空間の near（見ているカメラの near）。</summary>
        float NearPlane{get;}
        /// <summary>見ているカメラを原点にした、描画空間の視錐台の平面（far は無限遠）。</summary>
        Plane[] ViewerPlanes{get;}
    }

    /// <summary>
    /// Scene View の比較表示で、変形前（写像しない、本当の位置）も描く配置（Omni の OmniPlanetPlacement）。
    /// <see cref="PlanetLayerSource"/> は、<see cref="DrawsStandard"/> が true の frame では、選んだ Cell をもう 1 回、<see cref="DescribeStandard"/> の値で描く。
    /// 変形後を隠して変形前だけを描く frame は、配置が <see cref="IPlanetPlacement.Describe"/> 自体を変形前の値にするので、ここは false。
    /// 区画をまとめて描く方式（IndexedTerrain）では、もう 1 回は描かない（変形前は出ない）。
    /// </summary>
    public interface IPlanetComparisonPlacement{
        /// <summary>直前の TryBeginFrame の camera で、変形後に加えて変形前も描くか。</summary>
        bool DrawsStandard{get;}
        /// <summary>直前の TryBeginFrame の camera で、変形後を隠して変形前だけを描くか（Describe 自体が変形前の値になる）。</summary>
        bool DrawsStandardOnly{get;}
        /// <summary>変形前の Cell の draw の値（<see cref="IPlanetPlacement.Describe"/> と同じ形）。</summary>
        bool DescribeStandard(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 objectToWorld,out Matrix4x4 objectToCull,MaterialPropertyBlock properties);
    }

    /// <summary>
    /// 惑星を置く座標系。既定(<see cref="StandardPlanetPlacement"/>)は Unity の world 空間で、惑星の GameObject の行列を使う。
    /// Omni の対数描画では、惑星の位置を Logical で持ち、カメラ相対の物理空間で cull し、Cell ごとに Omni の物体の値を書く実装を使う
    /// (VirtualGeometry.Omni の OmniPlanetPlacement。惑星と同じ GameObject に付けると <see cref="PlanetLayerSource"/> が使う)。
    /// 呼び出しは camera ごとに TryBeginFrame → Describe(Cell の数だけ)の順で、同じ camera の中で入れ子にならない。
    /// </summary>
    public interface IPlanetPlacement{
        /// <summary>この camera で描くための値を作る。描けないときは false(この camera では惑星を描かない)。</summary>
        bool TryBeginFrame(in VirtualGeometryClusterView view,Transform planet,out PlanetPlacementFrame frame);

        /// <summary>Cell ごとの MaterialPropertyBlock を使うか。</summary>
        bool UsesProperties{get;}

        /// <summary>
        /// Cell の draw の値。頂点は Cell の原点(cell.Origin = 半径 R の球面上の点を cell.HeightShift だけ外向きに持ち上げた点、惑星のローカル座標、Logical 精度)からの相対位置で書かれている。
        /// properties は UsesProperties が true のときだけ渡る。値を作れないときは false(この Cell を描かない)。
        /// </summary>
        bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 objectToWorld,out Matrix4x4 objectToCull,MaterialPropertyBlock properties);
    }

    /// <summary>Unity の world 空間に惑星を置く(float の精度で足りる大きさに限る)。</summary>
    public sealed class StandardPlanetPlacement:IPlanetPlacement{
        private Matrix4x4 localToWorld;

        public bool UsesProperties=>false;

        public bool TryBeginFrame(in VirtualGeometryClusterView view,Transform planet,out PlanetPlacementFrame frame){
            this.localToWorld=planet.localToWorldMatrix;
            Vector3 scale=planet.lossyScale;
            float maximum=Mathf.Max(Mathf.Abs(scale.x),Mathf.Max(Mathf.Abs(scale.y),Mathf.Abs(scale.z)));
            var space=new VirtualGeometryCullSpace(view.CameraPosition,view.FrustumPlanes,view.ViewProjection,view.NearPlane,true);
            // Unity の world 空間は float なので、カメラの位置も float から作る(大きな惑星では Omni の配置を使う)。
            frame=default;
            if(!LogicalVector3.TryFromFloat3(planet.InverseTransformPoint(view.CameraPosition),out LogicalVector3 cameraLocal)){return false;}
            frame=new PlanetPlacementFrame(in cameraLocal,this.localToWorld,view.CameraPosition,maximum,space);
            return true;
        }

        public bool Describe(in PlanetPlacementFrame frame,in PlanetCellFrame cell,out Matrix4x4 objectToWorld,out Matrix4x4 objectToCull,MaterialPropertyBlock properties){
            objectToWorld=this.localToWorld*Matrix4x4.Translate(cell.ApproximateOrigin);
            objectToCull=objectToWorld;
            return true;
        }
    }
}
