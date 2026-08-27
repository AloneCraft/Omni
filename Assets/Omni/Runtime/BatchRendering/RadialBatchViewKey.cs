using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omni.BatchRendering
{
    /// <summary>
    /// BRG callbackのviewを識別する不変キーです。
    /// <para>
    /// Unity 6000では <see cref="BatchPackedCullingViewID.GetInstanceID"/> が廃止されているため、
    /// Cameraのinstance IDではなく <see cref="EntityId"/> の64bit表現を保持します。
    /// SaturnシーンのGame View、Scene View、比較用CameraはこのキーごとにGPU bufferとBatchIDを分離します。
    /// </para>
    /// </summary>
    public readonly struct RadialBatchViewKey : IEquatable<RadialBatchViewKey>
    {
        private readonly ulong m_Value;

        /// <summary>BRG viewを一意に表す生のEntityId値です。</summary>
        public ulong Value => m_Value;

        /// <summary>有効なEntityIdからキーを作成します。</summary>
        /// <param name="entityId">Camera等のUnity Objectを表すEntityId。無効値なら無効キーになります。</param>
        public RadialBatchViewKey(EntityId entityId)
        {
            m_Value = EntityId.ToULong(entityId);
        }

        /// <summary>テスト・IPC向けに既知の64bit値からキーを作成します。</summary>
        /// <param name="value">EntityId.ToULongで取得した値。0は無効キーです。</param>
        public RadialBatchViewKey(ulong value)
        {
            m_Value = value;
        }

        /// <summary>キーが有効なUnity Entityを表すかを返します。</summary>
        public bool IsValid => m_Value != 0UL;

        /// <summary>BRG callbackのviewIDからキーを作成します。</summary>
        /// <param name="cullingContext">Unityが現在のCamera culling用に渡す読み取り専用コンテキストです。</param>
        public static RadialBatchViewKey FromCullingContext(in BatchCullingContext cullingContext)
        {
            return new RadialBatchViewKey(cullingContext.viewID.GetEntityId());
        }

        /// <summary>Cameraコンポーネントから同じviewキーを作成します。</summary>
        /// <param name="camera">SaturnシーンでBRGを描画するCamera。nullなら無効キーを返します。</param>
        public static RadialBatchViewKey FromCamera(Camera camera)
        {
            return camera == null
                ? default
                : new RadialBatchViewKey(camera.GetEntityId());
        }

        /// <inheritdoc />
        public bool Equals(RadialBatchViewKey other)
        {
            return m_Value == other.m_Value;
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is RadialBatchViewKey other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return m_Value.GetHashCode();
        }

        /// <summary>2つのviewキーが同じCamera/Scene viewを表すかを比較します。</summary>
        public static bool operator ==(RadialBatchViewKey left, RadialBatchViewKey right)
        {
            return left.Equals(right);
        }

        /// <summary>2つのviewキーが異なるCamera/Scene viewを表すかを比較します。</summary>
        public static bool operator !=(RadialBatchViewKey left, RadialBatchViewKey right)
        {
            return !left.Equals(right);
        }
    }
}
