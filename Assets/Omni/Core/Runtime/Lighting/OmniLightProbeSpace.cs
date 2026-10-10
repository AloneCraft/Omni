using System;
using UnityEngine;

namespace Omni.Lighting
{
    /// <summary>
    /// 対数表示のために移動した表示Rootと、原点付近に焼かれたLight Probe空間を対応付けます。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class OmniLightProbeSpace : MonoBehaviour
    {
        [SerializeField] private Transform bakedSpaceRoot;

        /// <summary>有効なLight Probe空間対応が変更されたことを通知します。</summary>
        public static event Action LightProbeSpaceChanged;

        /// <summary>ベイク空間の原点です。未指定時はUnityワールド原点を使います。</summary>
        public Transform BakedSpaceRoot => bakedSpaceRoot;

        /// <summary>検証用にベイク空間の原点を設定します。nullはUnityワールド原点を表します。</summary>
        public void Configure(Transform finiteBakedSpaceRoot)
        {
            if (bakedSpaceRoot == finiteBakedSpaceRoot)
            {
                return;
            }

            bakedSpaceRoot = finiteBakedSpaceRoot;
            NotifyChanged();
        }

        /// <summary>表示空間の位置をLight Probeが焼かれた有限空間へ変換します。</summary>
        public bool TryToBakedPosition(Vector3 displayWorldPosition, out Vector3 bakedWorldPosition)
        {
            bakedWorldPosition = default;
            if (!IsFinite(displayWorldPosition))
            {
                return false;
            }

            Vector3 local = transform.InverseTransformPoint(displayWorldPosition);
            bakedWorldPosition = bakedSpaceRoot != null
                ? bakedSpaceRoot.TransformPoint(local)
                : local;
            return IsFinite(bakedWorldPosition);
        }

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) &&
            float.IsFinite(value.y) &&
            float.IsFinite(value.z);

        private void OnEnable() => NotifyChanged();

        private void OnDisable() => NotifyChanged();

        private void OnValidate() => NotifyChanged();

        private static void NotifyChanged() => LightProbeSpaceChanged?.Invoke();
    }
}
