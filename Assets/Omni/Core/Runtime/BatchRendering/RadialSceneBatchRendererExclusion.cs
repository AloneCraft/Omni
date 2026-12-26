using UnityEngine;

namespace Omni.BatchRendering
{
    /// <summary>
    /// 外部のMaterialPropertyBlockを維持するScene Renderer（Animatorがmaterialのプロパティを書くもの等）を
    /// Scene BRGの自動所有から除外し、通常のOmni Radial MeshRenderer経路へ残します。
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class RadialSceneBatchRendererExclusion : MonoBehaviour
    {
        private static System.Func<Material, bool> s_ExternalMaterialOwnership;
        private static System.Func<MeshRenderer, int, Material, bool> s_UnmappedSceneMaterial;

        /// <summary>
        /// 正本（永続Material）へ戻せないScene Materialを判定する関数を登録します（Editor側が登録）。
        /// スクリプトがEditモードで作った照明ごとの複製などはsidecarを作れないため、そのRendererだけ
        /// Scene BRGから外して通常の描画へ残します。Play準備全体を止めないためです。
        /// </summary>
        public static void RegisterUnmappedSceneMaterial(
            System.Func<MeshRenderer, int, Material, bool> predicate)
        {
            s_UnmappedSceneMaterial = predicate;
        }

        [System.NonSerialized]
        private bool m_DiagnosticLogged;

        /// <summary>
        /// 検証などが所有するMaterialを製品用Scene BRGから除外する判定を登録します。
        /// Editor側の所有権判定をRuntime assemblyへ逆向き参照せず渡す境界です。
        /// </summary>
        public static void RegisterExternalMaterialOwnership(
            System.Func<Material, bool> ownership)
        {
            s_ExternalMaterialOwnership = ownership;
        }

        /// <summary>有効なマーカー、恒等の印（<see cref="Omni.RadialIdentityWarp"/>）、または外部所有Materialを持つRendererを除外します。</summary>
        /// <param name="renderer">Scene BRGの自動収集候補。nullは除外対象外です。</param>
        internal static bool IsExcluded(MeshRenderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            // 長い三角形の視点の近くを毎回作り直す Patch は形が変わり続けるので、Scene BRG には載せません。
            if (Omni.OmniNearPatch.IsPatchRenderer(renderer))
            {
                return true;
            }

            // 恒等の印はRendererごとのMaterialPropertyBlockで描くため、Scene BRGには載せません。
            if (Omni.RadialIdentityWarp.IsApplied(renderer))
            {
                return true;
            }

            // LODGroupが管理するRendererはUnityのLOD選択とCrossFadeを維持するためScene BRGへ移しません。
            if (IsControlledByLodGroup(renderer))
            {
                return true;
            }

            if (s_ExternalMaterialOwnership != null)
            {
                Material[] materials = renderer.sharedMaterials;
                for (int index = 0; materials != null && index < materials.Length; index++)
                {
                    Material material = materials[index];
                    if (material != null && s_ExternalMaterialOwnership(material))
                    {
                        return true;
                    }
                }
            }

            // 通常の地形にはマーカーがありません。存在確認専用APIで、
            // Editor Playのmissing-component診断オブジェクトを要求しません。
            // 印の有効は、Rendererの構成として判定します。isActiveAndEnabledだと、GameObjectを一時的に
            // 非アクティブにした間だけ除外が外れ、Scene BRGの候補へ戻ってsidecarの無いMaterialで
            // Activationが止まります（SpeedTreeの木を非表示にしたとき）。
            if (!renderer.TryGetComponent(out RadialSceneBatchRendererExclusion marker) ||
                !marker.enabled)
            {
                // マーカーが無くても、外部のMaterialPropertyBlock（Animatorがmaterial.*を書く等）を
                // 持つRendererはBRGで表現できないので、そのRendererだけ通常のMeshRenderer経路へ残します。
                if (HasExternalPropertyBlock(renderer))
                {
                    LogNativeExclusionOnce(renderer,
                        "has an external MaterialPropertyBlock");
                    return true;
                }

                // 除外されない大多数のRendererも毎回ここを通るので、sharedMaterialsの配列を確保せず一時リストで読みます。
                renderer.GetSharedMaterials(s_MaterialScratch);
                try
                {
                    if (HasUnmappedSceneMaterial(renderer, s_MaterialScratch))
                    {
                        LogNativeExclusionOnce(renderer,
                            "uses a Material that is not a persistent asset (for example a per-light copy made by a script)");
                        return true;
                    }

                    if (UsesSrpBatcherIncompatibleShader(s_MaterialScratch))
                    {
                        LogNativeExclusionOnce(renderer,
                            "uses a Shader that is not SRP Batcher compatible (BatchRendererGroup rejects its draw commands)");
                        return true;
                    }
                }
                finally
                {
                    s_MaterialScratch.Clear();
                }

                return false;
            }

            marker.LogExclusionOnce(renderer);
            return true;
        }

        /// <summary>
        /// SRP Batcherに対応しないShader（Material propertyがUnityPerMaterialの外のcbufferにある）の名前です。
        /// BatchRendererGroupはこれらのDraw Commandを拒否して何も描かないため、使うRendererはScene BRGへ載せません。
        /// URPのSpeedTree（_WindQuality、_Cutoff、_Color）とそのRadial版です。名前から推測せず、完全一致で判定します。
        /// </summary>
        private static readonly System.Collections.Generic.HashSet<string> s_SrpBatcherIncompatibleShaderNames =
            new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal)
            {
                "Universal Render Pipeline/Nature/SpeedTree7",
                "Universal Render Pipeline/Nature/SpeedTree7 Billboard",
                "Universal Render Pipeline/Nature/SpeedTree8",
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7",
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree7Billboard",
                "Omni/Radial/com.unity.render-pipelines.universal/Shaders/Nature/SpeedTree8",
            };

        /// <summary>
        /// Shaderごとの判定結果です。<see cref="Shader"/>の名前は読むたびに文字列を確保するので、Shaderごとに1回だけ
        /// 名前を照合して覚えます（ドメインの再読み込みで消えます）。対象はURPパッケージとその生成版の固定名です。
        /// Editorで既存のShaderの<c>Shader "..."</c>行を書き換えて対象名へ変えた場合だけは、再読み込みまで反映しません。
        /// </summary>
        private static readonly System.Collections.Generic.Dictionary<Shader, bool> s_SrpBatcherIncompatibleByShader =
            new System.Collections.Generic.Dictionary<Shader, bool>();

        /// <summary>
        /// <see cref="IsExcluded"/>の材質走査で使い回す一時リストです（メインスレッド専用）。
        /// 登録された判定関数の中から<see cref="IsExcluded"/>を呼び返してはいけません。
        /// </summary>
        private static readonly System.Collections.Generic.List<Material> s_MaterialScratch =
            new System.Collections.Generic.List<Material>(4);

        private static bool UsesSrpBatcherIncompatibleShader(System.Collections.Generic.List<Material> materials)
        {
            for (int index = 0; index < materials.Count; index++)
            {
                Material material = materials[index];
                if (material == null)
                {
                    continue;
                }

                Shader shader = material.shader;
                if (shader == null)
                {
                    continue;
                }

                if (!s_SrpBatcherIncompatibleByShader.TryGetValue(shader, out bool incompatible))
                {
                    incompatible = s_SrpBatcherIncompatibleShaderNames.Contains(shader.name);
                    s_SrpBatcherIncompatibleByShader.Add(shader, incompatible);
                }

                if (incompatible)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 明示登録されていないRendererが、少なくとも1つ描画可能なMaterialを持つかを返します。
        /// MeshCollider用に残された無効Rendererのnull slotをBRG候補へ入れません。
        /// </summary>
        private static bool IsControlledByLodGroup(MeshRenderer renderer)
        {
            for (Transform current = renderer.transform; current != null; current = current.parent)
            {
                if (!current.TryGetComponent<LODGroup>(out LODGroup group))
                {
                    continue;
                }

                LOD[] lods = group.GetLODs();
                for (int i = 0; i < lods.Length; i++)
                {
                    Renderer[] renderers = lods[i].renderers;
                    if (renderers == null)
                    {
                        continue;
                    }

                    for (int j = 0; j < renderers.Length; j++)
                    {
                        if (ReferenceEquals(renderers[j], renderer))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        internal static bool HasAutomaticDrawMaterial(MeshRenderer renderer)
        {
            if (renderer == null)
            {
                return false;
            }

            Material[] materials = renderer.sharedMaterials;
            for (int index = 0; materials != null && index < materials.Length; index++)
            {
                if (materials[index] != null)
                {
                    return true;
                }
            }

            return false;
        }

        private void OnEnable()
        {
            RequestRendererReevaluation();
        }

        private void OnDisable()
        {
            RequestRendererReevaluation();
        }

        private void OnValidate()
        {
#if UNITY_EDITOR
            // Unity forbids adding the hidden BRG driver while an OnValidate callback is
            // restoring serialized objects. Defer the rebuild to the next editor update;
            // deduplication also prevents a scene load from queuing one callback per marker.
            UnityEditor.EditorApplication.delayCall -= RequestRendererReevaluation;
            UnityEditor.EditorApplication.delayCall += RequestRendererReevaluation;
#else
            RequestRendererReevaluation();
#endif
        }

        private void LogExclusionOnce(MeshRenderer renderer)
        {
            if (m_DiagnosticLogged)
            {
                return;
            }

            m_DiagnosticLogged = true;
            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            ulong ownerEntityId = EntityId.ToULong(renderer.gameObject.GetEntityId());
            Debug.Log(
                $"[Omni][Scene BRG] {renderer.name} is excluded by " +
                $"{nameof(RadialSceneBatchRendererExclusion)} and remains on the native Radial renderer path. " +
                $"rendererEntityId={entityId}, ownerEntityId={ownerEntityId}, " +
                $"backendGeneration={RadialSceneBatchRendererService.BackendGeneration}.",
                renderer);
        }

        private static readonly System.Collections.Generic.HashSet<ulong> s_ExternalPropertyBlockLogged =
            new System.Collections.Generic.HashSet<ulong>();

        /// <summary>
        /// Omniが配ったもの以外のMaterialPropertyBlockを持つかを返します。条件はBRG構築時の
        /// 失敗判定（<c>RadialSceneBatchBackend.Build</c>）と同じで、明示登録されたRendererは除きます。
        /// 比較表示の複製はwarpの対象から外して値を持たせるので除きます。BRGが所有するRendererも同じ印が
        /// 付きますが、そちらは外の値として扱います。
        /// </summary>
        internal static bool HasExternalPropertyBlock(MeshRenderer renderer)
        {
            return renderer != null && renderer.HasPropertyBlock() &&
                !RadialBatchRendererRegistry.TryGetValues(renderer, out _) &&
                !RadialGlobalRenderSystem.IsOmniOwnedPropertyBlock(renderer) &&
                (!RadialGlobalRenderSystem.IsWarpExcluded(renderer) ||
                 RadialRendererSuppressionRegistry.IsPersistentlySuppressed(renderer));
        }

        private static bool HasUnmappedSceneMaterial(MeshRenderer renderer,
            System.Collections.Generic.List<Material> materials)
        {
            System.Func<MeshRenderer, int, Material, bool> unmapped = s_UnmappedSceneMaterial;
            if (unmapped == null)
            {
                return false;
            }

            for (int index = 0; index < materials.Count; index++)
            {
                if (materials[index] != null && unmapped(renderer, index, materials[index]))
                {
                    return true;
                }
            }

            return false;
        }

        private static readonly System.Collections.Generic.HashSet<string> s_UnpreparedMaterialLogged =
            new System.Collections.Generic.HashSet<string>(System.StringComparer.Ordinal);

        /// <summary>
        /// BRG用のMaterialが無いため通常の描画へ残したことを、Materialの名前ごとに1回だけ知らせます。
        /// Renderer.materialの複製は同じ名前なので、多数のRendererが使っても1回です。
        /// </summary>
        internal static void LogUnpreparedMaterialOnce(MeshRenderer renderer, Material material)
        {
            string name = material != null ? material.name : "<null>";
            if (!s_UnpreparedMaterialLogged.Add(name))
            {
                return;
            }

            Debug.Log(
                $"[Omni][Scene BRG] {renderer.name} uses the Material \"{name}\", which has no BRG Material, and remains on " +
                "the native Radial renderer path. Other renderers that use a Material of this name are treated the same way. " +
                "To batch them, assign a persistent Material asset that a build Scene references.",
                renderer);
        }

        /// <param name="once">知らせを1回にまとめる単位です。省略するとRendererごとに知らせます。</param>
        internal static void LogNativeExclusionOnce(MeshRenderer renderer, string cause, Object once = null)
        {
            ulong entityId = EntityId.ToULong(renderer.GetEntityId());
            if (!s_ExternalPropertyBlockLogged.Add(once != null ? EntityId.ToULong(once.GetEntityId()) : entityId))
            {
                return;
            }

            Debug.Log(
                $"[Omni][Scene BRG] {renderer.name} {cause} and remains on " +
                $"the native Radial renderer path. rendererEntityId={entityId}, " +
                $"backendGeneration={RadialSceneBatchRendererService.BackendGeneration}.",
                renderer);
        }

        private static void RequestRendererReevaluation()
        {
            RadialSceneBatchRendererService.RequestRebuild();
            RadialGlobalRenderSystem.MarkDirty();
        }
    }
}
