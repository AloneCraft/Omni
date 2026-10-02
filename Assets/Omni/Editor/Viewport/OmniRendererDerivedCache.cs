using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omni.Editor.Viewport
{
    /// <summary>
    /// Rendererの姿勢から導出される値（物理Bounds、外接球など）が依存する入力を、1か所に集めた鍵です。
    /// </summary>
    /// <remarks>
    /// 導出値のキャッシュが古くなる事故は、「鍵に入れ忘れた入力」で起きます。入力の追加・変更は
    /// この構造体だけで行い、各キャッシュには鍵の中身を書かせません（責務の分離）。
    /// <list type="bullet">
    /// <item>Logical値の世代（<see cref="Omni.Logical.Transform.Generation"/>）。論理位置・基底・Scaleの書込みで進みます。</item>
    /// <item>親Transformと、Unityのlocal-to-world行列。階層の付け替えと、float側の姿勢変化です。</item>
    /// <item>局所Bounds。呼び出し側が選んだ正本（登録済みBoundsなど）の値そのものを鍵に含めます。</item>
    /// <item>物理安全域の上限とモード。判定結果が変わるため鍵に含めます。</item>
    /// </list>
    /// 階層・コレクションの構造変更、Scene、Play、Undo、アセンブリ再読込は、鍵ではなく
    /// <see cref="OmniRendererDerivedCaches"/>が全キャッシュをまとめて破棄します。
    /// </remarks>
    internal readonly struct RendererPoseKey : IEquatable<RendererPoseKey>
    {
        private readonly ulong m_Generation;
        private readonly Transform m_Parent;
        private readonly Matrix4x4 m_LocalToWorld;
        private readonly Bounds m_LocalBounds;
        private readonly float m_SafetyLimit;
        private readonly Omni.Logical.PhysicalSafetyMode m_SafetyMode;

        private RendererPoseKey(Renderer renderer, in Bounds localBounds)
        {
            Transform transform = renderer.transform;
            m_Generation = Omni.Logical.Transform.Generation;
            m_Parent = transform.parent;
            m_LocalToWorld = transform.localToWorldMatrix;
            m_LocalBounds = localBounds;
            m_SafetyLimit = Omni.Logical.PhysicalSafety.Limit;
            m_SafetyMode = Omni.Logical.PhysicalSafety.Mode;
        }

        internal static RendererPoseKey Capture(Renderer renderer, in Bounds localBounds) =>
            new(renderer, in localBounds);

        public bool Equals(RendererPoseKey other)
        {
            return m_Generation == other.m_Generation &&
                m_Parent == other.m_Parent &&
                m_SafetyLimit.Equals(other.m_SafetyLimit) &&
                m_SafetyMode == other.m_SafetyMode &&
                m_LocalToWorld.Equals(other.m_LocalToWorld) &&
                m_LocalBounds.Equals(other.m_LocalBounds);
        }

        public override bool Equals(object obj) => obj is RendererPoseKey other && Equals(other);

        public override int GetHashCode() => m_Generation.GetHashCode();
    }

    /// <summary>
    /// <see cref="OmniRendererDerivedCache{TValue}"/>を全部まとめて破棄する構造変更の入口です。
    /// </summary>
    /// <remarks>
    /// 鍵（<see cref="RendererPoseKey"/>）では検出できない変更を、イベントで取りこぼさないための
    /// 第2の安全網です。再計算は一度だけ（結果は同じ値）なので、迷ったら破棄する側へ倒します。
    /// </remarks>
    [InitializeOnLoad]
    internal static class OmniRendererDerivedCaches
    {
        private static readonly List<IDerivedCache> s_Caches = new();

        /// <summary>
        /// 診断用に、キャッシュ命中のたびに再計算して一致を検証します。不一致は<see cref="VerificationFailures"/>へ
        /// 数え、<c>Debug.LogError</c>します。通常はfalseです（EditModeテストが有効にします）。
        /// </summary>
        internal static bool VerifyHits { get; set; }

        internal static int VerificationFailures { get; set; }

        static OmniRendererDerivedCaches()
        {
            AssemblyReloadEvents.beforeAssemblyReload += ClearAll;
            EditorApplication.playModeStateChanged += _ => ClearAll();
            Undo.undoRedoPerformed += ClearAll;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += (_, _) => ClearAll();
            UnityEditor.SceneManagement.EditorSceneManager.sceneClosed += _ => ClearAll();
            Omni.Logical.Transform.RenderHierarchyChanged += _ => ClearAll();
            Omni.Logical.Transform.CollectionsChanged += ClearAll;
        }

        internal static void Register(IDerivedCache cache)
        {
            s_Caches.Add(cache);
        }

        internal static void ClearAll()
        {
            for (int i = 0; i < s_Caches.Count; i++)
            {
                s_Caches[i].Clear();
            }
        }

        internal interface IDerivedCache
        {
            void Clear();
        }
    }

    /// <summary>
    /// Rendererごとの導出値を、<see cref="RendererPoseKey"/>が同じ間だけ再利用するキャッシュです。
    /// </summary>
    /// <remarks>
    /// 責務: 鍵の比較・保持・破棄はこのクラス、値の計算は呼び出し側の純関数
    /// （<see cref="ComputeDelegate"/>）に分けます。計算関数は「Rendererのtransform・渡された局所Bounds・
    /// 物理安全域設定」だけから値を決めなければならず、他の状態（Camera、Selection、時刻など）に
    /// 依存する値はこのキャッシュへ入れません。依存を増やす場合は<see cref="RendererPoseKey"/>へ足します。
    /// 失敗（計算がfalse）の結果も同じ鍵でキャッシュします。
    /// </remarks>
    internal sealed class OmniRendererDerivedCache<TValue> : OmniRendererDerivedCaches.IDerivedCache
    {
        /// <summary>鍵が変わったときだけ呼ばれる、副作用の無い計算です。</summary>
        internal delegate bool ComputeDelegate(Renderer renderer, in Bounds localBounds, out TValue value);

        private struct Entry
        {
            internal RendererPoseKey Key;
            internal bool Ok;
            internal TValue Value;
        }

        private readonly Dictionary<Renderer, Entry> m_Entries = new();
        private readonly ComputeDelegate m_Compute;
        private readonly Func<TValue, TValue, bool> m_ValueEquals;

        /// <param name="compute">鍵が変わったときの計算。</param>
        /// <param name="valueEquals">検証モードで、再計算した値と命中した値の一致を判定します（省略可）。</param>
        internal OmniRendererDerivedCache(
            ComputeDelegate compute,
            Func<TValue, TValue, bool> valueEquals = null)
        {
            m_Compute = compute ?? throw new ArgumentNullException(nameof(compute));
            m_ValueEquals = valueEquals;
            OmniRendererDerivedCaches.Register(this);
        }

        internal int Count => m_Entries.Count;

        internal long HitCount { get; private set; }

        internal long MissCount { get; private set; }

        /// <summary>
        /// 導出値を返します。戻り値は計算の成否で、値は鍵が同じなら前回の結果です。
        /// </summary>
        internal bool TryGet(Renderer renderer, in Bounds localBounds, out TValue value)
        {
            value = default;
            if (renderer == null)
            {
                return false;
            }

            RendererPoseKey key = RendererPoseKey.Capture(renderer, in localBounds);
            if (m_Entries.TryGetValue(renderer, out Entry cached) && cached.Key.Equals(key))
            {
                HitCount++;
                if (OmniRendererDerivedCaches.VerifyHits)
                {
                    VerifyHit(renderer, in localBounds, in cached);
                }

                value = cached.Value;
                return cached.Ok;
            }

            MissCount++;
            bool ok = m_Compute(renderer, in localBounds, out value);
            m_Entries[renderer] = new Entry { Key = key, Ok = ok, Value = value };
            return ok;
        }

        /// <summary>
        /// 破棄済みRendererの項目が溜まらないよう、対象数に対して多すぎるときは作り直します。
        /// </summary>
        internal void TrimTo(int liveRendererCount)
        {
            if (m_Entries.Count > (liveRendererCount * 2) + 64)
            {
                m_Entries.Clear();
            }
        }

        public void Clear()
        {
            m_Entries.Clear();
        }

        private void VerifyHit(Renderer renderer, in Bounds localBounds, in Entry cached)
        {
            bool ok = m_Compute(renderer, in localBounds, out TValue fresh);
            bool same = ok == cached.Ok &&
                (!ok || m_ValueEquals == null || m_ValueEquals(fresh, cached.Value));
            if (!same)
            {
                OmniRendererDerivedCaches.VerificationFailures++;
                Debug.LogError(
                    "[Omni] A renderer-derived cache returned a stale value for '" + renderer.name +
                    "'. A new input must be added to RendererPoseKey.", renderer);
            }
        }
    }
}
