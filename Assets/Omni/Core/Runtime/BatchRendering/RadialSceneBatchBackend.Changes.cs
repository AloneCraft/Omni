using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    internal sealed unsafe partial class RadialSceneBatchBackend
    {
        /// <summary>1回の見比べで、よく変わる設定を確かめるslot数の下限です。enabledは毎回すべて確かめます。</summary>
        private const int SettingScanMinimum = 4096;

        /// <summary>1回の見比べで、変える機会が少ない設定まで確かめるslot数の下限です。</summary>
        private const int DetailedSettingScanMinimum = 256;

        /// <summary>すべてのslotを確かめ終えるまでの回数の上限です。</summary>
        private const int SettingScanSweep = 8;

        /// <summary>
        /// residentを作った時の、元Rendererの設定です。BRGは作った時の値で描くので、今の設定と見比べて
        /// 実行中の変更を見つけます。Meshは<see cref="m_MeshByResident"/>が持ちます。
        /// </summary>
        private struct ResidentSettings
        {
            public GameObject GameObject;
            public MeshFilter Filter;
            public Material FirstMaterial;

            /// <summary>Materialが1つでないときだけ、全slotのMaterialを持ちます。</summary>
            public Material[] Materials;
            public uint RenderingLayerMask;
            public ShadowCastingMode Shadows;
            public int Layer;
            public bool Enabled;
            public bool ReceiveShadows;
            public bool HasPropertyBlock;

            /// <summary>明示登録です。Meshなどの変更は登録の持ち主がMarkDirtyで知らせます。</summary>
            public bool Registered;
        }

        private ResidentSettings[] m_SettingsByResident = Array.Empty<ResidentSettings>();
        private int m_SettingScanCursor;
        private int m_DetailedSettingScanCursor;
        private readonly List<Material> m_SettingMaterials = new(4);
        private readonly HashSet<Material> m_RebindMaterials = new();

        private void CaptureResidentSettings(int resident, MeshRenderer renderer)
        {
            if (ReferenceEquals(renderer, null))
            {
                m_SettingsByResident[resident] = default;
                return;
            }

            renderer.GetSharedMaterials(m_SettingMaterials);
            GameObject owner = renderer.gameObject;
            m_SettingsByResident[resident] = new ResidentSettings
            {
                GameObject = owner,
                Filter = renderer.GetComponent<MeshFilter>(),
                FirstMaterial = m_SettingMaterials.Count > 0 ? m_SettingMaterials[0] : null,
                Materials = m_SettingMaterials.Count == 1 ? null : m_SettingMaterials.ToArray(),
                RenderingLayerMask = renderer.renderingLayerMask,
                Shadows = renderer.shadowCastingMode,
                Layer = owner.layer,
                Enabled = renderer.enabled,
                ReceiveShadows = renderer.receiveShadows,
                HasPropertyBlock = renderer.HasPropertyBlock(),
                Registered = RadialBatchRendererRegistry.TryGetValues(renderer, out _)
            };
            m_SettingMaterials.Clear();
        }

        /// <summary>
        /// 元のRendererと共有Materialへの変更を見つけます。enabledは表示だけを切り替え、共有Materialの値は
        /// BRG用の複製へ写します。batchの分け方が変わる設定は、そのRendererだけをBRGから外す要求を出します。
        /// 外したRendererは、通常の描画がいまの設定で描きます。
        /// </summary>
        /// <returns>BRGから外す要求を出したらtrueです。</returns>
        internal bool DetectSourceChanges()
        {
            int count = m_RendererByResident.Length - 1;
            if (!IsActive || m_Disposed || count <= 0)
            {
                return false;
            }

            m_RebindMaterials.Clear();
            m_RuntimeMaterialCache?.SyncSharedProperties(m_LightmapMaterialCache, m_RebindMaterials);

            int budget = AdvanceSettingScan(count, SettingScanMinimum, ref m_SettingScanCursor, out int cursor);
            int detailedBudget = AdvanceSettingScan(
                count, DetailedSettingScanMinimum, ref m_DetailedSettingScanCursor, out int detailedCursor);
            bool removalRequested = false;
            for (int resident = 1; resident <= count; resident++)
            {
                MeshRenderer renderer = m_RendererByResident[resident];
                if (ReferenceEquals(renderer, null))
                {
                    continue;
                }

                if (renderer == null)
                {
                    RequestDestroyedRendererRemoval(resident);
                    removalRequested = true;
                    continue;
                }

                ref ResidentSettings settings = ref m_SettingsByResident[resident];
                bool enabled = renderer.enabled;
                if (settings.Enabled != enabled)
                {
                    settings.Enabled = enabled;
                    SetResidentVisibility(resident, renderer, settings.GameObject.activeInHierarchy);
                }

                if (settings.Registered)
                {
                    continue;
                }

                // 見えない間の設定の変更は、見えるようになった回で見つけます。Materialの作り直しが要る変更は、
                // 古い複製を残さないように、見えないRendererも外します。
                bool changed = m_RebindMaterials.Count > 0 && UsesRebindMaterial(in settings);
                bool detailed = IsInScan(resident, detailedCursor, detailedBudget, count);
                if (!changed &&
                    (detailed || IsInScan(resident, cursor, budget, count)) &&
                    m_Instances[resident].Enabled != 0)
                {
                    changed = HasSettingChanged(renderer, ref settings, m_MeshByResident[resident], detailed);
                }

                if (changed)
                {
                    if (RadialBatchRendererRegistry.TryGetValues(renderer, out _))
                    {
                        // residentになった後で明示登録されました。以後の変更は登録の持ち主が知らせます。
                        settings.Registered = true;
                        continue;
                    }

                    RadialSceneBatchRendererService.RequestKnownMembershipRemoval(
                        EntityId.ToULong(renderer.GetEntityId()));
                    removalRequested = true;
                }
            }

            return removalRequested;
        }

        /// <summary>
        /// 1回に確かめるslotの範囲を進め、数を返します。Rendererが多いSceneでは、数回に分けて全slotを確かめます。
        /// </summary>
        private static int AdvanceSettingScan(int count, int minimum, ref int position, out int cursor)
        {
            int budget = Math.Min(count, Math.Max(minimum, (count + SettingScanSweep - 1) / SettingScanSweep));
            cursor = position % count;
            position = (cursor + budget) % count;
            return budget;
        }

        private static bool IsInScan(int resident, int cursor, int budget, int count)
        {
            int distance = resident - 1 - cursor;
            return (distance >= 0 ? distance : distance + count) < budget;
        }

        /// <summary>
        /// batchの分け方や描くMeshが、residentを作った時から変わったかを返します。実行中に変える機会が少ない
        /// 値は、<paramref name="detailed"/>の回だけ確かめます。
        /// </summary>
        private bool HasSettingChanged(
            MeshRenderer renderer,
            ref ResidentSettings settings,
            Mesh mesh,
            bool detailed)
        {
            Material first = renderer.sharedMaterial;
            Mesh currentMesh = settings.Filter != null ? settings.Filter.sharedMesh : null;
            if (IsDifferent(first, settings.FirstMaterial) ||
                IsDifferent(currentMesh, mesh) ||
                settings.GameObject.layer != settings.Layer ||
                renderer.shadowCastingMode != settings.Shadows)
            {
                return true;
            }

            if (renderer.HasPropertyBlock() && (detailed || !settings.HasPropertyBlock))
            {
                if (RadialSceneBatchRendererExclusion.HasExternalPropertyBlock(renderer))
                {
                    return true;
                }

                settings.HasPropertyBlock = true;
            }

            return detailed &&
                (renderer.receiveShadows != settings.ReceiveShadows ||
                 renderer.renderingLayerMask != settings.RenderingLayerMask ||
                 HasMaterialListChanged(renderer, in settings));
        }

        /// <summary>大多数の変わらない値は、参照の比較だけで済ませます。</summary>
        private static bool IsDifferent(UnityEngine.Object left, UnityEngine.Object right) =>
            !ReferenceEquals(left, right) && left != right;

        private bool UsesRebindMaterial(in ResidentSettings settings)
        {
            if (settings.Materials == null)
            {
                return m_RebindMaterials.Contains(settings.FirstMaterial);
            }

            foreach (Material material in settings.Materials)
            {
                if (m_RebindMaterials.Contains(material))
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasMaterialListChanged(MeshRenderer renderer, in ResidentSettings settings)
        {
            renderer.GetSharedMaterials(m_SettingMaterials);
            bool changed = m_SettingMaterials.Count != (settings.Materials?.Length ?? 1);
            for (int index = 1; !changed && index < m_SettingMaterials.Count; index++)
            {
                changed = IsDifferent(m_SettingMaterials[index], settings.Materials[index]);
            }

            m_SettingMaterials.Clear();
            return changed;
        }
    }
}
