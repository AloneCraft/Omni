using System.IO;
using Unity.Cinemachine;
using Unity.Cinemachine.TargetTracking;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni.Observer.Editor
{
    /// <summary>
    /// <c>RadialObserverRig.prefab</c> をコードから生成します。Prefabは手編集せず、この生成器を正本とします。
    /// 構成: Rig／Focus／枠5つ（Orbit・Front・Right・Top・Iso。各枠はCamera＋Brain、VCam＋OrbitalFollow＋RotationComposer）。
    /// RadialCameraもLogicalTransformも付けません（LogicalTransformはCinemachineと同居できず、観察Cameraは
    /// Registry経由でワープ元を借りるため）。
    /// </summary>
    public static class RadialObserverRigBuilder
    {
        public static readonly string PrefabPath = OmniProductPaths.Combine("Runtime/Observer/Prefabs/RadialObserverRig.prefab");

        private const float OrbitFieldOfView = 50f;
        private const float FixedFieldOfView = 35f;
        private static readonly Color Background = new(0.04f, 0.05f, 0.07f, 1f);

        private readonly struct SlotSpec
        {
            public readonly string Name;
            public readonly ObserverSlotKind Kind;
            public readonly float Yaw;
            public readonly float Pitch;

            public SlotSpec(string name, ObserverSlotKind kind, float yaw, float pitch)
            {
                Name = name;
                Kind = kind;
                Yaw = yaw;
                Pitch = pitch;
            }
        }

        private static readonly SlotSpec[] s_Slots =
        {
            new("Orbit", ObserverSlotKind.Orbit, 0f, 25f),
            new("Front", ObserverSlotKind.Fixed, 0f, 0f),
            new("Right", ObserverSlotKind.Fixed, 90f, 0f),
            new("Top", ObserverSlotKind.Fixed, 0f, 89f),
            new("Iso", ObserverSlotKind.Fixed, 45f, 35.264f),
        };

        // 開発用メニュー: 開発プロジェクトが OMNI_DEVELOPMENT を定義したときだけ登録する（配布のパッケージには出さない。Docs/Verification.md）。
#if OMNI_DEVELOPMENT
        [MenuItem("Window/Omni Development/Observer/Rebuild Radial Observer Prefab")]
#endif
        public static void RebuildPrefab()
        {
            GameObject root = BuildRig();
            try
            {
                string directory = Path.GetDirectoryName(PrefabPath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Omni] Rebuilt " + PrefabPath);
        }

        /// <summary>メモリ上にRigを組み立てます。呼び出し側がPrefab化または破棄します。</summary>
        public static GameObject BuildRig()
        {
            var root = new GameObject("RadialObserverRig");
            var focus = new GameObject("Focus");
            focus.transform.SetParent(root.transform, false);
            var rig = root.AddComponent<RadialObserverRig>();

            var slots = new RadialObserverSlot[s_Slots.Length];
            for (int i = 0; i < s_Slots.Length; i++)
            {
                slots[i] = BuildSlot(root.transform, focus.transform, rig, i, s_Slots[i]);
            }

            rig.Configure(focus.transform, slots);
            return root;
        }

        private static RadialObserverSlot BuildSlot(
            Transform parent, Transform focus, RadialObserverRig rig, int index, SlotSpec spec)
        {
            var slotObject = new GameObject("Slot_" + spec.Name);
            slotObject.transform.SetParent(parent, false);
            var slot = slotObject.AddComponent<RadialObserverSlot>();

            float fieldOfView = spec.Kind == ObserverSlotKind.Orbit ? OrbitFieldOfView : FixedFieldOfView;

            var cameraObject = new GameObject("Camera");
            cameraObject.transform.SetParent(slotObject.transform, false);
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;
            camera.orthographic = false;
            camera.fieldOfView = fieldOfView;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 1000f;
            // 表示・位置・depthはRigがレイアウトに従って決める。生成直後は無効にしておく。
            camera.enabled = false;
            var cameraData = cameraObject.AddComponent<UniversalAdditionalCameraData>();
            cameraData.renderPostProcessing = false;
            var brain = cameraObject.AddComponent<CinemachineBrain>();
            brain.ShowDebugText = false;
            brain.ShowCameraFrustum = false;
            brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);

            var vcamObject = new GameObject("VCam");
            vcamObject.transform.SetParent(slotObject.transform, false);
            var vcam = vcamObject.AddComponent<CinemachineCamera>();
            vcam.Target.TrackingTarget = focus;
            vcam.Target.LookAtTarget = focus;
            LensSettings lens = LensSettings.Default;
            lens.FieldOfView = fieldOfView;
            vcam.Lens = lens;

            var orbital = vcamObject.AddComponent<CinemachineOrbitalFollow>();
            orbital.OrbitStyle = CinemachineOrbitalFollow.OrbitStyles.Sphere;
            orbital.Radius = 10f;
            orbital.TrackerSettings = new TrackerSettings
            {
                BindingMode = BindingMode.WorldSpace,
                PositionDamping = Vector3.zero,
                AngularDampingMode = AngularDampingMode.Euler,
                RotationDamping = Vector3.zero,
                QuaternionDamping = 0f,
            };
            orbital.HorizontalAxis = new InputAxis
            {
                Value = spec.Yaw,
                Range = new Vector2(-180f, 180f),
                Wrap = true,
                Center = spec.Yaw,
            };
            orbital.VerticalAxis = new InputAxis
            {
                Value = spec.Pitch,
                Range = new Vector2(-89f, 89f),
                Wrap = false,
                Center = spec.Pitch,
            };
            orbital.RadialAxis = new InputAxis
            {
                Value = 1f,
                Range = new Vector2(0.05f, 5f),
                Wrap = false,
                Center = 1f,
            };

            var composer = vcamObject.AddComponent<CinemachineRotationComposer>();
            composer.Damping = Vector2.zero;

            slot.Configure(camera, index, spec.Kind, spec.Yaw, spec.Pitch, fieldOfView);

            var orbit = vcamObject.AddComponent<RadialObserverOrbit>();
            orbit.Configure(rig, slot, vcam, orbital);

            var guard = vcamObject.AddComponent<RadialObserverChannelGuard>();
            guard.Configure(slot, brain, vcam);
            vcam.OutputChannel = RadialObserverChannelGuard.ChannelForSlot(index);
            brain.ChannelMask = RadialObserverChannelGuard.ChannelForSlot(index);

            return slot;
        }
    }
}
