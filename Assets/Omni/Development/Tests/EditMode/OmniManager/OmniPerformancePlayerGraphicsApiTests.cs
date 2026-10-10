using System;
using NUnit.Framework;
using Omni.Editor.Performance;
using UnityEngine.Rendering;

namespace Omni.Editor.Manager.Tests
{
    /// <summary>Garden性能BuildのDX12一時切替を検証します。</summary>
    [TestFixture]
    public sealed class OmniPerformancePlayerGraphicsApiTests
    {
        /// <summary>Build処理が例外終了しても元のGraphics API配列へ戻します。</summary>
        [Test]
        public void ExecuteWithBenchmarkGraphicsApis_ExceptionRestoresOriginalApis()
        {
            GraphicsDeviceType[] current = { GraphicsDeviceType.Direct3D11 };
            bool useDefaultApis = true;
            int setCount = 0;
            int setDefaultCount = 0;
            int synchronizeCount = 0;

            Assert.Throws<InvalidOperationException>(() =>
                OmniPerformancePlayerBuilder.ExecuteWithBenchmarkGraphicsApis(
                    () => useDefaultApis,
                    value =>
                    {
                        useDefaultApis = value;
                        setDefaultCount++;
                    },
                    () => (GraphicsDeviceType[])current.Clone(),
                    value =>
                    {
                        current = (GraphicsDeviceType[])value.Clone();
                        setCount++;
                    },
                    () => synchronizeCount++,
                    () => throw new InvalidOperationException("expected")));

            Assert.That(setCount, Is.EqualTo(2));
            Assert.That(setDefaultCount, Is.EqualTo(2));
            Assert.That(synchronizeCount, Is.EqualTo(2));
            Assert.That(useDefaultApis, Is.True);
            Assert.That(current, Is.EqualTo(new[] { GraphicsDeviceType.Direct3D11 }));
        }

        /// <summary>
        /// PlayerSettingsがDX12単独へ切り替わらなければ、重いBuildへ入る前に停止します。
        /// </summary>
        [Test]
        public void ExecuteWithBenchmarkGraphicsApis_SettingDidNotApply_DoesNotBuild()
        {
            GraphicsDeviceType[] reportedApis =
                { GraphicsDeviceType.Direct3D11 };
            bool reportedUseDefaultApis = true;
            bool buildInvoked = false;
            int synchronizeCount = 0;

            InvalidOperationException exception =
                Assert.Throws<InvalidOperationException>(() =>
                    OmniPerformancePlayerBuilder.ExecuteWithBenchmarkGraphicsApis(
                        () => reportedUseDefaultApis,
                        _ => { },
                        () => (GraphicsDeviceType[])reportedApis.Clone(),
                        _ => { },
                        () => synchronizeCount++,
                        () => buildInvoked = true));

            Assert.That(buildInvoked, Is.False);
            Assert.That(synchronizeCount, Is.EqualTo(2));
            Assert.That(exception.Message, Does.Contain("Direct3D12"));
        }

        /// <summary>
        /// Build本体から見えるGraphics APIはDX12単独で、終了後は元設定へ戻します。
        /// </summary>
        [Test]
        public void ExecuteWithBenchmarkGraphicsApis_Applied_BuildSeesDx12Only()
        {
            GraphicsDeviceType[] current =
                { GraphicsDeviceType.Direct3D11 };
            bool useDefaultApis = true;
            bool buildInvoked = false;

            OmniPerformancePlayerBuilder.ExecuteWithBenchmarkGraphicsApis(
                () => useDefaultApis,
                value => useDefaultApis = value,
                () => (GraphicsDeviceType[])current.Clone(),
                value => current = (GraphicsDeviceType[])value.Clone(),
                () => { },
                () =>
                {
                    buildInvoked = true;
                    Assert.That(useDefaultApis, Is.False);
                    Assert.That(
                        current,
                        Is.EqualTo(new[] { GraphicsDeviceType.Direct3D12 }));
                });

            Assert.That(buildInvoked, Is.True);
            Assert.That(useDefaultApis, Is.True);
            Assert.That(
                current,
                Is.EqualTo(new[] { GraphicsDeviceType.Direct3D11 }));
        }

        /// <summary>S00、EarthToMoon、Gardenの性能PlayerはDX12固定トランザクションを使います。</summary>
        [Test]
        public void RequiresDx12Build_EarthToMoonAndGardenAreEnabled()
        {
            Assert.That(
                OmniPerformancePlayerBuilder.RequiresDx12BuildForTests("S00"),
                Is.True);
            Assert.That(
                OmniPerformancePlayerBuilder.RequiresDx12BuildForTests("S08"),
                Is.True);
            Assert.That(
                OmniPerformancePlayerBuilder.RequiresDx12BuildForTests("S10"),
                Is.True);
            Assert.That(
                OmniPerformancePlayerBuilder.RequiresDx12BuildForTests("S10A"),
                Is.True);
            Assert.That(
                OmniPerformancePlayerBuilder.RequiresDx12BuildForTests("EarthToMoon"),
                Is.True);
            Assert.That(
                OmniPerformancePlayerBuilder.RequiresDx12BuildForTests("Garden"),
                Is.True);
            Assert.That(
                OmniPerformancePlayerBuilder.RequiresDx12BuildForTests("Scale"),
                Is.False);
        }

        /// <summary>元にWindows専用設定が無ければ、一時DX12設定を完全に除去します。</summary>
        [Test]
        public void RestoreWindowsGraphicsApiEntry_OriginalEntryAbsent_RemovesTemporaryEntry()
        {
            const string current =
                "  m_BuildTargetGraphicsAPIs:\n" +
                "  - m_BuildTarget: LinuxStandaloneSupport\n" +
                "    m_APIs: 1500000011000000\n" +
                "    m_Automatic: 0\n" +
                "  - m_BuildTarget: WindowsStandaloneSupport\n" +
                "    m_APIs: 12000000\n" +
                "    m_Automatic: 0\n" +
                "  m_DefaultShaderChunkSizeInMB: 16\n";

            string restored =
                OmniGardenGraphicsApiBuildTransaction.RestoreWindowsGraphicsApiEntry(
                    current,
                    string.Empty);

            Assert.That(restored, Does.Not.Contain("WindowsStandaloneSupport"));
            Assert.That(restored, Does.Contain("LinuxStandaloneSupport"));
            Assert.That(restored, Does.Contain("m_DefaultShaderChunkSizeInMB: 16"));
        }

        /// <summary>元にWindows専用設定があれば、そのYAMLをバイト相当で復元します。</summary>
        [Test]
        public void RestoreWindowsGraphicsApiEntry_OriginalEntryPresent_RestoresExactEntry()
        {
            const string originalEntry =
                "  - m_BuildTarget: WindowsStandaloneSupport\r\n" +
                "    m_APIs: 0b000000\r\n" +
                "    m_Automatic: 1\r\n";
            const string current =
                "  m_BuildTargetGraphicsAPIs:\r\n" +
                "  - m_BuildTarget: WindowsStandaloneSupport\r\n" +
                "    m_APIs: 12000000\r\n" +
                "    m_Automatic: 0\r\n" +
                "  m_DefaultShaderChunkSizeInMB: 16\r\n";

            string restored =
                OmniGardenGraphicsApiBuildTransaction.RestoreWindowsGraphicsApiEntry(
                    current,
                    originalEntry);

            Assert.That(restored, Does.Contain(originalEntry));
            Assert.That(restored, Does.Not.Contain("m_APIs: 12000000"));
        }
    }
}
