using System.Collections.Generic;
using UnityEngine;

namespace Omni
{
    /// <summary>
    /// Radial描画中だけRenderer.localBoundsをカメラ別の保守Boundsへ差し替え、描画後に完全復元するRegistryです。
    /// Galaxyなど通常MeshRendererのUnity標準カリング経路で使い、BRGのinstance dataは扱いません。
    /// </summary>
    public static class RadialRendererBoundsRegistry
    {
        private sealed class Record
        {
            internal Renderer Renderer;
            internal Bounds OriginalLocalBounds;
            internal Bounds AppliedWorldBounds;
            internal int ScopeRevision;
        }

        private const float MinimumUsableLossyScale = 1.0e-6f;
        private const float LocalBoundsPadding = 0.001f;

        private static readonly Dictionary<Renderer, Record> s_Records = new();
        private static readonly List<Renderer> s_RendererScratch = new();
        private static int s_ScopeDepth;
        private static int s_ScopeRevision;

        /// <summary>現在一時Boundsを適用しているRenderer数です。</summary>
        public static int AppliedCount => s_Records.Count;

        /// <summary>
        /// 1回のCamera描画スコープを開始します。
        /// 前のスコープが不意に残っていた場合も、ここで必ず元のBoundsへ戻します。
        /// </summary>
        public static void BeginScope()
        {
            if (s_ScopeDepth == 0)
            {
                RestoreAll();
                unchecked
                {
                    s_ScopeRevision++;
                }
            }

            s_ScopeDepth++;
        }

        /// <summary>
        /// 現在のCamera描画スコープを終了し、同スコープで適用したすべてのBoundsを復元します。
        /// </summary>
        public static void EndScope()
        {
            if (s_ScopeDepth <= 0)
            {
                RestoreAll();
                return;
            }

            s_ScopeDepth--;
            if (s_ScopeDepth == 0)
            {
                RestoreAll();
            }
        }

        /// <summary>
        /// RendererへワールドBoundsを一時適用します。適用時点のlocalBoundsを保存するため、
        /// LogicalRenderProxyRegistryなど先行経路が設定したBoundsも描画後にそのまま復元されます。
        /// </summary>
        /// <param name="renderer">一時適用先Renderer。nullならfalseです。</param>
        /// <param name="worldBounds">GPU変形後を保守的に包む有限ワールドBoundsです。</param>
        /// <returns>localBoundsへ安全に変換して適用できた場合はtrueです。</returns>
        public static bool TryApply(Renderer renderer, in Bounds worldBounds)
        {
            if (renderer == null || !IsFinite(worldBounds.center) || !IsFinite(worldBounds.extents) ||
                worldBounds.extents.x < 0.0f || worldBounds.extents.y < 0.0f ||
                worldBounds.extents.z < 0.0f ||
                !TryCreateLocalBounds(renderer.transform, in worldBounds, out Bounds localBounds))
            {
                return false;
            }

            if (!s_Records.TryGetValue(renderer, out Record record))
            {
                record = new Record
                {
                    Renderer = renderer,
                    OriginalLocalBounds = renderer.localBounds,
                    ScopeRevision = s_ScopeRevision,
                };
                s_Records.Add(renderer, record);
            }

            renderer.localBounds = localBounds;
            record.AppliedWorldBounds = worldBounds;
            record.ScopeRevision = s_ScopeRevision;
            return true;
        }

        /// <summary>指定Rendererへ適用中のBoundsを復元します。</summary>
        /// <param name="renderer">復元するRenderer。nullなら何もしません。</param>
        public static void Restore(Renderer renderer)
        {
            if (renderer == null || !s_Records.TryGetValue(renderer, out Record record))
            {
                return;
            }

            RestoreRecord(record);
            s_Records.Remove(renderer);
        }

        /// <summary>全Rendererの一時Boundsを復元します。</summary>
        /// <summary>
        /// 未完了の描画スコープを破棄して全Boundsを復元します。
        /// 例外、Camera破棄、明示準備APIの終了で次のCameraへ状態を持ち越しません。
        /// </summary>
        public static void AbortScope()
        {
            RestoreAll();
            s_ScopeDepth = 0;
        }
        public static void RestoreAll()
        {
            if (s_Records.Count == 0)
            {
                return;
            }

            s_RendererScratch.Clear();
            foreach (Renderer renderer in s_Records.Keys)
            {
                s_RendererScratch.Add(renderer);
            }

            for (int i = 0; i < s_RendererScratch.Count; i++)
            {
                Renderer renderer = s_RendererScratch[i];
                if (s_Records.TryGetValue(renderer, out Record record))
                {
                    RestoreRecord(record);
                }
            }

            s_Records.Clear();
            s_RendererScratch.Clear();
        }

        /// <summary>
        /// 現在の描画収集対象から外れたRendererだけを直ちに復元します。
        /// Camera callbackの途中で対象が破棄・無効化された場合にも、次の描画へBoundsを持ち越しません。
        /// </summary>
        /// <param name="activeRenderers">現スコープで引き続き適用するRenderer集合。nullでは全復元します。</param>
        public static void RestoreMissing(ISet<Renderer> activeRenderers)
        {
            s_RendererScratch.Clear();
            foreach (Renderer renderer in s_Records.Keys)
            {
                if (renderer == null || activeRenderers == null || !activeRenderers.Contains(renderer))
                {
                    s_RendererScratch.Add(renderer);
                }
            }

            for (int i = 0; i < s_RendererScratch.Count; i++)
            {
                Restore(s_RendererScratch[i]);
            }

            s_RendererScratch.Clear();
        }

        /// <summary>指定Rendererが一時Boundsを適用中かを返します。</summary>
        public static bool IsApplied(Renderer renderer)
        {
            return renderer != null && s_Records.ContainsKey(renderer);
        }

        /// <summary>指定Rendererへ最後に適用したワールドBoundsを返します。</summary>
        public static bool TryGetAppliedBounds(Renderer renderer, out Bounds worldBounds)
        {
            if (renderer != null && s_Records.TryGetValue(renderer, out Record record))
            {
                worldBounds = record.AppliedWorldBounds;
                return true;
            }

            worldBounds = default;
            return false;
        }

        /// <summary>現在の描画スコープrevisionを返します。</summary>
        public static int CurrentScopeRevision => s_ScopeRevision;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            RestoreAll();
            s_ScopeDepth = 0;
            s_ScopeRevision = 0;
        }

        private static bool TryCreateLocalBounds(
            Transform transform,
            in Bounds worldBounds,
            out Bounds localBounds)
        {
            localBounds = default;
            if (transform == null || !HasUsableScale(transform.lossyScale))
            {
                return false;
            }

            Vector3 minimum = worldBounds.min;
            Vector3 maximum = worldBounds.max;
            if (!IsFinite(minimum) || !IsFinite(maximum))
            {
                return false;
            }

            Vector3 localMinimum = Vector3.positiveInfinity;
            Vector3 localMaximum = Vector3.negativeInfinity;
            for (int x = 0; x < 2; x++)
            {
                for (int y = 0; y < 2; y++)
                {
                    for (int z = 0; z < 2; z++)
                    {
                        Vector3 worldPoint = new Vector3(
                            x == 0 ? minimum.x : maximum.x,
                            y == 0 ? minimum.y : maximum.y,
                            z == 0 ? minimum.z : maximum.z);
                        Vector3 localPoint = transform.InverseTransformPoint(worldPoint);
                        if (!IsFinite(localPoint))
                        {
                            return false;
                        }

                        localMinimum = Vector3.Min(localMinimum, localPoint);
                        localMaximum = Vector3.Max(localMaximum, localPoint);
                    }
                }
            }

            Vector3 localCenter = (localMinimum + localMaximum) * 0.5f;
            Vector3 localExtents = (localMaximum - localMinimum) * 0.5f;
            localExtents += new Vector3(LocalBoundsPadding, LocalBoundsPadding, LocalBoundsPadding);
            if (!IsFinite(localCenter) || !IsFinite(localExtents) ||
                localExtents.x <= 0.0f || localExtents.y <= 0.0f || localExtents.z <= 0.0f)
            {
                return false;
            }

            localBounds = new Bounds(localCenter, localExtents * 2.0f);
            return IsFinite(localBounds.center) && IsFinite(localBounds.extents);
        }

        private static void RestoreRecord(Record record)
        {
            if (record.Renderer != null)
            {
                // ResetLocalBoundsではなく保存値を戻します。先行するLogicalRenderProxyRegistryが
                // 同じ描画スコープで設定した一時Boundsを破壊しないためです。
                record.Renderer.localBounds = record.OriginalLocalBounds;
            }
        }

        private static bool HasUsableScale(Vector3 lossyScale)
        {
            return float.IsFinite(lossyScale.x) && float.IsFinite(lossyScale.y) && float.IsFinite(lossyScale.z) &&
                Mathf.Abs(lossyScale.x) >= MinimumUsableLossyScale &&
                Mathf.Abs(lossyScale.y) >= MinimumUsableLossyScale &&
                Mathf.Abs(lossyScale.z) >= MinimumUsableLossyScale;
        }

        private static bool IsFinite(Vector3 value)
        {
            return float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
        }
    }
}
