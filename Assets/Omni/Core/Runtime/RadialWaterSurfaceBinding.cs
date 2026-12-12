using System;
using System.Reflection;
using UnityEngine;

namespace Omni
{
    // URP Water System 3 の水面は最初の描画でインスタンシング用の Material を作る。
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu("")]
    public sealed class RadialWaterSurfaceBinding : MonoBehaviour
    {
        [SerializeField] MonoBehaviour water;
        [SerializeField] Material surfaceMaterial;
        Material previous;
        Material owned;
        FieldInfo slot;
        IDisposable cameraRegistration;

        public bool IsConfigured => water && surfaceMaterial && surfaceMaterial.shader;

        public void Configure(MonoBehaviour body, Material material)
        {
            if (water == body && surfaceMaterial == material && owned) return;
            Release();
            water = body;
            surfaceMaterial = material;
            if (isActiveAndEnabled) Install();
        }

        void OnEnable() => Install();
        void OnDisable() => Release();

        void Install()
        {
            if (!IsConfigured) return;
            cameraRegistration ??= ExternalDrawPaths.Register(() => water && water.isActiveAndEnabled
                ? ExternalDrawRequirements.CameraPacket : ExternalDrawRequirements.None);
            if (owned) return;
            slot = water.GetType().GetField("_waterMaterial", BindingFlags.Instance | BindingFlags.NonPublic);
            if (slot?.FieldType != typeof(Material))
                throw new InvalidOperationException("URP Water System surface material slot is unavailable.");
            previous = slot.GetValue(water) as Material;
            owned = new Material(previous ? previous : surfaceMaterial);
            owned.shader = surfaceMaterial.shader;
            owned.hideFlags = HideFlags.HideAndDontSave;
            owned.enableInstancing = true;
            slot.SetValue(water, owned);
        }

        void Release()
        {
            cameraRegistration?.Dispose();
            cameraRegistration = null;
            if (!owned) return;
            if (water && slot.GetValue(water) as Material == owned) slot.SetValue(water, previous);
            if (Application.isPlaying) Destroy(owned);
            else DestroyImmediate(owned);
            owned = null;
            previous = null;
        }
    }
}
