using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Omni.Editor.Manager.Tests{
    /// <summary>巨大座標の下位精度と、Cameraの描画用代理位置の所有・復元を検証します。</summary>
    public sealed class RadialCameraPhysicalOriginTests{
        [Test]
        public void Origin_PreservesLowCoordinatesAndRestoresOwnedPresentation(){
            var target=new GameObject("Finite physical camera origin");
            try{
                var camera=target.AddComponent<Camera>();
                var logical=target.AddComponent<Omni.Logical.Transform>();
                target.AddComponent<RadialCamera>();
                Assert.That(Omni.Logical.Scalar.TryFromDouble(1e21,out var huge),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromDouble(10,out var y),Is.True);
                Assert.That(Omni.Logical.Scalar.TryFromDouble(-26,out var z),Is.True);
                logical.LocalPosition=new Omni.Logical.Vector3(huge,y,z);
                logical.SyncUnityTransform();
                var raw=logical.LocalPosition;
                Vector3 initial=target.transform.position;
                Assert.That(logical.IsUnityTransformPlaceholder,Is.True);
                RadialCameraPhysicalOrigin.BeginContext(new List<Camera>{camera});
                Assert.That(target.transform.position,Is.EqualTo(new Vector3(0,10,-26)));
                Assert.That(logical.LocalPosition.Equals(raw),Is.True);
                {
                    // ネストした要求でも外側のCamera描画が終わるまでは代理を保持します。
                    RadialCameraPhysicalOrigin.BeginContext(new List<Camera>{camera});
                    RadialCameraPhysicalOrigin.EndContext();
                    Assert.That(target.transform.position,Is.EqualTo(new Vector3(0,10,-26)));
                }
                RadialCameraPhysicalOrigin.EndContext();
                Assert.That(target.transform.position,Is.EqualTo(initial));
                Assert.That(logical.LocalPosition.Equals(raw),Is.True);
            }finally{
                RadialCameraPhysicalOrigin.ClearAll();
                Object.DestroyImmediate(target);
            }
        }
    }
}
