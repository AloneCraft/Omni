using System.Linq;
using NUnit.Framework;
using Omni.Verification.Editor;
using Omni.Verification.Vfx;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.VFX;
using LogicalTransform = Omni.Logical.Transform;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// 原点から遠い Logical 位置の VFX の検証 Scene（<see cref="FarLogicalVfxVerificationSceneBuilder.ScenePath"/>）の構成と、
    /// 粒子の駆動部品が観測者の位置を Logical の精度で円盤の局所座標へ移すことを確かめます。
    /// </summary>
    public sealed class FarLogicalVfxVerificationSceneTests
    {
        [Test]
        public void Scene_遠いLogical位置のブラックホールの子に降着円盤と影がある()
        {
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(FarLogicalVfxVerificationSceneBuilder.ScenePath), Is.Not.Null,
                "Scene がありません。build-far-logical-vfx-verification で作ります。");
            Scene scene = SceneManager.GetSceneByPath(FarLogicalVfxVerificationSceneBuilder.ScenePath);
            bool openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest)
            {
                scene = EditorSceneManager.OpenScene(FarLogicalVfxVerificationSceneBuilder.ScenePath, OpenSceneMode.Additive);
            }
            try
            {
                AccretionDiskParticles[] disks = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<AccretionDiskParticles>(true)).ToArray();
                Assert.That(disks, Has.Length.EqualTo(1));
                AccretionDiskParticles disk = disks[0];
                Assert.That(disk.name, Is.EqualTo(FarLogicalVfxVerificationSceneBuilder.DiskName));

                var effect = disk.GetComponent<VisualEffect>();
                // 対数用の写しの表示になっていることがあります。写しは元と同じ名前です。
                Assert.That(System.IO.Path.GetFileName(AssetDatabase.GetAssetPath(effect.visualEffectAsset)),
                    Is.EqualTo(System.IO.Path.GetFileName(FarLogicalVfxVerificationSceneBuilder.AccretionDiskVfxPath)));

                Transform blackHole = disk.transform.parent;
                Assert.That(blackHole.name, Is.EqualTo(FarLogicalVfxVerificationSceneBuilder.BlackHoleName));
                Assert.That(blackHole.Find(FarLogicalVfxVerificationSceneBuilder.ShadowName), Is.Not.Null);
                // 円盤とブラックホールは Logical の正本を持ち、安全域の外（Unity Transform は正本ではない）にあります。
                var diskLogical = disk.GetComponent<LogicalTransform>();
                Assert.That(diskLogical, Is.Not.Null);
                diskLogical.SyncUnityTransform();
                Assert.That(diskLogical.IsPoseNeutralizedForFiniteProxy, Is.True, "円盤が安全域の外にありません。");

                Camera camera = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Camera>(true)).Single();
                Assert.That(camera.name, Is.EqualTo(FarLogicalVfxVerificationSceneBuilder.CameraName));
                Assert.That(camera.GetComponent<RadialCamera>(), Is.Not.Null);
                Assert.That(camera.GetComponent<OmniVerificationSceneControls>(), Is.Not.Null);
                Assert.That(disk.Observer, Is.SameAs(camera));

                // 1e20 m の位置でも、観測者の位置は円盤の局所座標（Rs 単位）で Scene の設定どおりに求まります
                // （float の world 座標では 1e20 m の 1 m も表せないので、Logical の差でなければ崩れます）。
                Assert.That(AccretionDiskParticles.TryGetLocalPosition(disk.transform, camera.transform, out Vector3 local), Is.True);
                Vector3 expected = FarLogicalVfxVerificationSceneBuilder.CameraOffsetRs;
                Assert.That(Vector3.Distance(local, expected), Is.LessThan(1e-3f), $"local={local} expected={expected}");
            }
            finally
            {
                if (openedForTest) EditorSceneManager.CloseScene(scene, true);
            }
        }

        /// <summary>同じ観測者の位置を、原点の近くと遠い位置で求めても同じ局所座標になります（原点への依存が無い）。</summary>
        [Test]
        public void TryGetLocalPosition_原点から遠くても近くと同じ局所座標になる()
        {
            var created = new System.Collections.Generic.List<GameObject>();
            try
            {
                Vector3 nearLocal = LocalObserver(created, "0");
                Vector3 farLocal = LocalObserver(created, "1e20");
                Assert.That(Vector3.Distance(nearLocal, farLocal), Is.LessThan(1e-4f), $"near={nearLocal} far={farLocal}");
                Assert.That(Vector3.Distance(nearLocal, new Vector3(3f, 4f, -40f)), Is.LessThan(1e-4f));
            }
            finally
            {
                foreach (GameObject owner in created) Object.DestroyImmediate(owner);
            }
        }

        private static Vector3 LocalObserver(System.Collections.Generic.List<GameObject> created, string distance)
        {
            Assert.That(Omni.Logical.Scalar.TryParse(distance, out Omni.Logical.Scalar x), Is.True);
            Assert.That(Omni.Logical.Scalar.TryParse("1e9", out Omni.Logical.Scalar rs), Is.True);
            var frame = new GameObject("Frame " + distance);
            created.Add(frame);
            LogicalTransform frameLogical = frame.AddComponent<LogicalTransform>();
            frameLogical.LocalPosition = new Omni.Logical.Vector3(x, Omni.Logical.Scalar.Zero, Omni.Logical.Scalar.Zero);
            frameLogical.SyncUnityTransform();

            var hole = new GameObject("Hole");
            hole.transform.SetParent(frame.transform, false);
            LogicalTransform holeLogical = hole.AddComponent<LogicalTransform>();
            holeLogical.LocalScale = new Omni.Logical.Vector3(rs, rs, rs);
            // 円盤を傾けても、局所座標は傾きを戻した値になります。
            Quaternion tilt = Quaternion.Euler(0f, 90f, 0f);
            Assert.That(Omni.Logical.Quaternion.TryFromFloat4(tilt.x, tilt.y, tilt.z, tilt.w, out Omni.Logical.Quaternion rotation), Is.True);
            holeLogical.LocalRotation = rotation;
            holeLogical.SyncUnityTransform();

            var eye = new GameObject("Eye");
            eye.transform.SetParent(frame.transform, false);
            LogicalTransform eyeLogical = eye.AddComponent<LogicalTransform>();
            Vector3 eyeWorldOffset = tilt * (new Vector3(3f, 4f, -40f) * 1e9f);
            Assert.That(Omni.Logical.Vector3.TryFromFloat3(eyeWorldOffset, out Omni.Logical.Vector3 eyeOffset), Is.True);
            eyeLogical.LocalPosition = eyeOffset;
            eyeLogical.SyncUnityTransform();

            Assert.That(AccretionDiskParticles.TryGetLocalPosition(hole.transform, eye.transform, out Vector3 local), Is.True);
            return local;
        }
    }
}
