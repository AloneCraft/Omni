using System.Runtime.Serialization;
using UnityEngine;

namespace Omni.Logical
{
    /// <summary>
    /// <see cref="Omni.Logical.Scalar"/>をUnityの<see cref="SerializeField"/>で直接保持できるようにする
    /// シリアライズ用ラッパーです。
    /// <para>
    /// <see cref="Omni.Logical.Scalar"/>自体は<c>readonly struct</c>で書き込み可能フィールドを持たないため
    /// Unityの標準シリアライザでは扱えません。このラッパーは<see cref="Omni.Logical.IntRaw.ToLimbArray"/>/
    /// <see cref="Omni.Logical.IntRaw.FromSerializedLimbs"/>を介して、シリアライズ時にlimb配列へパックし、
    /// デシリアライズ時に<see cref="Omni.Logical.Scalar"/>へ復元します（旧形式Q95.32の2 limbも同じ数値として読みます）。
    /// 利用側は暗黙変換で通常の<see cref="Omni.Logical.Scalar"/>と同様に読み書きできます。
    /// </para>
    /// </summary>
    [System.Serializable]
    public struct ScalarField : ISerializationCallbackReceiver
    {
        [SerializeField] private ulong[] m_Limbs;
        private Omni.Logical.Scalar m_Value;

        /// <summary><see cref="Omni.Logical.Scalar"/>への暗黙変換です。</summary>
        public static implicit operator Omni.Logical.Scalar(Omni.Logical.ScalarField field) => field.m_Value;

        /// <summary><see cref="Omni.Logical.Scalar"/>からの暗黙変換です。</summary>
        public static implicit operator Omni.Logical.ScalarField(Omni.Logical.Scalar value) => new Omni.Logical.ScalarField { m_Value = value };

        /// <summary>
        /// 任意精度の10進文字列からフィールドを構築します。変換に失敗した場合はゼロになります。
        /// </summary>
        public static Omni.Logical.ScalarField FromString(string text)
        {
            if (!Omni.Logical.Scalar.TryParse(text, out Omni.Logical.Scalar value))
            {
                return default;
            }

            return value;
        }

        /// <inheritdoc/>
        public void OnBeforeSerialize()
        {
            m_Limbs = m_Value.Raw.ToLimbArray();
        }

        /// <inheritdoc/>
        public void OnAfterDeserialize()
        {
            m_Value = new Omni.Logical.Scalar(Omni.Logical.IntRaw.FromSerializedLimbs(m_Limbs));
        }
    }
}
