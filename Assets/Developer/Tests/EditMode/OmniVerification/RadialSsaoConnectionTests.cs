using System;
using NUnit.Framework;
using Omni.Verification.Editor;

namespace Omni.Verification.Tests
{
    /// <summary>
    /// Radial の比較の採点が SSAO を Radial 対応の生成物へ接続する間の約束: 取得の間は接続され、入れ子でも
    /// 外側を解放するまで保たれ、最後の解放で取得前の状態へ戻る（取得前から接続していたなら触らない）。
    /// </summary>
    public sealed class RadialSsaoConnectionTests
    {
        [Test]
        public void Acquire_接続は最後の解放で取得前の状態へ戻る()
        {
            Assume.That(RadialSsaoConnection.HolderCount, Is.EqualTo(0), "他の採点が接続を取得中");
            bool before = RadialSsaoConnection.IsConnected;
            IDisposable outer = null;
            IDisposable inner = null;
            try
            {
                outer = RadialSsaoConnection.Acquire();
                Assert.That(RadialSsaoConnection.IsConnected, Is.True, "取得の間は Radial 対応の SSAO");
                inner = RadialSsaoConnection.Acquire();
                inner.Dispose();
                inner.Dispose();
                Assert.That(RadialSsaoConnection.HolderCount, Is.EqualTo(1), "二重の Dispose で数えすぎない");
                Assert.That(RadialSsaoConnection.IsConnected, Is.True, "内側を解放しても外側が持つ間は接続したまま");
            }
            finally
            {
                inner?.Dispose();
                outer?.Dispose();
            }

            Assert.That(RadialSsaoConnection.HolderCount, Is.EqualTo(0));
            Assert.That(RadialSsaoConnection.IsConnected, Is.EqualTo(before), "取得前の接続の状態へ戻る");
        }
    }
}
