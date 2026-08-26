using System.Runtime.Serialization;
using UnityEngine;

namespace Omni.Core
{
    /// <summary>
    /// <see cref="LogicalScalar"/>をUnityの<see cref="SerializeField"/>で直接保持できるようにする
    /// シリアライズ用ラッパーです。
    /// <para>
    /// <see cref="LogicalScalar"/>自体は<c>readonly struct</c>で書き込み可能フィールドを持たないため
    /// Unityの標準シリアライザでは扱えません。このラッパーは<see cref="LogicalIntRaw.ToLimbArray"/>/
    /// <see cref="LogicalIntRaw.FromLimbArray"/>を介して、シリアライズ時にlimb配列へパックし、
    /// デシリアライズ時に<see cref="LogicalScalar"/>へ復元します。
    /// 利用側は暗黙変換で通常の<see cref="LogicalScalar"/>と同様に読み書きできます。
    /// </para>
    /// </summary>
    [System.Serializable]
    public struct LogicalScalarField : ISerializationCallbackReceiver
    {
        [SerializeField] private ulong[] m_Limbs;
        private LogicalScalar m_Value;

        /// <summary><see cref="LogicalScalar"/>への暗黙変換です。</summary>
        public static implicit operator LogicalScalar(LogicalScalarField field) => field.m_Value;

        /// <summary><see cref="LogicalScalar"/>からの暗黙変換です。</summary>
        public static implicit operator LogicalScalarField(LogicalScalar value) => new LogicalScalarField { m_Value = value };

        /// <summary>
        /// 任意精度の10進文字列からフィールドを構築します。変換に失敗した場合はゼロになります。
        /// </summary>
        public static LogicalScalarField FromString(string text)
        {
            if (!LogicalScalar.TryParse(text, out LogicalScalar value))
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
            m_Value = new LogicalScalar(LogicalIntRaw.FromLimbArray(m_Limbs));
        }
    }
}
