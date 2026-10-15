using System.Collections.Generic;
using Omni;
using Omni.Core;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.SceneViewRadial
{
    /// <summary>
    /// Scene View自身を圧縮基準にするための計算用RadialCameraを、Scene Viewカメラごとに保持します。
    /// 設定は選択したシーン内RadialCameraから毎描画時にコピーし、シーン側へは書き戻しません。
    /// </summary>
    [InitializeOnLoad]
    internal static class RadialGlobalEditorAnchor
    {
        private const string AnchorName = "[Omni] SceneView Radial Anchor";
        private static readonly Dictionary<EntityId, Entry> s_Entries = new();

        static RadialGlobalEditorAnchor()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        /// <summary>現在描画中のScene Viewに属するアンカーです。</summary>
        internal static RadialCamera Current
        {
            get
            {
                SceneView current = SceneView.currentDrawingSceneView;
                if (current?.camera != null)
                {
                    return Get(current.camera);
                }

                if (s_Entries.Count == 1)
                {
                    foreach (Entry entry in s_Entries.Values)
                        return entry.Driver;
                }

                return null;
            }
        }

        internal static RadialCamera Get(Camera sceneViewCamera)
        {
            if (sceneViewCamera == null)
                return null;

            EntityId id = sceneViewCamera.GetEntityId();
            return s_Entries.TryGetValue(id, out Entry entry) &&
                entry.Owner == sceneViewCamera && entry.Driver != null
                ? entry.Driver
                : null;
        }

        internal static RadialCamera Update(
            Camera sceneViewCamera, Vector3 worldPosition, float nearClipPlane,
            Omni.Logical.Scalar logicalNearClip, in RadialSettings settings)
        {
            Entry entry = EnsureCreated(sceneViewCamera);
            if (entry == null || entry.Driver == null)
                return null;

            entry.Anchor.transform.position = worldPosition;
            if (entry.Camera.nearClipPlane != nearClipPlane)
                entry.Camera.nearClipPlane = nearClipPlane;

            entry.Driver.TryApplySettings(in settings);
            // Scene Viewのhardware nearは固定floatですが、ユーザーが設定した論理Nearは
            // Logicalの固定小数点のまま保持します。hardware値から逆算するとsub-floatのNearと
            // Scene Viewごとの値が失われます。
            entry.Driver.nearClip = logicalNearClip;
            return entry.Driver;
        }

        internal static void Dispose()
        {
            foreach (Entry entry in s_Entries.Values)
                DestroyEntry(entry);
            s_Entries.Clear();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.EnteredEditMode)
                Dispose();
        }

        private static Entry EnsureCreated(Camera owner)
        {
            if (owner == null)
                return null;

            PruneDestroyedOwners();
            EntityId id = owner.GetEntityId();
            if (s_Entries.TryGetValue(id, out Entry existing) &&
                existing.Owner == owner && existing.Driver != null)
            {
                return existing;
            }

            if (existing != null)
                DestroyEntry(existing);

            var anchor = new GameObject(AnchorName)
            {
                hideFlags = HideFlags.HideAndDontSave,
            };
            Camera camera = anchor.AddComponent<Camera>();
            camera.enabled = false;
            camera.cullingMask = 0;
            RadialCamera driver = anchor.AddComponent<RadialCamera>();
            var created = new Entry(owner, anchor, camera, driver);
            s_Entries[id] = created;
            return created;
        }

        private static void PruneDestroyedOwners()
        {
            List<EntityId> stale = null;
            foreach (KeyValuePair<EntityId, Entry> pair in s_Entries)
            {
                if (pair.Value.Owner == null || pair.Value.Driver == null)
                    (stale ??= new List<EntityId>()).Add(pair.Key);
            }

            if (stale == null)
                return;

            foreach (EntityId id in stale)
            {
                DestroyEntry(s_Entries[id]);
                s_Entries.Remove(id);
            }
        }

        private static void DestroyEntry(Entry entry)
        {
            if (entry?.Anchor == null)
                return;

            if (Application.isPlaying)
                Object.Destroy(entry.Anchor);
            else
                Object.DestroyImmediate(entry.Anchor);
        }

        private sealed class Entry
        {
            internal Entry(Camera owner, GameObject anchor, Camera camera, RadialCamera driver)
            {
                Owner = owner;
                Anchor = anchor;
                Camera = camera;
                Driver = driver;
            }

            internal Camera Owner { get; }
            internal GameObject Anchor { get; }
            internal Camera Camera { get; }
            internal RadialCamera Driver { get; }
        }
    }
}
