using System;
using System.Collections.Generic;
using UnityEngine;

namespace Omni{
    /// <summary>
    /// 表現不能なCamera位置の下位座標を有限描画空間へ保持します。全軸をゼロへ戻すことによる
    /// shadow行列・霧の物理位置の丸め差を避け、Logical正本は既存の代理所有権を通して保ちます。
    /// </summary>
    internal static class RadialCameraPhysicalOrigin{
        private static readonly object s_Owner=new();
        private static readonly HashSet<Omni.Logical.Transform> s_Owned=new();
        private static int s_ContextDepth;

        internal static void BeginContext(List<Camera> cameras){
            s_ContextDepth++;
            foreach(Camera camera in cameras){
                Prepare(camera);
            }
        }

        /// <summary>
        /// Unity の Transform が代理（10¹⁸ m 超）の Camera に加え、安全域の外にあって Unity の world 位置が原点から
        /// 遠い Camera（遠い枠の子。<see cref="Omni.Logical.Transform.SyncUnityTransform"/> は Radial Camera の local を 0 にするだけなので、
        /// 親が遠いと world も遠いまま）にも、原点の近くの元の位置を与えます。既に置いた Camera は、祖先が動いた後に置き直します
        /// （<see cref="RadialLightPresentation"/>）。
        /// </summary>
        internal static void Prepare(Camera camera){
            if(camera==null||!camera.TryGetComponent(out RadialCamera radial)||!radial.enabled||
                !camera.TryGetComponent(out Omni.Logical.Transform logical)||
                !(logical.IsUnityTransformPlaceholder||logical.IsPoseNeutralizedForFiniteProxy&&
                    (logical.IsPresentationPlaceholderOwnedBy(s_Owner)||IsFarFromUnityOrigin(camera.transform.position)))||
                !Omni.Logical.RenderPose.TryResolve(camera.transform,out var pose)||
                !TryResolveOrigin(in pose.Position,out Vector3 origin)){
                return;
            }
            if(logical.TryAcquirePresentationPlaceholder(s_Owner,origin)){
                s_Owned.Add(logical);
            }
        }

        /// <summary>元の位置の格子の幅（2^16 m）。Unity の world 位置がこれより遠い Camera は、元の位置を置き直します。</summary>
        internal const float OriginGridSize=65536f;

        internal static bool UsesOwnedOrigin(Camera camera)=>
            camera!=null&&camera.TryGetComponent(out Omni.Logical.Transform logical)&&
            logical.IsPresentationPlaceholderOwnedBy(s_Owner);

        private static bool IsFarFromUnityOrigin(Vector3 position)=>
            !(Mathf.Abs(position.x)<=OriginGridSize&&Mathf.Abs(position.y)<=OriginGridSize&&Mathf.Abs(position.z)<=OriginGridSize);

        /// <summary>2^16幅の最寄り格子を原点とし、rawの小数部と下位整数部だけをfloatへ渡します。</summary>
        internal static bool TryResolveOrigin(in Omni.Logical.Position3 position,out Vector3 origin){
            origin=default;
            if(!TryAxis(position.Value.X,out float x)||!TryAxis(position.Value.Y,out float y)||
                !TryAxis(position.Value.Z,out float z)){
                return false;
            }
            origin=new Vector3(x,y,z);
            return true;
        }

        private static bool TryAxis(in Omni.Logical.Scalar value,out float result){
            int keepBits=Omni.Logical.Scalar.FractionalBits+16;
            int signIndex=keepBits-1;
            ulong fill=0UL;
            if((value.Raw.GetLimb(signIndex/64)&(1UL<<(signIndex%64)))!=0UL){
                fill=ulong.MaxValue;
            }
            Span<ulong> limbs=stackalloc ulong[Omni.Logical.Precision.LimbCount];
            for(int index=0;index<limbs.Length;index++){
                int bits=keepBits-index*64;
                if(bits>=64){
                    limbs[index]=value.Raw.GetLimb(index);
                }else if(bits<=0){
                    limbs[index]=fill;
                }else{
                    ulong mask=(1UL<<bits)-1UL;
                    limbs[index]=(value.Raw.GetLimb(index)&mask)|(fill&~mask);
                }
            }
            var reduced=new Omni.Logical.Scalar(new Omni.Logical.IntRaw(limbs));
            return reduced.TryToFloat(out result)&&float.IsFinite(result);
        }

        internal static void EndContext(){
            if(s_ContextDepth>0){
                s_ContextDepth--;
            }
            RestoreOutsideContext();
        }

        internal static void RestoreOutsideContext(){
            if(s_ContextDepth==0){
                RestoreOwned();
            }
        }

        private static void RestoreOwned(){
            foreach(var logical in s_Owned){
                if(logical!=null){
                    logical.TryReleasePresentationPlaceholder(s_Owner);
                }
            }
            s_Owned.Clear();
        }

        internal static void ClearAll(){
            RestoreOwned();
            s_ContextDepth=0;
        }
    }
}
