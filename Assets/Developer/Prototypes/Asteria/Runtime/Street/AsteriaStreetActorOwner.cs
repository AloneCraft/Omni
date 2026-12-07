using System;
using Omni.BatchRendering;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using L = Omni.Logical;

namespace Omni.Asteria
{
    /// <summary>AsteriaStreetのSiteを論理anchorとして参照し、巨大Unity祖先の無いrootで1体とGraphを所有します。</summary>
    public sealed class AsteriaStreetActorOwner : IDisposable
    {
        private readonly GameObject root;
        private readonly Transform site;
        private readonly L.Transform pose;
        private readonly L.Vector3 siteLocalPosition;
        private readonly L.Quaternion siteLocalRotation;
        private readonly L.FiniteSkinnedPresentation finitePresentation;
        private readonly Animator animator;
        private readonly AnimationClip idle, walk;
        private PlayableGraph graph;
        private AnimationClipPlayable playable;
        private AnimationClip current;
        private double elapsed;
        private bool shown, disposed;
        private int hiddenFrame;
        private int appliedRendererCount, appliedMaterialSlotCount;
        private bool appliedRadialMaterials;

        /// <summary>正規化済みPrefabとrebinding済みclipを、通りの固定位置へ配置します。</summary>
        public AsteriaStreetActorOwner(Transform site, AsteriaStreetFrame frame,
            AsteriaStreetActorPlacement placement, AsteriaStreetActorAssets.Actor assets,
            string animatorPath, bool useRadialMaterials, L.Quaternion localRotation)
        {
            if (site == null || !frame.IsValid || assets == null || assets.preparedPrefab == null ||
                animatorPath == null || assets.idle == null || assets.walkInPlace == null)
                throw new ArgumentException("確認済みactorの参照が不足しています。");
            if (assets.idle.length <= 0 || assets.walkInPlace.length <= 0 || assets.idle.legacy || assets.walkInPlace.legacy)
                throw new ArgumentException("Animator向けの有限長Idle/Walk clipが必要です。");

            idle = assets.idle; walk = assets.walkInPlace;
            this.site = site;
            siteLocalPosition = AsteriaMath.Vector(placement.X, frame.SiteY, frame.SiteZ + placement.Z);
            siteLocalRotation = localRotation;
            root = new GameObject("StreetActor_" + placement.Id) { hideFlags = HideFlags.DontSave };
            root.SetActive(false);
            try
            {
                // native骨格に巨大Site祖先を残しません。保存するlayoutとSite参照からworld rawを派生します。
                pose = root.AddComponent<L.Transform>();
                SynchronizeSiteAnchor();

                GameObject instance = UnityEngine.Object.Instantiate(assets.preparedPrefab, root.transform, false);
                ApplyMaterials(instance, assets, useRadialMaterials);
                SkinnedMeshRenderer[] renderers=instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                appliedRendererCount=renderers.Length;
                foreach(SkinnedMeshRenderer renderer in renderers)appliedMaterialSlotCount+=renderer.sharedMaterials.Length;
                appliedRadialMaterials=useRadialMaterials;
                if (useRadialMaterials) finitePresentation = root.AddComponent<L.FiniteSkinnedPresentation>();
                Transform animatorRoot = animatorPath.Length == 0 ? instance.transform : instance.transform.Find(animatorPath);
                if (animatorRoot == null) throw new InvalidOperationException("Animator階層がありません: " + animatorPath);
                animator = animatorRoot.GetComponent<Animator>() ?? animatorRoot.gameObject.AddComponent<Animator>();
                animator.runtimeAnimatorController = null;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                Play(placement.InitialMotion);
                hiddenFrame = Time.frameCount;
            }
            catch
            {
                if (graph.IsValid()) graph.Destroy();
                UnityEngine.Object.Destroy(root);
                throw;
            }
        }

        /// <summary>明示されたIdleまたはWalkInPlaceを切り替えます。WalkInPlaceは位置を変更しません。</summary>
        public void Play(AsteriaStreetActorMotion motion)
        {
            ThrowIfDisposed();
            if (motion != AsteriaStreetActorMotion.Idle && motion != AsteriaStreetActorMotion.WalkInPlace)
                throw new ArgumentOutOfRangeException(nameof(motion));
            AnimationClip clip = motion == AsteriaStreetActorMotion.Idle ? idle : walk;
            if (current == clip) return;
            if (graph.IsValid()) graph.Destroy();
            graph = PlayableGraph.Create(root.name);
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetSpeed(0);
            AnimationPlayableOutput.Create(graph, "Actor", animator).SetSourcePlayable(playable);
            current = clip; elapsed = 0;
            graph.Play();
        }

        public void Show()
        {
            ThrowIfDisposed();
            if (shown) return;
            SynchronizeSiteAnchor();
            try
            {
                // LogicalのOnEnable完了後にraw姿勢を設定し、finiteの所有を開始します。
                if (finitePresentation != null) finitePresentation.enabled = false;
                root.SetActive(true);
                SynchronizeSiteAnchor();
                if (finitePresentation != null) finitePresentation.enabled = true;
                if (finitePresentation != null && !finitePresentation.IsReady)
                    throw new InvalidOperationException("finite actorの前提が成立しません: " + finitePresentation.FailureReason);
                Evaluate(0);
                shown = true;
            }
            catch
            {
                root.SetActive(false);
                throw;
            }
        }

        public void Hide()
        {
            ThrowIfDisposed();
            if (!shown) return;
            shown = false;
            root.SetActive(false);
            hiddenFrame = Time.frameCount;
        }

        /// <summary>actor単位のgraph、finite前提、raw Logical姿勢を診断用に返します。</summary>
        public string Describe()
        {
            L.Position3 rawPosition = default;
            bool rawReady = pose != null && pose.TryGetWorldTrs(out rawPosition, out _, out _);
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "graph={0} motion={1} finite={2} finiteReason={3} raw={4} position={5} materials(radial:renderers/slots)={6}",
                graph.IsValid(), current != null ? current.name : "none",
                finitePresentation != null ? finitePresentation.IsReady.ToString() : "not-requested",
                finitePresentation != null ? finitePresentation.FailureReason : "not-requested",
                rawReady, rawReady ? rawPosition.ToString() : "unavailable",
                appliedRadialMaterials + ":" + appliedRendererCount + "renderers/" + appliedMaterialSlotCount + "slots");
        }

        /// <summary>Street.Updateから呼び、非表示30フレーム経過後だけ所有GameObjectとGraphを破棄します。</summary>
        public bool Tick(float deltaSeconds)
        {
            if (disposed) return true;
            if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0) throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
            if (site == null) { Dispose(); return true; }
            if (shown)
            {
                try { Evaluate(deltaSeconds); }
                catch { Dispose(); throw; }
            }
            else if (Time.frameCount - hiddenFrame >= AsteriaStreet.DiscardDelayFrames) Dispose();
            return disposed;
        }

        private void Evaluate(double seconds)
        {
            SynchronizeSiteAnchor();
            elapsed = (elapsed + seconds) % current.length;
            playable.SetTime(elapsed);
            graph.Evaluate(0);
        }

        /// <summary>Site local layoutからLogical演算だけでroot-level world姿勢を派生します。</summary>
        private void SynchronizeSiteAnchor()
        {
            if (site == null || pose == null || root.transform.parent != null)
                throw new InvalidOperationException("actorのSiteまたは独立native rootが失われました。");
            // 今回のAsteriaはscale1に限定します。non-uniform/shearをTRSへ黙って近似しません。
            int depth = 0;
            for (Transform currentSite = site; currentSite != null; currentSite = currentSite.parent)
            {
                if (++depth > 256) throw new InvalidOperationException("Site anchor階層が深すぎます。");
                if (currentSite.TryGetComponent(out L.Transform logical))
                {
                    if (!logical.LocalScale.Equals(L.Vector3.One))
                        throw new InvalidOperationException("Asteria actor anchorのLogical scaleは1に限定しています。");
                }
                else if (currentSite.localScale != Vector3.one)
                    throw new InvalidOperationException("Asteria actor anchorのplain scaleは1に限定しています。");
            }
            if (!L.RenderPose.TryResolve(site, out L.RenderPose sitePose) || !sitePose.PrecisionGuaranteed ||
                !L.Matrix3x3.TryMultiplyVector(sitePose.Basis, siteLocalPosition, out L.Vector3 worldOffset) ||
                !L.Position3.TryAdd(sitePose.Position, worldOffset, out L.Position3 worldPosition) ||
                !TryResolveSiteRotation(site, 0, out L.Quaternion siteRotation) ||
                !L.Quaternion.TryMultiply(siteRotation, siteLocalRotation, out L.Quaternion rotation) ||
                !L.Quaternion.TryNormalize(rotation, out L.Quaternion normalized) ||
                !pose.SetWorld(worldPosition, normalized, L.Vector3.One))
                throw new InvalidOperationException("Site rawとactor local layoutからworld Logical姿勢を合成できません。");
        }

        internal static bool TryResolveSiteRotation(Transform target, int depth, out L.Quaternion rotation)
        {
            rotation = L.Quaternion.Identity;
            if (target == null || depth >= 256) return false;
            if (target.TryGetComponent(out L.Transform logical))
                return logical.TryGetWorldTrs(out _, out rotation, out _);
            L.Quaternion parent = L.Quaternion.Identity;
            if (target.parent != null && !TryResolveSiteRotation(target.parent, depth + 1, out parent))
                return false;
            if (!L.Quaternion.TryFromFloat4(target.localRotation.x, target.localRotation.y,
                    target.localRotation.z, target.localRotation.w, out L.Quaternion local) ||
                !L.Quaternion.TryMultiply(parent, local, out L.Quaternion combined)) return false;
            return L.Quaternion.TryNormalize(combined, out rotation);
        }

        private static void ApplyMaterials(GameObject instance, AsteriaStreetActorAssets.Actor assets, bool useRadial)
        {
            Material[] lit = assets.litMaterials;
            Material[] radial = assets.radialMaterials;
            if (lit == null || lit.Length == 0 || useRadial && (radial == null || radial.Length != lit.Length))
                throw new InvalidOperationException("Lit/Radial material配列が不足または不整合です。");
            foreach (SkinnedMeshRenderer renderer in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Material[] slots = renderer.sharedMaterials;
                for (int i = 0; i < slots.Length; i++)
                {
                    int materialIndex = Array.IndexOf(lit, slots[i]);
                    if (materialIndex < 0)
                        throw new InvalidOperationException("既知の元material slotと一致しません: " + renderer.name + "/" + (slots[i] != null ? slots[i].name : "<null>"));
                    slots[i] = useRadial ? radial[materialIndex] : lit[materialIndex];
                }
                renderer.sharedMaterials = slots;
            }
        }

        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException(nameof(AsteriaStreetActorOwner));
        }

        /// <summary>Site交換、30フレーム猶予終了、Street破棄で呼びます。共有assetは破棄しません。</summary>
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (graph.IsValid()) graph.Destroy();
            if (root != null)
            {
                root.SetActive(false);
                UnityEngine.Object.Destroy(root);
            }
        }
    }
}
