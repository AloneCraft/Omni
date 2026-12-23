using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Omni
{
    /// <summary>
    /// URP の <c>SharedDecalEntityManager</c> が破棄・再作成される際に発生する
    /// <see cref="DecalProjector"/> の登録漏れ（旧 ID 衝突）を防ぐランタイム保護です。
    /// <para>
    /// URP 17.6 / 17.7 の <c>SharedDecalEntityManager.Dispose()</c> は既存
    /// <see cref="DecalProjector"/> が保持する <c>decalEntity</c>（<c>index</c>/<c>version</c>）を
    /// リセットしません。そのため直後の <c>Get()</c> で新しい <c>DecalEntityManager</c> を構築する際、
    /// 先行登録された別の投影体に割り当てられた <c>{index, version}</c> と旧 ID が偶然一致すると
    /// <c>IsValid</c> が <c>true</c> を返して登録がスキップされ、デカールが一部消失します。
    /// 本保護は (1) マネージャ破棄直後の事前 ID リセット、(2) 新マネージャ観測時の登録漏れ修復の
    /// 二段で登録整合性を維持します。
    /// </para>
    /// </summary>
    internal static class OmniDecalEntityGuard
    {
        private const BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly FieldInfo s_SharedManagerField =
            typeof(DecalRendererFeature).GetField("sharedDecalEntityManager", StaticFlags);
        private static readonly FieldInfo s_ManagerField =
            s_SharedManagerField?.FieldType.GetField("m_DecalEntityManager", InstanceFlags);
        private static readonly FieldInfo s_ChunksField =
            s_ManagerField?.FieldType.GetField("entityChunks", InstanceFlags);
        private static readonly Type s_ChunkType =
            s_ChunksField?.FieldType.GetGenericArguments().SingleOrDefault();
        private static readonly FieldInfo s_ProjectorsField =
            s_ChunkType?.GetField("decalProjectors", InstanceFlags);
        private static readonly PropertyInfo s_CountProperty =
            s_ChunkType?.GetProperty("count", InstanceFlags);
        private static readonly PropertyInfo s_EntityProperty =
            typeof(DecalProjector).GetProperty("decalEntity", InstanceFlags);
        private static readonly FieldInfo s_EntityVersionField =
            s_EntityProperty?.PropertyType.GetField("version", InstanceFlags);
        private static readonly FieldInfo s_EntityIndexField =
            s_EntityProperty?.PropertyType.GetField("index", InstanceFlags);
        private static readonly MethodInfo s_OnDecalAddMethod =
            s_SharedManagerField?.FieldType.GetMethod("OnDecalAdd", InstanceFlags);
        private static readonly object s_EmptyEntity =
            s_EntityProperty != null ? Activator.CreateInstance(s_EntityProperty.PropertyType) : null;

        private static readonly bool s_IsSupported =
            s_SharedManagerField != null &&
            s_ManagerField != null &&
            s_ChunksField != null &&
            s_ProjectorsField != null &&
            s_CountProperty != null &&
            s_EntityProperty != null &&
            s_EntityVersionField != null &&
            s_EntityIndexField != null &&
            s_OnDecalAddMethod != null &&
            s_EmptyEntity != null;

        private static object s_ObservedManager;
        private static bool s_PendingInitialNullSweep = true;

        /// <summary>
        /// カメラ描画開始前に URP の <c>SharedDecalEntityManager</c> の世代変化を監視し、
        /// 旧 ID 衝突による <see cref="DecalProjector"/> の登録漏れを防ぎます。
        /// </summary>
        /// <returns>リセットまたは再登録を行った投影体の件数。</returns>
        internal static int EnsureRegistered()
        {
            if (!s_IsSupported)
                return 0;

            object shared = s_SharedManagerField.GetValue(null);
            if (shared == null)
                return 0;

            object manager = s_ManagerField.GetValue(shared);
            if (manager == null)
            {
                if (s_ObservedManager == null && !s_PendingInitialNullSweep)
                    return 0;

                s_ObservedManager = null;
                s_PendingInitialNullSweep = false;
                return ResetStaleProjectorEntities();
            }

            if (ReferenceEquals(manager, s_ObservedManager))
                return 0;

            s_ObservedManager = manager;
            s_PendingInitialNullSweep = false;
            return RepairMissingRegistrations(shared, manager);
        }

        /// <summary>
        /// URP が描く対象として登録した <see cref="DecalProjector"/> を集めます。<c>FindObjectsByType</c> は、投影体が無くても
        /// Scene の全 <see cref="MonoBehaviour"/> を調べるため、毎フレームは使いません。
        /// 削除直後の古い要素や無効な投影体も混ざるので、使う側で有効かどうかを確かめます。
        /// </summary>
        internal static void CollectProjectors(List<DecalProjector> projectors)
        {
            projectors.Clear();
            object shared = s_IsSupported ? s_SharedManagerField.GetValue(null) : null;
            object manager = shared != null ? s_ManagerField.GetValue(shared) : null;
            if (manager == null || s_ChunksField.GetValue(manager) is not IList chunks)
            {
                // URP はデカールを描く最初のカメラの描画中に登録先を作る。最初のフレームから範囲を合わせるため、その時だけ検索する。
                projectors.AddRange(UnityEngine.Object.FindObjectsByType<DecalProjector>());
                return;
            }

            for (int i = 0; i < chunks.Count; i++)
            {
                object chunk = chunks[i];
                if (chunk == null || s_ProjectorsField.GetValue(chunk) is not DecalProjector[] registered)
                    continue;

                for (int j = 0; j < registered.Length; j++)
                {
                    if (registered[j] != null)
                        projectors.Add(registered[j]);
                }
            }
        }

        /// <summary>カメラの Renderer に有効な Decal の機能があり、URP がこのカメラへデカールを描くかを返します。</summary>
        internal static bool DrawsDecals(Camera camera)
        {
            if (!OmniCameraRenderingPath.TryGetUniversalRendererData(camera, out _, out UniversalRendererData data))
                return false;

            List<ScriptableRendererFeature> features = data.rendererFeatures;
            for (int i = 0; i < features.Count; i++)
            {
                if (features[i] is DecalRendererFeature feature && feature != null && feature.isActive)
                    return true;
            }

            return false;
        }

        private static int ResetStaleProjectorEntities()
        {
            DecalProjector[] projectors = UnityEngine.Object.FindObjectsByType<DecalProjector>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            int resetCount = 0;
            for (int i = 0; i < projectors.Length; i++)
            {
                DecalProjector projector = projectors[i];
                if (projector == null)
                    continue;

                object current = s_EntityProperty.GetValue(projector);
                if (current == null)
                    continue;

                int version = (int)s_EntityVersionField.GetValue(current);
                int index = (int)s_EntityIndexField.GetValue(current);
                if (version != 0 || index != 0)
                {
                    s_EntityProperty.SetValue(projector, s_EmptyEntity);
                    resetCount++;
                }
            }

            return resetCount;
        }

        private static int RepairMissingRegistrations(object shared, object manager)
        {
            var registered = new HashSet<DecalProjector>();
            var chunks = (IEnumerable)s_ChunksField.GetValue(manager);
            if (chunks != null)
            {
                foreach (object chunk in chunks)
                {
                    if (chunk == null)
                        continue;

                    var chunkProjectors = (DecalProjector[])s_ProjectorsField.GetValue(chunk);
                    int count = (int)s_CountProperty.GetValue(chunk);
                    if (chunkProjectors == null)
                        continue;

                    int limit = Math.Min(count, chunkProjectors.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        DecalProjector p = chunkProjectors[i];
                        if (p != null)
                            registered.Add(p);
                    }
                }
            }

            DecalProjector[] projectors = UnityEngine.Object.FindObjectsByType<DecalProjector>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            int repairedCount = 0;
            for (int i = 0; i < projectors.Length; i++)
            {
                DecalProjector projector = projectors[i];
                if (projector == null || registered.Contains(projector))
                    continue;

                if (projector.isActiveAndEnabled)
                {
                    // 旧 ID のまま OnDecalRemove を呼ぶと新マネージャ上の別投影体を誤削除するため、
                    // ID を空へ戻してから登録だけを通知します。
                    s_EntityProperty.SetValue(projector, s_EmptyEntity);
                    s_OnDecalAddMethod.Invoke(shared, new object[] { projector });
                    repairedCount++;
                }
                else
                {
                    // 非アクティブな投影体も旧 ID を持ち越さないよう空へ戻しておきます。
                    object current = s_EntityProperty.GetValue(projector);
                    if (current != null &&
                        ((int)s_EntityVersionField.GetValue(current) != 0 ||
                         (int)s_EntityIndexField.GetValue(current) != 0))
                    {
                        s_EntityProperty.SetValue(projector, s_EmptyEntity);
                        repairedCount++;
                    }
                }
            }

            return repairedCount;
        }

        internal static void ResetObserverForTests()
        {
            s_ObservedManager = null;
            s_PendingInitialNullSweep = true;
        }
    }
}
