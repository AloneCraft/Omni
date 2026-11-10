#if UNITY_EDITOR
using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using L = Omni.Logical;
using UObject = UnityEngine.Object;

namespace Omni.Asteria.Editor
{
    internal sealed class SkinDiagnosticSafetyInvariantException : Exception
    {
        internal SkinDiagnosticSafetyInvariantException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>Finite所有SMRの骨を参照する診断用SMRを一体だけ作り、元SMRは変更しない候補です。</summary>
    internal sealed class AsteriaSkinDiagnosticCloneScope : IDisposable
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly SkinnedMeshRenderer source;
        private readonly L.FiniteSkinnedPresentation finite;
        private readonly L.Transform logical;
        private readonly SourceSnapshot before;
        private GameObject cloneObject;
        internal SkinnedMeshRenderer Clone { get; private set; }

        private sealed class SourceSnapshot
        {
            internal bool Enabled, ForceOff, UpdateOffscreen, ForceMatrices, FiniteReady, ProxySuppressed, TransientSuppressed, PersistentSuppressed, MotionVectors;
            internal int Layer, Frame;
            internal ulong RootId, SourceId, SceneHandle;
            internal Mesh Mesh;
            internal Material[] Materials;
            internal Transform RootBone;
            internal Transform[] Bones;
            internal Matrix4x4[] BoneMatrices;
            internal float[] BlendWeights;
            internal Matrix4x4 SourceMatrix, RootBoneMatrix;
            internal Bounds LocalBounds, WorldBounds;
            internal SkinQuality Quality;
            internal L.Position3 Position;
            internal L.Quaternion Rotation;
            internal L.Vector3 Scale;
            internal string Lease;
        }

        private AsteriaSkinDiagnosticCloneScope(SkinnedMeshRenderer source, L.FiniteSkinnedPresentation finite, L.Transform logical)
        {
            this.source = source; this.finite = finite; this.logical = logical;
            before = Snapshot();
            if (!before.FiniteReady || !before.ForceOff || !before.TransientSuppressed || !LeaseIsFiniteOwner(before.Lease))
                throw new InvalidOperationException("有限所有SMRのcamera間抑止を観測できません。");
        }

        /// <summary>cloneを作らずsourceの全stateを記録する読み取り専用guardです。</summary>
        internal static Action CreateGuard(SkinnedMeshRenderer source, L.FiniteSkinnedPresentation finite, L.Transform logical)
        {
            var guard = new AsteriaSkinDiagnosticCloneScope(source, finite, logical);
            return guard.AssertSourceUnchanged;
        }

        internal string SourceLease => before.Lease;

        /// <summary>source と同じ骨・mesh・quality・blend shapeを持つ別SMRを作ります。描画内容の同値は未証明です。</summary>
        internal AsteriaSkinDiagnosticCloneScope(SkinnedMeshRenderer source, L.FiniteSkinnedPresentation finite,
            L.Transform logical, int diagnosticLayer, Material[] diagnosticMaterials)
        {
            this.source = source; this.finite = finite; this.logical = logical;
            if (source == null || finite == null || logical == null || !finite.IsReady || source.sharedMesh == null ||
                source.rootBone == null || diagnosticLayer < 0 || diagnosticLayer > 31 || diagnosticMaterials == null ||
                finite.gameObject != logical.gameObject || !source.transform.IsChildOf(logical.transform) ||
                diagnosticMaterials.Length != source.sharedMesh.subMeshCount || source.GetComponent<Cloth>() != null)
                throw new InvalidOperationException("診断用cloneの前提が不足しています。");
            before = Snapshot();
            if (!before.ForceOff || !before.TransientSuppressed || before.ProxySuppressed || !before.UpdateOffscreen || !before.ForceMatrices || !LeaseIsFiniteOwner(before.Lease))
                throw new InvalidOperationException("有限presentationのcamera間抑止を検証できません。");
            try
            {
                cloneObject = new GameObject("AsteriaSkinDiagnosticClone") { hideFlags = HideFlags.HideAndDontSave, layer = diagnosticLayer };
                cloneObject.SetActive(false);
                SceneManager.MoveGameObjectToScene(cloneObject, source.gameObject.scene);
                // root-level TRSとしてnative world行列を再現できないshear等は不成立にします。
                cloneObject.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
                cloneObject.transform.localScale = source.transform.lossyScale;
                if (Delta(cloneObject.transform.localToWorldMatrix, source.transform.localToWorldMatrix) > 1e-5f)
                    throw new InvalidOperationException("source native transformをroot TRSへ再現できません。");
                Clone = cloneObject.AddComponent<SkinnedMeshRenderer>();
                Clone.sharedMesh = source.sharedMesh;
                Clone.bones = source.bones;
                Clone.rootBone = source.rootBone;
                Clone.quality = source.quality;
                Clone.skinnedMotionVectors = source.skinnedMotionVectors;
                Clone.updateWhenOffscreen = true;
                Clone.forceMatrixRecalculationPerRender = true;
                Clone.localBounds = source.localBounds;
                Clone.sharedMaterials = diagnosticMaterials;
                for (int i = 0; i < before.BlendWeights.Length; i++) Clone.SetBlendShapeWeight(i, before.BlendWeights[i]);
                cloneObject.SetActive(true);
                if (Clone.GetComponentInParent<L.Transform>(true) != null || !Clone.enabled || Clone.forceRenderingOff ||
                    Clone.rootBone != source.rootBone || Clone.sharedMesh != source.sharedMesh || Clone.quality != source.quality ||
                    Clone.skinnedMotionVectors != source.skinnedMotionVectors)
                    throw new InvalidOperationException("cloneの分離または参照が成立しません。");
                Transform[] cloneBones = Clone.bones;
                if (cloneBones.Length != before.Bones.Length) throw new InvalidOperationException("clone骨数が異なります。");
                for (int i = 0; i < cloneBones.Length; i++) if (cloneBones[i] != before.Bones[i]) throw new InvalidOperationException("clone骨参照が異なります。");
                for (int i = 0; i < before.BlendWeights.Length; i++) if (Clone.GetBlendShapeWeight(i) != before.BlendWeights[i]) throw new InvalidOperationException("clone blend shapeが異なります。");
                AssertSourceUnchanged();
            }
            catch
            {
                if (cloneObject != null) UObject.DestroyImmediate(cloneObject);
                cloneObject = null; Clone = null;
                AssertSourceUnchanged();
                throw;
            }
        }

        /// <summary>Camera.Renderが終わった後、元Renderer、論理値、骨、leaseが同じか検査します。</summary>
        internal void AssertSourceUnchanged()
        {
            SourceSnapshot after;
            try { after = Snapshot(); }
            catch (Exception error) { throw new SkinDiagnosticSafetyInvariantException("元SMR/registryの事後観測に失敗しました。", error); }
            if (before.Enabled != after.Enabled || before.ForceOff != after.ForceOff || before.Layer != after.Layer ||
                before.UpdateOffscreen != after.UpdateOffscreen || before.ForceMatrices != after.ForceMatrices ||
                before.MotionVectors != after.MotionVectors || before.Quality != after.Quality ||
                !before.LocalBounds.Equals(after.LocalBounds) || !before.WorldBounds.Equals(after.WorldBounds) ||
                before.FiniteReady != after.FiniteReady || before.ProxySuppressed != after.ProxySuppressed ||
                before.TransientSuppressed != after.TransientSuppressed || before.PersistentSuppressed != after.PersistentSuppressed ||
                before.RootId != after.RootId || before.SourceId != after.SourceId || before.SceneHandle != after.SceneHandle ||
                before.Frame != after.Frame || before.Mesh != after.Mesh || before.RootBone != after.RootBone || before.Lease != after.Lease ||
                !before.Position.Equals(after.Position) || !before.Rotation.Equals(after.Rotation) || !before.Scale.Equals(after.Scale) ||
                Delta(before.SourceMatrix, after.SourceMatrix) > 1e-6f || Delta(before.RootBoneMatrix, after.RootBoneMatrix) > 1e-6f ||
                before.Materials.Length != after.Materials.Length || before.Bones.Length != after.Bones.Length || before.BlendWeights.Length != after.BlendWeights.Length)
                throw new SkinDiagnosticSafetyInvariantException("元SMR、rawまたは抑止leaseの状態が変化しました。復元を推測せずFailedにします。");
            for (int i = 0; i < before.Materials.Length; i++) if (before.Materials[i] != after.Materials[i]) throw new SkinDiagnosticSafetyInvariantException("元materialが変化しました。");
            for (int i = 0; i < before.Bones.Length; i++) if (before.Bones[i] != after.Bones[i] || Delta(before.BoneMatrices[i], after.BoneMatrices[i]) > 1e-6f) throw new SkinDiagnosticSafetyInvariantException("元骨または姿勢が変化しました。");
            for (int i = 0; i < before.BlendWeights.Length; i++) if (before.BlendWeights[i] != after.BlendWeights[i]) throw new SkinDiagnosticSafetyInvariantException("元blend shapeが変化しました。");
        }

        /// <summary>診断Cameraの後で、cloneがCore収集・抑止経路へ入らなかったことを観測します。</summary>
        internal void AssertCloneUntracked()
        {
            try
            {
                if (Clone == null || Clone.forceRenderingOff || L.RenderProxyRegistry.IsSourceSuppressed(Clone))
                    throw new SkinDiagnosticSafetyInvariantException("診断cloneが抑止または破棄されました。");
                Type system = typeof(L.Transform).Assembly.GetType("Omni.RadialGlobalRenderSystem");
                foreach (string field in new[] { "s_Targets", "s_PreciseTargets", "s_NonRadialTargets" })
                {
                    if (system?.GetField(field, BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) is not IEnumerable targets)
                        throw new SkinDiagnosticSafetyInvariantException("Coreのclone収集状態を確認できません: " + field);
                    foreach (object entry in targets) if (ReferenceEquals(entry, Clone))
                        throw new SkinDiagnosticSafetyInvariantException("診断cloneがCoreの対象一覧へ入りました: " + field);
                }
            }
            catch (SkinDiagnosticSafetyInvariantException) { throw; }
            catch (Exception error) { throw new SkinDiagnosticSafetyInvariantException("Coreのclone収集状態の事後観測に失敗しました。", error); }
        }

        /// <summary>所有cloneだけを破棄し、その後の元状態を確認します。元leaseの解除・再取得は行いません。</summary>
        public void Dispose()
        {
            if (cloneObject != null) UObject.DestroyImmediate(cloneObject);
            cloneObject = null; Clone = null;
            AssertSourceUnchanged();
        }

        private SourceSnapshot Snapshot()
        {
            if (source == null || finite == null || logical == null || source.sharedMesh == null || source.rootBone == null ||
                !logical.TryGetWorldTrs(out L.Position3 p, out L.Quaternion q, out L.Vector3 s))
                throw new InvalidOperationException("元Actorが失われたため比較できません。");
            Transform[] bones = source.bones;
            var matrices = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) throw new InvalidOperationException("元Actorの骨がありません。");
                matrices[i] = bones[i].localToWorldMatrix;
            }
            var weights = new float[source.sharedMesh.blendShapeCount];
            for (int i = 0; i < weights.Length; i++) weights[i] = source.GetBlendShapeWeight(i);
            return new SourceSnapshot { Enabled = source.enabled, ForceOff = source.forceRenderingOff, Layer = source.gameObject.layer,
                UpdateOffscreen = source.updateWhenOffscreen, ForceMatrices = source.forceMatrixRecalculationPerRender,
                MotionVectors = source.skinnedMotionVectors, Quality = source.quality, LocalBounds = source.localBounds, WorldBounds = source.bounds,
                FiniteReady = finite.IsReady, ProxySuppressed = L.RenderProxyRegistry.IsSourceSuppressed(source),
                TransientSuppressed = RegistryFlag("IsTransientlySuppressed"), PersistentSuppressed = RegistryFlag("IsPersistentlySuppressed"),
                RootId = EntityId.ToULong(logical.gameObject.GetEntityId()), SourceId = EntityId.ToULong(source.GetEntityId()),
                SceneHandle = source.gameObject.scene.handle.GetRawData(), Frame = Time.frameCount, Mesh = source.sharedMesh,
                Materials = source.sharedMaterials, RootBone = source.rootBone, Bones = bones, BoneMatrices = matrices, BlendWeights = weights,
                SourceMatrix = source.localToWorldMatrix, RootBoneMatrix = source.rootBone.localToWorldMatrix,
                Position = p, Rotation = q, Scale = s, Lease = FiniteLease() };
        }

        private bool RegistryFlag(string method)
        {
            Type registry = typeof(L.Transform).Assembly.GetType("Omni.RadialRendererSuppressionRegistry");
            MethodInfo getter = registry?.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic);
            if (getter == null) throw new InvalidOperationException("抑止registryを観測できません: " + method);
            return (bool)getter.Invoke(null, new object[] { source });
        }

        private string FiniteLease()
        {
            FieldInfo list = typeof(L.FiniteSkinnedPresentation).GetField("m_Renderers", Instance);
            if (list?.GetValue(finite) is not IEnumerable states) throw new InvalidOperationException("Finite所有一覧を観測できません。");
            foreach (object state in states)
            {
                Type type = state.GetType();
                if (!ReferenceEquals(type.GetField("Renderer", Instance)?.GetValue(state), source)) continue;
                object lease = type.GetField("SuppressionLease", Instance)?.GetValue(state);
                if (lease == null) throw new InvalidOperationException("Finite leaseを観測できません。");
                Type lt = lease.GetType();
                object id = lt.GetProperty("RendererEntityId", Instance)?.GetValue(lease);
                object generation = lt.GetProperty("Generation", Instance)?.GetValue(lease);
                object owner = lt.GetProperty("Owner", Instance)?.GetValue(lease);
                object valid = lt.GetProperty("IsValid", Instance)?.GetValue(lease);
                if (id is not ulong entityId || generation is not uint leaseGeneration || valid is not bool leaseValid ||
                    !leaseValid || owner == null || !string.Equals(owner.ToString(), "FiniteSkinned", StringComparison.Ordinal) ||
                    entityId != EntityId.ToULong(source.GetEntityId()))
                    throw new InvalidOperationException("Finite lease形状/所有が不明です。");
                Type registry = typeof(L.Transform).Assembly.GetType("Omni.RadialRendererSuppressionRegistry");
                FieldInfo entriesField = registry?.GetField("s_TransientEntries", BindingFlags.Static | BindingFlags.NonPublic);
                if (entriesField?.GetValue(null) is not IDictionary entries || !entries.Contains(entityId))
                    throw new InvalidOperationException("Transient registry entryが不明です。");
                object entry = entries[entityId];
                Type entryType = entry?.GetType();
                if (entryType == null || entryType.FullName != "Omni.RadialRendererSuppressionRegistry+TransientEntry")
                    throw new InvalidOperationException("Transient registry entry型が不明です。");
                object entryRenderer = entryType.GetField("Renderer", Instance)?.GetValue(entry);
                object entryGeneration = entryType.GetField("Generation", Instance)?.GetValue(entry);
                object entryOwners = entryType.GetField("Owners", Instance)?.GetValue(entry);
                if (!ReferenceEquals(entryRenderer, source) || entryGeneration is not uint actualGeneration ||
                    actualGeneration != leaseGeneration || entryOwners == null ||
                    entryOwners.GetType() != owner.GetType() ||
                    (Convert.ToUInt64(entryOwners) & Convert.ToUInt64(owner)) != Convert.ToUInt64(owner))
                    throw new InvalidOperationException("Transient registryとFinite leaseが一致しません。");
                // Owners全体を比較することで別ownerの追加/解除も検出する。
                return entityId + "/" + leaseGeneration + "/" + owner + "/" + leaseValid + "/owners=" + Convert.ToUInt64(entryOwners);
            }
            throw new InvalidOperationException("このRendererのFinite所有が見つかりません。");
        }

        private static bool LeaseIsFiniteOwner(string lease) => lease.Contains("/FiniteSkinned/True/owners=");
        private static float Delta(Matrix4x4 a, Matrix4x4 b)
        {
            float max = 0;
            for (int i = 0; i < 16; i++)
            {
                if (!float.IsFinite(a[i]) || !float.IsFinite(b[i])) return float.PositiveInfinity;
                max = Mathf.Max(max, Mathf.Abs(a[i] - b[i]));
            }
            return max;
        }
    }
}
#endif
