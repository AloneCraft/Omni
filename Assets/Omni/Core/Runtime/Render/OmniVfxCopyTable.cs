using System;
using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.VFX;

namespace Omni
{
    /// <summary>
    /// 元の VFX と、対数用の写しの対応表です。Play と Player Build の Scene に、Omni が自動で入れます（保存した Scene には入りません）。
    /// <para>
    /// 実行中に Prefab や Resources から作られた VFX は、Scene の処理では替えられません。そこで、作られたフレームの最後
    /// （<c>LateUpdate</c>）に写しへ替えます。描画の開始時に替えると、最初の 1 枚に何も映らないためです。
    /// <c>LateUpdate</c> より後に作られたものは、描画の対象へ登録するとき（<see cref="RadialGlobalRenderSystem"/>）に替えます。
    /// </para>
    /// <para>
    /// 替えると、その前に作った <see cref="VFXEventAttribute"/> は使えなくなります（Unity が、別の資産のものとして例外を出します）。
    /// VFX Graph に付属のイベントの部品は、替えた後に作り直させます。自分のコードで先に作る場合は、<see cref="UseCopy"/> を先に呼びます。
    /// </para>
    /// <para>写しは標準カメラでも元と同じ絵なので、実行中に標準カメラへ切り替えても元へ戻しません。</para>
    /// </summary>
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(32000)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class OmniVfxCopyTable : MonoBehaviour
    {
        // 同じ番号の要素どうしが、元と写しの組です。
        [SerializeField] private VisualEffectAsset[] m_Sources;
        [SerializeField] private VisualEffectAsset[] m_Copies;

        // Scene を閉じても消しません。DontDestroyOnLoad の部品が、前の Scene の Prefab から後で作ることがあるためです。
        private static readonly Dictionary<VisualEffectAsset, VisualEffectAsset> s_Copies = new();
        // 型ごとの、VFX Graph に付属のイベントの部品かどうかです。
        private static readonly Dictionary<Type, bool> s_EventBinderTypes = new();
        private static readonly List<MonoBehaviour> s_Behaviours = new();
        // このフレームに替えた VFX の、いちばん上の親です。
        private static readonly HashSet<Transform> s_SwappedRoots = new();
        private static int s_SwappedFrame = -1;
        // Play を始めるたびに増えます。表が入っていない間に消された（または前の Play の）登録を、やり直すためです。
        private static int s_Generation;
        private int m_Generation = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForPlay()
        {
            s_Copies.Clear();
            s_SwappedFrame = -1;
            s_Generation++;
        }

        /// <summary>元と写しの組を入れます。2 つの配列の長さは同じです。</summary>
        public void SetPairs(VisualEffectAsset[] sources, VisualEffectAsset[] copies)
        {
            m_Sources = sources;
            m_Copies = copies;
            if (isActiveAndEnabled && Application.isPlaying) Register();
        }

        /// <summary>元の VFX に対応する写しを探します。この Scene の組だけを見ます。</summary>
        public bool TryGetCopy(VisualEffectAsset source, out VisualEffectAsset copy)
        {
            int index = m_Sources == null || source == null ? -1 : Array.IndexOf(m_Sources, source);
            copy = index >= 0 ? m_Copies[index] : null;
            return copy != null;
        }

        /// <summary>
        /// 実行中に作った VFX を、フレームの最後を待たずに、対数用の写しへ替えます。<see cref="VFXEventAttribute"/> を作る前や、
        /// 作ったフレームでイベントを送る前に呼んでください。写しが無ければ何もせず、false を返します。
        /// </summary>
        public static bool UseCopy(VisualEffect effect)
        {
            if (effect == null || !Application.isPlaying) return false;
            // Scene の読み込みの途中では、表がまだ登録されていないことがあります。
            if (effect.visualEffectAsset != null && !s_Copies.ContainsKey(effect.visualEffectAsset))
                foreach (OmniVfxCopyTable table in FindObjectsByType<OmniVfxCopyTable>(FindObjectsInactive.Include))
                    if (table.m_Generation != s_Generation) table.Register();
            if (!Swap(effect)) return false;
            RefreshEventBinders(effect.transform.root);
            return true;
        }

        /// <summary>
        /// VFX の資産を替えます。資産を入れると Unity が影などの設定を資産の値へ戻すので、控えておいて戻します。
        /// </summary>
        public static void Assign(VisualEffect effect, VisualEffectAsset asset)
        {
            if (!effect.TryGetComponent(out Renderer renderer))
            {
                effect.visualEffectAsset = asset;
                return;
            }

            ShadowCastingMode shadows = renderer.shadowCastingMode;
            bool receiveShadows = renderer.receiveShadows;
            MotionVectorGenerationMode motionVectors = renderer.motionVectorGenerationMode;
            LightProbeUsage lightProbes = renderer.lightProbeUsage;
            ReflectionProbeUsage reflectionProbes = renderer.reflectionProbeUsage;
            effect.visualEffectAsset = asset;
            // 変わったものだけを戻します。同じ値でも書くと、Scene に余計な変更が残ることがあります。
            if (renderer.shadowCastingMode != shadows) renderer.shadowCastingMode = shadows;
            if (renderer.receiveShadows != receiveShadows) renderer.receiveShadows = receiveShadows;
            if (renderer.motionVectorGenerationMode != motionVectors) renderer.motionVectorGenerationMode = motionVectors;
            if (renderer.lightProbeUsage != lightProbes) renderer.lightProbeUsage = lightProbes;
            if (renderer.reflectionProbeUsage != reflectionProbes) renderer.reflectionProbeUsage = reflectionProbes;
        }

        /// <summary>描画の対象へ登録する Renderer が、元の VFX のままなら写しへ替えます。編集中は何もしません。</summary>
        internal static void SwapRegistered(Renderer renderer)
        {
            if (s_Copies.Count == 0 || !Application.isPlaying) return;
            if (renderer.TryGetComponent(out VisualEffect effect) && Swap(effect)) RefreshEventBinders(effect.transform.root);
        }

        private void OnEnable()
        {
            if (Application.isPlaying) Register();
        }

        private void LateUpdate()
        {
            if (m_Generation != s_Generation) Register();
            // 表は Scene ごとにありますが、調べるのは 1 フレームに 1 回で足ります。
            if (s_Copies.Count == 0 || s_SwappedFrame == Time.frameCount) return;
            s_SwappedFrame = Time.frameCount;
            foreach (VisualEffect effect in VFXManager.GetComponents())
                if (Swap(effect)) s_SwappedRoots.Add(effect.transform.root);
            if (s_SwappedRoots.Count == 0) return;
            // 同じ親の下にいくつあっても、部品を探すのは 1 回だけです。
            foreach (Transform root in s_SwappedRoots) RefreshEventBinders(root);
            s_SwappedRoots.Clear();
        }

        private void Register()
        {
            m_Generation = s_Generation;
            if (m_Sources == null || m_Copies == null) return;
            for (int index = 0; index < m_Sources.Length && index < m_Copies.Length; index++)
            {
                if (m_Sources[index] != null && m_Copies[index] != null) s_Copies[m_Sources[index]] = m_Copies[index];
            }
        }

        private static bool Swap(VisualEffect effect)
        {
            if (effect == null) return false;
            VisualEffectAsset asset = effect.visualEffectAsset;
            if (asset == null || !s_Copies.TryGetValue(asset, out VisualEffectAsset copy) || copy == null) return false;
            Assign(effect, copy);
            return true;
        }

        // VFX Graph に付属のイベントの部品は、有効になった時に VFXEventAttribute を作って持ち続けます。型が公開されていないので名前で探し、
        // 有効にし直して、写しのものを作らせます。探すのは、VFX を替えたときだけです。
        private static void RefreshEventBinders(Transform root)
        {
            // 有効にし直すと利用者のコードが動き、ここへまた来ることがあるので、先に集め終えます。
            if (root == null) return;
            List<MonoBehaviour> binders = null;
            root.GetComponentsInChildren(false, s_Behaviours);
            foreach (MonoBehaviour behaviour in s_Behaviours)
                if (behaviour != null && behaviour.isActiveAndEnabled && IsEventBinder(behaviour.GetType()))
                    (binders ??= new List<MonoBehaviour>()).Add(behaviour);
            s_Behaviours.Clear();
            if (binders == null) return;
            foreach (MonoBehaviour binder in binders)
            {
                if (binder == null || !binder.isActiveAndEnabled) continue;
                binder.enabled = false;
                binder.enabled = true;
            }
        }

        private static bool IsEventBinder(Type type)
        {
            if (s_EventBinderTypes.TryGetValue(type, out bool binder)) return binder;
            binder = type.BaseType?.FullName == "UnityEngine.VFX.Utility.VFXEventBinderBase";
            s_EventBinderTypes.Add(type, binder);
            return binder;
        }
    }
}
