using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    /// <summary>
    /// ランタイム生成したMeshRendererをScene BRGへ登録した結果です。
    /// Garden/OasisなどのScene Meshを、再利用されたslotの古い参照から保護するためgenerationを持ちます。
    /// </summary>
    public readonly struct RadialBatchInstanceHandle : IEquatable<RadialBatchInstanceHandle>
    {
        /// <summary>登録slotと世代番号からHandleを作成します。</summary>
        /// <param name="index">Scene backend内の0始まりslotです。負数は無効です。</param>
        /// <param name="generation">slot再利用ごとに増える世代です。0は無効です。</param>
        public RadialBatchInstanceHandle(int index, uint generation)
        {
            Index = index;
            Generation = generation;
        }

        /// <summary>Scene backend内のslotです。</summary>
        public int Index { get; }

        /// <summary>slotの再利用を区別する世代番号です。</summary>
        public uint Generation { get; }

        /// <summary>現在のbackendへ問い合わせ可能な形式かを返します。</summary>
        public bool IsValid => Index >= 0 && Generation != 0U;

        /// <inheritdoc />
        public bool Equals(RadialBatchInstanceHandle other) =>
            Index == other.Index && Generation == other.Generation;

        /// <inheritdoc />
        public override bool Equals(object obj) =>
            obj is RadialBatchInstanceHandle other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Index, Generation);

        /// <summary>2つのHandleが同じslot世代を指すかを返します。</summary>
        public static bool operator ==(RadialBatchInstanceHandle left, RadialBatchInstanceHandle right) =>
            left.Equals(right);

        /// <summary>2つのHandleが異なるslot世代を指すかを返します。</summary>
        public static bool operator !=(RadialBatchInstanceHandle left, RadialBatchInstanceHandle right) =>
            !left.Equals(right);
    }

    /// <summary>BRG instanceのどの入力が変わったかを表します。</summary>
    [Flags]
    public enum RadialBatchDirtyFlags : byte
    {
        /// <summary>変更はありません。</summary>
        None = 0,

        /// <summary>TransformまたはLogicalTransformが変わりました。</summary>
        Transform = 1 << 0,

        /// <summary>Mesh、SubMesh、MaterialまたはMaterial propertyが変わりました。</summary>
        GeometryOrMaterial = 1 << 1,

        /// <summary>Layer、Shadow、Lightmap、Motionなどのfilter設定が変わりました。</summary>
        Filtering = 1 << 2,

        /// <summary>Renderer.enabledまたはGameObjectのactive状態が変わりました。</summary>
        Visibility = 1 << 3,

        /// <summary>
        /// 同じMeshの頂点内容とBoundsだけが変わりました。Mesh/SubMesh構成・材質は不変です。
        /// 共有Meshの場合は影響する各Rendererへ通知します。UVだけの変更には通知不要です。
        /// </summary>
        MeshVertexData = 1 << 4,

        /// <summary>
        /// 同じRendererのMesh参照だけを差し替えます。Material、SubMeshの材質対応、
        /// filtering、Transform、Logical分類は不変でなければなりません。
        /// </summary>
        MeshBinding = 1 << 5,

        /// <summary>すべての入力を再評価します。</summary>
        All = Transform | GeometryOrMaterial | Filtering | Visibility |
            MeshVertexData | MeshBinding
    }

    /// <summary>
    /// 同じBRG Draw CommandへまとめられるMeshRenderer submeshの不変キーです。
    /// Rendererの位置はinstance dataなのでキーに含めません。
    /// </summary>
    public readonly struct RadialSceneBatchKey :
        IEquatable<RadialSceneBatchKey>, IComparable<RadialSceneBatchKey>
    {
        /// <summary>描画状態からBatch keyを作成します。</summary>
        public RadialSceneBatchKey(
            int meshInstanceId,
            int materialInstanceId,
            int submeshIndex,
            int renderQueue,
            int layer,
            uint renderingLayerMask,
            int lightmapIndex,
            ShadowCastingMode shadowCastingMode,
            bool receiveShadows,
            bool staticShadowCaster,
            MotionVectorGenerationMode motionMode,
            int rendererPriority,
            bool transparent,
            int lightProbeUsage = 0,
            int reflectionProbeUsage = 0,
            ulong sceneCullingMask = 0,
            bool flipWinding = false)
        {
            MeshInstanceId = meshInstanceId;
            MaterialInstanceId = materialInstanceId;
            SubmeshIndex = submeshIndex;
            RenderQueue = renderQueue;
            Layer = layer;
            RenderingLayerMask = renderingLayerMask;
            LightmapIndex = lightmapIndex;
            ShadowCastingMode = shadowCastingMode;
            ReceiveShadows = receiveShadows;
            StaticShadowCaster = staticShadowCaster;
            MotionMode = motionMode;
            RendererPriority = rendererPriority;
            Transparent = transparent;
            LightProbeUsage = lightProbeUsage;
            ReflectionProbeUsage = reflectionProbeUsage;
            SceneCullingMask = sceneCullingMask;
            FlipWinding = flipWinding;
        }

        /// <summary>共有MeshのUnity instance IDです。</summary>
        public int MeshInstanceId { get; }

        /// <summary>BRG sidecar MaterialのUnity instance IDです。</summary>
        public int MaterialInstanceId { get; }

        /// <summary>Mesh内のsubmesh indexです。</summary>
        public int SubmeshIndex { get; }

        /// <summary>Materialのrender queueです。</summary>
        public int RenderQueue { get; }

        /// <summary>GameObject layerです。</summary>
        public int Layer { get; }

        /// <summary>URP rendering layer maskです。</summary>
        public uint RenderingLayerMask { get; }

        /// <summary>Unity lightmap indexです。未使用は負数です。</summary>
        public int LightmapIndex { get; }

        /// <summary>Shadow caster設定です。</summary>
        public ShadowCastingMode ShadowCastingMode { get; }

        /// <summary>影を受けるかどうかです。</summary>
        public bool ReceiveShadows { get; }

        /// <summary>cached shadow map向けのstatic casterかどうかです。</summary>
        public bool StaticShadowCaster { get; }

        /// <summary>Motion Vector生成方式です。</summary>
        public MotionVectorGenerationMode MotionMode { get; }

        /// <summary>URP renderer priorityです。</summary>
        public int RendererPriority { get; }

        /// <summary>透明ソートが必要なMaterialかどうかです。</summary>
        public bool Transparent { get; }

        /// <summary>Light Probe利用方式の整数値です。</summary>
        public int LightProbeUsage { get; }

        /// <summary>Reflection Probe利用方式の整数値です。</summary>
        public int ReflectionProbeUsage { get; }

        /// <summary>Editor Scene可視性に使用するAuthoring GameObjectのmaskです。</summary>
        public ulong SceneCullingMask { get; }

        public bool FlipWinding { get; }

        /// <summary>常駐中に姿勢が反転したとき、描画の向きだけを置き換えます。</summary>
        internal RadialSceneBatchKey WithFlipWinding(bool flipWinding) =>
            new RadialSceneBatchKey(
                MeshInstanceId, MaterialInstanceId, SubmeshIndex, RenderQueue,
                Layer, RenderingLayerMask, LightmapIndex, ShadowCastingMode,
                ReceiveShadows, StaticShadowCaster, MotionMode, RendererPriority,
                Transparent, LightProbeUsage, ReflectionProbeUsage,
                SceneCullingMask, flipWinding);

        /// <summary>submeshだけを置き換えたkeyを返します。</summary>
        public RadialSceneBatchKey WithSubmeshIndex(int submeshIndex) =>
            new RadialSceneBatchKey(
                MeshInstanceId, MaterialInstanceId, submeshIndex, RenderQueue,
                Layer, RenderingLayerMask, LightmapIndex, ShadowCastingMode,
                ReceiveShadows, StaticShadowCaster, MotionMode, RendererPriority,
                Transparent, LightProbeUsage, ReflectionProbeUsage,
                SceneCullingMask, FlipWinding);

        /// <summary>透明状態とrender queueだけを置き換えたkeyを返します。</summary>
        public RadialSceneBatchKey WithTransparency(bool transparent, int renderQueue) =>
            new RadialSceneBatchKey(
                MeshInstanceId, MaterialInstanceId, SubmeshIndex, renderQueue,
                Layer, RenderingLayerMask, LightmapIndex, ShadowCastingMode,
                ReceiveShadows, StaticShadowCaster, MotionMode, RendererPriority,
                transparent, LightProbeUsage, ReflectionProbeUsage,
                SceneCullingMask, FlipWinding);

        /// <inheritdoc />
        public bool Equals(RadialSceneBatchKey other) =>
            MeshInstanceId == other.MeshInstanceId &&
            MaterialInstanceId == other.MaterialInstanceId &&
            SubmeshIndex == other.SubmeshIndex &&
            RenderQueue == other.RenderQueue &&
            Layer == other.Layer &&
            RenderingLayerMask == other.RenderingLayerMask &&
            LightmapIndex == other.LightmapIndex &&
            ShadowCastingMode == other.ShadowCastingMode &&
            ReceiveShadows == other.ReceiveShadows &&
            StaticShadowCaster == other.StaticShadowCaster &&
            MotionMode == other.MotionMode &&
            RendererPriority == other.RendererPriority &&
            Transparent == other.Transparent &&
            LightProbeUsage == other.LightProbeUsage &&
            ReflectionProbeUsage == other.ReflectionProbeUsage &&
            SceneCullingMask == other.SceneCullingMask &&
            FlipWinding == other.FlipWinding;

        /// <inheritdoc />
        public override bool Equals(object obj) =>
            obj is RadialSceneBatchKey other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            var first = new HashCode();
            first.Add(MeshInstanceId);
            first.Add(MaterialInstanceId);
            first.Add(SubmeshIndex);
            first.Add(RenderQueue);
            first.Add(Layer);
            first.Add(RenderingLayerMask);
            first.Add(LightmapIndex);
            first.Add(ShadowCastingMode);
            first.Add(ReceiveShadows);
            first.Add(StaticShadowCaster);
            first.Add(MotionMode);
            first.Add(RendererPriority);
            first.Add(Transparent);
            first.Add(LightProbeUsage);
            first.Add(ReflectionProbeUsage);
            first.Add(SceneCullingMask);
            first.Add(FlipWinding);
            return first.ToHashCode();
        }

        /// <inheritdoc />
        public int CompareTo(RadialSceneBatchKey other)
        {
            int comparison = MeshInstanceId.CompareTo(other.MeshInstanceId);
            if (comparison != 0) return comparison;
            comparison = MaterialInstanceId.CompareTo(other.MaterialInstanceId);
            if (comparison != 0) return comparison;
            comparison = SubmeshIndex.CompareTo(other.SubmeshIndex);
            if (comparison != 0) return comparison;
            comparison = RenderQueue.CompareTo(other.RenderQueue);
            if (comparison != 0) return comparison;
            comparison = Layer.CompareTo(other.Layer);
            if (comparison != 0) return comparison;
            comparison = RenderingLayerMask.CompareTo(other.RenderingLayerMask);
            if (comparison != 0) return comparison;
            comparison = LightmapIndex.CompareTo(other.LightmapIndex);
            if (comparison != 0) return comparison;
            // Enum.CompareTo(object)は両辺をboxingするため、同一キーの大量ソートでも
            // 一時オブジェクトを作らないよう基になるintで順序を比較します。
            comparison = ((int)ShadowCastingMode).CompareTo((int)other.ShadowCastingMode);
            if (comparison != 0) return comparison;
            comparison = ReceiveShadows.CompareTo(other.ReceiveShadows);
            if (comparison != 0) return comparison;
            comparison = StaticShadowCaster.CompareTo(other.StaticShadowCaster);
            if (comparison != 0) return comparison;
            comparison = ((int)MotionMode).CompareTo((int)other.MotionMode);
            if (comparison != 0) return comparison;
            comparison = RendererPriority.CompareTo(other.RendererPriority);
            if (comparison != 0) return comparison;
            comparison = Transparent.CompareTo(other.Transparent);
            if (comparison != 0) return comparison;
            comparison = LightProbeUsage.CompareTo(other.LightProbeUsage);
            if (comparison != 0) return comparison;
            comparison = ReflectionProbeUsage.CompareTo(other.ReflectionProbeUsage);
            if (comparison != 0) return comparison;
            comparison = SceneCullingMask.CompareTo(other.SceneCullingMask);
            if (comparison != 0) return comparison;
            return FlipWinding.CompareTo(other.FlipWinding);
        }

        /// <summary>2つのkeyが同じBatchを表すかを返します。</summary>
        public static bool operator ==(RadialSceneBatchKey left, RadialSceneBatchKey right) => left.Equals(right);

        /// <summary>2つのkeyが異なるBatchを表すかを返します。</summary>
        public static bool operator !=(RadialSceneBatchKey left, RadialSceneBatchKey right) => !left.Equals(right);
    }
}
