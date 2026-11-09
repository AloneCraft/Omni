using UnityEngine;
using VirtualGeometry.World;
using L=Omni.Logical;

namespace Omni.SolarSystem.Surface{
    /// <summary>SolarSystemの予測視点をCamera相対の選択空間へ変換する。絶対位置をfloatの行列へ入れない。</summary>
    public static class SolarSurfaceProjection{
        /// <summary>rotationは天体ローカル空間のCamera姿勢。projectionとplanesはCamera空間で扱う。</summary>
        public static PlanetSelectionView Create(in L.Vector3 cameraLocal,in L.Scalar radius,Quaternion rotation,Matrix4x4 projection,
            float projectionScale,float near,bool orthographic,Plane[] planes){
            Matrix4x4 toCamera=Matrix4x4.Scale(new Vector3(1,1,-1))*Matrix4x4.Rotate(Quaternion.Inverse(rotation));
            GeometryUtility.CalculateFrustumPlanes(projection,planes);
            return new PlanetSelectionView(in cameraLocal,in radius,toCamera,Vector3.zero,1,planes,projectionScale,near,orthographic,true);
        }
    }
}
